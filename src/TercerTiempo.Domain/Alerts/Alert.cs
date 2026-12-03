using TercerTiempo.Domain.Common;

namespace TercerTiempo.Domain.Alerts;

public enum AlertKind
{
    // La licencia del club acaba sin renovarse (prueba sin contratar o renovación cancelada).
    LicenseExpiring = 1,

    // Alguien pide acceso al acta interna o al vídeo de un partido del club.
    PassRequest = 2,

    // Para el jugador: va convocado a un partido y tiene que firmar. Solo partidos: a los entrenamientos se cita a toda
    // la plantilla y no hay convocatoria.
    MatchCallUp = 3,

    // Para el jugador: la convocatoria del partido se ha publicado y no entra en ella.
    MatchNotCalledUp = 4,

    // Para el cuerpo técnico y el club: un jugador avisa de que falta a un entrenamiento. (Los partidos no llevan
    // avisos del jugador: la convocatoria la emite el cuerpo técnico y el jugador solo la firma.)
    TrainingAbsence = 6,

    // Para el jugador: le citan a entrenar (una sesión o una serie semanal), o una sesión cambia o se anula. No se firma:
    // a los entrenamientos se cita a toda la plantilla y el jugador solo avisa si falta.
    TrainingCall = 7,

    // Para el cuerpo técnico y el club: la convocatoria se ha enviado sin llegar al número de convocados. Se resuelve
    // al completarla.
    CallUpShort = 8,

    // Para el jugador, su cuerpo técnico y su club: el comité de competición le ha puesto partidos de suspensión. Se
    // resuelve al cumplirla o si el comité la cambia (llega otro con los partidos nuevos).
    LeagueSuspension = 9,

    // Para el cuerpo técnico y el club: la crónica de un partido cuenta que un jugador se lesionó. Se registra la lesión
    // o se descarta; se resuelve al decidirlo.
    InjuryProposal = 10,

    // Para el cuerpo técnico y el club: la convocatoria del próximo partido sigue sin enviarse (sin hacer o en borrador).
    // Se resuelve al enviarla o al empezar el partido, cuando ya no se puede hacer.
    CallUpDue = 11,

    // Para quien pidió acceso al acta interna o al vídeo de un partido (cualquier cuenta, también sin club): el club ha
    // contestado. Si lo acepta, el pase le espera en «Mis pases» para canjearlo.
    PassRequestAnswered = 12,

    // Para la cuenta a la que el club o su cuerpo técnico mandan un pase sin que lo haya pedido: le espera en «Mis pases»,
    // en «Por canjear», y solo ella puede canjearlo.
    PassReceived = 13,

    // Para el club, que es quien puede ampliarlo: sus vídeos han pasado del 80 % o del 95 % de su espacio de vídeo, o un
    // vídeo no ha cabido. Se resuelve al bajar de ese nivel (se borran vídeos, se comprime uno, caduca una subida) o al
    // cambiar el espacio.
    VideoStorageLow = 14,

    // Para el club y el cuerpo técnico de los dos equipos de un partido: un cambio de horario. Al otro equipo, cada propuesta
    // y cada mensaje; a los dos, el acuerdo, el rechazo, la anulación, el envío a la federación y que el calendario lo
    // recoja. Se resuelve al contestar o al cerrarse la solicitud.
    MatchReschedule = 15,
}

