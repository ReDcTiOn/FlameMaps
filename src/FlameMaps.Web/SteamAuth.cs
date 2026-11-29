using System.Net;
using System.Security.Claims;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Options;

namespace FlameMaps.Web;

public sealed class AuthOptions
{
    /// <summary>Hidden login address. Nothing on the site links to it; only admins know it.</summary>
    public string LoginPath { get; set; } = "/auth/steam";
    /// <summary>SteamID64 of the people allowed in. Re-read on every request, so edits apply without a restart.</summary>
    public string[] Admins { get; set; } = Array.Empty<string>();
    /// <summary>Public address when the site sits behind a proxy (e.g. "https://maps.example.com"); empty = from the request.</summary>
    public string? PublicBaseUrl { get; set; }
    public int SessionDays { get; set; } = 30;
}

/// <summary>
/// "Sign in through Steam" — OpenID 2.0, the same flow Rust server sites and RustMaps use.
/// Steam proves who the user is; the site only lets in SteamIDs listed in Auth:Admins.
/// </summary>
public static class SteamAuth
{
    public const string Policy = "admin";
    public const string SteamIdClaim = "steamid";
    private const string Endpoint = "https://steamcommunity.com/openid/login";
    private const string Ns = "http://specs.openid.net/auth/2.0";
    private const string IdentifierSelect = "http://specs.openid.net/auth/2.0/identifier_select";
    private static readonly Regex ClaimedId = new(@"^https://steamcommunity\.com/openid/id/(\d{17})$", RegexOptions.Compiled);

    public static void AddSteamAdminAuth(this WebApplicationBuilder builder)
    {
        builder.Services.Configure<AuthOptions>(builder.Configuration.GetSection("Auth"));
        builder.Services.AddHttpClient("steam", c => c.Timeout = TimeSpan.FromSeconds(15));
        builder.Services
            .AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
            .AddCookie(o =>
            {
                o.Cookie.Name = "fm_session";
                o.Cookie.HttpOnly = true;
                o.Cookie.SameSite = SameSiteMode.Lax;
                o.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
                o.SlidingExpiration = true;
                // An API should answer 401/403, not redirect anywhere (and never reveal the login address).
                o.Events.OnRedirectToLogin = ctx => { ctx.Response.StatusCode = StatusCodes.Status401Unauthorized; return Task.CompletedTask; };
                o.Events.OnRedirectToAccessDenied = ctx => { ctx.Response.StatusCode = StatusCodes.Status403Forbidden; return Task.CompletedTask; };
            });
        builder.Services.AddAuthorization(o => o.AddPolicy(Policy, p => p.RequireAssertion(IsAdmin)));
    }

    private static bool IsAdmin(AuthorizationHandlerContext ctx)
    {
        var id = ctx.User.FindFirst(SteamIdClaim)?.Value;
        if (id == null || ctx.Resource is not HttpContext http) return false;
        var opt = http.RequestServices.GetRequiredService<IOptionsMonitor<AuthOptions>>().CurrentValue;
        return opt.Admins.Contains(id);
    }

    public static async Task<bool> IsAdminAsync(HttpContext ctx)
    {
        var authz = ctx.RequestServices.GetRequiredService<IAuthorizationService>();
        return (await authz.AuthorizeAsync(ctx.User, ctx, Policy)).Succeeded;
    }

