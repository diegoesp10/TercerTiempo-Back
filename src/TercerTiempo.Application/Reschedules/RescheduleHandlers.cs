using Microsoft.Extensions.Logging;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Matches;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Reschedules;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Reschedules;

// Lo común de las órdenes sobre una solicitud: el partido, la solicitud al día con el calendario y guardar avisando.
internal sealed class RescheduleWork(
    IMatchStore matches, IMatchRescheduleStore reschedules, RescheduleAccess access, RescheduleView view, RescheduleNotices notices,
    IUnitOfWork unitOfWork, TimeProvider clock, ILogger<RescheduleWork> logger)
{
    public RescheduleAccess Access => access;
    public RescheduleNotices Notices => notices;
    public DateTimeOffset Now => clock.GetUtcNow();

    public async Task<Match> MatchAsync(Guid matchId, CancellationToken cancellationToken) =>
        await matches.GetByIdAsync(matchId, cancellationToken) ?? throw new NotFoundException(ErrorCode.MatchNotFound, matchId);

    // La solicitud de ese partido, puesta al día con el calendario. Si justo ahora ha caducado o se ha aplicado, se guarda
    // (con sus avisos) y la orden no sigue: 409 reschedule.closed.
    public async Task<MatchReschedule> RescheduleAsync(Match match, Guid rescheduleId, CancellationToken cancellationToken)
    {
        var reschedule = await reschedules.GetByIdAsync(rescheduleId, cancellationToken);
        if (reschedule is null || reschedule.MatchId != match.Id) throw new NotFoundException(ErrorCode.RescheduleNotFound);
        if (reschedule.Refresh(match, Now) is { } closed)
        {
            await notices.RaiseAsync(reschedule, match, closed, cancellationToken);
            await unitOfWork.SaveChangesAsync(cancellationToken);
            throw new ConflictException(ErrorCode.RescheduleClosed);
        }
        return reschedule;
    }

    public async Task<MatchRescheduleViewDto> CommitAsync(
        MatchReschedule reschedule, Match match, RescheduleEntry entry, Guid teamId, CancellationToken cancellationToken, FederationMail? mail = null)
    {
        await notices.RaiseAsync(reschedule, match, entry, cancellationToken);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        if (mail is not null && !notices.Dispatch(mail))
            logger.LogError("El acuerdo de cambio de horario {Reschedule} quedó como enviado a {To}, pero la cola de correo no lo ha admitido", reschedule.Id, mail.To);
        return await view.BuildAsync(match, teamId, cancellationToken);
    }

    // Con acuerdo y la federación con correo, el acuerdo sale ya: se apunta el envío antes de guardar y el correo se encola
    // después, con lo guardado.
    public async Task<FederationMail?> MarkSentIfPossibleAsync(MatchReschedule reschedule, Match match, RescheduleActor actor, CancellationToken cancellationToken)
    {
        if (await notices.PrepareFederationMailAsync(reschedule, match, cancellationToken) is not { } mail) return null;
        reschedule.MarkSentToFederation(actor, mail.To, Now);
        return mail;
    }
}

internal sealed class GetMatchRescheduleHandler(IMatchStore matches, RescheduleAccess access, RescheduleView view)
    : IQueryHandler<GetMatchRescheduleQuery, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(GetMatchRescheduleQuery query, CancellationToken cancellationToken)
    {
        var match = await matches.GetByIdAsync(query.MatchId, cancellationToken) ?? throw new NotFoundException(ErrorCode.MatchNotFound, query.MatchId);
        var team = await access.ViewerTeamAsync(match, null, cancellationToken);
        return await view.BuildAsync(match, team, cancellationToken);
    }
}

