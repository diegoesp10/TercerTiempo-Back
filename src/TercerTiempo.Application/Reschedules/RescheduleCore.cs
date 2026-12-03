using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using TercerTiempo.Application.Abstractions.Email;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Matches;
using TercerTiempo.Domain.Alerts;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Licensing;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Reschedules;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Reschedules;

// Quién habla en un cambio de horario: la cuenta del club que gestiona uno de los dos equipos del partido o un técnico vigente
// de su plantilla en la temporada del partido, con la licencia del club vigente. Nunca los jugadores; el administrador lo ve
// todo, pero solo para leer.
internal sealed class RescheduleAccess(
    ICurrentUser user, IClubStore clubs, ICoachStore coaches, ISquadStore squads, ILicenseGate licenses, TimeProvider clock)
{
    // Los equipos del partido en cuyo nombre puede hablar quien mira (ninguno si no es su club ni su cuerpo técnico).
    public async Task<IReadOnlyList<Guid>> TeamsAsync(Match match, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated || user.IsAdmin) return [];
        var teams = new[] { match.HomeTeamId, match.AwayTeamId };
        if (user.ClubId is { } clubId)
            return await clubs.GetByIdAsync(clubId, cancellationToken) is { } club ? teams.Where(club.Manages).ToList() : [];

        if (user.CoachId is not { } coachId) return [];
        var today = SquadAccess.Today(clock);
        var result = new List<Guid>();
        foreach (var teamId in teams)
            if (await squads.GetByTeamAndSeasonAsync(teamId, match.SeasonId, cancellationToken) is { } squad && squad.IsStaff(coachId, today))
                result.Add(teamId);
        return result;
    }

    // Para leer: el equipo de quien mira (null para el administrador). Nadie más lo ve.
    public async Task<Guid?> ViewerTeamAsync(Match match, Guid? preferred, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) throw new UnauthenticatedException();
        if (user.IsAdmin) return null;
        var teams = await TeamsAsync(match, cancellationToken);
        if (teams.Count == 0) throw new ForbiddenException(ErrorCode.RescheduleNotAllowed);
        return preferred is { } p && teams.Contains(p) ? p : teams[0];
    }

    public async Task<bool> IsLicensedAsync(Guid teamId, CancellationToken cancellationToken) =>
        await licenses.StatusForTeamAsync(teamId, cancellationToken) != LicenseStatus.Expired;

    // Para escribir en nombre de un equipo: el suyo, con la licencia del club vigente.
    public async Task<RescheduleActor> ActorAsync(Match match, Guid? preferred, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) throw new UnauthenticatedException();
        if (user.IsAdmin) throw new ForbiddenException(ErrorCode.RescheduleNotAllowed);
        var teamId = await ViewerTeamAsync(match, preferred, cancellationToken) ?? throw new ForbiddenException(ErrorCode.RescheduleNotAllowed);
        if (!await IsLicensedAsync(teamId, cancellationToken)) throw new ForbiddenException(ErrorCode.RescheduleLicenseRequired);

        if (user.ClubId is { } clubId)
            return new RescheduleActor(teamId, clubId, null, user.UserId, (await clubs.GetByIdAsync(clubId, cancellationToken))?.Name ?? "Club");

        var coachId = user.CoachId!.Value;
        var coach = await coaches.GetByIdAsync(coachId, cancellationToken);
        var squad = await squads.GetByTeamAndSeasonAsync(teamId, match.SeasonId, cancellationToken);
        return new RescheduleActor(teamId, null, coachId, user.UserId, coach?.DisplayName ?? "Técnico", squad?.StaffMemberOf(coachId, SquadAccess.Today(clock))?.Role);
    }
}

// La federación de la liga del partido: su correo (el del ámbito, si el administrador lo ha puesto) y el nombre de la liga.
internal sealed record RescheduleFederation(Competition? Competition, Territory? Territory, FederationContact? Contact)
{
    public string? CompetitionName => Competition?.Name;
    public bool Configured => Contact is not null;
    public string? Addressee => Contact is null ? null : Contact.Name ?? Contact.Email;
}

internal sealed class RescheduleFederations(ICompetitionStore competitions, ITerritoryStore territories, IFederationContactStore contacts)
{
    public async Task<RescheduleFederation> ForAsync(Match match, CancellationToken cancellationToken)
    {
        var competition = await competitions.GetBySeasonAsync(match.SeasonId, cancellationToken);
        if (competition is null) return new(null, null, null);
        var territory = (await territories.GetAllAsync(cancellationToken)).FirstOrDefault(t => t.Id == competition.TerritoryId);
        var contact = await contacts.GetByTerritoryAsync(competition.TerritoryId, cancellationToken);
        return new(competition, territory, contact);
    }
}

