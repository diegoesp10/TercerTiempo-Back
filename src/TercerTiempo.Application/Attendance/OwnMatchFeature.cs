using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Matches;
using TercerTiempo.Domain.Attendance;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Attendance;

// Partidos propios del club para la taquilla: los que no trae la liga (amistosos, copa, torneos u otra cosa por la que se
// cobre entrada). Los crea, cambia y borra la cuenta del club, con su licencia, y su taquilla funciona igual que la de un
// partido de liga en casa.

[Description("Partido propio del club (amistoso, copa, torneo u otro), creado desde la taquilla. Opponent es el rival escrito a mano; Title, el nombre (la competición, la ronda, el torneo...). Al menos uno de los dos.")]
public sealed record OwnMatchDto(
    Guid Id,
    Guid TeamId,
    [property: Description("Friendly (amistoso), Cup (copa), Tournament (torneo) u Other (otro).")]
    OwnMatchKind Kind,
    string? Opponent,
    string? Title,
    DateTimeOffset KickoffAt,
    string? Venue);

// Lo que se escribe de un partido propio, al crearlo y al cambiarlo.
public interface IOwnMatchFields
{
    Guid TeamId { get; }
    OwnMatchKind Kind { get; }
    string? Opponent { get; }
    string? Title { get; }
    DateTimeOffset KickoffAt { get; }
    string? Venue { get; }
}

public sealed record CreateOwnMatchCommand(Guid TeamId, OwnMatchKind Kind, string? Opponent, string? Title, DateTimeOffset KickoffAt, string? Venue)
    : ICommand<MatchAttendanceDto>, IOwnMatchFields;

public sealed record UpdateOwnMatchCommand(Guid Id, Guid TeamId, OwnMatchKind Kind, string? Opponent, string? Title, DateTimeOffset KickoffAt, string? Venue)
    : ICommand<MatchAttendanceDto>, IOwnMatchFields;

public sealed record DeleteOwnMatchCommand(Guid Id) : ICommand<bool>;

internal static class OwnMatchRules
{
    public static void Apply<T>(AbstractValidator<T> validator) where T : IOwnMatchFields
    {
        validator.RuleFor(x => x.TeamId).NotEmpty();
        validator.RuleFor(x => x.Kind).IsInEnum();
        validator.RuleFor(x => x.Opponent).MaximumLength(OwnMatch.MaxOpponentLength);
        validator.RuleFor(x => x.Title).MaximumLength(OwnMatch.MaxTitleLength);
        validator.RuleFor(x => x.Venue).MaximumLength(OwnMatch.MaxVenueLength);
        validator.RuleFor(x => x.KickoffAt).NotEqual(default(DateTimeOffset));
    }

    public static OwnMatchDraft Draft(IOwnMatchFields c) => new(c.Kind, c.Opponent, c.Title, c.KickoffAt, c.Venue);

    // El equipo tiene que ser del club: sus partidos en casa son los de su taquilla.
    public static void EnsureTeamOfClub(Club club, Guid teamId)
    {
        if (club.Teams.All(t => t.TeamId != teamId)) throw new ForbiddenException(ErrorCode.ClubTeamNotLinked);
    }
}

internal sealed class CreateOwnMatchValidator : AbstractValidator<CreateOwnMatchCommand>
{
    public CreateOwnMatchValidator() => OwnMatchRules.Apply(this);
}

internal sealed class UpdateOwnMatchValidator : AbstractValidator<UpdateOwnMatchCommand>
{
    public UpdateOwnMatchValidator()
    {
        RuleFor(x => x.Id).NotEmpty();
        OwnMatchRules.Apply(this);
    }
}

internal static class OwnMatchLabels
{
    public static string Kind(OwnMatchKind kind) => kind switch
    {
        OwnMatchKind.Friendly => "Amistoso",
        OwnMatchKind.Cup => "Copa",
        OwnMatchKind.Tournament => "Torneo",
        _ => "Otro",
    };

