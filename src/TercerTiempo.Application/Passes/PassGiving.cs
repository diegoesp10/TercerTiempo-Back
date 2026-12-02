using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Matches;
using TercerTiempo.Application.Squads;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Performances;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Videos;

namespace TercerTiempo.Application.Passes;

public sealed record GivenPassDto(
    [property: Description("El pase como en la pestaña «Pases» del acta interna; CanRevoke solo si nadie lo ha canjeado y quien pregunta sigue llevando esa plantilla.")]
    MatchPassDto Pass,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    MatchDto Match,
    [property: Description("Técnico que lo generó; null si lo dio el club (también los de sus solicitudes aprobadas).")]
    string? GivenByCoach);

public sealed record GivenPassesDto(
    [property: Description("La cuenta puede dar pases ahora: es un club con equipos o está en el cuerpo técnico vigente de alguna plantilla.")]
    bool CanGive,
    IReadOnlyList<GivenPassDto> Passes);

public sealed record GiveableMatchDto(
    MatchDto Match,
    [property: Description("Hay acta interna registrada: el pase puede incluirla.")]
    bool HasSheet,
    [property: Description("Hay vídeo subido: el pase puede incluirlo.")]
    bool HasVideo);

public sealed record GiveableSquadDto(
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    string CompetitionName,
    string SeasonLabel,
    [property: Description("Partidos ya jugados de la plantilla en su temporada, del más reciente al más antiguo.")]
    IReadOnlyList<GiveableMatchDto> Matches);

public sealed record ListGivenPassesQuery : IQuery<GivenPassesDto>;

public sealed record ListGiveableMatchesQuery : IQuery<IReadOnlyList<GiveableSquadDto>>;

// Los partidos de los que se pueden dar pases: los ya jugados de cada plantilla en su temporada, con si tienen acta interna
// y vídeo (un pase abre al menos una de las dos). Los usan los precios del club y el «Generar» de «Mis pases».
internal static class GiveableMatches
{
    public static async Task<IReadOnlyList<(Squad Squad, Match Match, bool HasSheet, bool HasVideo)>> ListAsync(
        IReadOnlyList<Squad> squads, IMatchStore matches, IPerformanceStore performances, IMatchVideoStore videos, DateTimeOffset now,
        CancellationToken cancellationToken)
    {
        if (squads.Count == 0) return [];

        var videoKeys = (await videos.GetBySquadsAsync(squads.Select(s => s.Id), cancellationToken))
            .Select(v => (v.SquadId, v.MatchId))
            .ToHashSet();

        var rows = new List<(Squad Squad, Match Match, bool HasSheet, bool HasVideo)>();
        foreach (var squad in squads)
        {
            var withSheet = (await performances.GetBySquadAsync(squad.Id, cancellationToken)).Select(p => p.MatchId).ToHashSet();
            foreach (var match in await matches.GetTeamMatchesAsync(squad.SeasonId, squad.TeamId, cancellationToken))
                if (match.IsOver(now))
                    rows.Add((squad, match, withSheet.Contains(match.Id), videoKeys.Contains((squad.Id, match.Id))));
        }

        return rows;
    }
}