// Lo que se ve del cambio de horario de un partido, con lo que quien mira puede hacer ahora.
internal sealed class RescheduleView(
    RescheduleAccess access, RescheduleFederations federations, IMatchRescheduleStore reschedules, ITeamStore teams,
    IEmailOutbox outbox, TimeProvider clock)
{
    private const int PastShown = 10;

    public async Task<MatchRescheduleViewDto> BuildAsync(Match match, Guid? viewerTeam, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var all = await reschedules.GetByMatchAsync(match.Id, cancellationToken);
        var teamMap = (await teams.GetByIdsAsync([match.HomeTeamId, match.AwayTeamId], cancellationToken)).ToDictionary(t => t.Id);
        var federation = await federations.ForAsync(match, cancellationToken);
        var licensed = viewerTeam is { } mine && await access.IsLicensedAsync(mine, cancellationToken);

        var active = all.FirstOrDefault(r => IsOpenNow(r, match, now));
        var past = all.Where(r => r != active).Take(PastShown).ToList();

        string? cannotCode = null;
        if (viewerTeam is null) cannotCode = ErrorCode.RescheduleNotAllowed;
        else if (active is not null) cannotCode = null;
        else if (!licensed) cannotCode = ErrorCode.RescheduleLicenseRequired;
        else if (!MatchReschedule.CanBeRequested(match, now)) cannotCode = ErrorCode.RescheduleMatchNotUpcoming;
        else if (!await access.IsLicensedAsync(match.OpponentOf(viewerTeam.Value), cancellationToken)) cannotCode = ErrorCode.RescheduleOtherTeamUnavailable;
        var canRequest = viewerTeam is not null && active is null && cannotCode is null;
        var cannotMessage = cannotCode is null || active is not null || viewerTeam is null
            ? null
            : cannotCode == ErrorCode.RescheduleOtherTeamUnavailable
                ? ErrorCatalog.Format(cannotCode, Name(match.OpponentOf(viewerTeam.Value), teamMap))
                : ErrorCatalog.Format(cannotCode);

        var canSend = federation.Configured && outbox.Available;
        return new MatchRescheduleViewDto(
            match.Id,
            MatchMapper.ToDto(match, teamMap),
            federation.CompetitionName,
            viewerTeam,
            viewerTeam is { } t ? Name(t, teamMap) : null,
            canRequest,
            viewerTeam is null || active is not null ? null : cannotCode,
            cannotMessage,
            federation.Configured,
            federation.Addressee,
            active is null ? null : ToDto(active, match, teamMap, viewerTeam, licensed, canSend, now),
            past.Select(r => ToDto(r, match, teamMap, viewerTeam, false, false, now)).ToList(),
            StampOf(match, all.Count, all.Sum(r => r.Entries.Count), all.Select(r => (DateTimeOffset?)r.UpdatedAt).Max(), now));
    }

    public static bool IsOpenNow(MatchReschedule reschedule, Match match, DateTimeOffset now) =>
        reschedule.StatusFor(match, now) is RescheduleStatus.Negotiating or RescheduleStatus.Agreed;

    // Cambia con cualquier cosa que se vea: una solicitud nueva, cada línea de la conversación, cada cambio de estado, y lo
    // que el calendario de la liga cambie del partido (su hora, su estado, que empiece).
    public static string StampOf(Match match, int count, int entries, DateTimeOffset? lastUpdatedAt, DateTimeOffset now)
    {
        var text = string.Join('|', match.Id, count, entries, lastUpdatedAt?.UtcTicks, match.KickoffAt.UtcTicks, match.Status, MatchReschedule.CanBeRequested(match, now));
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)))[..16];
    }

    private static MatchRescheduleDto ToDto(
        MatchReschedule r, Match match, IReadOnlyDictionary<Guid, Team> teamMap, Guid? viewerTeam, bool canAct, bool canSend, DateTimeOffset now)
    {
        var status = r.StatusFor(match, now);
        var negotiating = canAct && status == RescheduleStatus.Negotiating;
        var agreedUnsent = canAct && status == RescheduleStatus.Agreed && r.FederationSentAt is null;
        var proposal = status == RescheduleStatus.Negotiating ? r.CurrentProposal : null;
        var awaiting = proposal is null ? (Guid?)null : r.OtherTeam(proposal.TeamId!.Value);

        return new MatchRescheduleDto(
            r.Id, r.MatchId, status,
            r.RequestedByTeamId, Name(r.RequestedByTeamId, teamMap),
            r.RespondingTeamId, Name(r.RespondingTeamId, teamMap),
            r.OriginalKickoffAt, r.AgreedKickoffAt, r.AgreedAt, r.FederationSentAt, r.FederationSentTo,
            r.CreatedAt, r.UpdatedAt, r.ClosedAt,
            proposal is null ? null : Entry(proposal, viewerTeam),
            awaiting,
            viewerTeam is not null && awaiting == viewerTeam,
            r.Entries.OrderBy(e => e.Sequence).Select(e => Entry(e, viewerTeam)).ToList(),
            CanPropose: negotiating && MatchReschedule.CanBeRequested(match, now),
            CanAccept: negotiating && awaiting == viewerTeam && proposal?.KickoffAt > now,
            CanEnd: negotiating,
            CanCancel: canAct && status == RescheduleStatus.Agreed,
            CanMessage: canAct && status is RescheduleStatus.Negotiating or RescheduleStatus.Agreed,
            CanSend: agreedUnsent && canSend,
            CanMarkPresented: agreedUnsent);
    }

    private static RescheduleEntryDto Entry(RescheduleEntry e, Guid? viewerTeam) =>
        new(e.Id, e.Kind, e.TeamId, e.AuthorName, e.ClubId is not null, e.AuthorStaffRole, e.KickoffAt, e.Text, e.CreatedAt,
            viewerTeam is not null && e.TeamId == viewerTeam);

    public static string Name(Guid teamId, IReadOnlyDictionary<Guid, Team> teamMap) => teamMap.GetValueOrDefault(teamId)?.Name ?? "Equipo";
}

