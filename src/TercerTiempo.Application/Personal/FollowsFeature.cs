using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Matches;
using TercerTiempo.Application.Teams;
using TercerTiempo.Application.Teams.Roster;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Follows;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.OfficialSheets;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Standings;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Personal;

// El seguimiento («ojeo») de equipos y jugadores de las cuentas de jugador y de entrenador: lo público de cada uno
// (próximo partido, último resultado, clasificación y números de las actas oficiales) y una nota que solo ve quien
// sigue. Lo que enseña es lo mismo que la ficha pública del equipo: nada interno de ningún club.

public sealed record FollowDto(
    Guid Id,
    FollowKind Kind,
    [property: Description("Nota privada: solo la ve quien sigue.")]
    string? Note,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    [property: Description("El equipo seguido (o el del jugador seguido) en la temporada que se está viendo.")]
    FollowedTeamDto Team,
    [property: Description("Solo al seguir a un jugador: su ficha con los números de su temporada según las actas oficiales; null si su club lo ha retirado de la plantilla publicada (Withdrawn).")]
    FollowedPlayerDto? Player = null,
    [property: Description("Se seguía a un jugador que su club ha retirado de la plantilla publicada: ya no se enseña nada de él.")]
    bool Withdrawn = false);

public sealed record FollowedTeamDto(
    Guid Id,
    string Name,
    string ShortName,
    string? CrestUrl,
    [property: Description("Liga de la temporada que se está viendo; null si el equipo no juega ninguna en ella.")]
    string? CompetitionName,
    string? SeasonLabel,
    [property: Description("Puesto en la clasificación oficial; null si aún no la hay.")]
    int? Position,
    int? Played,
    int? Points,
    [property: Description("El que se está jugando o, si no, el próximo programado; null si no queda ninguno.")]
    FollowedMatchDto? NextMatch,
    [property: Description("El último con resultado; null si aún no ha jugado ninguno.")]
    FollowedMatchDto? LastMatch);

public sealed record FollowedMatchDto(
    Guid MatchId,
    int Matchday,
    DateTimeOffset KickoffAt,
    MatchStatus Status,
    [property: Description("El equipo seguido juega en casa.")]
    bool Home,
    TeamRefDto Opponent,
    int? GoalsFor,
    int? GoalsAgainst,
    [property: Description("Resultado para el equipo seguido: W, D o L; null sin resultado.")]
    string? Outcome);

public sealed record FollowedPlayerDto(
    Guid RosterEntryId,
    string FullName,
    Position? Position,
    [property: Description("Temporada de la ficha seguida, que es la de sus números.")]
    string? SeasonLabel,
    [property: Description("Totales de esa temporada según las actas oficiales; null si aún no aparece en ninguna.")]
    RosterEntryStatsDto? Stats,
    [property: Description("Dorsales que ha llevado según las actas oficiales, del más usado al menos. La ficha no tiene dorsal fijo.")]
    IReadOnlyList<ShirtNumberUsageDto> ShirtNumbers);

public sealed record FollowRefDto(Guid Id, FollowKind Kind, Guid TeamId, Guid? RosterEntryId);

public sealed record FollowTargetsDto(
    [property: Description("La cuenta puede seguir: es de jugador o de entrenador y tiene licencia (la de su club o la individual).")]
    bool CanFollow,
    [property: Description("Cuántos equipos y jugadores se pueden seguir a la vez.")]
    int Max,
    IReadOnlyList<FollowRefDto> Follows);

public sealed record ListFollowsQuery : IQuery<IReadOnlyList<FollowDto>>;

public sealed record GetFollowTargetsQuery : IQuery<FollowTargetsDto>;

public sealed record FollowCommand(FollowKind Kind, Guid? TeamId, Guid? RosterEntryId, string? Note) : ICommand<FollowDto>;

public sealed record UpdateFollowNoteCommand(Guid FollowId, string? Note) : ICommand<FollowDto>;

public sealed record UnfollowCommand(Guid FollowId) : ICommand<bool>;

internal sealed class FollowValidator : AbstractValidator<FollowCommand>
{
    public FollowValidator()
    {
        RuleFor(x => x.Kind).IsInEnum();
        RuleFor(x => x.TeamId).NotEmpty().When(x => x.Kind == FollowKind.Team);
        RuleFor(x => x.RosterEntryId).NotEmpty().When(x => x.Kind == FollowKind.Player);
        RuleFor(x => x.Note).MaximumLength(Follow.MaxNoteLength).WithCatalogMessage(ErrorCode.FollowNoteTooLong, Follow.MaxNoteLength);
    }
}

