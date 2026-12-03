using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Reschedules;

namespace TercerTiempo.Repository.Reschedules;

public interface IReschedulesRepository
{
    Task<MatchRescheduleViewDto> GetAsync(Guid matchId, CancellationToken cancellationToken = default);
    Task<RescheduleStampDto> GetStampAsync(Guid matchId, CancellationToken cancellationToken = default);
    Task<MyReschedulesDto> ListMineAsync(CancellationToken cancellationToken = default);
    Task<MatchRescheduleViewDto> OpenAsync(Guid matchId, RescheduleProposalRequest request, CancellationToken cancellationToken = default);
    Task<MatchRescheduleViewDto> ProposeAsync(Guid matchId, Guid rescheduleId, RescheduleProposalRequest request, CancellationToken cancellationToken = default);
    Task<MatchRescheduleViewDto> AcceptAsync(Guid matchId, Guid rescheduleId, RescheduleAcceptRequest request, CancellationToken cancellationToken = default);
    Task<MatchRescheduleViewDto> EndAsync(Guid matchId, Guid rescheduleId, RescheduleMessageRequest? request, CancellationToken cancellationToken = default);
    Task<MatchRescheduleViewDto> CancelAsync(Guid matchId, Guid rescheduleId, RescheduleCancelRequest request, CancellationToken cancellationToken = default);
    Task<MatchRescheduleViewDto> SayAsync(Guid matchId, Guid rescheduleId, RescheduleTextRequest request, CancellationToken cancellationToken = default);
    Task<MatchRescheduleViewDto> SendAsync(Guid matchId, Guid rescheduleId, CancellationToken cancellationToken = default);
    Task<MatchRescheduleViewDto> MarkPresentedAsync(Guid matchId, Guid rescheduleId, CancellationToken cancellationToken = default);

    Task<IReadOnlyList<FederationContactDto>> ListFederationContactsAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<FederationContactDto>> SetFederationContactAsync(Guid territoryId, FederationContactRequest request, CancellationToken cancellationToken = default);
}

public sealed record RescheduleProposalRequest(
    [property: Description("La fecha y hora nuevas, con su desfase (hora de España, p. ej. 2026-12-12T17:00:00+01:00). Tiene que ser posterior a ahora y distinta de la que ya tiene el partido.")]
    DateTimeOffset KickoffAt,
    [property: Description("El motivo o lo que se le quiere decir al otro equipo (opcional, hasta 1000 caracteres; sin palabras malsonantes). No se manda a la federación.")]
    string? Message);

public sealed record RescheduleAcceptRequest(
    [property: Description("La propuesta que se acepta (currentProposal.id): si entretanto ha llegado otra, 409 reschedule.proposal_changed.")]
    Guid ProposalId,
    [property: Description("Tiene que ser true: aceptar deja el acuerdo hecho y, si la liga tiene correo de la federación, lo manda.")]
    bool Confirmed);

public sealed record RescheduleMessageRequest(
    [property: Description("El motivo (opcional, hasta 1000 caracteres).")]
    string? Message);

public sealed record RescheduleCancelRequest(
    [property: Description("El motivo (opcional, hasta 1000 caracteres).")]
    string? Message,
    [property: Description("Tiene que ser true.")]
    bool Confirmed);

public sealed record RescheduleTextRequest(
    [property: Description("El mensaje (hasta 1000 caracteres, sin palabras malsonantes ni insultos).")]
    string Text);

public sealed record FederationContactRequest(
    [property: Description("El correo de la federación para los cambios de horario de las ligas de ese ámbito; vacío lo quita.")]
    string? Email,
    [property: Description("A quién va dirigido («Comité de Competición…»), opcional.")]
    string? Name);

