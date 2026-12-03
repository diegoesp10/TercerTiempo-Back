using System.ComponentModel;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Auth.Verification;
using Atilen.Application.Common;
using Atilen.Application.Teams;
using Atilen.Domain.Clubs;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Teams;

namespace Atilen.Application.Clubs.Verification;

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

// El club se verifica aceptando el correo: el administrador solo se lo puede volver a mandar (no le llegó o caducó).
public sealed record SendClubVerificationEmailCommand(Guid ClubId) : ICommand<VerificationEmailDto>;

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

internal sealed class SendClubVerificationEmailHandler(IClubStore clubs, AccountVerificationSender sender)
    : ICommandHandler<SendClubVerificationEmailCommand, VerificationEmailDto>
{
    public async Task<VerificationEmailDto> Handle(SendClubVerificationEmailCommand command, CancellationToken cancellationToken)
    {
        var club = await clubs.GetByIdAsync(command.ClubId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.ClubNotFound, command.ClubId);
        return AccountVerificationSender.ToDtoOrThrow(await sender.SendAsync(club.UserId, cancellationToken));
    }
}
