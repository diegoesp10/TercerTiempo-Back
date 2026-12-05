using System.ComponentModel;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Common;
using Atilen.Application.Matches;
using Atilen.Application.Squads;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Competitions;
using Atilen.Domain.Matches;
using Atilen.Domain.Passes;
using Atilen.Domain.Performances;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;
using Atilen.Domain.Videos;

namespace Atilen.Application.Passes;

public sealed record GivenPassDto(
    [property: Description("El pase como en la pestaña «Pases» del acta interna; CanRevoke solo si nadie lo ha canjeado y quien pregunta sigue pudiendo dar pases de esa plantilla (su primer entrenador vigente o el club).")]
    MatchPassDto Pass,
    Guid SquadId,
    Guid TeamId,
    string TeamName,
    MatchDto Match,
    [property: Description("Técnico que lo generó; null si lo dio el club (también los de sus solicitudes aprobadas).")]
    string? GivenByCoach);

public sealed record GivenPassesDto(
    [property: Description("La cuenta puede dar pases ahora: es un club con equipos o el primer entrenador vigente de alguna plantilla.")]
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
// de las solicitudes que aprobó y los de su cuerpo técnico), cada uno con quién lo dio. Revocar sigue siendo de quien puede
// dar pases de la plantilla, como en el acta interna (su primer entrenador vigente o el club): el técnico que ya no está en
// ella, o que ya no es su primer entrenador, sigue viendo sus pases, pero no los revoca.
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
            manages = p => squadMap.GetValueOrDefault(p.SquadId)?.CanGrantAccess(coachId, today) == true;
            canGive = (await squads.GetByCoachAsync(coachId, today, cancellationToken)).Any(s => s.CanGrantAccess(coachId, today));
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
// (el club, las de sus equipos de cualquier temporada; el técnico, aquellas de las que hoy es el primer entrenador). Son
// las mismas que deja el generador (Resolvers.SquadForGrantingAccessAsync y PassContext.PlayedMatchOfSquadAsync), que lo
// vuelve a comprobar todo al generar.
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
            managed = (await squads.GetByCoachAsync(coachId, today, cancellationToken)).Where(s => s.CanGrantAccess(coachId, today)).ToList();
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
