using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Coaches.Photos;
using Atilen.Application.Common;
using Atilen.Application.Squads.Injuries;
using Atilen.Application.Teams;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Competitions;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Teams;

namespace Atilen.Application.Squads;

internal static class SquadMapper
{
    public static SquadSummaryDto ToSummary(Squad squad, Team team, Competition competition, Season season, Guid? coachId, DateOnly today) =>
        new(squad.Id,
            team.Id, team.Name, team.ShortName, team.CrestLink(),
            competition.Id, competition.Name, competition.Level,
            season.Id, season.Label,
            squad.Visibility,
            squad.ActivePlayers.Count(),
            squad.StaffOn(today).Count(),
            coachId is { } c ? squad.StaffMemberOf(c, today)?.Role : null);

    public static async Task<SquadSummaryDto> ToSummaryAsync(
        Squad squad, Guid? coachId, TimeProvider clock, ITeamStore teams, ICompetitionStore competitions, CancellationToken cancellationToken)
    {
        var team = await teams.GetByIdAsync(squad.TeamId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.TeamNotFound, squad.TeamId);

        var (competition, season) = await Resolvers.SeasonOfSquadAsync(competitions, squad, cancellationToken);

        return ToSummary(squad, team, competition, season, coachId, SquadAccess.Today(clock));
    }

    // Como ToSummaryAsync para varias plantillas: equipos y ligas en dos consultas en lugar de dos por plantilla.
    public static async Task<IReadOnlyList<SquadSummaryDto>> ToSummariesAsync(
        IReadOnlyList<Squad> squads, Guid? coachId, TimeProvider clock, ITeamStore teams, ICompetitionStore competitions, CancellationToken cancellationToken)
    {
        if (squads.Count == 0) return [];
        var teamMap = (await teams.GetByIdsAsync(squads.Select(s => s.TeamId), cancellationToken)).ToDictionary(t => t.Id);
        var bySeason = (await competitions.GetBySeasonIdsAsync(squads.Select(s => s.SeasonId), cancellationToken))
            .SelectMany(c => c.Seasons.Select(season => (Competition: c, Season: season)))
            .ToDictionary(x => x.Season.Id);
        var today = SquadAccess.Today(clock);

        return squads
            .Select(squad =>
            {
                var team = teamMap.GetValueOrDefault(squad.TeamId) ?? throw new NotFoundException(ErrorCode.TeamNotFound, squad.TeamId);
                if (!bySeason.TryGetValue(squad.SeasonId, out var found))
                    throw new NotFoundException(ErrorCode.CompetitionNotFound, squad.SeasonId);
                return ToSummary(squad, team, found.Competition, found.Season, coachId, today);
            })
            .ToList();
    }

    public static SquadPlayerDto ToPlayerDto(SquadPlayer player, IReadOnlyDictionary<Guid, Player>? linkedPlayers, IReadOnlyDictionary<Guid, InjuryDto>? injuries = null) =>
        new(player.Id, player.FullName, player.Position, player.ShirtNumber,
            player.RosterEntryId is not null,
            player.IsLinked,
            player.PlayerId is { } id && linkedPlayers is not null && linkedPlayers.TryGetValue(id, out var linked) ? linked.DisplayName : null,
            player.Status,
            injuries?.GetValueOrDefault(player.Id),
            LeftOn: player.LeftOn);

    public static async Task<IReadOnlyDictionary<Guid, string>> PhotoLinksAsync(Squad squad, ITeamStore teams, CancellationToken cancellationToken) =>
        (await teams.GetRosterAsync(squad.TeamId, squad.SeasonId, cancellationToken))
            .Where(e => e.PhotoKey is not null)
            .ToDictionary(e => e.Id, e => e.PhotoLink()!);

