using System.Text.Json.Serialization;
using TercerTiempo.Application.Abstractions.Identity;

namespace TercerTiempo.Application.Auth;

// AccessToken dura poco (Jwt:ExpirationMinutes); lo que renueva la sesión va aparte, en una cookie que el código de la
// web no puede leer: Refresh nunca sale en el JSON.
public sealed record AuthResponse(
    string AccessToken,
    DateTimeOffset ExpiresAt,
    AccountDto Account,
    [property: JsonIgnore] RefreshCredential? Refresh = null);
