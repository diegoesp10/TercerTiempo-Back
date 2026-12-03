using System.ComponentModel;
using FluentValidation;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Common;
using TercerTiempo.Application.Matches;
using TercerTiempo.Application.Moderation;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Reschedules;
using TercerTiempo.Domain.Squads;

namespace TercerTiempo.Application.Reschedules;

[Description("Una línea de la conversación de un cambio de horario.")]
public sealed record RescheduleEntryDto(
    Guid Id,
    RescheduleEntryKind Kind,
    [property: Description("Equipo en cuyo nombre se escribió; null en lo que pasa solo (que el calendario lo recoja, que caduque).")]
    Guid? TeamId,
    [property: Description("Nombre del club o del técnico que lo escribió.")]
    string? AuthorName,
    [property: Description("Lo escribió la cuenta del club (si no, un técnico, con su función en AuthorRole).")]
    bool AuthorIsClub,
    StaffRole? AuthorRole,
    [property: Description("La fecha y hora propuesta (Proposal), aceptada (Accepted) o la que publicó el calendario (Applied).")]
    DateTimeOffset? KickoffAt,
    [property: Description("El motivo o el mensaje; en SentToFederation, la dirección a la que salió.")]
    string? Text,
    DateTimeOffset CreatedAt,
    [property: Description("La escribió el equipo de quien mira.")]
    bool Mine);

[Description("Una solicitud de cambio de horario, con lo que quien mira puede hacer en ella ahora.")]
public sealed record MatchRescheduleDto(
    Guid Id,
    Guid MatchId,
    [property: Description("Estado al día con el calendario de la liga (aunque el trabajo que la pone al día no haya pasado todavía).")]
    RescheduleStatus Status,
    Guid RequestedByTeamId,
    string RequestedByTeamName,
    Guid RespondingTeamId,
    string RespondingTeamName,
    [property: Description("La fecha que tenía el partido al pedir el cambio.")]
    DateTimeOffset OriginalKickoffAt,
    DateTimeOffset? AgreedKickoffAt,
    DateTimeOffset? AgreedAt,
    [property: Description("Cuándo salió hacia la federación (por correo de la app o presentado a mano por un club).")]
    DateTimeOffset? FederationSentAt,
    [property: Description("La dirección a la que la app lo mandó; null si un club lo presentó a mano.")]
    string? FederationSentTo,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    DateTimeOffset? ClosedAt,
    [property: Description("La propuesta que está sobre la mesa mientras se negocia (la última).")]
    RescheduleEntryDto? CurrentProposal,
    [property: Description("El equipo que tiene que contestarla.")]
    Guid? AwaitingTeamId,
    [property: Description("Le toca contestar al equipo de quien mira.")]
    bool AwaitingMe,
    IReadOnlyList<RescheduleEntryDto> Entries,
    bool CanPropose,
    bool CanAccept,
    [property: Description("Cerrar sin acuerdo: retirarla (si la pidió su equipo) o rechazarla (si no).")]
    bool CanEnd,
    [property: Description("Anular el acuerdo antes de que la federación lo aplique.")]
    bool CanCancel,
    bool CanMessage,
    [property: Description("Mandar ahora el acuerdo por correo a la federación (con acuerdo sin enviar, correo de la federación y envío de correo disponibles).")]
    bool CanSend,
    [property: Description("Dejar apuntado que el club lo ha presentado él en la federación.")]
    bool CanMarkPresented);

