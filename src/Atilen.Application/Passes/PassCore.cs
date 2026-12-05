using System.ComponentModel;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Common;
using Atilen.Application.Matches;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Matches;
using Atilen.Domain.Passes;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;

namespace Atilen.Application.Passes;

public sealed class PassOptions
{
    public const string SectionName = "Passes";

    // Días que tiene la persona para canjear un código; una vez canjeado, el acceso no caduca.
    public int RedeemDays { get; set; } = 30;

    // Parte de cada venta para el club; el resto es de la plataforma por gestionarla.
    public int ClubSharePercent { get; set; } = 60;

    public string Currency { get; set; } = "EUR";

    // Mínimo para pedir un cobro: cada mes con algún cobro, la pasarela le cobra a la plataforma una cuota por la cuenta.
    public int MinPayoutCents { get; set; } = 2000;

    // La pasarela retiene lo acumulado como mucho 90 días: antes de llegar ahí, la app manda el saldo sola a la cuenta del club.
    public int AutoPayoutDays { get; set; } = 80;

    // Con la pasarela simulada, minutos que tarda un cobro en «llegar» al banco.
    public int SimulatedPayoutMinutes { get; set; } = 5;

    // Si con las pasarelas simuladas (FakePaymentGateway y SimulatedPayoutProvider) se puede dar de alta la cuenta de cobro,
    // vender pases y cobrar sin mover dinero. false en Production hasta conectar Stripe Connect: ningún club abre su cuenta
    // de cobro, así que sus pases solo pueden ser gratis y no queda ninguna venta ni ningún saldo de mentira.
    public bool SimulatedPayments { get; set; } = true;
}

// Lo que los pases de una persona le abren de una plantilla en un partido.
public sealed record MatchInsight(bool Sheet, bool Video, bool Download)
{
    public static readonly MatchInsight None = new(false, false, false);
}

public sealed record MatchPassDto(
    Guid Id,
    [property: Description("Código de 12 caracteres; el enlace para canjearlo es {frontal}/pase/{code}.")]
    string Code,
    bool IncludesSheet,
    bool IncludesVideo,
    bool AllowsDownload,
    int PriceCents,
    string Currency,
    string? Recipient,
    [property: Description("Pending (sin canjear), Redeemed, Revoked o Expired (caducó sin canjearse).")]
    MatchPassStatus Status,
    bool FromRequest,
    [property: Description("Cuenta a la que va ligado (la de la solicitud o la elegida al mandarlo), como era entonces: solo ella puede canjearlo. Null si lo puede canjear cualquiera con el código.")]
    string? ForAccount,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    DateTimeOffset? RedeemedAt,
    string? RedeemedBy,
    bool CanRevoke);

public sealed record MatchPassesDto(
    Guid SquadId,
    Guid MatchId,
    [property: Description("Precio del acta interna y del vídeo de este partido (el suyo o, si no tiene, el general del club).")]
    int SheetPriceCents,
    int VideoPriceCents,
    string Currency,
    [property: Description("Lo que se queda el club de cada venta (Passes:ClubSharePercent); el resto es de la plataforma.")]
    int ClubSharePercent,
    bool HasSheet,
    bool HasVideo,
    [property: Description("La plantilla es pública: otros usuarios pueden solicitar el acceso.")]
    bool OpenToRequests,
    [property: Description("El club tiene activa su cuenta de cobro; sin ella, los pases solo pueden ser gratis.")]
    bool CanCharge,
    IReadOnlyList<MatchPassDto> Passes,
    [property: Description("Quien pregunta puede dar y revocar pases de esta plantilla: el primer entrenador vigente o el club. El resto del cuerpo técnico ve los pases, pero no los da ni los revoca.")]
    bool CanGive = false);

