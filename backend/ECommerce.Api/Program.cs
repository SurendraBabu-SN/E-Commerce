using System.Threading.RateLimiting;
using ECommerce.Api.Middleware;
using ECommerce.Api.Services;
using ECommerce.Application.Common;
using ECommerce.Application.Cqrs;
using ECommerce.Application.Features;
using ECommerce.Payments;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Identity;

var builder = WebApplication.CreateBuilder(args);
var isDevelopment = builder.Environment.IsDevelopment();

builder.Services.AddControllers();
builder.Services.Configure<ShopOptions>(builder.Configuration.GetSection("Shop"));
builder.Services.AddSingleton<IDb, SqlServerDb>();
builder.Services.AddSingleton<IPasswordHasher<UserInfo>, PasswordHasher<UserInfo>>();
builder.Services.AddCqrs();
builder.Services.AddPayments(builder.Configuration, isDevelopment);
builder.Services.AddHostedService<UnpaidOrderCleaner>();

// Login is kept in a cookie that JavaScript cannot read. SameSite=Strict stops other websites from using it.
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme).AddCookie(o =>
{
    o.Cookie.Name = "shop_login";
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Strict;
    o.Cookie.SecurePolicy = isDevelopment ? CookieSecurePolicy.SameAsRequest : CookieSecurePolicy.Always;
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.Events.OnRedirectToLogin = c => { c.Response.StatusCode = 401; return Task.CompletedTask; };
    o.Events.OnRedirectToAccessDenied = c => { c.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddAuthorizationBuilder().AddPolicy("Staff", p => p.RequireRole("Admin", "Staff"));

// Slows down people who guess passwords: 10 tries a minute from one address
builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = 429;
    o.AddPolicy("login", http => RateLimitPartition.GetFixedWindowLimiter(
        http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();

app.UseMiddleware<ErrorMiddleware>();
if (!isDevelopment)
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseDefaultFiles();      // serves the built React app from wwwroot, if it is there
app.UseStaticFiles();
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();
app.MapFallback("/api/{**path}", () => Results.NotFound(new { message = "Not found." }));
app.MapFallbackToFile("index.html");

if (isDevelopment) await DevSetup.SetSamplePasswordsAsync(app.Services, app.Configuration);
app.Run();
