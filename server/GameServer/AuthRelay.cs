using System.Collections.Concurrent;
using System.Net;
using System.Text.RegularExpressions;

namespace DemoRacing.Server;

/// <summary>
/// Hands the Google sign-in code from the browser back to the game, without the game having to be
/// awake when the browser finishes (Android freezes apps in the background).
///
/// 1. The game makes a random <c>state</c> and a PKCE challenge and opens <c>/auth/start</c> in the browser.
///    That page remembers the state in a short-lived cookie and sends the browser to Supabase (Google),
///    asking to come back to <c>/auth/callback</c>.
/// 2. Supabase brings the browser back to <c>/auth/callback?code=…</c>; the cookie says which state it's for,
///    and the code waits here (ten minutes at most).
/// 3. The game polls <c>/auth/poll?state=…</c>, gets the code once and swaps it for the session itself.
///
/// The code is worthless without the PKCE verifier, which never leaves the game, so this server can't
/// sign in as anyone. Supabase's Redirect URLs must include <c>{PUBLIC_URL}/auth/callback</c>.
/// </summary>
public static class AuthRelay
{
    private const string Cookie = "mm_auth_state";
    private static readonly Regex Token = new("^[A-Za-z0-9_-]{32,128}$", RegexOptions.Compiled);
    private static readonly ConcurrentDictionary<string, (string? Code, string? Error, DateTime Until)> Pending = new();

    public static void Map(WebApplication app, string supabaseUrl, string publicUrl)
    {
        string callback = publicUrl.TrimEnd('/') + "/auth/callback";

        app.MapGet("/auth/start", (HttpContext ctx) =>
        {
            string state = ctx.Request.Query["state"].ToString();
            string challenge = ctx.Request.Query["challenge"].ToString();
            if (!Token.IsMatch(state) || !Token.IsMatch(challenge)) return Results.BadRequest();
            ctx.Response.Cookies.Append(Cookie, state, new CookieOptions
            {
                HttpOnly = true, Secure = true, SameSite = SameSiteMode.Lax, Path = "/auth", MaxAge = TimeSpan.FromMinutes(10),
            });
            string authorize = $"{supabaseUrl.TrimEnd('/')}/auth/v1/authorize?provider=google" +
                               $"&redirect_to={Uri.EscapeDataString(callback)}" +
                               $"&code_challenge={challenge}&code_challenge_method=s256";
            return Results.Redirect(authorize);
        });

        app.MapGet("/auth/callback", (HttpContext ctx) =>
        {
            Sweep();
            string? state = ctx.Request.Cookies[Cookie];
            string? code = ctx.Request.Query["code"].FirstOrDefault();
            string? error = ctx.Request.Query["error_description"].FirstOrDefault() ?? ctx.Request.Query["error"].FirstOrDefault();
            ctx.Response.Cookies.Delete(Cookie, new CookieOptions { Path = "/auth", Secure = true, SameSite = SameSiteMode.Lax });
            if (state == null || !Token.IsMatch(state))
                return Page("No se pudo iniciar sesión", "Este enlace ha caducado. Vuelve al juego y pulsa otra vez ENTRAR CON GOOGLE.");
            if (string.IsNullOrEmpty(code))
            {
                Pending[state] = (null, error ?? "Inicio de sesión cancelado", DateTime.UtcNow.AddMinutes(10));
                return Page("No se pudo iniciar sesión", WebUtility.HtmlEncode(error ?? "Vuelve al juego e inténtalo otra vez."));
            }
            Pending[state] = (code, null, DateTime.UtcNow.AddMinutes(10));
            return Page("Sesión iniciada", "Ya puedes volver al juego.");
        });

        app.MapGet("/auth/poll", (HttpContext ctx) =>
        {
            string state = ctx.Request.Query["state"].ToString();
            if (!Token.IsMatch(state)) return Results.BadRequest();
            if (!Pending.TryRemove(state, out var p) || p.Until < DateTime.UtcNow)
                return Results.Json(new { pending = true }, statusCode: 202);
            return p.Code != null ? Results.Json(new { code = p.Code }) : Results.Json(new { error = p.Error });
        });
    }

    private static void Sweep()
    {
        foreach (var kv in Pending.Where(kv => kv.Value.Until < DateTime.UtcNow).ToList()) Pending.TryRemove(kv.Key, out _);
    }

    private static IResult Page(string title, string text) => Results.Content(
        "<!doctype html><html lang=\"es\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">" +
        $"<title>{title}</title></head><body style=\"font-family:sans-serif;background:#15151e;color:#fff;display:flex;" +
        "align-items:center;justify-content:center;height:100vh;margin:0;text-align:center;padding:0 24px\">" +
        $"<div><h1 style=\"font-size:28px\">{title}</h1><p style=\"font-size:18px;color:#bbb\">{text}</p></div></body></html>",
        "text/html; charset=utf-8");
}