internal sealed class GetMatchRescheduleStampHandler(IMatchStore matches, IMatchRescheduleStore reschedules, RescheduleAccess access, TimeProvider clock)
    : IQueryHandler<GetMatchRescheduleStampQuery, RescheduleStampDto>
{
    public async Task<RescheduleStampDto> Handle(GetMatchRescheduleStampQuery query, CancellationToken cancellationToken)
    {
        var match = await matches.GetByIdAsync(query.MatchId, cancellationToken) ?? throw new NotFoundException(ErrorCode.MatchNotFound, query.MatchId);
        await access.ViewerTeamAsync(match, null, cancellationToken);
        var (count, entries, last) = await reschedules.GetStampAsync(match.Id, cancellationToken);
        return new RescheduleStampDto(RescheduleView.StampOf(match, count, entries, last, clock.GetUtcNow()));
    }
}

// Las de los equipos de quien mira: los del club, o los de las plantillas de las que es técnico vigente (solo los partidos de
// esa temporada). Solo con la licencia del club de cada equipo.
internal sealed class ListMyReschedulesHandler(
    ICurrentUser user, IClubStore clubs, ISquadStore squads, IMatchStore matches, IMatchRescheduleStore reschedules, ITeamStore teams,
    RescheduleAccess access, TimeProvider clock) : IQueryHandler<ListMyReschedulesQuery, MyReschedulesDto>
{
    private const int RecentDays = 14;
    private const int MaxItems = 30;

    public async Task<MyReschedulesDto> Handle(ListMyReschedulesQuery query, CancellationToken cancellationToken)
    {
        if (!user.IsAuthenticated) throw new UnauthenticatedException();
        var now = clock.GetUtcNow();

        // Equipo → temporada en la que es suyo (null: cualquiera, para el club).
        var mine = new Dictionary<Guid, HashSet<Guid>?>();
        if (user.ClubId is { } clubId && await clubs.GetByIdAsync(clubId, cancellationToken) is { } club)
            foreach (var team in club.Teams) mine[team.TeamId] = null;
        else if (user.CoachId is { } coachId)
            foreach (var squad in await squads.GetByCoachAsync(coachId, SquadAccess.Today(clock), cancellationToken))
            {
                if (!mine.TryGetValue(squad.TeamId, out var seasons) || seasons is null) mine[squad.TeamId] = seasons = [];
                seasons.Add(squad.SeasonId);
            }

        var licensed = new List<Guid>();
        foreach (var teamId in mine.Keys)
            if (await access.IsLicensedAsync(teamId, cancellationToken)) licensed.Add(teamId);
        if (licensed.Count == 0) return new MyReschedulesDto([], 0);

        var list = await reschedules.GetForTeamsAsync(licensed, now.AddDays(-RecentDays), cancellationToken);
        var matchMap = (await matches.GetByIdsAsync(list.Select(r => r.MatchId).Distinct(), cancellationToken)).ToDictionary(m => m.Id);
        var teamMap = (await teams.GetByIdsAsync(matchMap.Values.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct(), cancellationToken))
            .ToDictionary(t => t.Id);

        var items = new List<RescheduleSummaryDto>();
        foreach (var r in list)
        {
            if (!matchMap.TryGetValue(r.MatchId, out var match)) continue;
            var myTeam = new[] { r.RequestedByTeamId, r.RespondingTeamId }
                .Where(licensed.Contains)
                .FirstOrDefault(t => mine[t] is not { } seasons || seasons.Contains(match.SeasonId));
            if (myTeam == Guid.Empty) continue;

            var status = r.StatusFor(match, now);
            var proposal = status == RescheduleStatus.Negotiating ? r.CurrentProposal : null;
            items.Add(new RescheduleSummaryDto(
                r.Id, MatchMapper.ToDto(match, teamMap), myTeam, RescheduleView.Name(r.OtherTeam(myTeam), teamMap), status,
                proposal is not null && r.AwaitingTeamId == myTeam, proposal?.KickoffAt, r.AgreedKickoffAt, r.FederationSentAt, r.UpdatedAt));
        }

        var shown = items.OrderByDescending(i => i.AwaitingMe).ThenByDescending(i => i.UpdatedAt).Take(MaxItems).ToList();
        return new MyReschedulesDto(shown, items.Count(i => i.AwaitingMe));
    }
}

