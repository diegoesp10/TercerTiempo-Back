using System.ComponentModel;
using TercerTiempo.Application.Abstractions.Messaging;
using TercerTiempo.Application.Passes;

namespace TercerTiempo.Repository.Passes;

public interface IPassesRepository
{
    Task<MatchPassesDto> ListMatchPassesAsync(Guid squadId, Guid matchId, CancellationToken cancellationToken = default);
    Task<MatchPassDto> CreateMatchPassAsync(Guid squadId, Guid matchId, CreateMatchPassRequest request, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<PassRecipientDto>> SearchRecipientsAsync(Guid squadId, string? q, CancellationToken cancellationToken = default);
    Task<MatchPassesDto> RevokeMatchPassAsync(Guid squadId, Guid matchId, Guid passId, CancellationToken cancellationToken = default);
    Task<PassPreviewDto> GetByCodeAsync(string code, CancellationToken cancellationToken = default);
    Task<MyPassDto> RedeemAsync(string code, CancellationToken cancellationToken = default);
    Task<MyPassesDto> ListMineAsync(CancellationToken cancellationToken = default);
    Task<GivenPassesDto> ListGivenAsync(CancellationToken cancellationToken = default);
    Task<IReadOnlyList<GiveableSquadDto>> ListGiveableAsync(CancellationToken cancellationToken = default);
    Task<MyPassRequestDto> CreateRequestAsync(PassAccessRequest request, CancellationToken cancellationToken = default);
    Task<bool> CancelRequestAsync(Guid requestId, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ClubPassRequestDto>> ListClubRequestsAsync(CancellationToken cancellationToken = default);
    Task<ClubPassRequestDto> ApproveRequestAsync(Guid requestId, ApprovePassRequest request, CancellationToken cancellationToken = default);
    Task<ClubPassRequestDto> RejectRequestAsync(Guid requestId, CancellationToken cancellationToken = default);
    Task<ClubPassPricesDto> GetClubPricesAsync(CancellationToken cancellationToken = default);
    Task<ClubPassPricesDto> SetClubPricesAsync(ClubPassPricesRequest request, CancellationToken cancellationToken = default);
    Task<MatchPassPriceDto> SetMatchPriceAsync(Guid squadId, Guid matchId, MatchPassPriceRequest request, CancellationToken cancellationToken = default);
    Task<PassEarningsDto> GetClubEarningsAsync(CancellationToken cancellationToken = default);
    Task<PlatformPassEarningsDto> GetPlatformEarningsAsync(CancellationToken cancellationToken = default);
    Task<ClubPayoutsDto> GetClubPayoutsAsync(CancellationToken cancellationToken = default);
    Task<PayoutOnboardingDto> StartPayoutOnboardingAsync(CancellationToken cancellationToken = default);
    Task<ClubPayoutsDto> RequestPayoutAsync(CancellationToken cancellationToken = default);
    Task<PassHistoryDto> GetPassHistoryAsync(Guid? clubId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default);
    Task<PassTransactionsDto> GetPassTransactionsAsync(Guid? clubId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default);
}

public sealed record CreateMatchPassRequest(
    [property: Description("El pase abre el acta interna del partido.")]
    bool IncludesSheet,
    [property: Description("El pase abre los vídeos del partido.")]
    bool IncludesVideo,
    [property: Description("Además de verlos, puede descargar los archivos (solo con vídeo).")]
    bool AllowsDownload,
    [property: Description("Precio en céntimos; si no se indica, el del club para este partido. 0 = gratis.")]
    int? PriceCents,
    [property: Description("Para quién es (nota interna del club); no limita quién lo canjea.")]
    string? Recipient,
    [property: Description("Mandarlo a una cuenta de la app (kind Club, Coach o Player, con el id que da GET /api/squads/{squadId}/pass-recipients): solo ella podrá canjearlo y le llega un aviso. Sin él, lo canjea quien tenga el código.")]
    PassRecipientRef? SendTo = null);

public sealed record PassAccessRequest(
    Guid SquadId,
    Guid MatchId,
    bool WantsSheet,
    bool WantsVideo,
    [property: Description("Mensaje opcional para el club (máximo 300 caracteres).")]
    string? Message);

public sealed record ApprovePassRequest(
    bool IncludesSheet,
    bool IncludesVideo,
    bool AllowsDownload,
    [property: Description("Precio en céntimos; si no se indica, el del club para este partido.")]
    int? PriceCents);

public sealed record ClubPassPricesRequest(
    [property: Description("Precio por defecto del acta interna de un partido, en céntimos (0 = gratis).")]
    int SheetPriceCents,
    [property: Description("Precio por defecto de los vídeos de un partido, en céntimos (0 = gratis).")]
    int VideoPriceCents);

public sealed record MatchPassPriceRequest(
    [property: Description("Precio del acta de este partido en céntimos; null = el del club.")]
    int? SheetPriceCents,
    [property: Description("Precio del vídeo de este partido en céntimos; null = el del club.")]
    int? VideoPriceCents);

internal sealed class PassesRepository(
    IQueryHandler<ListMatchPassesQuery, MatchPassesDto> listMatchPasses,
    ICommandHandler<CreateMatchPassCommand, MatchPassDto> createMatchPass,
    IQueryHandler<SearchPassRecipientsQuery, IReadOnlyList<PassRecipientDto>> searchRecipients,
    ICommandHandler<RevokeMatchPassCommand, MatchPassesDto> revokeMatchPass,
    IQueryHandler<GetPassByCodeQuery, PassPreviewDto> getByCode,
    ICommandHandler<RedeemPassCommand, MyPassDto> redeem,
    IQueryHandler<ListMyPassesQuery, MyPassesDto> listMine,
    IQueryHandler<ListGivenPassesQuery, GivenPassesDto> listGiven,
    IQueryHandler<ListGiveableMatchesQuery, IReadOnlyList<GiveableSquadDto>> listGiveable,
    ICommandHandler<CreatePassRequestCommand, MyPassRequestDto> createRequest,
    ICommandHandler<CancelPassRequestCommand, bool> cancelRequest,
    IQueryHandler<ListClubPassRequestsQuery, IReadOnlyList<ClubPassRequestDto>> listClubRequests,
    ICommandHandler<ApprovePassRequestCommand, ClubPassRequestDto> approveRequest,
    ICommandHandler<RejectPassRequestCommand, ClubPassRequestDto> rejectRequest,
    IQueryHandler<GetClubPassPricesQuery, ClubPassPricesDto> getClubPrices,
    ICommandHandler<SetClubPassPricesCommand, ClubPassPricesDto> setClubPrices,
    ICommandHandler<SetMatchPassPriceCommand, MatchPassPriceDto> setMatchPrice,
    IQueryHandler<GetClubPassEarningsQuery, PassEarningsDto> getClubEarnings,
    IQueryHandler<GetPlatformPassEarningsQuery, PlatformPassEarningsDto> getPlatformEarnings,
    IQueryHandler<GetClubPayoutsQuery, ClubPayoutsDto> getClubPayouts,
    ICommandHandler<StartPayoutOnboardingCommand, PayoutOnboardingDto> startPayoutOnboarding,
    ICommandHandler<RequestClubPayoutCommand, ClubPayoutsDto> requestPayout,
    IQueryHandler<GetPassHistoryQuery, PassHistoryDto> getPassHistory,
    IQueryHandler<GetPassTransactionsQuery, PassTransactionsDto> getPassTransactions) : IPassesRepository
{
    public Task<MatchPassesDto> ListMatchPassesAsync(Guid squadId, Guid matchId, CancellationToken cancellationToken = default) =>
        listMatchPasses.Handle(new ListMatchPassesQuery(squadId, matchId), cancellationToken);

    public Task<MatchPassDto> CreateMatchPassAsync(Guid squadId, Guid matchId, CreateMatchPassRequest request, CancellationToken cancellationToken = default) =>
        createMatchPass.Handle(new CreateMatchPassCommand(
            squadId, matchId, request.IncludesSheet, request.IncludesVideo, request.AllowsDownload, request.PriceCents, request.Recipient,
            request.SendTo), cancellationToken);

    public Task<IReadOnlyList<PassRecipientDto>> SearchRecipientsAsync(Guid squadId, string? q, CancellationToken cancellationToken = default) =>
        searchRecipients.Handle(new SearchPassRecipientsQuery(squadId, q), cancellationToken);

    public Task<MatchPassesDto> RevokeMatchPassAsync(Guid squadId, Guid matchId, Guid passId, CancellationToken cancellationToken = default) =>
        revokeMatchPass.Handle(new RevokeMatchPassCommand(squadId, matchId, passId), cancellationToken);

    public Task<PassPreviewDto> GetByCodeAsync(string code, CancellationToken cancellationToken = default) =>
        getByCode.Handle(new GetPassByCodeQuery(code), cancellationToken);

    public Task<MyPassDto> RedeemAsync(string code, CancellationToken cancellationToken = default) =>
        redeem.Handle(new RedeemPassCommand(code), cancellationToken);

    public Task<MyPassesDto> ListMineAsync(CancellationToken cancellationToken = default) =>
        listMine.Handle(new ListMyPassesQuery(), cancellationToken);

    public Task<GivenPassesDto> ListGivenAsync(CancellationToken cancellationToken = default) =>
        listGiven.Handle(new ListGivenPassesQuery(), cancellationToken);

    public Task<IReadOnlyList<GiveableSquadDto>> ListGiveableAsync(CancellationToken cancellationToken = default) =>
        listGiveable.Handle(new ListGiveableMatchesQuery(), cancellationToken);

    public Task<MyPassRequestDto> CreateRequestAsync(PassAccessRequest request, CancellationToken cancellationToken = default) =>
        createRequest.Handle(new CreatePassRequestCommand(request.SquadId, request.MatchId, request.WantsSheet, request.WantsVideo, request.Message), cancellationToken);

    public Task<bool> CancelRequestAsync(Guid requestId, CancellationToken cancellationToken = default) =>
        cancelRequest.Handle(new CancelPassRequestCommand(requestId), cancellationToken);

    public Task<IReadOnlyList<ClubPassRequestDto>> ListClubRequestsAsync(CancellationToken cancellationToken = default) =>
        listClubRequests.Handle(new ListClubPassRequestsQuery(), cancellationToken);

    public Task<ClubPassRequestDto> ApproveRequestAsync(Guid requestId, ApprovePassRequest request, CancellationToken cancellationToken = default) =>
        approveRequest.Handle(new ApprovePassRequestCommand(
            requestId, request.IncludesSheet, request.IncludesVideo, request.AllowsDownload, request.PriceCents), cancellationToken);

    public Task<ClubPassRequestDto> RejectRequestAsync(Guid requestId, CancellationToken cancellationToken = default) =>
        rejectRequest.Handle(new RejectPassRequestCommand(requestId), cancellationToken);

    public Task<ClubPassPricesDto> GetClubPricesAsync(CancellationToken cancellationToken = default) =>
        getClubPrices.Handle(new GetClubPassPricesQuery(), cancellationToken);

    public Task<ClubPassPricesDto> SetClubPricesAsync(ClubPassPricesRequest request, CancellationToken cancellationToken = default) =>
        setClubPrices.Handle(new SetClubPassPricesCommand(request.SheetPriceCents, request.VideoPriceCents), cancellationToken);

    public Task<MatchPassPriceDto> SetMatchPriceAsync(Guid squadId, Guid matchId, MatchPassPriceRequest request, CancellationToken cancellationToken = default) =>
        setMatchPrice.Handle(new SetMatchPassPriceCommand(squadId, matchId, request.SheetPriceCents, request.VideoPriceCents), cancellationToken);

    public Task<PassEarningsDto> GetClubEarningsAsync(CancellationToken cancellationToken = default) =>
        getClubEarnings.Handle(new GetClubPassEarningsQuery(), cancellationToken);

    public Task<PlatformPassEarningsDto> GetPlatformEarningsAsync(CancellationToken cancellationToken = default) =>
        getPlatformEarnings.Handle(new GetPlatformPassEarningsQuery(), cancellationToken);

    public Task<ClubPayoutsDto> GetClubPayoutsAsync(CancellationToken cancellationToken = default) =>
        getClubPayouts.Handle(new GetClubPayoutsQuery(), cancellationToken);

    public Task<PayoutOnboardingDto> StartPayoutOnboardingAsync(CancellationToken cancellationToken = default) =>
        startPayoutOnboarding.Handle(new StartPayoutOnboardingCommand(), cancellationToken);

    public Task<ClubPayoutsDto> RequestPayoutAsync(CancellationToken cancellationToken = default) =>
        requestPayout.Handle(new RequestClubPayoutCommand(), cancellationToken);

    public Task<PassHistoryDto> GetPassHistoryAsync(Guid? clubId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default) =>
        getPassHistory.Handle(new GetPassHistoryQuery(clubId, from, to), cancellationToken);

    public Task<PassTransactionsDto> GetPassTransactionsAsync(Guid? clubId, DateOnly? from, DateOnly? to, CancellationToken cancellationToken = default) =>
        getPassTransactions.Handle(new GetPassTransactionsQuery(clubId, from, to), cancellationToken);
}
