using TercerTiempo.Application.Abstractions.Identity;
using TercerTiempo.Application.Clubs;
using TercerTiempo.Application.Coaches;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Licensing;
using TercerTiempo.Application.Players;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Coaches;
using TercerTiempo.Domain.Competitions;
using TercerTiempo.Domain.Players;
using TercerTiempo.Domain.Squads;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Domain.Common.Errors;

namespace TercerTiempo.Application.Auth;

public sealed record AccountDto(
    AccountType Type,
    PlayerDto? Player,
    CoachDto? Coach,
    ClubDto? Club,
    [property: System.ComponentModel.Description("Jugador sin plantilla o entrenador sin ninguna plantilla vigente: trabaja por su cuenta, sin club (seguimiento y, el entrenador, biblioteca, planificación y previas), con la licencia individual.")]
    bool Independent = false,
    [property: System.ComponentModel.Description("Desde cuándo está verificada la cuenta (aceptó el correo que le llega al darse de alta); null si aún no lo está.")]
    DateTimeOffset? VerifiedAt = null);

internal sealed record AccountStores(
    IPlayerStore Players,
    ICoachStore Coaches,
    IClubStore Clubs,
    ICoachAppointmentStore Appointments,
    ISquadStore Squads,
    ITeamStore Teams,
    ICompetitionStore Competitions,
    ILicenseGate Licenses,
    TimeProvider Clock,
    Seasons.ISeasonContext Seasons,
    PublicDataCache? Cache = null);

internal static class AccountResolver
{
    public static async Task<(AccountType Type, Guid ProfileId)> IdentifyAsync(
        Guid userId, IPlayerStore players, ICoachStore coaches, IClubStore clubs, CancellationToken cancellationToken)
    {
        if (await players.GetByUserIdAsync(userId, cancellationToken) is { } player)
            return (AccountType.Player, player.Id);

        if (await coaches.GetByUserIdAsync(userId, cancellationToken) is { } coach)
            return (AccountType.Coach, coach.Id);

        if (await clubs.GetByUserIdAsync(userId, cancellationToken) is { } club)
            return (AccountType.Club, club.Id);

        throw new NotFoundException(ErrorCode.AccountNotFound, userId);
    }

    public static async Task<AccountDto> ForUserAsync(Guid userId, AccountStores stores, CancellationToken cancellationToken)
    {
        if (await stores.Players.GetByUserIdAsync(userId, cancellationToken) is { } player)
        {
            var dto = await PlayerMapper.ToDtoAsync(player, stores.Squads, stores.Teams, stores.Competitions, cancellationToken);
            return new AccountDto(AccountType.Player, dto, null, null, Independent: dto.Squad is null, player.VerifiedAt);
        }

        if (await stores.Coaches.GetByUserIdAsync(userId, cancellationToken) is { } coach)
        {
            var dto = await CoachMapper.ToDtoAsync(coach, stores, cancellationToken);
            return new AccountDto(AccountType.Coach, null, dto, null, Independent: dto.Squads.Count == 0, coach.VerifiedAt);
        }

        var club = await stores.Clubs.GetByUserIdAsync(userId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.AccountNotFound, userId);

        return new AccountDto(AccountType.Club, null, null, await ClubMapper.ToDtoAsync(club, stores, cancellationToken), VerifiedAt: club.VerifiedAt);
    }
}