internal sealed class UpdateFollowNoteValidator : AbstractValidator<UpdateFollowNoteCommand>
{
    public UpdateFollowNoteValidator()
    {
        RuleFor(x => x.FollowId).NotEmpty();
        RuleFor(x => x.Note).MaximumLength(Follow.MaxNoteLength).WithCatalogMessage(ErrorCode.FollowNoteTooLong, Follow.MaxNoteLength);
    }
}

internal static class Follows
{
    public static async Task<Follow> MineAsync(IFollowStore follows, FollowOwner owner, Guid followId, CancellationToken cancellationToken)
    {
        var follow = await follows.GetByIdAsync(followId, cancellationToken);
        return follow is not null && follow.IsOwnedBy(owner)
            ? follow
            : throw new NotFoundException(ErrorCode.FollowNotFound, followId);
    }
}

// Las tarjetas del seguimiento. Lo de cada equipo y temporada es público e igual para todas las cuentas, así que se
// guarda como la ficha del equipo (PublicDataCache) hasta que cambian sus partidos, su clasificación o sus actas; el
// próximo partido se elige al leer, con la hora de ese momento.
internal sealed class FollowCards(
    ITeamStore teams,
    ICompetitionStore competitions,
    IStandingStore standings,
    IMatchStore matches,
    IOfficialSheetStore sheets,
    Seasons.ISeasonContext seasons,
    PublicDataCache cache,
    TimeProvider clock)
{
    // Solo valores: lo guardado en la caché no puede ser una entidad de la base.
    private sealed record TeamSeason(string CompetitionName, string SeasonLabel, StandingRow? Standing, IReadOnlyList<SeasonMatch> Matches);

    private sealed record StandingRow(int Position, int Played, int Points);

    private sealed record SeasonMatch(Guid Id, int Matchday, DateTimeOffset KickoffAt, MatchStatus Status, bool Home, TeamRefDto Opponent, int? GoalsFor, int? GoalsAgainst);

    public async Task<IReadOnlyList<FollowDto>> BuildAsync(IReadOnlyList<Follow> follows, CancellationToken cancellationToken)
    {
        if (follows.Count == 0) return [];

        var year = await seasons.SelectedAsync(cancellationToken);
        var now = clock.GetUtcNow();

        var teamCards = new Dictionary<Guid, FollowedTeamDto>();
        foreach (var team in await teams.GetByIdsAsync(follows.Select(f => f.TeamId).Distinct(), cancellationToken))
            teamCards[team.Id] = await TeamAsync(team, year, now, cancellationToken);

        // Una ficha oculta es la de un jugador que su club ha retirado de la plantilla publicada: no se enseña.
        var entryIds = follows.Where(f => f.RosterEntryId is not null).Select(f => f.RosterEntryId!.Value).Distinct().ToList();
        var entries = (await teams.GetRosterEntriesAsync(entryIds, cancellationToken)).Where(e => !e.Hidden).ToList();
        var players = new Dictionary<Guid, FollowedPlayerDto>();
        foreach (var group in entries.GroupBy(e => (e.TeamId, e.SeasonId)))
        {
            var people = await PeopleAsync(group.Key.TeamId, group.Key.SeasonId, cancellationToken);
            var competition = await competitions.GetBySeasonAsync(group.Key.SeasonId, cancellationToken);
            var label = competition?.Seasons.FirstOrDefault(s => s.Id == group.Key.SeasonId)?.Label;
            foreach (var entry in group)
                if (people.TryGetValue(entry.Id, out var person))
                    players[entry.Id] = person with { RosterEntryId = entry.Id, SeasonLabel = label };
        }

        return follows
            .Where(f => teamCards.ContainsKey(f.TeamId))
            .Select(f =>
            {
                var player = f.Kind == FollowKind.Player && f.RosterEntryId is { } id ? players.GetValueOrDefault(id) : null;
                return new FollowDto(
                    f.Id, f.Kind, f.Note, f.CreatedAt, f.UpdatedAt, teamCards[f.TeamId], player,
                    Withdrawn: f.Kind == FollowKind.Player && player is null);
            })
            .ToList();
    }

    private async Task<FollowedTeamDto> TeamAsync(Team team, SeasonYear? year, DateTimeOffset now, CancellationToken cancellationToken)
    {
        var competition = await competitions.GetByTeamAsync(team.Id, year?.Id, cancellationToken);
        var season = competition is null ? null : Resolvers.SeasonFor(competition, year);
        if (competition is null || season is null)
            return new FollowedTeamDto(team.Id, team.Name, team.ShortName, team.CrestLink(), null, null, null, null, null, null, null);

        var data = await cache.GetAsync(
            $"follow-team:{team.Id:N}:{season.Id:N}",
            [PublicTags.Structure, PublicTags.Standings(season.Id), PublicTags.Matches(season.Id)],
            ct => TeamSeasonAsync(team.Id, competition, season, ct),
            cancellationToken);

        // En juego manda sobre el próximo; uno con la hora ya pasada y sin resultado no es ni el próximo ni el último.
        var next = data.Matches.Where(m => m.Status == MatchStatus.InProgress).MinBy(m => m.KickoffAt)
            ?? data.Matches.Where(m => m.Status == MatchStatus.Scheduled && m.KickoffAt > now).MinBy(m => m.KickoffAt);
        var last = data.Matches.Where(m => m.Status == MatchStatus.Played && m.GoalsFor is not null).MaxBy(m => m.KickoffAt);

        return new FollowedTeamDto(
            team.Id, team.Name, team.ShortName, team.CrestLink(), data.CompetitionName, data.SeasonLabel,
            data.Standing?.Position, data.Standing?.Played, data.Standing?.Points,
            next is null ? null : ToDto(next),
            last is null ? null : ToDto(last));
    }

    private async Task<TeamSeason> TeamSeasonAsync(Guid teamId, Competition competition, Season season, CancellationToken cancellationToken)
    {
        var standing = await standings.GetByTeamAsync(season.Id, teamId, cancellationToken);
        var list = await matches.GetTeamMatchesAsync(season.Id, teamId, cancellationToken);
        var opponents = (await teams.GetByIdsAsync(list.Select(m => m.IsHome(teamId) ? m.AwayTeamId : m.HomeTeamId).Distinct(), cancellationToken))
            .ToDictionary(t => t.Id);

        var rows = list.Select(m =>
        {
            var home = m.IsHome(teamId);
            var score = m.Score;
            return new SeasonMatch(
                m.Id, m.Matchday, m.KickoffAt, m.Status, home,
                MatchMapper.Ref(home ? m.AwayTeamId : m.HomeTeamId, opponents),
                score is null ? null : home ? score.Home : score.Away,
                score is null ? null : home ? score.Away : score.Home);
        }).ToList();

        return new TeamSeason(
            competition.Name, season.Label,
            standing is null ? null : new StandingRow(standing.Position, standing.Played, standing.Points),
            rows);
    }

    private static FollowedMatchDto ToDto(SeasonMatch match) => new(
        match.Id, match.Matchday, match.KickoffAt, match.Status, match.Home, match.Opponent, match.GoalsFor, match.GoalsAgainst,
        match is { GoalsFor: { } scored, GoalsAgainst: { } conceded }
            ? scored > conceded ? "W" : scored == conceded ? "D" : "L"
            : null);

    // Cada ficha de la plantilla publicada con los números de su persona (la web publica a algunos jugadores dos veces):
    // seguir cualquiera de sus fichas enseña lo mismo que su fila en la ficha del equipo.
    private Task<IReadOnlyDictionary<Guid, FollowedPlayerDto>> PeopleAsync(Guid teamId, Guid seasonId, CancellationToken cancellationToken) =>
        cache.GetAsync<IReadOnlyDictionary<Guid, FollowedPlayerDto>>(
            $"follow-roster:{teamId:N}:{seasonId:N}",
            [PublicTags.Structure, PublicTags.Matches(seasonId), PublicTags.Rosters, PublicTags.Sheets],
            async ct =>
            {
                var roster = await teams.GetRosterAsync(teamId, seasonId, ct);
                var people = await RosterSummary.PeopleAsync(teamId, seasonId, roster, matches, sheets, ct);
                return people
                    .SelectMany(p => p.Person.Entries.Select(e => new FollowedPlayerDto(
                        e.Id, p.Person.Main.FullName, p.Person.Position, null,
                        RosterSummary.Stats(p.Appearances), RosterSummary.ShirtNumbers(p.Appearances))))
                    .ToDictionary(p => p.RosterEntryId);
            },
            cancellationToken);
}

