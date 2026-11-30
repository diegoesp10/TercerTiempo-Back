using System.ComponentModel;
using System.Globalization;
using System.Text;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Matches;
using TercerTiempo.Application.Seasons;
using TercerTiempo.Application.Teams;
using TercerTiempo.Domain.Attendance;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Attendance;

public sealed record TicketSaleDto(string Name, int PriceCents, int Sold, long AmountCents);

public sealed record MatchAttendanceDto(
    Guid MatchId,
    Guid TeamId,
    string TeamName,
    MatchDto Match,
    [property: Description("El equipo del club juega en casa: es su taquilla.")]
    bool IsHome,
    [property: Description("El partido ya ha empezado: se puede apuntar su taquilla.")]
    bool Started,
    [property: Description("Ya tiene taquilla apuntada.")]
    bool Recorded,
    [property: Description("Personas que vinieron al partido (con o sin entrada); null si no se ha apuntado.")]
    int? Spectators,
    int TicketsSold,
    long RevenueCents,
    IReadOnlyList<TicketSaleDto> Tickets,
    string? Notes,
    DateTimeOffset? UpdatedAt);

public sealed record ClubAttendanceTeamDto(Guid TeamId, string TeamName, string? CrestUrl);

public sealed record ClubAttendanceDto(
    [property: Description("La temporada de la app que se está viendo.")]
    string? SeasonLabel,
    string Currency,
    IReadOnlyList<ClubAttendanceTeamDto> Teams,
    [property: Description("Los partidos de los equipos del club en la temporada, del más reciente al más antiguo, sin los cancelados.")]
    IReadOnlyList<MatchAttendanceDto> Matches,
    [property: Description("Los tipos de entrada y precios de la última taquilla apuntada, para proponerlos en la siguiente.")]
    IReadOnlyList<TicketSaleDto> LastTickets);

public sealed record TicketSaleInput(string Name, int PriceCents, int Sold);

public sealed record AttendanceExportDto(string FileName, byte[] Content);

public sealed record GetClubAttendanceQuery(Guid? TeamId) : IQuery<ClubAttendanceDto>;

public sealed record ExportClubAttendanceQuery(Guid? TeamId, bool HomeOnly) : IQuery<AttendanceExportDto>;

public sealed record RecordMatchAttendanceCommand(Guid MatchId, Guid? TeamId, int? Spectators, IReadOnlyList<TicketSaleInput>? Tickets, string? Notes)
    : ICommand<MatchAttendanceDto>;

public sealed record DeleteMatchAttendanceCommand(Guid MatchId, Guid? TeamId) : ICommand<MatchAttendanceDto>;

internal sealed class RecordMatchAttendanceValidator : AbstractValidator<RecordMatchAttendanceCommand>
{
    public RecordMatchAttendanceValidator()
    {
        RuleFor(x => x.MatchId).NotEmpty();
        RuleFor(x => x.Spectators).InclusiveBetween(0, MatchAttendance.MaxSpectators).When(x => x.Spectators.HasValue);
        RuleFor(x => x.Notes).MaximumLength(MatchAttendance.MaxNotesLength);
        RuleFor(x => x.Tickets!.Count).LessThanOrEqualTo(MatchAttendance.MaxTicketTypes).When(x => x.Tickets is not null).OverridePropertyName("tickets");
        RuleForEach(x => x.Tickets).ChildRules(ticket =>
        {
            ticket.RuleFor(t => t.Name).NotEmpty().MaximumLength(MatchAttendance.MaxTicketNameLength);
            ticket.RuleFor(t => t.PriceCents).InclusiveBetween(0, MatchAttendance.MaxPriceCents);
            ticket.RuleFor(t => t.Sold).InclusiveBetween(0, MatchAttendance.MaxTicketsPerType);
        });
    }
}

// La taquilla es solo de la cuenta de club, con su licencia vigente: la de los partidos de sus equipos en la temporada que
// se está viendo. Sin licencia no se ve ni se exporta, pero lo apuntado se conserva para cuando la renueve.
internal static class ClubAttendance
{
    public const string Currency = "EUR";

