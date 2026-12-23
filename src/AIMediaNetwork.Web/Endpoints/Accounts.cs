using System.Security.Claims;
using AIMediaNetwork.Application.Abstractions;
using AIMediaNetwork.Domain;
using AIMediaNetwork.Infrastructure.Data;
using AIMediaNetwork.Infrastructure.Security;
using AIMediaNetwork.Integrations;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace AIMediaNetwork.Web.Endpoints;

public class DatabaseHealthCheck(AppDb db) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken ct = default) =>
        await db.Database.CanConnectAsync(ct) ? HealthCheckResult.Healthy() : HealthCheckResult.Unhealthy();
}

public static class Accounts
{
    private const int MaxFailures = 5;
    private static readonly string DummyHash = Passwords.Hash(Guid.NewGuid().ToString());

    public static void MapAccounts(this IEndpointRouteBuilder app)
    {
        app.MapPost("/entrar", async (HttpContext http, [FromForm] string email, [FromForm] string password, [FromForm] string? returnUrl, AppDb db, CancellationToken ct) =>
        {
            var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email.Trim().ToLower(), ct);
            var now = DateTimeOffset.UtcNow;
            // Verifica sempre uma palavra-passe, para o tempo de resposta não revelar se a conta existe.
            var valid = Passwords.Verify(password, user?.PasswordHash ?? DummyHash) && user is { IsActive: true } && !(user.LockedUntil > now);
            if (!valid)
            {
                if (user is not null && !(user.LockedUntil > now) && ++user.FailedLogins >= MaxFailures)
                {
                    user.FailedLogins = 0;
                    user.LockedUntil = now.AddMinutes(15);
                }
                await db.SaveChangesAsync(ct);
                return Flash.Error(http, "/entrar", "Email ou palavra-passe incorretos.");
            }
            user!.FailedLogins = 0;
            user.LockedUntil = null;
            await db.SaveChangesAsync(ct);
            var identity = new ClaimsIdentity([new(ClaimTypes.NameIdentifier, user.Id.ToString()), new(ClaimTypes.Name, user.Email), new(ClaimTypes.Role, user.Role)], CookieAuthenticationDefaults.AuthenticationScheme);
            await http.SignInAsync(new ClaimsPrincipal(identity));
            return Results.LocalRedirect(returnUrl is { Length: > 0 } && returnUrl.StartsWith('/') && !returnUrl.StartsWith("//") && !returnUrl.StartsWith("/\\") ? returnUrl : "/");
        }).AllowAnonymous().RequireRateLimiting("entrar");

        app.MapPost("/sair", async (HttpContext http) => { await http.SignOutAsync(); return Results.LocalRedirect("/entrar"); }).RequireAuthorization();

        app.MapGet("/contas/ligar/{channelId:guid}", (Guid channelId, HttpContext http, YouTubeClient youtube, IDataProtectionProvider protection) =>
        {
            var nonce = Guid.NewGuid().ToString("N");
            http.Response.Cookies.Append("amn.oauth", nonce, new() { HttpOnly = true, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps, MaxAge = TimeSpan.FromMinutes(10) });
            var state = protection.CreateProtector("youtube-oauth").ToTimeLimitedDataProtector().Protect($"{channelId}|{nonce}", TimeSpan.FromMinutes(10));
            try { return Results.Redirect(youtube.AuthorizationUrl(Callback(http), state)); }
            catch (DomainException ex) { return Flash.Error(http, "/contas", ex.Message); }
        }).RequireAuthorization("Admin");

