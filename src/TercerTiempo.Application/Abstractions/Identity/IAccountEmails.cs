namespace TercerTiempo.Application.Abstractions.Identity;

// El correo de inicio de sesión de unas cuentas (solo las confirmadas), para mandarles una copia de lo que les toca, como el
// acuerdo de un cambio de horario. Las que no existen no salen.
public interface IAccountEmails
{
    Task<IReadOnlyDictionary<Guid, string>> GetAsync(IReadOnlyCollection<Guid> userIds, CancellationToken cancellationToken);
}