internal sealed class ReschedulesRepository(
    IQueryHandler<GetMatchRescheduleQuery, MatchRescheduleViewDto> get,
    IQueryHandler<GetMatchRescheduleStampQuery, RescheduleStampDto> stamp,
    IQueryHandler<ListMyReschedulesQuery, MyReschedulesDto> mine,
    ICommandHandler<OpenRescheduleCommand, MatchRescheduleViewDto> open,
    ICommandHandler<ProposeRescheduleCommand, MatchRescheduleViewDto> propose,
    ICommandHandler<AcceptRescheduleCommand, MatchRescheduleViewDto> accept,
    ICommandHandler<EndRescheduleCommand, MatchRescheduleViewDto> end,
    ICommandHandler<CancelRescheduleCommand, MatchRescheduleViewDto> cancel,
    ICommandHandler<SayRescheduleCommand, MatchRescheduleViewDto> say,
    ICommandHandler<SendRescheduleCommand, MatchRescheduleViewDto> send,
    ICommandHandler<MarkReschedulePresentedCommand, MatchRescheduleViewDto> presented,
    IQueryHandler<ListFederationContactsQuery, IReadOnlyList<FederationContactDto>> contacts,
    ICommandHandler<SetFederationContactCommand, IReadOnlyList<FederationContactDto>> setContact) : IReschedulesRepository
{
    public Task<MatchRescheduleViewDto> GetAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        get.Handle(new GetMatchRescheduleQuery(matchId), cancellationToken);

    public Task<RescheduleStampDto> GetStampAsync(Guid matchId, CancellationToken cancellationToken = default) =>
        stamp.Handle(new GetMatchRescheduleStampQuery(matchId), cancellationToken);

    public Task<MyReschedulesDto> ListMineAsync(CancellationToken cancellationToken = default) =>
        mine.Handle(new ListMyReschedulesQuery(), cancellationToken);

    public Task<MatchRescheduleViewDto> OpenAsync(Guid matchId, RescheduleProposalRequest request, CancellationToken cancellationToken = default) =>
        open.Handle(new OpenRescheduleCommand(matchId, request.KickoffAt, request.Message), cancellationToken);

    public Task<MatchRescheduleViewDto> ProposeAsync(Guid matchId, Guid rescheduleId, RescheduleProposalRequest request, CancellationToken cancellationToken = default) =>
        propose.Handle(new ProposeRescheduleCommand(matchId, rescheduleId, request.KickoffAt, request.Message), cancellationToken);

    public Task<MatchRescheduleViewDto> AcceptAsync(Guid matchId, Guid rescheduleId, RescheduleAcceptRequest request, CancellationToken cancellationToken = default) =>
        accept.Handle(new AcceptRescheduleCommand(matchId, rescheduleId, request.ProposalId, request.Confirmed), cancellationToken);

    public Task<MatchRescheduleViewDto> EndAsync(Guid matchId, Guid rescheduleId, RescheduleMessageRequest? request, CancellationToken cancellationToken = default) =>
        end.Handle(new EndRescheduleCommand(matchId, rescheduleId, request?.Message), cancellationToken);

    public Task<MatchRescheduleViewDto> CancelAsync(Guid matchId, Guid rescheduleId, RescheduleCancelRequest request, CancellationToken cancellationToken = default) =>
        cancel.Handle(new CancelRescheduleCommand(matchId, rescheduleId, request.Message, request.Confirmed), cancellationToken);

    public Task<MatchRescheduleViewDto> SayAsync(Guid matchId, Guid rescheduleId, RescheduleTextRequest request, CancellationToken cancellationToken = default) =>
        say.Handle(new SayRescheduleCommand(matchId, rescheduleId, request.Text), cancellationToken);

    public Task<MatchRescheduleViewDto> SendAsync(Guid matchId, Guid rescheduleId, CancellationToken cancellationToken = default) =>
        send.Handle(new SendRescheduleCommand(matchId, rescheduleId), cancellationToken);

    public Task<MatchRescheduleViewDto> MarkPresentedAsync(Guid matchId, Guid rescheduleId, CancellationToken cancellationToken = default) =>
        presented.Handle(new MarkReschedulePresentedCommand(matchId, rescheduleId), cancellationToken);

    public Task<IReadOnlyList<FederationContactDto>> ListFederationContactsAsync(CancellationToken cancellationToken = default) =>
        contacts.Handle(new ListFederationContactsQuery(), cancellationToken);

    public Task<IReadOnlyList<FederationContactDto>> SetFederationContactAsync(Guid territoryId, FederationContactRequest request, CancellationToken cancellationToken = default) =>
        setContact.Handle(new SetFederationContactCommand(territoryId, request.Email, request.Name), cancellationToken);
}