internal sealed class OpenRescheduleHandler(RescheduleWork work, IMatchRescheduleStore reschedules, IUnitOfWork unitOfWork, ITeamStore teams)
    : ICommandHandler<OpenRescheduleCommand, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(OpenRescheduleCommand command, CancellationToken cancellationToken)
    {
        var match = await work.MatchAsync(command.MatchId, cancellationToken);
        var actor = await work.Access.ActorAsync(match, null, cancellationToken);
        var now = work.Now;

        // Antes de abrir otra: las abiertas, al día con el calendario (una que acaba de caducar ya no estorba).
        var refreshed = false;
        foreach (var existing in (await reschedules.GetByMatchAsync(match.Id, cancellationToken)).Where(r => r.IsOpen))
        {
            if (existing.Refresh(match, now) is { } closed)
            {
                await work.Notices.RaiseAsync(existing, match, closed, cancellationToken);
                refreshed = true;
            }
            else
            {
                if (refreshed) await unitOfWork.SaveChangesAsync(cancellationToken);
                throw new ConflictException(ErrorCode.RescheduleAlreadyOpen);
            }
        }

        if (!MatchReschedule.CanBeRequested(match, now))
        {
            if (refreshed) await unitOfWork.SaveChangesAsync(cancellationToken);
            throw new ConflictException(ErrorCode.RescheduleMatchNotUpcoming);
        }
        var other = match.OpponentOf(actor.TeamId);
        if (!await work.Access.IsLicensedAsync(other, cancellationToken))
        {
            if (refreshed) await unitOfWork.SaveChangesAsync(cancellationToken);
            throw new ConflictException(ErrorCode.RescheduleOtherTeamUnavailable, (await teams.GetByIdAsync(other, cancellationToken))?.Name ?? "El otro equipo");
        }

        var reschedule = MatchReschedule.Open(match, actor, command.KickoffAt, command.Message, now);
        reschedules.Add(reschedule);
        return await work.CommitAsync(reschedule, match, reschedule.Entries.Single(), actor.TeamId, cancellationToken);
    }
}

internal sealed class ProposeRescheduleHandler(RescheduleWork work) : ICommandHandler<ProposeRescheduleCommand, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(ProposeRescheduleCommand command, CancellationToken cancellationToken)
    {
        var match = await work.MatchAsync(command.MatchId, cancellationToken);
        var actor = await work.Access.ActorAsync(match, null, cancellationToken);
        var reschedule = await work.RescheduleAsync(match, command.RescheduleId, cancellationToken);
        var entry = reschedule.Propose(match, actor, command.KickoffAt, command.Message, work.Now);
        return await work.CommitAsync(reschedule, match, entry, actor.TeamId, cancellationToken);
    }
}

internal sealed class AcceptRescheduleHandler(RescheduleWork work) : ICommandHandler<AcceptRescheduleCommand, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(AcceptRescheduleCommand command, CancellationToken cancellationToken)
    {
        var match = await work.MatchAsync(command.MatchId, cancellationToken);
        var actor = await work.Access.ActorAsync(match, null, cancellationToken);
        var reschedule = await work.RescheduleAsync(match, command.RescheduleId, cancellationToken);
        // Si entretanto llegó otra propuesta (o un cambio de la misma), no se acepta a ciegas: que la revise.
        if (reschedule.Status == RescheduleStatus.Negotiating && reschedule.CurrentProposal?.Id != command.ProposalId)
            throw new ConflictException(ErrorCode.RescheduleProposalChanged);

        var accepted = reschedule.Accept(actor, command.ProposalId, work.Now);
        var mail = await work.MarkSentIfPossibleAsync(reschedule, match, actor, cancellationToken);
        return await work.CommitAsync(reschedule, match, accepted, actor.TeamId, cancellationToken, mail);
    }
}