public sealed record PassPreviewDto(
    string Code,
    MatchPassStatus Status,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    string ClubName,
    MatchDto Match,
    bool IncludesSheet,
    bool IncludesVideo,
    bool AllowsDownload,
    int PriceCents,
    string Currency,
    DateTimeOffset ExpiresAt,
    [property: Description("Lo canjeó la cuenta que pregunta.")]
    bool Mine,
    [property: Description("Es para otra cuenta (salió de la solicitud de otra persona o se lo mandaron a otra cuenta) o ya lo canjeó otra.")]
    bool ForSomeoneElse,
    [property: Description("El club que lo da tiene activa su cuenta de cobro; sin ella, un pase con precio no se puede canjear todavía.")]
    bool ClubCanCharge,
    [property: Description("Técnico que se lo mandó a la cuenta que pregunta; null si lo mandó el club (ClubName), salió de una solicitud o el pase no es para ella.")]
    string? SentByCoach);

public sealed record MyPassDto(
    Guid Id,
    string Code,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    MatchDto Match,
    bool IncludesSheet,
    bool IncludesVideo,
    bool AllowsDownload,
    int PriceCents,
    string Currency,
    DateTimeOffset RedeemedAt);

public sealed record MyPassRequestDto(
    Guid Id,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    MatchDto Match,
    bool WantsSheet,
    bool WantsVideo,
    string? Message,
    MatchPassRequestStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    [property: Description("Código del pase aprobado, mientras no se haya canjeado.")]
    string? PassCode,
    int? PassPriceCents,
    bool PassIncludesSheet,
    bool PassIncludesVideo,
    bool PassRedeemed);

public sealed record MyPendingPassDto(
    Guid Id,
    [property: Description("Código para canjearlo en {frontal}/pase/{code}; solo lo puede canjear esta cuenta.")]
    string Code,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    string ClubName,
    MatchDto Match,
    bool IncludesSheet,
    bool IncludesVideo,
    bool AllowsDownload,
    int PriceCents,
    string Currency,
    [property: Description("Pending (se puede canjear hasta ExpiresAt), Expired (caducó sin canjearse) o Revoked (el club lo retiró antes).")]
    MatchPassStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset ExpiresAt,
    [property: Description("El club que lo da tiene activa su cuenta de cobro; sin ella, uno con precio no se puede canjear todavía.")]
    bool ClubCanCharge,
    [property: Description("Salió de una solicitud suya que el club aprobó; si no, se lo mandaron sin pedirlo.")]
    bool FromRequest,
    [property: Description("Técnico que se lo mandó; null si lo mandó el club (ClubName) o salió de una solicitud.")]
    string? SentByCoach);

public sealed record MyPassesDto(
    IReadOnlyList<MyPassDto> Passes,
    IReadOnlyList<MyPassRequestDto> Requests,
    [property: Description("Pases que solo puede canjear esta cuenta (los de sus solicitudes aprobadas y los que le han mandado) y que no ha canjeado: primero los que aún valen.")]
    IReadOnlyList<MyPendingPassDto> ToRedeem);

public sealed record ClubPassRequestDto(
    Guid Id,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    MatchDto Match,
    string RequesterName,
    bool WantsSheet,
    bool WantsVideo,
    string? Message,
    MatchPassRequestStatus Status,
    DateTimeOffset CreatedAt,
    DateTimeOffset? DecidedAt,
    bool HasVideo,
    int SheetPriceCents,
    int VideoPriceCents,
    string Currency,
    string? PassCode,
    bool PassRedeemed);

internal static class PassAccess
{
    public static async Task<IReadOnlyDictionary<(Guid SquadId, Guid MatchId), MatchInsight>> AllAsync(
        ICurrentUser user, IMatchPassStore passes, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId) return new Dictionary<(Guid, Guid), MatchInsight>();

        return (await passes.GetRedeemedByAsync(userId, cancellationToken))
            .Where(p => p.Grants(userId))
            .GroupBy(p => (p.SquadId, p.MatchId))
            .ToDictionary(
                g => g.Key,
                g => new MatchInsight(g.Any(p => p.IncludesSheet), g.Any(p => p.IncludesVideo), g.Any(p => p.AllowsDownload)));
    }

    public static async Task<MatchInsight> ForAsync(ICurrentUser user, Guid squadId, Guid matchId, IMatchPassStore passes, CancellationToken cancellationToken) =>
        (await AllAsync(user, passes, cancellationToken)).GetValueOrDefault((squadId, matchId), MatchInsight.None);
}