    // «Copa · Copa Federación, 1.ª ronda»; sin nombre, solo el tipo.
    public static string KindAndTitle(OwnMatchDto match) => match.Title is { } title ? $"{Kind(match.Kind)} · {title}" : Kind(match.Kind);
}

internal static class OwnMatchMapper
{
    public static OwnMatchDto ToDto(OwnMatch match) =>
        new(match.Id, match.TeamId, match.Kind, match.Opponent, match.Title, match.KickoffAt, match.Venue);

    // Como un partido más de la taquilla: el equipo del club en casa y, enfrente, el rival (o el nombre) sin escudo. Sin
    // temporada ni jornada (0), y siempre programado: uno que no se juega se borra o se cambia de fecha.
    public static MatchDto ToMatchDto(OwnMatch match, IReadOnlyDictionary<Guid, Team> teams) =>
        new(match.Id, Guid.Empty, 0, match.KickoffAt, MatchStatus.Scheduled,
            MatchMapper.Ref(match.TeamId, teams),
            new TeamRefDto(Guid.Empty, match.Name, ShortName(match.Name), null),
            null, null, match.Venue);

    // Las iniciales del rival para su escudo de letras: hasta tres palabras, o las tres primeras letras si es una sola.
    public static string ShortName(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Select(w => new string(w.Where(char.IsLetterOrDigit).ToArray()))
            .Where(w => w.Length > 0)
            .ToList();
        var letters = words.Count switch
        {
            0 => "?",
            1 => words[0][..Math.Min(3, words[0].Length)],
            _ => string.Concat(words.Take(3).Select(w => w[0])),
        };
        return letters.ToUpperInvariant();
    }
}

// Lo que tiene taquilla: un partido de liga en casa (Match) o un partido propio del club (Own); siempre uno de los dos.
internal sealed record HomeFixture(Match? Match, OwnMatch? Own)
{
    public static HomeFixture Of(Match match) => new(match, null);

    public static HomeFixture Of(OwnMatch own) => new(null, own);

    public Guid Id => Match?.Id ?? Own!.Id;

    public Guid HomeTeamId => Match?.HomeTeamId ?? Own!.TeamId;

    public DateTimeOffset KickoffAt => Match?.KickoffAt ?? Own!.KickoffAt;

    public MatchStatus Status => Match?.Status ?? MatchStatus.Scheduled;

    public IEnumerable<Guid> TeamIds => Match is { } match ? [match.HomeTeamId, match.AwayTeamId] : [Own!.TeamId];

    public MatchAttendance NewAttendance(Guid clubId, Guid teamId, DateTimeOffset now) =>
        Own is null ? MatchAttendance.Create(clubId, teamId, Id, now) : MatchAttendance.ForOwnMatch(clubId, teamId, Id, now);

    public MatchDto ToDto(IReadOnlyDictionary<Guid, Team> teams) =>
        Match is { } match ? MatchMapper.ToDto(match, teams) : OwnMatchMapper.ToMatchDto(Own!, teams);

    public OwnMatchDto? OwnDto => Own is null ? null : OwnMatchMapper.ToDto(Own);
}

// El partido de una taquilla por su identificador: primero entre los de liga y, si no, entre los propios del club.
internal sealed class HomeFixtures(IMatchStore matches, IOwnMatchStore ownMatches)
{
    public async Task<HomeFixture?> FindAsync(Guid id, CancellationToken cancellationToken)
    {
        if (await matches.GetByIdAsync(id, cancellationToken) is { } match) return HomeFixture.Of(match);
        return await ownMatches.GetByIdAsync(id, cancellationToken) is { } own ? HomeFixture.Of(own) : null;
    }

    // El de la cuenta del club, con el equipo suyo que juega en casa. El partido propio de otro club no existe para él.
    public async Task<(HomeFixture Fixture, Guid TeamId)> OfClubAsync(Club club, Guid id, CancellationToken cancellationToken)
    {
        var fixture = await FindAsync(id, cancellationToken);
        if (fixture is null || fixture.Own is { } own && own.ClubId != club.Id)
            throw new NotFoundException(ErrorCode.MatchNotFound, id);
        return (fixture, ClubAttendance.HomeTeamOf(club, fixture));
    }