public sealed record FederationMail(string To, IReadOnlyList<EmailMessage> Messages);

// Los avisos de la campanita (que salen también como notificación push) y el correo a la federación.
internal sealed class RescheduleNotices(
    IAlertStore alerts, IClubStore clubs, ISquadStore squads, ITeamStore teams, RescheduleFederations federations,
    IAccountEmails emails, IEmailOutbox outbox, TimeProvider clock)
{
    public static string KeyPrefix(Guid rescheduleId) => $"reschedule:{rescheduleId}:";

    public static string Link(Guid matchId) => $"/partidos/{matchId}?tab=horario";

    private sealed record Recipient(Guid TeamId, Guid? ClubId, Guid? CoachId);

    // Avisa de una línea nueva: al otro equipo, de cada propuesta y cada mensaje; a los dos (menos a quien la escribió), de
    // lo demás. Lo anterior de esa solicitud queda resuelto (cada aviso nuevo sustituye al anterior), salvo con un mensaje,
    // que no contesta nada: entonces solo se sustituye el de quien lo recibe.
    public async Task RaiseAsync(MatchReschedule reschedule, Match match, RescheduleEntry entry, CancellationToken cancellationToken)
    {
        var now = clock.GetUtcNow();
        var teamMap = (await teams.GetByIdsAsync([match.HomeTeamId, match.AwayTeamId], cancellationToken)).ToDictionary(t => t.Id);
        var onlyOther = entry.Kind is RescheduleEntryKind.Proposal or RescheduleEntryKind.Message && entry.TeamId is not null;
        var targetTeams = onlyOther ? new[] { reschedule.OtherTeam(entry.TeamId!.Value) } : new[] { reschedule.RequestedByTeamId, reschedule.RespondingTeamId };

        var recipients = new List<Recipient>();
        foreach (var teamId in targetTeams)
            recipients.AddRange(await RecipientsAsync(teamId, match, cancellationToken));
        recipients.RemoveAll(r => (r.ClubId is not null && r.ClubId == entry.ClubId) || (r.CoachId is not null && r.CoachId == entry.CoachId));

        var open = await alerts.GetAllByKeyPrefixAsync(KeyPrefix(reschedule.Id), cancellationToken);
        foreach (var alert in open.Where(a => !a.IsResolved))
            if (entry.Kind != RescheduleEntryKind.Message || recipients.Any(r => alert.IsFor(r.ClubId, null, r.CoachId)))
                alert.Resolve(now);

        var key = KeyPrefix(reschedule.Id) + now.UtcTicks;
        var dueOn = SpainTime.Today(reschedule.AgreedKickoffAt ?? match.KickoffAt);
        foreach (var recipient in recipients)
        {
            var (title, message) = Text(reschedule, match, entry, recipient.TeamId, teamMap);
            alerts.Add(recipient.ClubId is { } clubId
                ? Alert.ForClub(clubId, AlertKind.MatchReschedule, key, title, message, Link(match.Id), dueOn, now)
                : Alert.ForCoach(recipient.CoachId!.Value, AlertKind.MatchReschedule, key, title, message, Link(match.Id), dueOn, now));
        }
    }

    // El acuerdo para la federación (las respuestas van a los dos clubes) y una copia para cada club, listos para encolar
    // después de guardar; null si no se puede mandar: la liga sin correo de la federación o el envío de correo sin configurar.
    public async Task<FederationMail?> PrepareFederationMailAsync(MatchReschedule reschedule, Match match, CancellationToken cancellationToken)
    {
        if (!outbox.Available || reschedule.Status != RescheduleStatus.Agreed || reschedule.FederationSentAt is not null) return null;
        var federation = await federations.ForAsync(match, cancellationToken);
        if (federation.Contact is not { } contact) return null;

        var teamMap = (await teams.GetByIdsAsync([match.HomeTeamId, match.AwayTeamId], cancellationToken)).ToDictionary(t => t.Id);
        var clubList = await clubs.GetByTeamsAsync([match.HomeTeamId, match.AwayTeamId], cancellationToken);
        var clubEmails = await emails.GetAsync(clubList.Select(c => c.UserId).ToList(), cancellationToken);
        var replyTo = clubEmails.Values.Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        var agreement = RescheduleEmails.Agreement(reschedule, match, teamMap, federation, contact, replyTo);
        return new FederationMail(contact.Email, [agreement, .. replyTo.Select(to => RescheduleEmails.Copy(agreement, to, contact.Email))]);
    }

    // Encola lo preparado (ya guardado el envío). false si la cola no lo admite (llena o sin configurar desde entonces).
    public bool Dispatch(FederationMail mail) => mail.Messages.Aggregate(true, (ok, message) => outbox.Enqueue(message) && ok);

    private async Task<IReadOnlyList<Recipient>> RecipientsAsync(Guid teamId, Match match, CancellationToken cancellationToken)
    {
        var result = new List<Recipient>();
        if (await squads.GetByTeamAndSeasonAsync(teamId, match.SeasonId, cancellationToken) is { } squad)
            result.AddRange(squad.StaffOn(SquadAccess.Today(clock)).Select(s => s.CoachId).Distinct().Select(c => new Recipient(teamId, null, c)));
        if (await clubs.GetByTeamAsync(teamId, cancellationToken) is { } club)
            result.Add(new Recipient(teamId, club.Id, null));
        return result;
    }

    private static (string Title, string Message) Text(
        MatchReschedule r, Match match, RescheduleEntry entry, Guid recipientTeam, IReadOnlyDictionary<Guid, Team> teamMap)
    {
        var fixture = $"{RescheduleView.Name(match.HomeTeamId, teamMap)} vs {RescheduleView.Name(match.AwayTeamId, teamMap)}";
        var by = entry.TeamId is { } t ? RescheduleView.Name(t, teamMap) : null;
        var mineActed = entry.TeamId == recipientTeam;
        var agreed = r.AgreedKickoffAt is { } a ? RescheduleEmails.When(a) : null;
        var sent = r.FederationSentAt is null ? " Falta presentarlo en la federación." : " Ya está enviado a la federación.";
        var pending = r.AwaitingTeamId == recipientTeam ? " Tienes una propuesta por contestar." : "";

        return entry.Kind switch
        {
            RescheduleEntryKind.Proposal when r.Entries.Count(e => e.Kind == RescheduleEntryKind.Proposal) == 1 => (
                $"{by} quiere cambiar el horario",
                $"{fixture}: propone jugarlo el {RescheduleEmails.When(entry.KickoffAt!.Value)}. Acéptalo, propón otra fecha y hora o recházalo."),
            RescheduleEntryKind.Proposal => (
                $"Otro horario para {fixture}",
                $"{by} propone jugarlo el {RescheduleEmails.When(entry.KickoffAt!.Value)}. Acéptalo, propón otra fecha y hora o recházalo."),
            RescheduleEntryKind.Message => (
                $"Mensaje de {by}",
                $"Te ha escrito sobre el cambio de horario de {fixture}.{pending}"),
            RescheduleEntryKind.Accepted => (
                "Cambio de horario acordado",
                $"{fixture} pasa al {agreed} si la federación lo aprueba.{sent}"),
            RescheduleEntryKind.Declined => (
                "Cambio de horario rechazado",
                mineActed ? $"Tu equipo ha rechazado el cambio de horario de {fixture}." : $"{by} ha rechazado el cambio de horario de {fixture}: se queda como estaba."),
            RescheduleEntryKind.Withdrawn => (
                "Cambio de horario retirado",
                mineActed ? $"Tu equipo ha retirado la solicitud de cambio de horario de {fixture}." : $"{by} ha retirado su solicitud de cambio de horario de {fixture}: se queda como estaba."),
            RescheduleEntryKind.Cancelled => (
                "Acuerdo de horario anulado",
                $"{by} ha anulado el acuerdo para jugar {fixture} el {agreed}. Si ya estaba en la federación, avisadla."),
            RescheduleEntryKind.SentToFederation => (
                "Acuerdo enviado a la federación",
                $"El acuerdo para jugar {fixture} el {agreed} ha salido por correo hacia la federación."),
            RescheduleEntryKind.MarkedSent => (
                "Acuerdo presentado en la federación",
                $"{by} ha presentado en la federación el acuerdo para jugar {fixture} el {agreed}."),
            RescheduleEntryKind.Applied => (
                "La federación ha cambiado el horario",
                $"{fixture} ya está en el calendario de la liga el {RescheduleEmails.When(match.KickoffAt)}."),
            _ => (
                "Cambio de horario sin aplicar",
                $"El cambio de horario de {fixture} se ha cerrado sin aplicarse: el partido ya empezó, se jugó, se canceló o pasó la hora acordada."),
        };
    }
}

