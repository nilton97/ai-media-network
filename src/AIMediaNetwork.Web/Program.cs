using System.Threading.RateLimiting;
using AIMediaNetwork.AI;
using AIMediaNetwork.API;
using AIMediaNetwork.Application;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure;
using AIMediaNetwork.Infrastructure.Data;
using AIMediaNetwork.Integrations;
using AIMediaNetwork.Web.Components;
using AIMediaNetwork.Web.Endpoints;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddApplication().AddInfrastructure(builder.Configuration).AddAi().AddIntegrations();
builder.Services.AddTransient<AIMediaNetwork.Web.Components.Shared.PageDb>();
builder.Services.AddRazorComponents();
builder.Services.AddHttpContextAccessor();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddHealthChecks().AddCheck<DatabaseHealthCheck>("base de dados");

if (builder.Configuration["Security:KeysPath"] is { Length: > 0 } keys)
    builder.Services.AddDataProtection().PersistKeysToFileSystem(new DirectoryInfo(keys)).SetApplicationName("AIMediaNetwork");

builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(o =>
    {
        o.LoginPath = "/entrar";
        o.AccessDeniedPath = "/sem-acesso";
        o.ExpireTimeSpan = TimeSpan.FromHours(10);
        o.SlidingExpiration = true;
        o.Cookie.Name = "amn";
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
        o.Events.OnValidatePrincipal = Accounts.ValidateAsync;
        o.Events.OnRedirectToLogin = Recovery.ToLoginAsync;
    })
    .AddScheme<AuthenticationSchemeOptions, ApiKeyAuthentication>(ApiKeyAuthentication.Scheme_, null);

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("Api", p => p.AddAuthenticationSchemes(ApiKeyAuthentication.Scheme_).RequireAuthenticatedUser())
    .AddPolicy("Admin", p => p.RequireRole(Roles.Admin))
    .AddPolicy("Editar", p => p.RequireRole(Roles.Admin, Roles.Editor))
    .AddPolicy("Produzir", p => p.RequireRole(Roles.Admin, Roles.Editor, Roles.Producer))
    .AddPolicy("Aprovar", p => p.RequireRole(Roles.Admin, Roles.Approver));

builder.Services.AddRateLimiter(o =>
{
    o.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    o.AddPolicy("entrar", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "?", _ => new() { PermitLimit = 10, Window = TimeSpan.FromMinutes(1) }));
    o.AddPolicy("api", c => RateLimitPartition.GetFixedWindowLimiter(c.Connection.RemoteIpAddress?.ToString() ?? "?", _ => new() { PermitLimit = 120, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
await app.Services.GetRequiredService<Migrator>().RunAsync();
await using (var scope = app.Services.CreateAsyncScope()) {
    await scope.ServiceProvider.GetRequiredService<Seeder>().RunAsync();
    await scope.ServiceProvider.GetRequiredService<AutoSetup>().RunAsync();
}

if (app.Configuration.GetValue("Proxy:Trusted", false))
{
    var forwarded = new ForwardedHeadersOptions { ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto };
    forwarded.KnownIPNetworks.Clear();
    forwarded.KnownProxies.Clear();
    app.UseForwardedHeaders(forwarded);
}
app.UseExceptionHandler("/erro");
app.Use(async (context, next) =>
{
    var h = context.Response.Headers;
    h.ContentSecurityPolicy = "default-src 'self'; img-src 'self' data:; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'; form-action 'self' https://accounts.google.com; base-uri 'self'";
    h.XContentTypeOptions = "nosniff";
    h["Referrer-Policy"] = "same-origin";
    await next();
});
app.UseStaticFiles();
app.UseWhen(Recovery.IsPage, pages => pages.UseStatusCodePages(Recovery.ExplainAsync));
app.UseAuthentication();
app.UseAuthorization();
app.UseRateLimiter();
app.UseAntiforgery();
app.Use(Recovery.OldFormAsync);
app.MapHealthChecks("/saude");
app.MapApi();
app.MapAccounts();
app.MapActions();
app.MapMedia();
app.MapRazorComponents<App>().RequireAuthorization();
app.Run();