    // La foto que sube el propio jugador manda sobre la que el club puso en la ficha.
    public static SquadPlayerDto WithPhoto(SquadPlayerDto dto, SquadPlayer player, IReadOnlyDictionary<Guid, string> photos, IReadOnlyDictionary<Guid, Player>? linkedPlayers = null)
    {
        if (player.PlayerId is { } playerId && linkedPlayers is not null && linkedPlayers.TryGetValue(playerId, out var account) && account.PhotoKey is not null)
            return dto with { PhotoUrl = Players.Photos.PlayerPhotos.PhotoLink(account) };
        return player.RosterEntryId is { } rosterId && photos.TryGetValue(rosterId, out var url) ? dto with { PhotoUrl = url } : dto;
    }

    public static IEnumerable<SquadPlayer> Ordered(IEnumerable<SquadPlayer> players) =>
        players.OrderBy(p => p.FullName, StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("es-ES"), true));

    public static async Task<SquadDetailDto> ToDetailAsync(
        Squad squad,
        ICurrentUser currentUser,
        TimeProvider clock,
        ICoachStore coaches,
        IPlayerStore players,
        ITeamStore teams,
        ICompetitionStore competitions,
        IInjuryStore injuries,
        IClubStore clubs,
        CancellationToken cancellationToken)
    {
        var today = SquadAccess.Today(clock);
        var summary = await ToSummaryAsync(squad, currentUser.CoachId, clock, teams, competitions, cancellationToken);
        // Llevar la plantilla es del cuerpo técnico; el club la consulta entera (canSupervise) sin poder cambiarla.
        var canManage = SquadAccess.IsStaff(squad, currentUser, clock);
        var canSupervise = await SquadAccess.IsManagerAsync(squad, currentUser, clock, clubs, cancellationToken);
        var canInvitePlayers = canManage;
        // Abrirla hacia fuera (visibilidad y pases): el primer entrenador vigente o el club, no el resto del cuerpo técnico.
        var canGrantAccess = await SquadAccess.CanGrantAccessAsync(squad, currentUser, clock, clubs, cancellationToken);

        var activeStaff = squad.StaffOn(today).ToList();
        var coachMap = (await coaches.GetByIdsAsync(activeStaff.Select(s => s.CoachId), cancellationToken))
            .ToDictionary(c => c.Id);

        var linkedIds = squad.Players.Where(p => p.PlayerId is not null).Select(p => p.PlayerId!.Value);
        var linkedMap = (await players.GetByIdsAsync(linkedIds, cancellationToken)).ToDictionary(p => p.Id);

        var staff = activeStaff
            .Select(s => new SquadStaffDto(
                s.CoachId, coachMap.GetValueOrDefault(s.CoachId)?.DisplayName ?? "Técnico", s.Role, s.JoinedAt, s.ValidUntil,
                coachMap.GetValueOrDefault(s.CoachId)?.PhotoLink()))
            .OrderBy(s => s.Role)
            .ThenBy(s => s.JoinedAt)
            .ToList();

        IReadOnlyDictionary<Guid, InjuryDto>? activeInjuries = null;
        if (await SquadAccess.IsInsiderAsync(squad, currentUser, clock, clubs, cancellationToken))
        {
            var visible = await InjuryAccess.VisibleSquadPlayersAsync(squad, currentUser, clock, clubs, cancellationToken);
            activeInjuries = InjuryMapper.ActiveByPlayer(await injuries.GetBySquadAsync(squad.Id, cancellationToken), squad, today)
                .Where(pair => visible(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value);
        }

        var photos = await PhotoLinksAsync(squad, teams, cancellationToken);
        var squadPlayers = Ordered(squad.ActivePlayers)
            .Select(p => WithPhoto(ToPlayerDto(p, linkedMap, activeInjuries) with { InviteCode = canInvitePlayers ? p.InviteCode : null }, p, photos, linkedMap))
            .ToList();
        var leftPlayers = squad.Players.Where(p => !p.IsActive)
            .OrderByDescending(p => p.LeftAt)
            .Select(p => WithPhoto(ToPlayerDto(p, linkedMap), p, photos, linkedMap))
            .ToList();

        return new SquadDetailDto(summary, canInvitePlayers, canManage, staff, squadPlayers, leftPlayers, squad.CallUpSize, canSupervise, canGrantAccess);
    }
}