    public static async Task<Club> LicensedClubAsync(
        ICurrentUser currentUser, IClubStore clubs, ILicenseGate licenses, TimeProvider clock, CancellationToken cancellationToken)
    {
        var club = await Resolvers.CurrentClubAsync(currentUser, clubs, cancellationToken);
        if (!(await licenses.EnsureForClubAsync(club, cancellationToken)).IsActiveOn(SquadAccess.Today(clock)))
            throw new ForbiddenException(ErrorCode.AttendanceLicenseRequired);
        return club;
    }

    public sealed record TeamSeason(Team Team, IReadOnlyList<Match> Matches);

    public static async Task<IReadOnlyList<TeamSeason>> SeasonsAsync(
        Club club, Guid? teamId, ITeamStore teams, IMatchStore matches, ICompetitionStore competitions, ISeasonContext seasons, CancellationToken cancellationToken)
    {
        var ids = club.Teams.Select(t => t.TeamId).Where(id => teamId is null || id == teamId).ToList();
        if (teamId is not null && ids.Count == 0) throw new ForbiddenException(ErrorCode.ClubTeamNotLinked);

        var teamMap = (await teams.GetByIdsAsync(ids, cancellationToken)).ToDictionary(t => t.Id);
        var result = new List<TeamSeason>();
        foreach (var id in ids)
        {
            if (!teamMap.TryGetValue(id, out var team)) continue;
            // Un equipo sin liga en esa temporada (todavía sin calendario) no tiene partidos que apuntar.
            IReadOnlyList<Match> list;
            try
            {
                var (_, season) = await Resolvers.SeasonOfTeamAsync(competitions, seasons, id, cancellationToken);
                list = await matches.GetTeamMatchesAsync(season.Id, id, cancellationToken);
            }
            catch (Exception e) when (e is NotFoundException or ConflictException)
            {
                list = [];
            }
            result.Add(new TeamSeason(team, list.Where(m => m.Status != MatchStatus.Cancelled).ToList()));
        }
        return result;
    }

    // El equipo del club en ese partido; si se enfrentan dos del club (primer equipo y filial), el que se pida o el local.
    public static Guid TeamOf(Club club, Match match, Guid? teamId)
    {
        var ours = club.Teams.Select(t => t.TeamId).Where(match.Involves).ToList();
        if (ours.Count == 0 || (teamId is { } asked && !ours.Contains(asked)))
            throw new ForbiddenException(ErrorCode.ClubTeamNotLinked);
        return teamId ?? (ours.Contains(match.HomeTeamId) ? match.HomeTeamId : ours[0]);
    }

    public static MatchAttendanceDto Row(Team team, Match match, MatchAttendance? attendance, IReadOnlyDictionary<Guid, Team> teamMap, DateTimeOffset now) =>
        new(match.Id, team.Id, team.Name, MatchMapper.ToDto(match, teamMap), match.IsHome(team.Id), match.KickoffAt <= now,
            attendance is not null, attendance?.Spectators, attendance?.TicketsSold ?? 0, attendance?.RevenueCents ?? 0,
            attendance is null ? [] : Tickets(attendance), attendance?.Notes, attendance?.UpdatedAt);

    public static IReadOnlyList<TicketSaleDto> Tickets(MatchAttendance attendance) =>
        attendance.Tickets.OrderBy(t => t.Order).Select(t => new TicketSaleDto(t.Name, t.PriceCents, t.Sold, t.AmountCents)).ToList();

    public static async Task<IReadOnlyDictionary<Guid, Team>> TeamsOfAsync(IEnumerable<Match> list, ITeamStore teams, CancellationToken cancellationToken) =>
        (await teams.GetByIdsAsync(list.SelectMany(m => new[] { m.HomeTeamId, m.AwayTeamId }).Distinct(), cancellationToken)).ToDictionary(t => t.Id);

    public static async Task<MatchAttendanceDto> RowAsync(
        Club club, Match match, Guid teamId, MatchAttendance? attendance, ITeamStore teams, TimeProvider clock, CancellationToken cancellationToken)
    {
        var teamMap = await TeamsOfAsync([match], teams, cancellationToken);
        var team = teamMap.GetValueOrDefault(teamId) ?? throw new NotFoundException(ErrorCode.TeamNotFound, teamId);
        return Row(team, match, attendance, teamMap, clock.GetUtcNow());
    }
}