[Description("El cambio de horario de un partido visto por la cuenta del club o un técnico de uno de los dos equipos (o el administrador, solo para leer).")]
public sealed record MatchRescheduleViewDto(
    Guid MatchId,
    MatchDto Match,
    string? CompetitionName,
    [property: Description("El equipo del partido en cuyo nombre actúa quien mira; null para el administrador.")]
    Guid? MyTeamId,
    string? MyTeamName,
    [property: Description("Puede abrir una solicitud ahora.")]
    bool CanRequest,
    [property: Description("Por qué no puede abrirla (código y texto), si no puede y no es porque ya haya una abierta.")]
    string? CannotRequestCode,
    string? CannotRequestMessage,
    [property: Description("La liga tiene correo de la federación configurado: el acuerdo sale solo al aceptarlo.")]
    bool FederationConfigured,
    [property: Description("A quién va el acuerdo en la federación (nombre o la dirección), si está configurado.")]
    string? FederationName,
    [property: Description("La solicitud abierta (en negociación o con acuerdo sin aplicar), si la hay.")]
    MatchRescheduleDto? Active,
    [property: Description("Las anteriores, de la más reciente a la más antigua.")]
    IReadOnlyList<MatchRescheduleDto> Past,
    [property: Description("Huella de lo que se ve: el frontal pregunta GET …/reschedule/stamp y solo vuelve a pedir esto si cambia.")]
    string Stamp);

public sealed record RescheduleStampDto(string Stamp);

[Description("Una solicitud de cambio de horario de uno de los equipos de quien mira, para su panel y las listas de partidos.")]
public sealed record RescheduleSummaryDto(
    Guid Id,
    MatchDto Match,
    Guid MyTeamId,
    string OtherTeamName,
    RescheduleStatus Status,
    [property: Description("Le toca contestar al equipo de quien mira.")]
    bool AwaitingMe,
    DateTimeOffset? ProposedKickoffAt,
    DateTimeOffset? AgreedKickoffAt,
    DateTimeOffset? FederationSentAt,
    DateTimeOffset UpdatedAt);

public sealed record MyReschedulesDto(
    [property: Description("Las abiertas y las cerradas en los últimos días, de la más reciente a la más antigua.")]
    IReadOnlyList<RescheduleSummaryDto> Items,
    [property: Description("Cuántas esperan respuesta del equipo de quien mira.")]
    int AwaitingMe);

public sealed record FederationContactDto(Guid TerritoryId, string TerritoryName, string? Email, string? Name, DateTimeOffset? UpdatedAt);

public sealed record GetMatchRescheduleQuery(Guid MatchId) : IQuery<MatchRescheduleViewDto>;

public sealed record GetMatchRescheduleStampQuery(Guid MatchId) : IQuery<RescheduleStampDto>;

public sealed record ListMyReschedulesQuery : IQuery<MyReschedulesDto>;

public sealed record OpenRescheduleCommand(Guid MatchId, DateTimeOffset KickoffAt, string? Message) : ICommand<MatchRescheduleViewDto>;

public sealed record ProposeRescheduleCommand(Guid MatchId, Guid RescheduleId, DateTimeOffset KickoffAt, string? Message) : ICommand<MatchRescheduleViewDto>;

public sealed record AcceptRescheduleCommand(Guid MatchId, Guid RescheduleId, Guid ProposalId, bool Confirmed) : ICommand<MatchRescheduleViewDto>;

public sealed record EndRescheduleCommand(Guid MatchId, Guid RescheduleId, string? Message) : ICommand<MatchRescheduleViewDto>;

public sealed record CancelRescheduleCommand(Guid MatchId, Guid RescheduleId, string? Message, bool Confirmed) : ICommand<MatchRescheduleViewDto>;

public sealed record SayRescheduleCommand(Guid MatchId, Guid RescheduleId, string Text) : ICommand<MatchRescheduleViewDto>;

public sealed record SendRescheduleCommand(Guid MatchId, Guid RescheduleId) : ICommand<MatchRescheduleViewDto>;

public sealed record MarkReschedulePresentedCommand(Guid MatchId, Guid RescheduleId) : ICommand<MatchRescheduleViewDto>;

public sealed record RefreshReschedulesCommand : ICommand<ReschedulesRefreshed>;

public sealed record ReschedulesRefreshed(int Checked, int Applied, int Expired);

