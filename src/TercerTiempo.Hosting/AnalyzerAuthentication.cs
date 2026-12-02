using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using TercerTiempo.Application.Abstractions.Videos;
using TercerTiempo.Application.Videos.Analysis;

namespace TercerTiempo.Hosting;

// La credencial propia del trabajador de análisis: «Authorization: Analyzer <clave>». El servidor solo guarda la huella
// SHA-256 de cada clave (Analysis:Workers), así que quien lea la configuración no se lleva la clave. Abre /media/analyzer y
// la descarga firmada del vídeo y nada más; con el token de una cuenta tampoco se entra ahí.
internal sealed partial class AnalyzerAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory loggerFactory,
    UrlEncoder encoder,
    IOptionsMonitor<VideoAnalysisOptions> analysis) : AuthenticationHandler<AuthenticationSchemeOptions>(options, loggerFactory, encoder)
{
    private const int MaxKeyLength = 256;
    private const string UnknownInstance = "desconocido:0";

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        var header = Request.Headers.Authorization.ToString();
        var prefix = AnalyzerProtocol.Scheme + " ";
        if (!header.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(AuthenticateResult.NoResult());

        var key = header[prefix.Length..].Trim();
        var worker = key.Length is > 0 and <= MaxKeyLength ? Find(key) : null;
        if (worker is null)
            return Task.FromResult(AuthenticateResult.Fail("La clave del trabajador de análisis no es válida."));

        var identity = new ClaimsIdentity(
            [new Claim(AnalyzerProtocol.NameClaim, worker), new Claim(AnalyzerProtocol.InstanceClaim, Instance(Request.Headers[AnalyzerProtocol.InstanceHeader].ToString()))],
            AnalyzerProtocol.Scheme);
        return Task.FromResult(AuthenticateResult.Success(new AuthenticationTicket(new ClaimsPrincipal(identity), AnalyzerProtocol.Scheme)));
    }

    // Se compara contra todas las huellas (sin cortar en la primera) y en tiempo constante.
    private string? Find(string key)
    {
        var hash = Encoding.ASCII.GetBytes(Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))));
        string? found = null;
        foreach (var worker in analysis.CurrentValue.Workers)
        {
            var expected = Encoding.ASCII.GetBytes((worker.KeyHash ?? "").Trim().ToLowerInvariant());
            if (CryptographicOperations.FixedTimeEquals(hash, expected) && found is null) found = Name(worker.Name);
        }
        return found;
    }

    // Va dentro del identificador del trabajador («nombre@equipo:proceso»): solo letras, números, punto, guion y guion bajo.
    private static string Name(string? name)
    {
        var clean = new string((name ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_').ToArray());
        return clean.Length == 0 ? "analizador" : clean.Length > AnalyzerProtocol.MaxNameLength ? clean[..AnalyzerProtocol.MaxNameLength] : clean;
    }

    private static string Instance(string header) =>
        header.Length <= AnalyzerProtocol.MaxInstanceLength && InstancePattern().IsMatch(header) ? header : UnknownInstance;

    [GeneratedRegex(@"^[A-Za-z0-9._-]{1,48}:\d{1,10}$")]
    private static partial Regex InstancePattern();
}

// Solo la usa el servicio de vídeo, que es quien reparte la cola de análisis.
public static class AnalyzerAuthenticationExtensions
{
    public static IServiceCollection AddAnalyzerAuthentication(this IServiceCollection services)
    {
        services.AddAuthentication()
            .AddScheme<AuthenticationSchemeOptions, AnalyzerAuthenticationHandler>(AnalyzerProtocol.Scheme, null);
        services.AddAuthorizationBuilder()
            .AddPolicy(AnalyzerProtocol.Policy, policy => policy
                .AddAuthenticationSchemes(AnalyzerProtocol.Scheme)
                .RequireAuthenticatedUser()
                .RequireClaim(AnalyzerProtocol.NameClaim));
        return services;
    }

    public static AnalyzerCaller AnalyzerCaller(this ClaimsPrincipal user) =>
        new(user.FindFirstValue(AnalyzerProtocol.NameClaim) ?? "analizador", user.FindFirstValue(AnalyzerProtocol.InstanceClaim) ?? "desconocido:0");
}