// Los pases que ha dado quien pregunta. El técnico ve los que generó él; el club, todos los de sus equipos (los suyos, los
// de las solicitudes que aprobó y los de su cuerpo técnico), cada uno con quién lo dio. Revocar sigue siendo de quien lleva
// la plantilla, como en el acta interna: el técnico que ya no está en ella sigue viendo sus pases, pero no los revoca.
internal sealed class ListGivenPassesHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ICoachStore coaches,
    ISquadStore squads,
    IMatchPassStore passes,
    IMatchStore matches,
    ITeamStore teams,
    TimeProvider clock) : IQueryHandler<ListGivenPassesQuery, GivenPassesDto>
{
    public const int Shown = 500;

    public async Task<GivenPassesDto> Handle(ListGivenPassesQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is null) throw new UnauthenticatedException();
        var today = SquadAccess.Today(clock);

        IReadOnlyList<MatchPass> given;
        Func<MatchPass, bool> manages;
        bool canGive;
        if (currentUser.ClubId is not null)
        {
            var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
            given = await passes.GetByClubAsync(club.Id, cancellationToken);
            manages = p => club.Manages(p.TeamId);
            canGive = club.Teams.Count > 0;
        }
        else if (currentUser.CoachId is { } coachId)
        {
            given = await passes.GetCreatedByCoachAsync(coachId, cancellationToken);
            var squadMap = (await squads.GetByIdsAsync(given.Select(p => p.SquadId), cancellationToken)).ToDictionary(s => s.Id);
            manages = p => squadMap.GetValueOrDefault(p.SquadId)?.IsStaff(coachId, today) == true;
            canGive = (await squads.GetRefsByCoachAsync(coachId, today, cancellationToken)).Count > 0;
        }
        else
        {
            return new GivenPassesDto(false, []);
        }

        var recent = given.OrderByDescending(p => p.CreatedAt).Take(Shown).ToList();
        var matchMap = (await matches.GetByIdsAsync(recent.Select(p => p.MatchId), cancellationToken)).ToDictionary(m => m.Id);
        var teamMap = await PassContext.TeamsOfAsync(matchMap.Values, teams, cancellationToken);
        var coachNames = (await coaches.GetByIdsAsync(recent.Where(p => p.CreatedByCoachId != null).Select(p => p.CreatedByCoachId!.Value), cancellationToken))
            .ToDictionary(c => c.Id, c => c.DisplayName);

        var now = clock.GetUtcNow();
        var list = recent
            .Where(p => matchMap.ContainsKey(p.MatchId))
            .Select(p =>
            {
                var dto = PassContext.ToDto(p, now);
                return new GivenPassDto(
                    dto with { CanRevoke = dto.CanRevoke && manages(p) },
                    p.SquadId, p.TeamId, teamMap.GetValueOrDefault(p.TeamId)?.Name ?? "Equipo", MatchMapper.ToDto(matchMap[p.MatchId], teamMap),
                    p.CreatedByCoachId is { } id ? coachNames.GetValueOrDefault(id) ?? "Técnico" : null);
            })
            .ToList();

        return new GivenPassesDto(canGive, list);
    }
}

// De qué partidos puede dar pases quien pregunta, para elegirlo en «Mis pases»: los ya jugados de las plantillas que lleva
// (el club, las de sus equipos de cualquier temporada; el técnico, aquellas en cuyo cuerpo técnico está hoy). Son las
// mismas que deja el generador (Resolvers.SquadForManagerAsync y PassContext.PlayedMatchOfSquadAsync), que lo vuelve a
// comprobar todo al generar.
internal sealed class ListGiveableMatchesHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ISquadStore squads,
    IMatchStore matches,
    ITeamStore teams,
    ICompetitionStore competitions,
    IPerformanceStore performances,
    IMatchVideoStore videos,
    TimeProvider clock) : IQueryHandler<ListGiveableMatchesQuery, IReadOnlyList<GiveableSquadDto>>
{
    public async Task<IReadOnlyList<GiveableSquadDto>> Handle(ListGiveableMatchesQuery query, CancellationToken cancellationToken)
    {
        if (currentUser.UserId is null) throw new UnauthenticatedException();
        var today = SquadAccess.Today(clock);

        IReadOnlyList<Squad> managed;
        if (currentUser.ClubId is not null)
        {
            var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
            managed = club.Teams.Count == 0 ? [] : await squads.GetByTeamIdsAsync(club.Teams.Select(t => t.TeamId), cancellationToken);
        }
        else if (currentUser.CoachId is { } coachId)
        {
            managed = (await squads.GetByCoachAsync(coachId, today, cancellationToken)).Where(s => s.IsStaff(coachId, today)).ToList();
        }
        else
        {
            return [];
        }

        if (managed.Count == 0) return [];

        var rows = await GiveableMatches.ListAsync(managed, matches, performances, videos, clock.GetUtcNow(), cancellationToken);
        var teamMap = await PassContext.TeamsOfAsync(rows.Select(r => r.Match), teams, cancellationToken);
        var summaries = await SquadMapper.ToSummariesAsync(managed, currentUser.CoachId, clock, teams, competitions, cancellationToken);
        var names = StringComparer.Create(System.Globalization.CultureInfo.GetCultureInfo("es-ES"), true);

        return summaries
            .OrderByDescending(s => s.SeasonLabel, StringComparer.Ordinal)
            .ThenBy(s => s.TeamName, names)
            .Select(s => new GiveableSquadDto(
                s.Id, s.TeamId, s.TeamName, s.CompetitionName, s.SeasonLabel,
                rows.Where(r => r.Squad.Id == s.Id)
                    .OrderByDescending(r => r.Match.KickoffAt)
                    .Select(r => new GiveableMatchDto(MatchMapper.ToDto(r.Match, teamMap), r.HasSheet, r.HasVideo))
                    .ToList()))
            .ToList();
    }
}