public sealed record ListFederationContactsQuery : IQuery<IReadOnlyList<FederationContactDto>>;

public sealed record SetFederationContactCommand(Guid TerritoryId, string? Email, string? Name) : ICommand<IReadOnlyList<FederationContactDto>>;

// Lo que se escribe al otro equipo: con límite y sin palabrotas ni insultos (tabla PalabrasProhibidas).
internal static class RescheduleText
{
    public static void Rules<T>(AbstractValidator<T> validator, System.Linq.Expressions.Expression<Func<T, string?>> text, string field, CommentModeration moderation)
    {
        validator.RuleFor(text).MaximumLength(MatchReschedule.MaxTextLength).WithName(field);
        validator.RuleFor(text).CustomAsync(async (value, context, cancellationToken) =>
        {
            var found = await moderation.FindAsync(value, cancellationToken);
            if (found.Count > 0) context.AddFailure(CommentModeration.Failure(field, found, ErrorCode.RescheduleTextNotAllowed));
        });
    }
}

internal sealed class OpenRescheduleValidator : AbstractValidator<OpenRescheduleCommand>
{
    public OpenRescheduleValidator(CommentModeration moderation)
    {
        RuleFor(x => x.MatchId).NotEmpty();
        RuleFor(x => x.KickoffAt).NotEmpty();
        RescheduleText.Rules(this, x => x.Message, "message", moderation);
    }
}

internal sealed class ProposeRescheduleValidator : AbstractValidator<ProposeRescheduleCommand>
{
    public ProposeRescheduleValidator(CommentModeration moderation)
    {
        RuleFor(x => x.RescheduleId).NotEmpty();
        RuleFor(x => x.KickoffAt).NotEmpty();
        RescheduleText.Rules(this, x => x.Message, "message", moderation);
    }
}

internal sealed class AcceptRescheduleValidator : AbstractValidator<AcceptRescheduleCommand>
{
    public AcceptRescheduleValidator()
    {
        RuleFor(x => x.RescheduleId).NotEmpty();
        RuleFor(x => x.ProposalId).NotEmpty();
        RuleFor(x => x.Confirmed).Equal(true).WithCatalogMessage(ErrorCode.RescheduleNotConfirmed);
    }
}

internal sealed class EndRescheduleValidator : AbstractValidator<EndRescheduleCommand>
{
    public EndRescheduleValidator(CommentModeration moderation)
    {
        RuleFor(x => x.RescheduleId).NotEmpty();
        RescheduleText.Rules(this, x => x.Message, "message", moderation);
    }
}

internal sealed class CancelRescheduleValidator : AbstractValidator<CancelRescheduleCommand>
{
    public CancelRescheduleValidator(CommentModeration moderation)
    {
        RuleFor(x => x.RescheduleId).NotEmpty();
        RuleFor(x => x.Confirmed).Equal(true).WithCatalogMessage(ErrorCode.RescheduleNotConfirmed);
        RescheduleText.Rules(this, x => x.Message, "message", moderation);
    }
}

internal sealed class SayRescheduleValidator : AbstractValidator<SayRescheduleCommand>
{
    public SayRescheduleValidator(CommentModeration moderation)
    {
        RuleFor(x => x.RescheduleId).NotEmpty();
        RuleFor(x => x.Text).NotEmpty().WithName("text");
        RescheduleText.Rules(this, x => x.Text, "text", moderation);
    }
}

internal sealed class SetFederationContactValidator : AbstractValidator<SetFederationContactCommand>
{
    public SetFederationContactValidator()
    {
        RuleFor(x => x.TerritoryId).NotEmpty();
        RuleFor(x => x.Email).EmailAddress().MaximumLength(FederationContact.MaxEmailLength).When(x => !string.IsNullOrWhiteSpace(x.Email));
        RuleFor(x => x.Name).MaximumLength(FederationContact.MaxNameLength);
    }
}