// Aviso dentro de la app: la campanita del panel. Cada aviso tiene un solo destinatario: una cuenta de club, un jugador
// o un técnico. La clave dice qué aviso es y de qué va, para no crearlo dos veces. Como en las redes sociales, al abrir la
// campanita los nuevos quedan vistos (dejan de contar y pasan a «Anteriores»); al pulsarlo además queda leído. Se da por
// resuelto cuando deja de tener sentido (por ejemplo, si el club reactiva la renovación).
public sealed class Alert : AggregateRoot
{
    public Guid? ClubId { get; private set; }
    public Guid? PlayerId { get; private set; }
    public Guid? CoachId { get; private set; }
    public AlertKind Kind { get; private set; }
    public string Key { get; private set; } = string.Empty;
    public string Title { get; private set; } = string.Empty;
    public string Message { get; private set; } = string.Empty;
    // Ruta del frontal a la que lleva el aviso.
    public string? Link { get; private set; }
    // Día al que se refiere (el último con acceso, en los de caducidad; el del partido o del entrenamiento, en los suyos).
    public DateOnly? DueOn { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset? SeenAt { get; private set; }
    public DateTimeOffset? ReadAt { get; private set; }
    public DateTimeOffset? ResolvedAt { get; private set; }
    // Cuándo salió como notificación push hacia los dispositivos de su destinatario, o cuándo se decidió no mandarla (ya
    // visto, resuelto o demasiado viejo). Sin fecha, está por mandar.
    public DateTimeOffset? PushedAt { get; private set; }

    public bool IsSeen => SeenAt is not null;
    public bool IsRead => ReadAt is not null;
    // Lo que cuenta la campanita y sale arriba: ni visto ni resuelto.
    public bool IsNew => !IsSeen && !IsResolved;
    public bool IsResolved => ResolvedAt is not null;

    private Alert() { }

    public static Alert Raise(Guid clubId, AlertKind kind, string key, string title, string message, string? link, DateOnly? dueOn, DateTimeOffset now) =>
        ForClub(clubId, kind, key, title, message, link, dueOn, now);

    public static Alert ForClub(Guid clubId, AlertKind kind, string key, string title, string message, string? link, DateOnly? dueOn, DateTimeOffset now)
    {
        var alert = New(kind, key, title, message, link, dueOn, now);
        alert.ClubId = Guard.NotEmpty(clubId, nameof(clubId));
        return alert;
    }

    public static Alert ForPlayer(Guid playerId, AlertKind kind, string key, string title, string message, string? link, DateOnly? dueOn, DateTimeOffset now)
    {
        var alert = New(kind, key, title, message, link, dueOn, now);
        alert.PlayerId = Guard.NotEmpty(playerId, nameof(playerId));
        return alert;
    }

    public static Alert ForCoach(Guid coachId, AlertKind kind, string key, string title, string message, string? link, DateOnly? dueOn, DateTimeOffset now)
    {
        var alert = New(kind, key, title, message, link, dueOn, now);
        alert.CoachId = Guard.NotEmpty(coachId, nameof(coachId));
        return alert;
    }

    public bool IsFor(Guid? clubId, Guid? playerId, Guid? coachId) =>
        (ClubId is { } c && c == clubId) || (PlayerId is { } p && p == playerId) || (CoachId is { } k && k == coachId);

    public void MarkSeen(DateTimeOffset now) => SeenAt ??= now;

    public void MarkRead(DateTimeOffset now)
    {
        ReadAt ??= now;
        SeenAt ??= now;
    }

    public void Resolve(DateTimeOffset now) => ResolvedAt ??= now;

    private static Alert New(AlertKind kind, string key, string title, string message, string? link, DateOnly? dueOn, DateTimeOffset now) =>
        new()
        {
            Id = NewId(),
            Kind = kind,
            Key = Guard.NotEmpty(key, "clave", 120),
            Title = Guard.NotEmpty(title, "título", 150),
            Message = Guard.NotEmpty(message, "mensaje", 500),
            Link = string.IsNullOrWhiteSpace(link) ? null : Guard.NotEmpty(link, "enlace", 200),
            DueOn = dueOn,
            CreatedAt = now,
        };
}

// La campanita de una cuenta: cuántos avisos son nuevos (sin ver y vigentes), y los nuevos más los últimos anteriores, del
// más reciente al más antiguo (solo para leer).
public sealed record AlertPage(int Unseen, IReadOnlyList<Alert> Latest);

// Recuentos de los avisos de una cuenta. Un aviso no cambia de texto: solo se crea, se ve, se lee, se resuelve o se borra
// (resuelto y viejo), y cada una de esas cosas mueve al menos uno de los cuatro, así que si no se mueve ninguno no ha
// cambiado nada de la campanita.
public sealed record AlertStamp(int Total, int Unseen, int Unread, int Unresolved);

public interface IAlertStore
{
    Task<Alert?> GetByIdAsync(Guid id, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Alert>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default);

    // Los de una cuenta: el club, el jugador o el técnico que haya detrás (solo uno de los tres).
    Task<IReadOnlyList<Alert>> GetForAsync(Guid? clubId, Guid? playerId, Guid? coachId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<Alert>> GetByKindAsync(AlertKind kind, CancellationToken cancellationToken = default);
    Task<AlertPage> GetPageForAsync(Guid? clubId, Guid? playerId, Guid? coachId, int newTake, int earlierTake, CancellationToken cancellationToken = default);
    Task<AlertStamp> GetStampForAsync(Guid? clubId, Guid? playerId, Guid? coachId, CancellationToken cancellationToken = default);

    // Sin resolver y cuya clave empieza por keyPrefix, de cualquiera de esos destinatarios (con seguimiento, para resolverlos).
    Task<IReadOnlyList<Alert>> GetOpenByKeyPrefixAsync(
        string keyPrefix, IReadOnlyCollection<Guid> playerIds, IReadOnlyCollection<Guid> coachIds, Guid? clubId, CancellationToken cancellationToken = default);

    // Todos los que empiezan por keyPrefix, resueltos o no y de cualquier destinatario (con seguimiento, para resolverlos).
    Task<IReadOnlyList<Alert>> GetAllByKeyPrefixAsync(string keyPrefix, CancellationToken cancellationToken = default);

    // Marca como vistos de una vez (sin cargarlos) esos avisos de la cuenta; los de otra cuenta se ignoran.
    Task<int> MarkSeenAsync(Guid? clubId, Guid? playerId, Guid? coachId, IReadOnlyCollection<Guid> alertIds, DateTimeOffset now, CancellationToken cancellationToken = default);

    // Marca como leídos (y vistos) de una vez, sin cargarlos, los avisos sin leer de la cuenta.
    Task<int> MarkAllReadAsync(Guid? clubId, Guid? playerId, Guid? coachId, DateTimeOffset now, CancellationToken cancellationToken = default);
    Task<int> DeleteResolvedBeforeAsync(DateTimeOffset before, CancellationToken cancellationToken = default);
    void Add(Alert alert);
}