    public Task<IReadOnlyList<OwnMatch>> OwnOfClubAsync(Guid clubId, CancellationToken cancellationToken) =>
        ownMatches.GetByClubAsync(clubId, cancellationToken);
}

internal sealed class CreateOwnMatchHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ILicenseGate licenses,
    ITeamStore teams,
    IOwnMatchStore ownMatches,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<CreateOwnMatchCommand, MatchAttendanceDto>
{
    public async Task<MatchAttendanceDto> Handle(CreateOwnMatchCommand command, CancellationToken cancellationToken)
    {
        var club = await ClubAttendance.LicensedClubAsync(currentUser, clubs, licenses, clock, cancellationToken);
        OwnMatchRules.EnsureTeamOfClub(club, command.TeamId);

        var match = OwnMatch.Create(club.Id, command.TeamId, OwnMatchRules.Draft(command), clock.GetUtcNow());
        ownMatches.Add(match);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await ClubAttendance.RowAsync(HomeFixture.Of(match), match.TeamId, null, attendances, teams, clock, cancellationToken);
    }
}

// Cambiar el partido (fecha, rival, equipo...): su taquilla va con él. Con la taquilla abierta no se toca: primero se cierra.
internal sealed class UpdateOwnMatchHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ILicenseGate licenses,
    ITeamStore teams,
    IOwnMatchStore ownMatches,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<UpdateOwnMatchCommand, MatchAttendanceDto>
{
    public async Task<MatchAttendanceDto> Handle(UpdateOwnMatchCommand command, CancellationToken cancellationToken)
    {
        var club = await ClubAttendance.LicensedClubAsync(currentUser, clubs, licenses, clock, cancellationToken);
        var match = await ownMatches.GetByIdAsync(command.Id, cancellationToken);
        if (match is null || match.ClubId != club.Id) throw new NotFoundException(ErrorCode.MatchNotFound, command.Id);
        OwnMatchRules.EnsureTeamOfClub(club, command.TeamId);

        var attendance = await attendances.GetAsync(club.Id, match.Id, cancellationToken);
        if (attendance?.IsOpen == true) throw new ConflictException(ErrorCode.OwnMatchBoxOfficeOpen);

        var now = clock.GetUtcNow();
        match.Change(command.TeamId, OwnMatchRules.Draft(command), now);
        attendance?.MoveTo(match.TeamId, now);
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await ClubAttendance.RowAsync(HomeFixture.Of(match), match.TeamId, attendance, attendances, teams, clock, cancellationToken);
    }
}

// Borrar el partido se lleva su taquilla (lo apuntado, los toques de la puerta y su enlace). Abierta no se borra.
internal sealed class DeleteOwnMatchHandler(
    ICurrentUser currentUser,
    IClubStore clubs,
    ILicenseGate licenses,
    IOwnMatchStore ownMatches,
    IMatchAttendanceStore attendances,
    IUnitOfWork unitOfWork,
    TimeProvider clock) : ICommandHandler<DeleteOwnMatchCommand, bool>
{
    public async Task<bool> Handle(DeleteOwnMatchCommand command, CancellationToken cancellationToken)
    {
        var club = await ClubAttendance.LicensedClubAsync(currentUser, clubs, licenses, clock, cancellationToken);
        var match = await ownMatches.GetByIdAsync(command.Id, cancellationToken);
        if (match is null || match.ClubId != club.Id) throw new NotFoundException(ErrorCode.MatchNotFound, command.Id);

        if (await attendances.GetAsync(club.Id, match.Id, cancellationToken) is { } attendance)
        {
            if (attendance.IsOpen) throw new ConflictException(ErrorCode.OwnMatchBoxOfficeOpen);
            attendances.Remove(attendance);
        }
        ownMatches.Remove(match);
        await unitOfWork.SaveChangesAsync(cancellationToken);
        return true;
    }
}
