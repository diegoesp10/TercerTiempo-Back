using System.ComponentModel;
using FluentValidation;
using Atilen.Application.Abstractions.Messaging;
using Atilen.Application.Abstractions.Teams;
using Atilen.Application.Common;
using Atilen.Domain.Common;
using Atilen.Domain.Teams;
using Atilen.Domain.Common.Errors;

namespace Atilen.Application.Teams.ImportCrest;

public sealed record ImportTeamCrestCommand(
    Guid TeamId,
    [property: Description("URL pública de la imagen del escudo (png, jpg, gif, webp o svg).")]
    string Url) : ICommand<TeamCrestImportDto>;

public sealed record TeamCrestImportDto(Guid TeamId, string TeamName, string CrestUrl, string ContentType, int Bytes);

internal sealed class ImportTeamCrestValidator : AbstractValidator<ImportTeamCrestCommand>
{
    public ImportTeamCrestValidator()
    {
        RuleFor(x => x.TeamId).NotEmpty();
        RuleFor(x => x.Url).NotEmpty().MaximumLength(1000)
            .Must(url => Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https")
            .WithCatalogMessage(ErrorCode.CrestInvalidUrl);
    }
}

internal sealed class ImportTeamCrestHandler(
    ITeamStore teams,
    ICrestDownloader downloader,
    ICrestStorage crests,
    IUnitOfWork unitOfWork) : ICommandHandler<ImportTeamCrestCommand, TeamCrestImportDto>
{
    public async Task<TeamCrestImportDto> Handle(ImportTeamCrestCommand command, CancellationToken cancellationToken)
    {
        var team = await teams.GetByIdAsync(command.TeamId, cancellationToken)
            ?? throw new NotFoundException(ErrorCode.TeamNotFound, command.TeamId);

        var image = await downloader.DownloadAsync(command.Url, cancellationToken)
            ?? throw new DomainException(ErrorCode.CrestDownloadFailed);

        team.SetCrest(await crests.SaveAsync(team.Id, image, cancellationToken));
        await unitOfWork.SaveChangesAsync(cancellationToken);

        return new TeamCrestImportDto(team.Id, team.Name, TeamCrests.Route(team.Id, team.CrestKey), image.ContentType, image.Content.Length);
    }
}