internal sealed class ListFollowsHandler(ICurrentUser currentUser, ILicenseGate gate, IFollowStore follows, FollowCards cards)
    : IQueryHandler<ListFollowsQuery, IReadOnlyList<FollowDto>>
{
    public async Task<IReadOnlyList<FollowDto>> Handle(ListFollowsQuery query, CancellationToken cancellationToken)
    {
        var owner = await PersonalAccess.FollowerAsync(currentUser, gate, cancellationToken);
        return await cards.BuildAsync(await follows.GetByOwnerAsync(owner, cancellationToken), cancellationToken);
    }
}

// Para los botones «Seguir» de las fichas de equipos y jugadores: qué sigue ya la cuenta y si puede seguir. Cualquier
// cuenta con sesión puede preguntarlo; a la que no puede seguir se le contesta que no, sin error.
internal sealed class GetFollowTargetsHandler(ICurrentUser currentUser, ILicenseGate gate, IFollowStore follows)
    : IQueryHandler<GetFollowTargetsQuery, FollowTargetsDto>
{
    public async Task<FollowTargetsDto> Handle(GetFollowTargetsQuery query, CancellationToken cancellationToken)
    {
        if (!currentUser.IsAuthenticated) throw new UnauthenticatedException();
        if (PersonalAccess.OwnerOf(currentUser) is not { } owner || !await gate.HasAccountLicenseAsync(currentUser, cancellationToken))
            return new FollowTargetsDto(false, Follow.MaxPerAccount, []);

        var list = await follows.GetByOwnerAsync(owner, cancellationToken);
        return new FollowTargetsDto(true, Follow.MaxPerAccount, list.Select(f => new FollowRefDto(f.Id, f.Kind, f.TeamId, f.RosterEntryId)).ToList());
    }
}

