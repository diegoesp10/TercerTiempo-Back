using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Teams;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Teams;

namespace TercerTiempo.Application.Clubs.Verification;

public sealed record AdminClubDto(
    Guid Id,
    string Name,
    [property: Description("Primer equipo del club (enlace a su ficha y escudo); null si no tiene ninguno vinculado.")]
    Guid? TeamId,
    string? CrestUrl,
    IReadOnlyList<string> TeamNames,
    DateTimeOffset RegisteredAt,
    [property: Description("Desde cuándo está verificado; null si no lo está.")]
    DateTimeOffset? VerifiedAt);

public sealed record ListAdminClubsQuery : IQuery<IReadOnlyList<AdminClubDto>>;

public sealed record SetClubVerificationCommand(
    Guid ClubId,
    [property: Description("true lo verifica (si ya lo estaba, conserva la fecha); false le quita la verificación.")]
    bool Verified) : ICommand<AdminClubDto>;

internal static class AdminClubMapper
{
    public static AdminClubDto ToDto(Club club, IReadOnlyDictionary<Guid, Team> teams)
    {
        var own = club.Teams.OrderBy(t => t.AddedAt).Select(t => teams.GetValueOrDefault(t.TeamId)).OfType<Team>().ToList();
        return new AdminClubDto(
            club.Id, club.Name, own.FirstOrDefault()?.Id, own.Select(t => t.CrestLink()).FirstOrDefault(u => u is not null),
            own.Select(t => t.Name).ToList(), club.RegisteredAt, club.VerifiedAt);
    }
}

internal sealed class ListAdminClubsHandler(IClubStore clubs, ITeamStore teams) : IQueryHandler<ListAdminClubsQuery, IReadOnlyList<AdminClubDto>>
{
    public async Task<IReadOnlyList<AdminClubDto>> Handle(ListAdminClubsQuery query, CancellationToken cancellationToken)
    {
        var all = await clubs.GetAllAsync(cancellationToken);
        var byId = (await teams.GetByIdsAsync(all.SelectMany(c => c.Teams.Select(t => t.TeamId)), cancellationToken)).ToDictionary(t => t.Id);
        return all.Select(c => AdminClubMapper.ToDto(c, byId)).ToList();
    }
}

internal sealed class SetClubVerificationHandler(IClubStore clubs, ITeamStore teams, IUnitOfWork unitOfWork, TimeProvider clock)
    : ICommandHandler<SetClubVerificationCommand, AdminClubDto>
{
    public async Task<AdminClubDto> Handle(SetClubVerificationCommand command, CancellationToken cancellationToken)
    {
        var club = await clubs.GetByIdAsync(command.ClubId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.ClubNotFound, command.ClubId);

        if (command.Verified) club.Verify(clock.GetUtcNow());
        else club.RevokeVerification();
        await unitOfWork.SaveChangesAsync(cancellationToken);

        var byId = (await teams.GetByIdsAsync(club.Teams.Select(t => t.TeamId), cancellationToken)).ToDictionary(t => t.Id);
        return AdminClubMapper.ToDto(club, byId);
    }
}