    public static void MapSteamAuth(this WebApplication app)
    {
        var monitor = app.Services.GetRequiredService<IOptionsMonitor<AuthOptions>>();
        var login = "/" + monitor.CurrentValue.LoginPath.Trim('/');
        var callback = login + "/callback";

        app.MapGet(login, (HttpContext ctx) =>
        {
            var baseUrl = BaseUrl(ctx, monitor.CurrentValue);
            var url = QueryHelpers.AddQueryString(Endpoint, new Dictionary<string, string?>
            {
                ["openid.ns"] = Ns,
                ["openid.mode"] = "checkid_setup",
                ["openid.return_to"] = baseUrl + callback,
                ["openid.realm"] = baseUrl + "/",
                ["openid.identity"] = IdentifierSelect,
                ["openid.claimed_id"] = IdentifierSelect,
            });
            return Results.Redirect(url);
        }).ExcludeFromDescription();

        app.MapGet(callback, async (HttpContext ctx, IHttpClientFactory http, ILoggerFactory logs) =>
        {
            var log = logs.CreateLogger("SteamAuth");
            var q = ctx.Request.Query;
            var opt = monitor.CurrentValue;
            if (q["openid.mode"] != "id_res") return Page("Вход отменён", "Steam не подтвердил вход.", 400);
            if (q["openid.op_endpoint"] != Endpoint || q["openid.return_to"] != BaseUrl(ctx, opt) + callback)
                return Page("Ошибка входа", "Ответ пришёл не от Steam или на другой адрес.", 400);

            // Ask Steam itself whether this signed response is genuine (and not replayed).
            var form = q.Where(kv => kv.Key.StartsWith("openid.", StringComparison.Ordinal))
                        .ToDictionary(kv => kv.Key, kv => kv.Value.ToString());
            form["openid.mode"] = "check_authentication";
            string body;
            try
            {
                using var resp = await http.CreateClient("steam").PostAsync(Endpoint, new FormUrlEncodedContent(form));
                body = resp.IsSuccessStatusCode ? await resp.Content.ReadAsStringAsync() : "";
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
            {
                log.LogWarning(e, "Steam check_authentication failed");
                return Page("Steam недоступен", "Не удалось проверить вход. Попробуйте ещё раз.", 502);
            }
            if (!body.Split('\n').Any(l => l.Trim() == "is_valid:true"))
                return Page("Ошибка входа", "Steam не подтвердил подпись.", 400);

            var m = ClaimedId.Match(q["openid.claimed_id"].ToString());
            if (!m.Success) return Page("Ошибка входа", "Steam вернул неожиданный идентификатор.", 400);
            var steamId = m.Groups[1].Value;

            if (!opt.Admins.Contains(steamId))
            {
                log.LogWarning("Steam login refused for {SteamId}", steamId);
                return Page("Нет доступа", $"Этот аккаунт не администратор. SteamID64: {steamId}", 403);
            }

            var identity = new ClaimsIdentity(new[] { new Claim(SteamIdClaim, steamId) }, CookieAuthenticationDefaults.AuthenticationScheme);
            await ctx.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, new ClaimsPrincipal(identity),
                new AuthenticationProperties { IsPersistent = true, ExpiresUtc = DateTimeOffset.UtcNow.AddDays(opt.SessionDays) });
            log.LogInformation("Admin {SteamId} signed in", steamId);
            return Results.Redirect("/#/maps");
        }).ExcludeFromDescription();

        app.MapPost("/auth/logout", async (HttpContext ctx) =>
        {
            await ctx.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return Results.NoContent();
        }).ExcludeFromDescription();
    }

    private static string BaseUrl(HttpContext ctx, AuthOptions opt) =>
        !string.IsNullOrWhiteSpace(opt.PublicBaseUrl)
            ? opt.PublicBaseUrl.TrimEnd('/')
            : $"{ctx.Request.Scheme}://{ctx.Request.Host}";

    private static IResult Page(string title, string text, int status) => Results.Content($$"""
        <!doctype html><html lang="ru"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
        <title>FlameMaps</title>
        <style>
          body{margin:0;min-height:100vh;display:grid;place-items:center;background:#15130f;color:#e6ded4;font:16px/1.4 "Roboto Condensed","Arial Narrow",sans-serif}
          .box{background:rgba(38,36,32,.9);padding:24px 28px;max-width:440px;margin:16px}
          h1{margin:0 0 8px;font-size:26px;text-transform:uppercase;letter-spacing:.04em}
          p{margin:0 0 18px;color:#b3aa9f;word-break:break-word}
          a{display:inline-block;background:rgba(255,255,255,.1);color:#e6ded4;text-decoration:none;padding:9px 16px;font-weight:700;text-transform:uppercase;letter-spacing:.04em}
        </style></head><body><div class="box"><h1>{{WebUtility.HtmlEncode(title)}}</h1><p>{{WebUtility.HtmlEncode(text)}}</p><a href="/">На главную</a></div></body></html>
        """, "text/html; charset=utf-8", statusCode: status);
}
