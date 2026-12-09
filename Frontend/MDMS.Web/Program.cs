using System.Globalization;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Localization;
using MDMS.Web.Services.ApiClient;

var builder = WebApplication.CreateBuilder(args);

var apiBaseUrl = builder.Configuration["Api:BaseUrl"];
if (!Uri.TryCreate(apiBaseUrl, UriKind.Absolute, out var apiBaseUri)
    || (apiBaseUri.Scheme != Uri.UriSchemeHttp && apiBaseUri.Scheme != Uri.UriSchemeHttps))
{
    throw new InvalidOperationException("Api:BaseUrl must be an absolute HTTP or HTTPS URL.");
}

var indiaCulture = CultureInfo.GetCultureInfo("en-IN");
builder.Services.Configure<RequestLocalizationOptions>(options =>
{
    options.DefaultRequestCulture = new RequestCulture(indiaCulture);
    options.SupportedCultures = [indiaCulture];
    options.SupportedUICultures = [indiaCulture];
});

builder.Services.AddHttpContextAccessor();
builder.Services.AddTransient<BearerTokenHandler>();
builder.Services.AddHttpClient<IBillsApiClient, BillsApiClient>(client => client.BaseAddress = apiBaseUri)
    .AddHttpMessageHandler<BearerTokenHandler>();
builder.Services.AddHttpClient<IEndUserApiClient, EndUserApiClient>(client => client.BaseAddress = apiBaseUri)
    .AddHttpMessageHandler<BearerTokenHandler>();
builder.Services.AddHttpClient<NotificationsApiClient>(client => client.BaseAddress = apiBaseUri)
    .AddHttpMessageHandler<BearerTokenHandler>();
builder.Services.AddHttpClient("MdmsApi", client => client.BaseAddress = apiBaseUri);
builder.Services.AddRazorPages(options =>
{
    options.Conventions.AuthorizeFolder("/");
    options.Conventions.AllowAnonymousToFolder("/Auth");
    options.Conventions.AllowAnonymousToFolder("/Errors");
    options.Conventions.AuthorizePage("/Index", "EndUserOnly");
    options.Conventions.AuthorizeFolder("/Bills", "EndUserOnly");
    options.Conventions.AuthorizeFolder("/MeterData", "EndUserOnly");
    options.Conventions.AuthorizeFolder("/Profile", "EndUserOnly");
    options.Conventions.AuthorizeFolder("/Zone", "ZoneOperations");
    options.Conventions.AuthorizeFolder("/Enterprise", "EnterpriseAdminOnly");
});
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.Cookie.Name = ".MDMS.Auth";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
            ? CookieSecurePolicy.SameAsRequest
            : CookieSecurePolicy.Always;
        options.LoginPath = "/Auth/Login";
        options.AccessDeniedPath = "/Errors/AccessDenied";
        options.SlidingExpiration = false;
    });
builder.Services.AddAuthorization(options =>
{
    options.AddPolicy("EndUserOnly", policy =>
        policy.RequireRole("EndUser"));
    options.AddPolicy("ZoneOperations", policy =>
        policy.RequireRole("ZoneAdmin", "EnterpriseAdmin"));
    options.AddPolicy("EnterpriseAdminOnly", policy =>
        policy.RequireRole("EnterpriseAdmin"));
});

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Errors/500");
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRequestLocalization();
app.UseRouting();
app.UseAuthentication();
app.UseStatusCodePagesWithReExecute("/Errors/{0}");
app.UseAuthorization();
app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();

app.Run();