internal sealed class EndRescheduleHandler(RescheduleWork work) : ICommandHandler<EndRescheduleCommand, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(EndRescheduleCommand command, CancellationToken cancellationToken)
    {
        var match = await work.MatchAsync(command.MatchId, cancellationToken);
        var actor = await work.Access.ActorAsync(match, null, cancellationToken);
        var reschedule = await work.RescheduleAsync(match, command.RescheduleId, cancellationToken);
        var entry = reschedule.End(actor, command.Message, work.Now);
        return await work.CommitAsync(reschedule, match, entry, actor.TeamId, cancellationToken);
    }
}

internal sealed class CancelRescheduleHandler(RescheduleWork work) : ICommandHandler<CancelRescheduleCommand, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(CancelRescheduleCommand command, CancellationToken cancellationToken)
    {
        var match = await work.MatchAsync(command.MatchId, cancellationToken);
        var actor = await work.Access.ActorAsync(match, null, cancellationToken);
        var reschedule = await work.RescheduleAsync(match, command.RescheduleId, cancellationToken);
        var entry = reschedule.Cancel(actor, command.Message, work.Now);
        return await work.CommitAsync(reschedule, match, entry, actor.TeamId, cancellationToken);
    }
}

internal sealed class SayRescheduleHandler(RescheduleWork work) : ICommandHandler<SayRescheduleCommand, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(SayRescheduleCommand command, CancellationToken cancellationToken)
    {
        var match = await work.MatchAsync(command.MatchId, cancellationToken);
        var actor = await work.Access.ActorAsync(match, null, cancellationToken);
        var reschedule = await work.RescheduleAsync(match, command.RescheduleId, cancellationToken);
        var entry = reschedule.Say(actor, command.Text, work.Now);
        return await work.CommitAsync(reschedule, match, entry, actor.TeamId, cancellationToken);
    }
}

internal sealed class SendRescheduleHandler(RescheduleWork work) : ICommandHandler<SendRescheduleCommand, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(SendRescheduleCommand command, CancellationToken cancellationToken)
    {
        var match = await work.MatchAsync(command.MatchId, cancellationToken);
        var actor = await work.Access.ActorAsync(match, null, cancellationToken);
        var reschedule = await work.RescheduleAsync(match, command.RescheduleId, cancellationToken);
        if (reschedule.Status != RescheduleStatus.Agreed) throw new ConflictException(ErrorCode.RescheduleNotAgreed);
        if (reschedule.FederationSentAt is not null) throw new ConflictException(ErrorCode.RescheduleAlreadySent);

        var mail = await work.Notices.PrepareFederationMailAsync(reschedule, match, cancellationToken)
            ?? throw new ConflictException(ErrorCode.RescheduleFederationUnavailable);
        var entry = reschedule.MarkSentToFederation(actor, mail.To, work.Now);
        return await work.CommitAsync(reschedule, match, entry, actor.TeamId, cancellationToken, mail);
    }
}

internal sealed class MarkReschedulePresentedHandler(RescheduleWork work) : ICommandHandler<MarkReschedulePresentedCommand, MatchRescheduleViewDto>
{
    public async Task<MatchRescheduleViewDto> Handle(MarkReschedulePresentedCommand command, CancellationToken cancellationToken)
    {
        var match = await work.MatchAsync(command.MatchId, cancellationToken);
        var actor = await work.Access.ActorAsync(match, null, cancellationToken);
        var reschedule = await work.RescheduleAsync(match, command.RescheduleId, cancellationToken);
        var entry = reschedule.MarkPresented(actor, work.Now);
        return await work.CommitAsync(reschedule, match, entry, actor.TeamId, cancellationToken);
    }
}