internal static class PassContext
{
    // El club que gestiona el equipo de la plantilla: es quien vende y cobra.
    public static async Task<Club> OwnerClubAsync(Squad squad, IClubStore clubs, CancellationToken cancellationToken) =>
        await clubs.GetByTeamAsync(squad.TeamId, cancellationToken)
            ?? throw new ConflictException(ErrorCode.PassNoClub);

    public static async Task<Match> PlayedMatchOfSquadAsync(Squad squad, Guid matchId, IMatchStore matches, TimeProvider clock, CancellationToken cancellationToken)
    {
        var match = await matches.GetByIdAsync(matchId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.MatchNotFound, matchId);

        if (match.SeasonId != squad.SeasonId || !match.Involves(squad.TeamId))
            throw new ConflictException(ErrorCode.MatchNotOfSquad);

        if (!match.IsOver(clock.GetUtcNow()))
            throw new ConflictException(ErrorCode.PassMatchNotPlayed);

        return match;
    }

    public static async Task<(int Sheet, int Video)> PricesAsync(Club club, Guid squadId, Guid matchId, IMatchPassPriceStore prices, CancellationToken cancellationToken)
    {
        var custom = await prices.GetAsync(squadId, matchId, cancellationToken);
        return (custom?.SheetPriceCents ?? club.SheetPassPriceCents, custom?.VideoPriceCents ?? club.VideoPassPriceCents);
    }

    public static int Total((int Sheet, int Video) prices, bool sheet, bool video) =>
        (sheet ? prices.Sheet : 0) + (video ? prices.Video : 0);

    // Nombre con el que el club ve a quien solicita o canjea; nunca el correo.
    public static async Task<string> AccountNameAsync(ICurrentUser user, IClubStore clubs, ICoachStore coaches, IPlayerStore players, CancellationToken cancellationToken)
    {
        if (user.UserId is not { } userId) throw new UnauthenticatedException();

        if (user.ClubId is not null && await clubs.GetByUserIdAsync(userId, cancellationToken) is { } club)
            return AccountName(PassRecipientKind.Club, club.Name);

        if (user.CoachId is not null && await coaches.GetByUserIdAsync(userId, cancellationToken) is { } coach)
            return AccountName(PassRecipientKind.Coach, coach.DisplayName);

        if (user.PlayerId is not null && await players.GetByUserIdAsync(userId, cancellationToken) is { } player)
            return AccountName(PassRecipientKind.Player, player.DisplayName);

        return "Cuenta de Atilen";
    }

    public static string AccountName(PassRecipientKind kind, string name) => kind switch
    {
        PassRecipientKind.Coach => $"{name} (técnico)",
        PassRecipientKind.Player => $"{name} (jugador)",
        _ => name,
    };

    public static async Task<IReadOnlyDictionary<Guid, Team>> TeamsOfAsync(IEnumerable<Match> matches, ITeamStore teams, CancellationToken cancellationToken) =>
        (await teams.GetByIdsAsync(matches.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct(), cancellationToken)).ToDictionary(t => t.Id);

    public static MatchPassDto ToDto(MatchPass pass, DateTimeOffset now) =>
        new(pass.Id, pass.Code, pass.IncludesSheet, pass.IncludesVideo, pass.AllowsDownload, pass.PriceCents, pass.Currency,
            pass.Recipient, pass.StatusOn(now), pass.RequestId is not null, pass.ForUserName, pass.CreatedAt, pass.ExpiresAt,
            pass.RedeemedAt, pass.RedeemedByName, !pass.IsRevoked && !pass.IsRedeemed);

    public static MyPassDto ToMine(MatchPass pass, IReadOnlyDictionary<Guid, Match> matchMap, IReadOnlyDictionary<Guid, Team> teamMap) =>
        new(pass.Id, pass.Code, pass.SquadId, pass.TeamId, teamMap.GetValueOrDefault(pass.TeamId)?.Name ?? "Equipo",
            MatchMapper.ToDto(matchMap[pass.MatchId], teamMap), pass.IncludesSheet, pass.IncludesVideo, pass.AllowsDownload,
            pass.PriceCents, pass.Currency, pass.RedeemedAt ?? pass.CreatedAt);
}