        app.MapGet("/contas/retorno", async (HttpContext http, string? code, string? state, YouTubeClient youtube, IDataProtectionProvider protection, ISecretProtector secrets, AppDb db, CancellationToken ct) =>
        {
            if (code is null || state is null) return Flash.Error(http, "/contas", "A ligação foi cancelada.");
            string[] parts;
            try { parts = protection.CreateProtector("youtube-oauth").ToTimeLimitedDataProtector().Unprotect(state).Split('|'); }
            catch (System.Security.Cryptography.CryptographicException) { return Flash.Error(http, "/contas", "O pedido expirou. Tenta outra vez."); }
            if (http.Request.Cookies["amn.oauth"] != parts[1]) return Flash.Error(http, "/contas", "O pedido não começou neste browser.");
            http.Response.Cookies.Delete("amn.oauth");
            try
            {
                var tokens = await youtube.ExchangeCodeAsync(code, Callback(http), ct);
                if (tokens.RefreshToken is null) return Flash.Error(http, "/contas", "O Google não deu acesso permanente. Remove a app em myaccount.google.com e tenta de novo.");
                var info = await youtube.GetOwnChannelAsync(tokens.AccessToken, ct);
                var channelId = Guid.Parse(parts[0]);
                var other = await db.PlatformAccounts.Include(a => a.Channel).FirstOrDefaultAsync(a => a.ExternalChannelId == info.Id && a.ChannelId != channelId, ct);
                if (other is not null) return Flash.Error(http, "/contas", $"O canal YouTube '{info.Title}' já está ligado a {other.Channel!.Name}.");
                var account = await db.PlatformAccounts.FirstOrDefaultAsync(a => a.ChannelId == channelId && a.Platform == "YouTube", ct);
                if (account is null) db.PlatformAccounts.Add(account = new PlatformAccount { ChannelId = channelId });
                account.ExternalChannelId = info.Id;
                account.DisplayName = info.Title;
                account.ProtectedRefreshToken = secrets.Protect(tokens.RefreshToken);
                db.AuditLogs.Add(new AuditLog { UserName = http.User.Identity!.Name!, Action = "Ligou conta YouTube", Target = info.Title });
                await db.SaveChangesAsync(ct);
                return Flash.Ok(http, "/contas", $"Conta '{info.Title}' ligada.");
            }
            catch (DomainException ex) { return Flash.Error(http, "/contas", ex.Message); }
        }).RequireAuthorization("Admin");
    }

    /// <summary>Uma conta desativada ou com outro papel perde a sessão no pedido seguinte.</summary>
    public static async Task ValidateAsync(CookieValidatePrincipalContext context)
    {
        var id = context.Principal?.FindFirstValue(ClaimTypes.NameIdentifier);
        var role = context.Principal?.FindFirstValue(ClaimTypes.Role);
        var db = context.HttpContext.RequestServices.GetRequiredService<AppDb>();
        if (Guid.TryParse(id, out var guid) && await db.Users.AnyAsync(u => u.Id == guid && u.IsActive && u.Role == role)) return;
        context.RejectPrincipal();
        await context.HttpContext.SignOutAsync();
    }

    private static string Callback(HttpContext http) => $"{http.Request.Scheme}://{http.Request.Host}/contas/retorno";
}

/// <summary>Mensagem de uma só leitura, mostrada na página seguinte.</summary>
public static class Flash
{
    private const string Name = "amn.msg";

    public static IResult Ok(HttpContext http, string url, string text) => Redirect(http, url, "ok", text);
    public static IResult Error(HttpContext http, string url, string text) => Redirect(http, url, "erro", text);

    private static IResult Redirect(HttpContext http, string url, string kind, string text)
    {
        http.Response.Cookies.Append(Name, Uri.EscapeDataString($"{kind}|{(text.Length > 600 ? text[..600] : text)}"), new() { HttpOnly = true, SameSite = SameSiteMode.Lax, MaxAge = TimeSpan.FromMinutes(1) });
        return Results.LocalRedirect(url);
    }

    public static (string Kind, string Text)? Take(HttpContext http)
    {
        if (http.Request.Cookies[Name] is not { Length: > 0 } value) return null;
        if (!http.Response.HasStarted) http.Response.Cookies.Delete(Name);
        var parts = Uri.UnescapeDataString(value).Split('|', 2);
        return parts.Length == 2 ? (parts[0] == "ok" ? "ok" : "erro", parts[1]) : null;
    }
}
