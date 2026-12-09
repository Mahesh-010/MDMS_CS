using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using MDMS.API;
using MDMS.API.Services;
using MDMS.API.Services.Imports;
using MDMS.API.Messaging;
using MDMS.Application.Authentication;
using MDMS.Application.Billing;
using MDMS.Domain.Entities;
using MDMS.Infrastructure;
using MDMS.Infrastructure.Data;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using QuestPDF.Infrastructure;

QuestPDF.Settings.License = LicenseType.Community;

var builder = WebApplication.CreateBuilder(args);

NeonConnectionConfiguration.Apply(builder.Configuration, builder.Environment.ContentRootPath);

var resetPageUrl = builder.Configuration["PasswordReset:ResetPageUrl"];
if (!Uri.TryCreate(resetPageUrl, UriKind.Absolute, out var resetPageUri)
    || (resetPageUri.Scheme != Uri.UriSchemeHttp && resetPageUri.Scheme != Uri.UriSchemeHttps)
    || (!builder.Environment.IsDevelopment() && resetPageUri.Scheme != Uri.UriSchemeHttps))
{
    throw new InvalidOperationException(
        "PasswordReset:ResetPageUrl must be an absolute HTTP URL for development and HTTPS URL otherwise.");
}

var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>();
if (allowedOrigins is null || allowedOrigins.Length == 0)
{
    allowedOrigins = ["http://localhost:5081", "https://localhost:7150"];
}

builder.Services.AddCors(options =>
{
    options.AddPolicy("Frontend", policy =>
        policy.WithOrigins(allowedOrigins)
            .AllowAnyHeader()
            .AllowAnyMethod());
});

builder.Services.AddControllers();
builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("password-reset", context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions
            {
                PermitLimit = 5,
                Window = TimeSpan.FromMinutes(15),
                QueueLimit = 0,
                AutoReplenishment = true
            }));
});

builder.Services.AddMdmsInfrastructure(builder.Configuration);
builder.Services.AddOptions<BillingOptions>()
    .Bind(builder.Configuration.GetSection(BillingOptions.SectionName))
    .Validate(options => options.RatePerKwhInr > 0m, "Billing:RatePerKwhInr must be greater than zero.")
    .ValidateOnStart();
builder.Services.AddSingleton<IBillingCalculator, FixedTariffBillingCalculator>();
builder.Services.AddIdentityCore<AppUser>(options =>
    {
        options.User.RequireUniqueEmail = true;
        options.Password.RequiredLength = 12;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.AllowedForNewUsers = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
    })
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<MdmsDbContext>()
    .AddDefaultTokenProviders();
builder.Services.AddScoped<IAuthService, JwtIdentityAuthService>();
builder.Services.AddScoped<IPasswordHashService, IdentityPasswordHashService>();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.Configure<PasswordResetOptions>(builder.Configuration.GetSection(PasswordResetOptions.SectionName));
builder.Services.Configure<SmtpEmailOptions>(builder.Configuration.GetSection(SmtpEmailOptions.SectionName));
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddSingleton<CsvImportParser>();
builder.Services.AddScoped<CustomerCsvImportValidator>();
builder.Services.AddScoped<MeterCsvImportValidator>();
builder.Services.AddScoped<CustomerCsvImportService>();
builder.Services.AddScoped<MeterCsvImportService>();
builder.Services.AddSingleton<PasswordResetEmailQueue>();
builder.Services.AddSingleton<IEmailSender>(serviceProvider =>
    serviceProvider.GetRequiredService<PasswordResetEmailQueue>());
builder.Services.AddSingleton<SmtpEmailSender>();
builder.Services.AddHostedService<PasswordResetEmailWorker>();
builder.Services.Configure<RabbitMqOptions>(builder.Configuration.GetSection("RabbitMq"));
builder.Services.AddSingleton<IMeterCommandPublisher, RabbitMqMeterCommandPublisher>();

var jwtOptions = builder.Configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
    ?? throw new InvalidOperationException("JWT configuration is missing.");
if (Encoding.UTF8.GetByteCount(jwtOptions.SigningKey) < 32)
{
    throw new InvalidOperationException("Jwt:SigningKey must contain at least 32 UTF-8 bytes.");
}
if (jwtOptions.ExpiryMinutes is < 5 or > 120)
{
    throw new InvalidOperationException("Jwt:ExpiryMinutes must be between 5 and 120.");
}

builder.Services.Configure<JwtOptions>(builder.Configuration.GetSection(JwtOptions.SectionName));
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer(options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtOptions.SigningKey)),
            ValidateIssuer = true,
            ValidIssuer = jwtOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = jwtOptions.Audience,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30),
            NameClaimType = ClaimTypes.Name,
            RoleClaimType = ClaimTypes.Role
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = async context =>
            {
                var userIdRaw = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
                var tokenVersionRaw = context.Principal?.FindFirstValue("token_version");
                var roleClaim = context.Principal?.FindFirstValue(ClaimTypes.Role);
                if (!Guid.TryParse(userIdRaw, out var userId)
                    || !int.TryParse(tokenVersionRaw, out var tokenVersion))
                {
                    context.Fail("Invalid token claims.");
                    return;
                }

                var db = context.HttpContext.RequestServices.GetRequiredService<MdmsDbContext>();
                var account = await db.Users
                    .AsNoTracking()
                    .Where(u => u.Id == userId)
                    .Select(u => new
                    {
                        u.IsActive,
                        u.IsSetupPending,
                        u.TokenVersion,
                        u.Role,
                        u.ZoneId,
                        ZoneIsActive = u.Zone != null && u.Zone.IsActive
                    })
                    .SingleOrDefaultAsync(context.HttpContext.RequestAborted);

                if (account is null
                    || !account.IsActive
                    || account.IsSetupPending
                    || account.TokenVersion != tokenVersion
                    || !string.Equals(roleClaim, account.Role.ToString(), StringComparison.Ordinal)
                    || (account.Role == UserRole.ZoneAdmin && !account.ZoneIsActive))
                {
                    context.Fail("Account is inactive or token has been revoked.");
                    return;
                }

                if (account.Role == UserRole.ZoneAdmin
                    && (!Guid.TryParse(context.Principal?.FindFirstValue("zone_id"), out var tokenZoneId)
                        || account.ZoneId != tokenZoneId))
                {
                    context.Fail("The token zone does not match the user's assigned zone.");
                }
            }
        };
    });
builder.Services.AddAuthorization();

var app = builder.Build();

app.UseExceptionHandler();
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}
else
{
    app.UseHttpsRedirection();
}

app.UseRouting();
app.UseCors("Frontend");
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" })).AllowAnonymous();
app.MapControllers();

await DatabaseInitializer.InitializeAsync(app.Services, app.Configuration);

app.Run();

public partial class Program { }
