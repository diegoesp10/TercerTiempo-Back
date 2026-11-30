namespace TercerTiempo.Infrastructure.Identity;

public sealed class JwtOptions
{
    public const string SectionName = "Jwt";

    public string Issuer { get; set; } = "TercerTiempo";
    public string Audience { get; set; } = "TercerTiempo.Web";

    public string Key { get; set; } = string.Empty;

    // Token de acceso de las cuentas: corto, porque la sesión se renueva sola con la cookie (RefreshDays / SessionHours).
    public int ExpirationMinutes { get; set; } = 15;

    // El del administrador no se renueva: dura lo de siempre y luego vuelve a entrar con su segundo paso.
    public int AdminExpirationMinutes { get; set; } = 720;

    // «Mantener la sesión iniciada»: la sesión sigue mientras se use al menos una vez en estos días.
    public int RefreshDays { get; set; } = 30;

    // Sin marcarlo: la cookie se borra al cerrar el navegador y la sesión acaba tras estas horas sin usarse.
    public int SessionHours { get; set; } = 12;

    // Tope de cualquier sesión, se use o no: pasado, hay que volver a entrar.
    public int RefreshMaxDays { get; set; } = 90;

    // Margen en el que el token de renovación anterior aún se acepta (dos pestañas que renuevan a la vez, un reintento).
    public int RefreshGraceSeconds { get; set; } = 30;

    // Sesiones abiertas a la vez por cuenta (navegadores o dispositivos): al pasar, se cierra la que lleva más sin usarse.
    public int MaxSessionsPerUser { get; set; } = 10;
}