internal sealed class FollowHandler(
    ICurrentUser currentUser,
    ILicenseGate gate,
    IFollowStore follows,
    ITeamStore teams,
    FollowCards cards,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<FollowCommand, FollowDto>
{
    public async Task<FollowDto> Handle(FollowCommand command, CancellationToken cancellationToken)
    {
        var owner = await PersonalAccess.FollowerAsync(currentUser, gate, cancellationToken);
        var mine = await follows.GetByOwnerAsync(owner, cancellationToken);
        var now = clock.GetUtcNow();

        Follow follow;
        if (command.Kind == FollowKind.Team)
        {
            var teamId = command.TeamId!.Value;
            if (await teams.GetByIdAsync(teamId, cancellationToken) is null)
                throw new NotFoundException(ErrorCode.TeamNotFound, teamId);
            // Si ya lo seguía, se queda como estaba (con su nota).
            if (mine.FirstOrDefault(f => f.Targets(FollowKind.Team, teamId, null)) is { } existing)
                return (await cards.BuildAsync([existing], cancellationToken))[0];
            EnsureRoom(mine);
            follow = Follow.Team(owner, teamId, command.Note, now);
        }
        else
        {
            var entryId = command.RosterEntryId!.Value;
            // Una ficha que su club ha retirado de la plantilla publicada es como si no existiera.
            var entry = await teams.GetRosterEntryAsync(entryId, cancellationToken);
            if (entry is null || entry.Hidden)
                throw new NotFoundException(ErrorCode.RosterEntryNotFound, entryId);
            if (mine.FirstOrDefault(f => f.Targets(FollowKind.Player, entry.TeamId, entry.Id)) is { } existing)
                return (await cards.BuildAsync([existing], cancellationToken))[0];
            EnsureRoom(mine);
            follow = Follow.Player(owner, entry, command.Note, now);
        }

        follows.Add(follow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await cards.BuildAsync([follow], cancellationToken))[0];
    }

    private static void EnsureRoom(IReadOnlyList<Follow> mine)
    {
        if (mine.Count >= Follow.MaxPerAccount)
            throw new ConflictException(ErrorCode.FollowLimit, Follow.MaxPerAccount);
    }
}

internal sealed class UpdateFollowNoteHandler(
    ICurrentUser currentUser,
    ILicenseGate gate,
    IFollowStore follows,
    FollowCards cards,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<UpdateFollowNoteCommand, FollowDto>
{
    public async Task<FollowDto> Handle(UpdateFollowNoteCommand command, CancellationToken cancellationToken)
    {
        var owner = await PersonalAccess.FollowerAsync(currentUser, gate, cancellationToken);
        var follow = await Follows.MineAsync(follows, owner, command.FollowId, cancellationToken);
        follow.SetNote(command.Note, clock.GetUtcNow());
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return (await cards.BuildAsync([follow], cancellationToken))[0];
    }
}

internal sealed class UnfollowHandler(ICurrentUser currentUser, ILicenseGate gate, IFollowStore follows, IUnitOfWork unitOfWork)
    : ICommandHandler<UnfollowCommand, bool>
{
    public async Task<bool> Handle(UnfollowCommand command, CancellationToken cancellationToken)
    {
        var owner = await PersonalAccess.FollowerAsync(currentUser, gate, cancellationToken);
        var follow = await Follows.MineAsync(follows, owner, command.FollowId, cancellationToken);
        follows.Remove(follow);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}
