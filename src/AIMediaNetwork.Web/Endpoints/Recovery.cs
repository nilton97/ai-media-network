using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.WebUtilities;

namespace AIMediaNetwork.Web.Endpoints;

/// <summary>Leva a pessoa de volta a uma página que funciona quando a sessão acabou ou o formulário é antigo, em vez de mostrar o erro em branco do browser.</summary>
public static class Recovery
{
    public static bool IsPage(HttpContext http) => !http.Request.Path.StartsWithSegments("/api") && !http.Request.Path.StartsWithSegments("/saude") && !http.Request.Path.StartsWithSegments("/media");

    /// <summary>Depois de entrar só se pode voltar a uma página. O endereço de um formulário não abre com um GET.</summary>
    public static Task ToLoginAsync(RedirectContext<CookieAuthenticationOptions> context)
    {
        var request = context.Request;
        var back = HttpMethods.IsGet(request.Method) ? request.PathBase + request.Path + request.QueryString : PreviousPage(context.HttpContext);
        context.Response.Redirect(QueryHelpers.AddQueryString(context.Options.LoginPath, context.Options.ReturnUrlParameter, back));
        return Task.CompletedTask;
    }

    public static async Task OldFormAsync(HttpContext http, RequestDelegate next)
    {
        if (http.Features.Get<IAntiforgeryValidationFeature>() is not { IsValid: false } || !IsPage(http))
        {
            await next(http);
            return;
        }
        var signedIn = http.User.Identity?.IsAuthenticated == true;
        // Um segundo separador com o ecrã de entrada antigo: a pessoa já entrou, não precisa de o fazer outra vez.
        if (http.Request.Path == "/entrar" && signedIn) http.Response.Redirect("/");
        else await Flash.Error(http, http.Request.Path == "/entrar" ? "/entrar" : PreviousPage(http), "Esta página estava aberta há muito tempo e nada foi alterado. Tenta outra vez.").ExecuteAsync(http);
    }

    public static async Task ExplainAsync(StatusCodeContext context)
    {
        var http = context.HttpContext;
        var code = http.Response.StatusCode;
        var text = code switch
        {
            404 => "Esta página não existe.",
            405 => "Este endereço não se abre diretamente.",
            429 => "Foram muitos pedidos seguidos. Espera um minuto e tenta outra vez.",
            _ => "Não foi possível concluir o pedido."
        };
        http.Response.ContentType = "text/html; charset=utf-8";
        await http.Response.WriteAsync($"""
            <!DOCTYPE html><html lang="pt"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width"><title>AI Media Network</title><link rel="stylesheet" href="/app.css"></head>
            <body class="plain"><main class="card"><h1>{text}</h1><p><a class="button" href="/">Voltar ao início</a></p><p><small>Código {code}</small></p></main></body></html>
            """);
    }

    private static string PreviousPage(HttpContext http) =>
        Uri.TryCreate(http.Request.Headers.Referer, UriKind.Absolute, out var from) && from.Authority == http.Request.Host.Value && !from.AbsolutePath.StartsWith("/acoes") && from.AbsolutePath != "/entrar"
            ? from.PathAndQuery : "/";
}