// El correo del acuerdo: a la federación (las respuestas van a los dos clubes) y su copia a cada club. Lleva los hechos (el
// partido, la fecha que tenía, la acordada y quién la propuso y la aceptó), nunca los mensajes que se han escrito los
// clubes. Texto y HTML dicen lo mismo; el HTML con los estilos en línea.
internal static class RescheduleEmails
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    public static string When(DateTimeOffset at) => SpainTime.Local(at).ToString("dddd d 'de' MMMM 'a las' HH:mm", Spanish);

    public static EmailMessage Agreement(
        MatchReschedule r, Match match, IReadOnlyDictionary<Guid, Team> teamMap, RescheduleFederation federation, FederationContact contact,
        IReadOnlyList<string> replyTo)
    {
        var home = RescheduleView.Name(match.HomeTeamId, teamMap);
        var away = RescheduleView.Name(match.AwayTeamId, teamMap);
        var subject = $"Solicitud de cambio de horario: {home} - {away} (jornada {match.Matchday})";
        var proposal = r.Entries.Where(e => e.Kind == RescheduleEntryKind.Proposal).MaxBy(e => e.Sequence);
        var accepted = r.Entries.Where(e => e.Kind == RescheduleEntryKind.Accepted).MaxBy(e => e.Sequence);

        var rows = new List<(string Label, string Value)>
        {
            ("Competición", federation.CompetitionName ?? "—"),
            ("Jornada", match.Matchday.ToString(Spanish)),
            ("Partido", $"{home} - {away}"),
            ("Campo", string.IsNullOrWhiteSpace(match.Venue) ? "El del equipo local" : match.Venue!),
            ("Fecha y hora actuales", match.Status == MatchStatus.Postponed ? $"Aplazado (estaba el {When(r.OriginalKickoffAt)})" : When(r.OriginalKickoffAt)),
            ("Fecha y hora acordadas", r.AgreedKickoffAt is { } at ? When(at) : "—"),
            ("Lo propuso", Signer(proposal, teamMap)),
            ("Lo aceptó", Signer(accepted, teamMap)),
        };
        var addressee = contact.Name ?? "Federación";
        var intro = $"Los dos clubes del partido han acordado en Tercer Tiempo jugarlo en otra fecha y hora, y piden a la federación que lo cambie en el calendario de la competición.";
        var reply = replyTo.Count > 0
            ? $"Para cualquier duda, responded a este correo: la respuesta llega a los dos clubes ({string.Join(", ", replyTo)})."
            : "Para cualquier duda, contactad con los dos clubes.";

        var text = string.Join("\n",
            new[] { $"A la atención de: {addressee}", "", intro, "" }
                .Concat(rows.Select(row => $"{row.Label}: {row.Value}"))
                .Concat(["", reply, "", "Tercer Tiempo"]));
        var html = Layout(subject,
            $"""<p style="margin:0 0 16px">A la atención de: <strong>{Escape(addressee)}</strong></p>""",
            $"""<p style="margin:0 0 16px">{Escape(intro)}</p>""",
            Table(rows),
            $"""<p style="margin:16px 0 0">{Escape(reply)}</p>""");

        return new EmailMessage(contact.Email, subject, text, html, replyTo);
    }

    // La copia para un club: lo mismo que ha recibido la federación, con una línea delante que lo dice.
    public static EmailMessage Copy(EmailMessage agreement, string to, string federationEmail)
    {
        var note = $"Copia del acuerdo de cambio de horario que Tercer Tiempo ha enviado a la federación ({federationEmail}). Si la federación responde, su respuesta os llegará directamente.";
        var html = agreement.Html.Replace(
            """<tr><td style="padding:28px 24px">""",
            $"""<tr><td style="padding:28px 24px"><p style="margin:0 0 16px;padding:12px;background:#eef4ff;border-radius:8px;font-size:13px">{Escape(note)}</p>""");
        return new EmailMessage(to, "Copia · " + agreement.Subject, note + "\n\n" + agreement.Text, html);
    }

    private static string Signer(RescheduleEntry? entry, IReadOnlyDictionary<Guid, Team> teamMap)
    {
        if (entry is null) return "—";
        var team = entry.TeamId is { } t ? RescheduleView.Name(t, teamMap) : "";
        // El club solo se nombra si no se llama como el equipo (un filial, por ejemplo): si no, se repetiría.
        var who = entry.ClubId is null ? $"{entry.AuthorName}, {RoleLabel(entry.AuthorStaffRole).ToLowerInvariant()}"
            : entry.AuthorName == team ? "la cuenta del club" : $"la cuenta del club ({entry.AuthorName})";
        return $"{team}: {who}, el {When(entry.CreatedAt)}";
    }

    public static string RoleLabel(StaffRole? role) => role switch
    {
        StaffRole.HeadCoach => "Entrenador",
        StaffRole.AssistantCoach => "Segundo entrenador",
        StaffRole.Delegate => "Delegado",
        StaffRole.Physio => "Fisio",
        StaffRole.Analyst => "Analista",
        _ => "Cuerpo técnico",
    };

    private static string Table(IEnumerable<(string Label, string Value)> rows) =>
        """<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="border-collapse:collapse;font-size:14px">"""
        + string.Concat(rows.Select(row =>
            $"""<tr><td style="padding:8px 12px 8px 0;border-bottom:1px solid #eaecf0;color:#667085;white-space:nowrap;vertical-align:top">{Escape(row.Label)}</td><td style="padding:8px 0;border-bottom:1px solid #eaecf0;font-weight:600">{Escape(row.Value)}</td></tr>"""))
        + "</table>";

    private static string Layout(string title, params string[] body) => string.Join("\n",
        "<!DOCTYPE html>",
        """<html lang="es">""",
        $"""<head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>{Escape(title)}</title></head>""",
        """<body style="margin:0;padding:0;background:#f2f4f7">""",
        """<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="background:#f2f4f7;padding:24px 12px"><tr><td align="center">""",
        """<table role="presentation" width="100%" cellpadding="0" cellspacing="0" style="max-width:600px;background:#ffffff;border-radius:12px;overflow:hidden;font-family:Archivo,'Segoe UI',Roboto,Helvetica,Arial,sans-serif;color:#101828;font-size:15px;line-height:1.55">""",
        """<tr><td style="background:#10306f;padding:18px 24px;color:#ffffff;font-size:13px;font-weight:600;letter-spacing:.14em;text-transform:uppercase">Tercer Tiempo · Cambio de horario</td></tr>""",
        """<tr><td style="padding:28px 24px">""",
        string.Join("\n", body),
        "</td></tr>",
        """<tr><td style="padding:16px 24px;border-top:1px solid #eaecf0;font-size:12px;color:#667085">Este correo lo manda Tercer Tiempo en nombre de los dos clubes, que lo han acordado en la app.</td></tr>""",
        "</table>",
        "</td></tr></table>",
        "</body>",
        "</html>");

    private static readonly System.Text.Encodings.Web.HtmlEncoder Html =
        System.Text.Encodings.Web.HtmlEncoder.Create(System.Text.Unicode.UnicodeRanges.All);

    private static string Escape(string value) => Html.Encode(value);
}
