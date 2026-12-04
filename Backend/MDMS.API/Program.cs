using System.Security.Claims;
using System.Text;
using MDMS.API;
using MDMS.Application.Authentication;
using MDMS.Domain.Entities;
using MDMS.Infrastructure;
using MDMS.Infrastructure.Data;
using MDMS.API.Services;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.IdentityModel.Tokens;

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

builder.Services.AddControllers();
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
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IPasswordHashService, IdentityPasswordHashService>();
builder.Services.AddScoped<IPasswordHasher<AppUser>, PasswordHasher<AppUser>>();
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.Configure<PasswordResetOptions>(builder.Configuration.GetSection(PasswordResetOptions.SectionName));
builder.Services.Configure<SmtpEmailOptions>(builder.Configuration.GetSection(SmtpEmailOptions.SectionName));
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddSingleton<PasswordResetEmailQueue>();
builder.Services.AddSingleton<IEmailSender>(serviceProvider =>
    serviceProvider.GetRequiredService<PasswordResetEmailQueue>());
builder.Services.AddSingleton<SmtpEmailSender>();
builder.Services.AddHostedService<PasswordResetEmailWorker>();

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
    });
builder.Services.AddAuthorization();

builder.Services.AddInfrastructure(builder.Configuration);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/health", () => Results.Ok(new { status = "healthy" })).AllowAnonymous();
app.MapControllers();

await DatabaseInitializer.InitializeAsync(app.Services, app.Configuration);

app.Run();

public partial class Program { }