internal sealed class GetClubAttendanceHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ILicenseGate licenses,
    ITeamStore teams,
    IMatchStore matches,
    ICompetitionStore competitions,
    ISeasonContext seasons,
    IMatchAttendanceStore attendances,
    TimeProvider clock) : IQueryHandler<GetClubAttendanceQuery, ClubAttendanceDto>
{
    public async Task<ClubAttendanceDto> Handle(GetClubAttendanceQuery query, CancellationToken cancellationToken)
    {
        var club = await ClubAttendance.LicensedClubAsync(currentUser, clubs, licenses, clock, cancellationToken);
        var seasonsOfTeams = await ClubAttendance.SeasonsAsync(club, query.TeamId, teams, matches, competitions, seasons, cancellationToken);
        var all = await attendances.GetByClubAsync(club.Id, cancellationToken);
        var recorded = all.ToDictionary(a => (a.TeamId, a.MatchId));
        var teamMap = await ClubAttendance.TeamsOfAsync(seasonsOfTeams.SelectMany(s => s.Matches), teams, cancellationToken);
        var now = clock.GetUtcNow();

        var rows = seasonsOfTeams
            .SelectMany(s => s.Matches.Select(m => ClubAttendance.Row(s.Team, m, recorded.GetValueOrDefault((s.Team.Id, m.Id)), teamMap, now)))
            .OrderByDescending(r => r.Match.KickoffAt)
            .ToList();
        // Los precios de la última taquilla de cualquier temporada: lo normal es que se repitan.
        var last = all.Where(a => a.Tickets.Count > 0).OrderByDescending(a => a.UpdatedAt).FirstOrDefault();
        var allTeams = seasonsOfTeams.Count == club.Teams.Count || query.TeamId is null
            ? seasonsOfTeams.Select(s => s.Team)
            : (await teams.GetByIdsAsync(club.Teams.Select(t => t.TeamId), cancellationToken));

        return new ClubAttendanceDto(
            (await seasons.SelectedAsync(cancellationToken))?.Label,
            ClubAttendance.Currency,
            allTeams.OrderBy(t => t.Name).Select(t => new ClubAttendanceTeamDto(t.Id, t.Name, t.CrestLink())).ToList(),
            rows,
            last is null ? [] : ClubAttendance.Tickets(last).Select(t => t with { Sold = 0, AmountCents = 0 }).ToList());
    }
}

internal sealed class RecordMatchAttendanceHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ILicenseGate licenses,
    ITeamStore teams,
    IMatchStore matches,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<RecordMatchAttendanceCommand, MatchAttendanceDto>
{
    public async Task<MatchAttendanceDto> Handle(RecordMatchAttendanceCommand command, CancellationToken cancellationToken)
    {
        var club = await ClubAttendance.LicensedClubAsync(currentUser, clubs, licenses, clock, cancellationToken);
        var match = await matches.GetByIdAsync(command.MatchId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.MatchNotFound, command.MatchId);
        var teamId = ClubAttendance.TeamOf(club, match, command.TeamId);
        var now = clock.GetUtcNow();
        if (match.Status == MatchStatus.Cancelled || match.KickoffAt > now)
            throw new ConflictException(ErrorCode.AttendanceMatchNotStarted);

        var attendance = await attendances.GetAsync(club.Id, match.Id, cancellationToken);
        if (attendance is null)
        {
            attendance = MatchAttendance.Create(club.Id, teamId, match.Id, now);
            attendances.Add(attendance);
        }
        attendance.Record(
            command.Spectators,
            (command.Tickets ?? []).Select(t => new TicketSaleDraft(t.Name, t.PriceCents, t.Sold)).ToList(),
            command.Notes,
            now);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await ClubAttendance.RowAsync(club, match, attendance.TeamId, attendance, teams, clock, cancellationToken);
    }
}

internal sealed class DeleteMatchAttendanceHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ILicenseGate licenses,
    ITeamStore teams,
    IMatchStore matches,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<DeleteMatchAttendanceCommand, MatchAttendanceDto>
{
    public async Task<MatchAttendanceDto> Handle(DeleteMatchAttendanceCommand command, CancellationToken cancellationToken)
    {
        var club = await ClubAttendance.LicensedClubAsync(currentUser, clubs, licenses, clock, cancellationToken);
        var match = await matches.GetByIdAsync(command.MatchId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.MatchNotFound, command.MatchId);
        var teamId = ClubAttendance.TeamOf(club, match, command.TeamId);

        if (await attendances.GetAsync(club.Id, match.Id, cancellationToken) is { } attendance)
        {
            teamId = attendance.TeamId;
            attendances.Remove(attendance);
            await unitOfWork.SaveChangesAsync(cancellationToken);
        }
        return await ClubAttendance.RowAsync(club, match, teamId, null, teams, clock, cancellationToken);
    }
}

