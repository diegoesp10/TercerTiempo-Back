using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Atilen.Application.Common;
using Atilen.Application.Search;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Competitions;
using Atilen.Domain.Matches;
using Atilen.Domain.OfficialSheets;
using Atilen.Domain.Players;
using Atilen.Domain.Referees;
using Atilen.Domain.Sanctions;
using Atilen.Domain.Squads;
using Atilen.Domain.Standings;
using Atilen.Domain.Teams;

namespace Atilen.Infrastructure.Search;

// Al guardar cambios en lo que enlaza el buscador (plantillas y sus jugadores, fichas, equipos, clubes, ligas, cuentas
// de jugador, técnicos y sus nombramientos), el índice se da por viejo cuando el guardado ha terminado y se rehace en
// segundo plano. Las lecturas públicas en memoria (PublicDataCache) solo pierden lo que depende de lo guardado: ligas,
// partidos y clasificaciones de esa temporada, árbitros, fichas, actas, cuerpo técnico o comité.
internal sealed class SearchIndexInvalidator(SearchIndexHolder holder, PublicDataCache publicData) : SaveChangesInterceptor
{
    private static readonly Type[] Indexed =
        [typeof(Squad), typeof(SquadPlayer), typeof(RosterEntry), typeof(Team), typeof(Club), typeof(ClubTeam), typeof(Competition), typeof(Season), typeof(Player),
         typeof(Coach), typeof(CoachAppointment)];

    private readonly ConditionalWeakTable<DbContext, Pending> _pending = [];

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
    {
        Track(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    public override InterceptionResult<int> SavingChanges(DbContextEventData eventData, InterceptionResult<int> result)
    {
        Track(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<int> SavedChangesAsync(SaveChangesCompletedEventData eventData, int result, CancellationToken cancellationToken = default)
    {
        Flush(eventData.Context);
        return base.SavedChangesAsync(eventData, result, cancellationToken);
    }

    public override int SavedChanges(SaveChangesCompletedEventData eventData, int result)
    {
        Flush(eventData.Context);
        return base.SavedChanges(eventData, result);
    }

    private void Track(DbContext? context)
    {
        if (context is null) return;
        var search = false;
        var tags = new HashSet<string>();
        foreach (var entry in context.ChangeTracker.Entries())
        {
            if (entry.State is not (EntityState.Added or EntityState.Modified or EntityState.Deleted)) continue;
            search |= Indexed.Contains(entry.Metadata.ClrType);
            tags.UnionWith(PublicTagsOf(entry.Entity));
        }
        if (search || tags.Count > 0) _pending.AddOrUpdate(context, new Pending(search, tags));
    }

    internal static IEnumerable<string> PublicTagsOf(object entity) => entity switch
    {
        Match match => [PublicTags.Matches(match.SeasonId), PublicTags.AllMatches],
        Standing standing => [PublicTags.Standings(standing.SeasonId), PublicTags.AllStandings],
        Referee or MatchOfficial or RefereeRating => [PublicTags.Referees],
        SeasonYear or Competition or Season or SeasonZone or Team or TeamProfile => [PublicTags.Structure],
        RosterEntry => [PublicTags.Rosters],
        OfficialMatchSheet or OfficialSheetLine or OfficialSheetEvent or OfficialSheetStaff => [PublicTags.Sheets],
        CoachAppointment or Coach => [PublicTags.Staff],
        CommitteeResolution or CommitteeSanction => [PublicTags.Committee],
        _ => [],
    };

    private void Flush(DbContext? context)
    {
        if (context is null || !_pending.TryGetValue(context, out var pending)) return;
        _pending.Remove(context);
        if (pending.Search) holder.Invalidate();
        if (pending.PublicTags.Count > 0) publicData.Invalidate(pending.PublicTags);
    }

    private sealed record Pending(bool Search, IReadOnlySet<string> PublicTags);
}