// El trabajo «match-reschedules»: pone al día con el calendario las solicitudes abiertas (aplicadas cuando la liga publica la
// hora acordada; caducadas si el partido empieza, se juega o se cancela) y avisa a los dos equipos.
internal sealed class RefreshReschedulesHandler(
    IMatchRescheduleStore reschedules, IMatchStore matches, RescheduleNotices notices, IUnitOfWork unitOfWork, TimeProvider clock)
    : ICommandHandler<RefreshReschedulesCommand, ReschedulesRefreshed>
{
    public async Task<ReschedulesRefreshed> Handle(RefreshReschedulesCommand command, CancellationToken cancellationToken)
    {
        var open = await reschedules.GetOpenAsync(cancellationToken);
        if (open.Count == 0) return new ReschedulesRefreshed(0, 0, 0);

        var now = clock.GetUtcNow();
        var matchMap = (await matches.GetByIdsAsync(open.Select(r => r.MatchId).Distinct(), cancellationToken)).ToDictionary(m => m.Id);
        int applied = 0, expired = 0;
        foreach (var reschedule in open)
        {
            if (!matchMap.TryGetValue(reschedule.MatchId, out var match)) continue;
            if (reschedule.Refresh(match, now) is not { } entry) continue;
            if (entry.Kind == RescheduleEntryKind.Applied) applied++;
            else expired++;
            await notices.RaiseAsync(reschedule, match, entry, cancellationToken);
        }

        if (applied + expired > 0) await unitOfWork.SaveChangesAsync(cancellationToken);
        return new ReschedulesRefreshed(open.Count, applied, expired);
    }
}

internal sealed class ListFederationContactsHandler(ITerritoryStore territories, IFederationContactStore contacts)
    : IQueryHandler<ListFederationContactsQuery, IReadOnlyList<FederationContactDto>>
{
    public async Task<IReadOnlyList<FederationContactDto>> Handle(ListFederationContactsQuery query, CancellationToken cancellationToken) =>
        FederationContactList.Of(await territories.GetAllAsync(cancellationToken), await contacts.GetAllAsync(cancellationToken));
}

// Solo el administrador (el grupo /api/admin lo exige). Sin correo, el ámbito se queda sin él: los clubes imprimen el acuerdo.
internal sealed class SetFederationContactHandler(ITerritoryStore territories, IFederationContactStore contacts, IUnitOfWork unitOfWork, TimeProvider clock)
    : ICommandHandler<SetFederationContactCommand, IReadOnlyList<FederationContactDto>>
{
    public async Task<IReadOnlyList<FederationContactDto>> Handle(SetFederationContactCommand command, CancellationToken cancellationToken)
    {
        var all = await territories.GetAllAsync(cancellationToken);
        if (all.All(t => t.Id != command.TerritoryId)) throw new NotFoundException(ErrorCode.FederationContactTerritoryNotFound);

        var existing = await contacts.GetByTerritoryAsync(command.TerritoryId, cancellationToken);
        if (string.IsNullOrWhiteSpace(command.Email))
        {
            if (existing is not null) contacts.Remove(existing);
        }
        else if (existing is null) contacts.Add(FederationContact.Create(command.TerritoryId, command.Email, command.Name, clock.GetUtcNow()));
        else existing.Update(command.Email, command.Name, clock.GetUtcNow());

        await unitOfWork.SaveChangesAsync(cancellationToken);
        return FederationContactList.Of(all, await contacts.GetAllAsync(cancellationToken));
    }
}

internal static class FederationContactList
{
    public static IReadOnlyList<FederationContactDto> Of(IReadOnlyList<Territory> territories, IReadOnlyList<FederationContact> contacts)
    {
        var byTerritory = contacts.ToDictionary(c => c.TerritoryId);
        return territories
            .OrderBy(t => t.Kind == TerritoryKind.National ? 0 : 1).ThenBy(t => t.Name)
            .Select(t =>
            {
                var contact = byTerritory.GetValueOrDefault(t.Id);
                return new FederationContactDto(t.Id, t.Name, contact?.Email, contact?.Name, contact?.UpdatedAt);
            })
            .ToList();
    }
}