// Hoja para Excel: punto y coma, coma decimal y BOM UTF-8, que es lo que abre bien un Excel en español.
internal sealed class ExportClubAttendanceHandler(
    GetClubAttendanceHandler attendance) : IQueryHandler<ExportClubAttendanceQuery, AttendanceExportDto>
{
    private static readonly CultureInfo Spanish = CultureInfo.GetCultureInfo("es-ES");

    public async Task<AttendanceExportDto> Handle(ExportClubAttendanceQuery query, CancellationToken cancellationToken)
    {
        var data = await attendance.Handle(new GetClubAttendanceQuery(query.TeamId), cancellationToken);
        var rows = data.Matches
            .Where(r => r.Recorded && (!query.HomeOnly || r.IsHome))
            .OrderBy(r => r.Match.KickoffAt)
            .ToList();

        var csv = new StringBuilder();
        csv.AppendLine(Line("Fecha", "Jornada", "Equipo", "Local", "Visitante", "Resultado", "En casa", "Asistentes", "Tipo de entrada",
            "Precio (€)", "Vendidas", "Importe (€)", "Notas"));
        foreach (var row in rows)
        {
            var common = new[]
            {
                SpainTime.Local(row.Match.KickoffAt).ToString("dd/MM/yyyy HH:mm", Spanish),
                row.Match.Matchday > 0 ? row.Match.Matchday.ToString(Spanish) : string.Empty,
                row.TeamName,
                row.Match.HomeTeam.Name,
                row.Match.AwayTeam.Name,
                row.Match.HomeGoals is { } home && row.Match.AwayGoals is { } away ? $"{home}-{away}" : string.Empty,
                row.IsHome ? "Sí" : "No",
                row.Spectators?.ToString(Spanish) ?? string.Empty,
            };
            if (row.Tickets.Count == 0)
                csv.AppendLine(Line([.. common, string.Empty, string.Empty, string.Empty, string.Empty, row.Notes ?? string.Empty]));
            foreach (var ticket in row.Tickets)
                csv.AppendLine(Line([.. common, ticket.Name, Euros(ticket.PriceCents), ticket.Sold.ToString(Spanish), Euros(ticket.AmountCents), row.Notes ?? string.Empty]));
        }

        csv.AppendLine();
        csv.AppendLine(Line("Total", string.Empty, string.Empty, string.Empty, string.Empty, string.Empty, $"{rows.Count} {(rows.Count == 1 ? "partido" : "partidos")}",
            rows.Sum(r => r.Spectators ?? 0).ToString(Spanish), string.Empty, string.Empty, rows.Sum(r => r.TicketsSold).ToString(Spanish),
            Euros(rows.Sum(r => r.RevenueCents)), string.Empty));

        var season = (data.SeasonLabel ?? "temporada").Replace('/', '-');
        var team = query.TeamId is { } id ? data.Teams.FirstOrDefault(t => t.TeamId == id)?.TeamName : null;
        var fileName = $"Taquilla {team ?? "del club"} {season}.csv";
        return new AttendanceExportDto(fileName, [.. Encoding.UTF8.GetPreamble(), .. Encoding.UTF8.GetBytes(csv.ToString())]);
    }

    private static string Euros(long cents) => (cents / 100m).ToString("0.00", Spanish);

    private static string Line(params string[] cells) => string.Join(';', cells.Select(Cell));

    // Comillas si hace falta, y nada que Excel lea como fórmula.
    private static string Cell(string value)
    {
        if (value.Length > 0 && "=+-@".Contains(value[0]) && !decimal.TryParse(value, NumberStyles.Number, Spanish, out _))
            value = "'" + value;
        return value.IndexOfAny([';', '"', '\n', '\r']) >= 0 ? $"\"{value.Replace("\"", "\"\"")}\"" : value;
    }
}
