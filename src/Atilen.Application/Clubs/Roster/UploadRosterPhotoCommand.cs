using System.ComponentModel;
using FluentValidation;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Abstractions.Teams;
using Atilen.Application.Auth;
using Atilen.Application.Clubs.ManageTeams;
using Atilen.Application.Common;
using Atilen.Application.Teams;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Clubs.Roster;

public sealed record UploadRosterPhotoCommand(
    [property: Description("Equipo del club.")]
    Guid TeamId,
    Guid EntryId,
    CrestUpload File) : ICommand<IReadOnlyList<RosterEntryDto>>;

internal sealed class UploadRosterPhotoValidator : AbstractValidator<UploadRosterPhotoCommand>
{
    public const int MaxBytes = 2 * 1024 * 1024;

    public static readonly HashSet<string> AllowedContentTypes = new(StringComparer.OrdinalIgnoreCase)
    {
        "image/png", "image/jpeg", "image/webp",
    };

    public UploadRosterPhotoValidator()
    {
        RuleFor(x => x.TeamId).NotEmpty();
        RuleFor(x => x.EntryId).NotEmpty();
        RuleFor(x => x.File).NotNull();
        RuleFor(x => x.File.Length).GreaterThan(0).WithCatalogMessage(ErrorCode.FileEmpty)
            .LessThanOrEqualTo(MaxBytes).WithCatalogMessage(ErrorCode.RosterPhotoTooLarge);
        RuleFor(x => x.File.ContentType).Must(AllowedContentTypes.Contains)
            .WithCatalogMessage(ErrorCode.RosterPhotoFormat);
    }
}

internal sealed class UploadRosterPhotoHandler(
    ICurrentUser currentUser,
    AccountStores stores,
    RosterStores roster,
    IPlayerPhotoStorage photos,
    IUnitOfWork unitOfWork) : ICommandHandler<UploadRosterPhotoCommand, IReadOnlyList<RosterEntryDto>>
{
    public async Task<IReadOnlyList<RosterEntryDto>> Handle(UploadRosterPhotoCommand command, CancellationToken cancellationToken)
    {
        var (seasonId, _) = await ClubRoster.ContextAsync(command.TeamId, currentUser, stores, cancellationToken);
        var entry = await ClubRoster.EntryAsync(command.TeamId, seasonId, command.EntryId, stores.Teams, cancellationToken);

        using var buffer = new MemoryStream();
        await command.File.Content.CopyToAsync(buffer, cancellationToken);
        if (buffer.Length == 0 || buffer.Length > UploadRosterPhotoValidator.MaxBytes)
            throw new DomainException(ErrorCode.RosterPhotoInvalid);
        if (!ImageSignature.Matches(buffer.GetBuffer().AsSpan(0, (int)buffer.Length), command.File.ContentType))
            throw new DomainException(ErrorCode.RosterPhotoFormat);

        var image = new CrestImage(buffer.ToArray(), command.File.ContentType.ToLowerInvariant());
        entry.SetPhoto(await photos.SaveAsync(entry.Id, image, cancellationToken));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return await ClubRoster.ListAsync(command.TeamId, seasonId, roster, cancellationToken);
    }
}
