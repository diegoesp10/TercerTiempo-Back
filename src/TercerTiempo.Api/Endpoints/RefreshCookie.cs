using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Auth;

namespace TercerTiempo.Api.Endpoints;

// La cookie que renueva la sesión: HttpOnly (el código de la web no la lee, así que un script inyectado no se la puede
// llevar), SameSite=Strict (otra web no consigue que el navegador la envíe) y limitada a /api/auth, de modo que solo viaja
// al renovar o salir, nunca con el resto de peticiones. Sin «Mantener la sesión iniciada» no lleva caducidad y el
// navegador la borra al cerrarse.
internal static class RefreshCookie
{
    public const string Name = "tt.refresh";
    private const string Path = "/api/auth";

    public static string? Read(HttpContext http) => http.Request.Cookies[Name];

    public static AuthResponse Issue(HttpContext http, AuthResponse response)
    {
        if (response.Refresh is { } refresh)
            http.Response.Cookies.Append(Name, refresh.Token, Options(http, refresh.Persistent ? refresh.ExpiresAt : null));
        return response;
    }

    public static void Clear(HttpContext http) => http.Response.Cookies.Delete(Name, Options(http, null));

    private static CookieOptions Options(HttpContext http, DateTimeOffset? expires) => new()
    {
        HttpOnly = true,
        Secure = http.Request.IsHttps,
        SameSite = SameSiteMode.Strict,
        Path = Path,
        Expires = expires,
        IsEssential = true,
    };
}
