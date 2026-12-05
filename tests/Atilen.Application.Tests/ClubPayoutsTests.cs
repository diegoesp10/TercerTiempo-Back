using System.Reflection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Atilen.Application.Abstractions.Identity;
using Atilen.Application.Abstractions.Videos;
using Atilen.Application.Common;
using Atilen.Application.Licensing;
using Atilen.Application.Passes;
using Atilen.Domain.Alerts;
using Atilen.Domain.Clubs;
using Atilen.Domain.Coaches;
using Atilen.Domain.Common;
using Atilen.Domain.Common.Errors;
using Atilen.Domain.Licensing;
using Atilen.Domain.Matches;
using Atilen.Domain.Passes;
using Atilen.Domain.Performances;
using Atilen.Domain.Players;
using Atilen.Domain.Squads;
using Atilen.Domain.Teams;
using Atilen.Domain.Videos;

namespace Atilen.Application.Tests;

// Saldo y cobros del club con lo ganado con los pases: «Cobrar» manda todo el saldo de una vez, el trabajo de cobros lo da
// por recibido cuando llega al banco, un rechazo lo devuelve al saldo, un corte a mitad se reintenta sin pagar dos veces y
// el saldo que lleva demasiado sin cobrarse sale solo. Sin la cuenta de cobro activa, los pases del club solo son gratis.
public class ClubPayoutsTests
{
    [Fact]
    public async Task Without_an_active_payout_account_passes_can_only_be_free()
    {
        var f = new Fixture();
        Task Check(params int?[] prices) => PassSelling.EnsurePricesAllowedAsync(f.Club.Id, prices, f.Accounts, default);

        await Check(0, null);
        Assert.Equal(ErrorCode.PassPriceNeedsPayoutAccount, (await Assert.ThrowsAsync<ConflictException>(() => Check(0, 500))).Code);

        f.Provider.AccountStatus = PayoutAccountStatus.Pending;
        await f.Onboard();
        Assert.Equal(ErrorCode.PassPricePayoutAccountPending, (await Assert.ThrowsAsync<ConflictException>(() => Check(500))).Code);

        f.Provider.AccountStatus = PayoutAccountStatus.Restricted;
        await f.Onboard();
        Assert.Equal(ErrorCode.PassPricePayoutAccountRestricted, (await Assert.ThrowsAsync<ConflictException>(() => Check(500))).Code);
        Assert.False(await PassSelling.CanChargeAsync(f.Club.Id, f.Accounts, default));

        f.Provider.AccountStatus = PayoutAccountStatus.Active;
        await f.Onboard();
        await Check(500, 1000);
        Assert.True(await PassSelling.CanChargeAsync(f.Club.Id, f.Accounts, default));
    }

    // En Production, hasta conectar Stripe Connect (Passes:SimulatedPayments = false), la pasarela simulada no abre cuentas de
    // cobro: el club no puede poner precio y sus pases solo son gratis. Con una pasarela de verdad, el ajuste no cuenta.
    [Fact]
    public async Task Without_simulated_payments_the_simulated_provider_opens_no_payout_account()
    {
        var f = new Fixture(new PassOptions { SimulatedPayments = false });

        Assert.Equal(ErrorCode.PayoutsUnavailable, (await Assert.ThrowsAsync<ConflictException>(f.Onboard)).Code);
        Assert.Null(await f.Accounts.GetByClubAsync(f.Club.Id, default));
        Assert.Equal(ErrorCode.PassPriceNeedsPayoutAccount, (await Assert.ThrowsAsync<ConflictException>(() => f.SetPrices(500, 0))).Code);
        Assert.False(await PassSelling.CanChargeAsync(f.Club.Id, f.Accounts, default));

        f.Provider.Real = true;
        await f.Onboard();
        Assert.True(await PassSelling.CanChargeAsync(f.Club.Id, f.Accounts, default));
    }

    [Fact]
    public async Task Club_prices_above_zero_wait_for_the_payout_account()
    {
        var f = new Fixture();

        Assert.Equal(ErrorCode.PassPriceNeedsPayoutAccount, (await Assert.ThrowsAsync<ConflictException>(() => f.SetPrices(500, 0))).Code);
        Assert.Equal((0, 0), (f.Club.SheetPassPriceCents, f.Club.VideoPassPriceCents));
        Assert.False((await f.SetPrices(0, 0)).CanCharge);

        await f.Onboard();
        Assert.True((await f.SetPrices(500, 1000)).CanCharge);
        Assert.Equal((500, 1000), (f.Club.SheetPassPriceCents, f.Club.VideoPassPriceCents));
    }

    [Fact]
    public async Task A_priced_pass_is_not_sold_while_the_club_cannot_charge()
    {
        var f = new Fixture();
        var shop = new Storefront(f, 800);

        Assert.False((await shop.Preview()).ClubCanCharge);
        var refused = await Assert.ThrowsAsync<ConflictException>(shop.Redeem);
        Assert.Equal(ErrorCode.PassClubCannotCharge, refused.Code);
        Assert.Equal((false, 0), (shop.Pass.IsRedeemed, shop.Charges));

        await f.Onboard();
        Assert.True((await shop.Preview()).ClubCanCharge);
        await shop.Redeem();
        Assert.Equal((true, 1), (shop.Pass.IsRedeemed, shop.Charges));
        Assert.Equal(480, (await f.View()).BalanceCents);
    }

    private static readonly DateTimeOffset Start = new(2026, 11, 28, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Cobrar_needs_the_payout_account_and_the_minimum()
    {
        var f = new Fixture();
        f.Sell(1000);

        Assert.Equal(ErrorCode.PayoutAccountRequired, (await Assert.ThrowsAsync<ConflictException>(() => f.Request())).Code);

        var link = await f.Onboard();
        Assert.Equal(PassLedger.ReturnPath, link.Url);
        var view = await f.View();
        Assert.Equal((PayoutAccountStatus.Active, "0000"), (view.Account!.Status, view.Account.BankLast4));
        Assert.Equal((600, 600, 2000), (view.BalanceCents, view.EarnedCents, view.MinPayoutCents));

        var below = await Assert.ThrowsAsync<ConflictException>(() => f.Request());
        Assert.Equal(ErrorCode.PayoutBelowMinimum, below.Code);
        Assert.Equal(["20,00 €", "6,00 €"], below.Args.Select(a => a.ToString()));
    }

    [Fact]
    public async Task Cobrar_sends_the_whole_balance_and_the_job_marks_it_paid_when_it_arrives()
    {
        var f = new Fixture();
        f.Sell(2000);
        f.Sell(2000);
        await f.Onboard();

        var view = await f.Request();
        var payout = Assert.Single(view.Payouts);
        Assert.Equal((0, 2400, 0), (view.BalanceCents, view.InTransitCents, view.PaidOutCents));
        Assert.Equal((2400, ClubPayoutStatus.InTransit, "0000"), (payout.AmountCents, payout.Status, payout.BankLast4));
        Assert.Equal(
            [(PassTransactionKind.Payout, -2400, 0), (PassTransactionKind.Sale, 1200, 2400), (PassTransactionKind.Sale, 1200, 1200)],
            view.Movements.Select(m => (m.Kind, m.ClubCents, m.BalanceAfterCents)));
        Assert.Equal(ClubPayoutStatus.InTransit, view.Movements[0].PayoutStatus);

        Assert.Equal(0, (await f.Settle()).Paid);
        f.Clock.Advance(TimeSpan.FromDays(2));
        Assert.Equal(1, (await f.Settle()).Paid);

        view = await f.View();
        Assert.Equal((0, 0, 2400), (view.BalanceCents, view.InTransitCents, view.PaidOutCents));
        Assert.Equal(ClubPayoutStatus.Paid, Assert.Single(view.Payouts).Status);
    }

    [Fact]
    public async Task A_rejected_payout_returns_its_amount_to_the_balance()
    {
        var f = new Fixture();
        f.Sell(5000);
        await f.Onboard();
        f.Provider.RejectWith = "cuenta cerrada";

        var rejected = await Assert.ThrowsAsync<ConflictException>(() => f.Request());
        Assert.Equal(ErrorCode.PayoutRejected, rejected.Code);

        var view = await f.View();
        Assert.Equal((3000, 0), (view.BalanceCents, view.InTransitCents));
        Assert.Equal((ClubPayoutStatus.Failed, "cuenta cerrada"), (Assert.Single(view.Payouts).Status, view.Payouts[0].FailureReason));
        Assert.Equal(
            [(PassTransactionKind.PayoutReturned, 3000), (PassTransactionKind.Payout, 0), (PassTransactionKind.Sale, 3000)],
            view.Movements.Select(m => (m.Kind, m.BalanceAfterCents)));
        // El cobro devuelto no pagó nada: el plazo del cobro automático sigue contando desde la venta.
        Assert.Equal(Start.AddDays(80), view.AutoPayoutOn);
    }

    [Fact]
    public async Task A_payout_left_unsent_by_a_connection_error_is_retried_without_paying_twice()
    {
        var f = new Fixture();
        f.Sell(4000);
        await f.Onboard();
        f.Provider.FailConnection = true;

        var view = await f.Request();
        Assert.Equal((0, ClubPayoutStatus.Requested), (view.BalanceCents, Assert.Single(view.Payouts).Status));

        f.Provider.FailConnection = false;
        Assert.Equal(0, (await f.Settle()).Sent);
        f.Clock.Advance(TimeSpan.FromMinutes(3));
        Assert.Equal(1, (await f.Settle()).Sent);

        Assert.Equal(ClubPayoutStatus.InTransit, Assert.Single((await f.View()).Payouts).Status);
        Assert.Equal(2, f.Provider.Orders.Count);
        Assert.Single(f.Provider.Orders.Select(o => o.PayoutId).Distinct());
    }

    [Fact]
    public async Task Balance_left_too_long_without_cobrar_goes_alone_to_the_club_account()
    {
        var f = new Fixture();
        f.Sell(1000);
        await f.Onboard();

        f.Clock.Advance(TimeSpan.FromDays(79));
        Assert.Equal(0, (await f.Settle()).Automatic);
        Assert.Equal(Start.AddDays(80), (await f.View()).AutoPayoutOn);

        f.Clock.Advance(TimeSpan.FromDays(1));
        Assert.Equal(1, (await f.Settle()).Automatic);

        var view = await f.View();
        var payout = Assert.Single(view.Payouts);
        Assert.Equal((600, true, PassLedger.AutomaticRequester), (payout.AmountCents, payout.Automatic, payout.RequestedBy));
        Assert.Equal((0, (DateTimeOffset?)null), (view.BalanceCents, view.AutoPayoutOn));
    }

    private sealed class Fixture
    {
        public Fixture(PassOptions? settings = null)
        {
            _options = Options.Create(settings ?? new PassOptions());
            Club = Club.Register(UserId, "CD Vallobín", Start);
            var club = Club;
            Clubs = Stub<IClubStore>((method, _) => method switch
            {
                nameof(IClubStore.GetByUserIdAsync) => Task.FromResult<Club?>(club),
                nameof(IClubStore.GetByIdAsync) => Task.FromResult<Club?>(club),
                nameof(IClubStore.GetByIdsAsync) => Task.FromResult<IReadOnlyList<Club>>([club]),
                _ => throw new NotSupportedException(method),
            });
            Provider = new TestProvider(Clock);
        }

        public Guid UserId { get; } = Guid.NewGuid();
        public Club Club { get; }
        public IClubStore Clubs { get; }
        public ManualClock Clock { get; } = new(Start);
        public TestProvider Provider { get; }
        public MemoryAccounts Accounts { get; } = new();
        public MemoryPayouts Payouts { get; } = new();
        public MemoryTransactions Transactions { get; } = new();
        private readonly IOptions<PassOptions> _options;

        private ICurrentUser User => new ClubUser(UserId, Club.Id);

        public void Sell(int priceCents)
        {
            var pass = MatchPass.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Club.Id, true, false, false,
                priceCents, "EUR", null, null, Club.Id, Clock.GetUtcNow(), TimeSpan.FromDays(30));
            var buyer = Guid.NewGuid();
            pass.Redeem(buyer, "Analista", Clock.GetUtcNow());
            var sale = PassSale.Record(pass, buyer, 60, "fake", $"fake_{Guid.NewGuid():N}", Clock.GetUtcNow());
            Transactions.Add(PassTransaction.ForSale(sale, pass, Club.Name, "Partido · acta interna", pass.RedeemedByName));
            Clock.Advance(TimeSpan.FromSeconds(1));
        }

        public Task<PayoutOnboardingDto> Onboard() =>
            new StartPayoutOnboardingHandler(User, Clubs, Accounts, Provider, _options, new NoSaves(), Clock).Handle(new StartPayoutOnboardingCommand(), default);

        public Task<ClubPayoutsDto> View() =>
            new GetClubPayoutsHandler(User, Clubs, Accounts, Payouts, Transactions, Provider, _options, new NoSaves(), Clock)
                .Handle(new GetClubPayoutsQuery(), default);

        public Task<ClubPayoutsDto> Request() =>
            new RequestClubPayoutHandler(User, Clubs, Accounts, Payouts, Transactions, Provider, _options, new NoSaves(), Clock,
                NullLogger<RequestClubPayoutHandler>.Instance).Handle(new RequestClubPayoutCommand(), default);

        public Task<PayoutsSettled> Settle() =>
            new SettlePayoutsHandler(Clubs, Accounts, Payouts, Transactions, Provider, _options, new NoSaves(), Clock,
                NullLogger<SettlePayoutsHandler>.Instance).Handle(new SettlePayoutsCommand(), default);

        // El club aún no tiene equipos: la lista de partidos sale vacía y solo cuentan los precios por defecto.
        public Task<ClubPassPricesDto> SetPrices(int sheet, int video) =>
            new SetClubPassPricesHandler(User, Clubs,
                Stub<ISquadStore>((m, _) => m == nameof(ISquadStore.GetByTeamIdsAsync) ? Task.FromResult<IReadOnlyList<Squad>>([]) : throw new NotSupportedException(m)),
                Stub<IMatchStore>((m, _) => throw new NotSupportedException(m)),
                Stub<ITeamStore>((m, _) => m == nameof(ITeamStore.GetByIdsAsync) ? Task.FromResult<IReadOnlyList<Team>>([]) : throw new NotSupportedException(m)),
                Stub<IPerformanceStore>((m, _) => throw new NotSupportedException(m)),
                Stub<IMatchVideoStore>((m, _) => m == nameof(IMatchVideoStore.GetBySquadsAsync) ? Task.FromResult<IReadOnlyList<MatchVideo>>([]) : throw new NotSupportedException(m)),
                Stub<IMatchPassPriceStore>((m, _) => m == nameof(IMatchPassPriceStore.GetByClubAsync) ? Task.FromResult<IReadOnlyList<MatchPassPrice>>([]) : throw new NotSupportedException(m)),
                Accounts, _options, new NoSaves(), Clock).Handle(new SetClubPassPricesCommand(sheet, video), default);
    }

    // Un pase con precio de un partido ya jugado del club y alguien de fuera que lo mira y lo canjea con la pasarela de prueba.
    private sealed class Storefront
    {
        private readonly Fixture _f;
        private readonly Squad _squad;
        private readonly Match _match;
        private readonly ICurrentUser _visitor = new Visitor(Guid.NewGuid());

        public Storefront(Fixture f, int priceCents)
        {
            _f = f;
            var teamId = Guid.NewGuid();
            var seasonId = Guid.NewGuid();
            var now = f.Clock.GetUtcNow();
            _squad = Squad.Open(teamId, seasonId, now);
            _match = Match.Schedule(seasonId, 1, teamId, Guid.NewGuid(), now.AddDays(-2), null, null);
            Pass = MatchPass.Create(_squad.Id, teamId, _match.Id, f.Club.Id, true, false, false, priceCents, "EUR", null, null, f.Club.Id,
                now, TimeSpan.FromDays(30));
        }

        public MatchPass Pass { get; }
        public int Charges { get; private set; }

        public Task<PassPreviewDto> Preview() =>
            new GetPassByCodeHandler(_visitor, Passes(), Matches(), Teams(), _f.Clubs, Stub<ICoachStore>((m, _) => throw new NotSupportedException(m)),
                _f.Accounts, _f.Clock).Handle(new GetPassByCodeQuery(Pass.Code), default);

        public Task<MyPassDto> Redeem() =>
            new RedeemPassHandler(
                _visitor, Passes(), Stub<IPassSaleStore>((m, _) => m == nameof(IPassSaleStore.Add) ? null : throw new NotSupportedException(m)),
                _f.Transactions, _f.Accounts,
                Stub<ISquadStore>((m, _) => m == nameof(ISquadStore.GetByIdAsync) ? Task.FromResult<Squad?>(_squad) : throw new NotSupportedException(m)),
                _f.Clubs, Stub<ICoachStore>((m, _) => throw new NotSupportedException(m)), Stub<IPlayerStore>((m, _) => throw new NotSupportedException(m)),
                Matches(), Teams(),
                Stub<ILicenseGate>((m, _) => m == nameof(ILicenseGate.StatusForTeamAsync) ? Task.FromResult(LicenseStatus.Active) : throw new NotSupportedException(m)),
                Stub<IPaymentGateway>((m, _) => m switch
                {
                    "get_" + nameof(IPaymentGateway.ProviderName) => "fake",
                    nameof(IPaymentGateway.ChargeAsync) => Charge(),
                    _ => throw new NotSupportedException(m),
                }),
                Stub<IAlertStore>((m, _) => throw new NotSupportedException(m)),
                Options.Create(new PassOptions()), new NoSaves(), _f.Clock).Handle(new RedeemPassCommand(Pass.Code), default);

        private Task<PaymentResult> Charge()
        {
            Charges++;
            return Task.FromResult(new PaymentResult(true, $"fake_{Guid.NewGuid():N}", null));
        }

        private IMatchPassStore Passes() =>
            Stub<IMatchPassStore>((m, _) => m == nameof(IMatchPassStore.GetByCodeAsync) ? Task.FromResult<MatchPass?>(Pass) : throw new NotSupportedException(m));

        private IMatchStore Matches() =>
            Stub<IMatchStore>((m, _) => m == nameof(IMatchStore.GetByIdAsync) ? Task.FromResult<Match?>(_match) : throw new NotSupportedException(m));

        private static ITeamStore Teams() =>
            Stub<ITeamStore>((m, _) => m == nameof(ITeamStore.GetByIdsAsync) ? Task.FromResult<IReadOnlyList<Team>>([]) : throw new NotSupportedException(m));
    }

    private sealed class Visitor(Guid userId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId => userId;
        public AccountType? AccountType => null;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => null;
    }

    private sealed class ClubUser(Guid userId, Guid clubId) : ICurrentUser
    {
        public bool IsAuthenticated => true;
        public Guid? UserId => userId;
        public AccountType? AccountType => Abstractions.Identity.AccountType.Club;
        public Guid? PlayerId => null;
        public Guid? CoachId => null;
        public Guid? ClubId => clubId;
    }

    private sealed class TestProvider(TimeProvider clock) : IClubPayoutProvider
    {
        public string? RejectWith { get; set; }
        public bool FailConnection { get; set; }
        public PayoutAccountStatus AccountStatus { get; set; } = PayoutAccountStatus.Active;
        public List<PayoutOrder> Orders { get; } = [];

        public bool Real { get; set; }

        public string Name => Real ? "stripe" : "fake";
        public bool Simulated => !Real;

        public Task<PayoutOnboardingLink> StartOnboardingAsync(Guid clubId, string? accountId, string returnPath, CancellationToken cancellationToken) =>
            Task.FromResult(new PayoutOnboardingLink(accountId ?? $"acct_{clubId:N}", returnPath));

        public Task<PayoutAccountState> GetAccountAsync(string accountId, CancellationToken cancellationToken) =>
            Task.FromResult(new PayoutAccountState(AccountStatus, "0000"));

        public Task<PayoutSendResult> SendAsync(PayoutOrder order, CancellationToken cancellationToken)
        {
            Orders.Add(order);
            if (FailConnection) throw new HttpRequestException("Sin conexión con la pasarela");
            return Task.FromResult(RejectWith is { } reason
                ? PayoutSendResult.Rejected(reason)
                : PayoutSendResult.Sent($"po_{order.PayoutId:N}", clock.GetUtcNow().AddDays(1)));
        }

        public Task<PayoutState> GetPayoutAsync(string accountId, string reference, DateTimeOffset? expectedArrivalAt, CancellationToken cancellationToken) =>
            Task.FromResult(new PayoutState(expectedArrivalAt <= clock.GetUtcNow() ? PayoutProgress.Paid : PayoutProgress.InTransit, null));
    }

    private sealed class ManualClock(DateTimeOffset now) : TimeProvider
    {
        private DateTimeOffset _now = now;
        public override DateTimeOffset GetUtcNow() => _now;
        public void Advance(TimeSpan by) => _now += by;
    }

    private sealed class NoSaves : IUnitOfWork
    {
        public Task<int> SaveChangesAsync(CancellationToken cancellationToken = default) => Task.FromResult(0);
    }

    private sealed class MemoryAccounts : IClubPayoutAccountStore
    {
        private readonly List<ClubPayoutAccount> _items = [];
        public Task<ClubPayoutAccount?> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
            Task.FromResult(_items.FirstOrDefault(a => a.ClubId == clubId));
        public Task<IReadOnlyList<ClubPayoutAccount>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ClubPayoutAccount>>(_items.ToList());
        public void Add(ClubPayoutAccount account) => _items.Add(account);
    }

    private sealed class MemoryPayouts : IClubPayoutStore
    {
        private readonly List<ClubPayout> _items = [];
        public Task<IReadOnlyList<ClubPayout>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ClubPayout>>(_items.Where(p => p.ClubId == clubId).ToList());
        public Task<IReadOnlyList<ClubPayout>> GetOpenAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ClubPayout>>(_items.Where(p => p.IsOpen).ToList());
        public Task<IReadOnlyList<ClubPayout>> GetByIdsAsync(IEnumerable<Guid> ids, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ClubPayout>>(_items.Where(p => ids.Contains(p.Id)).ToList());
        public Task<IReadOnlyList<ClubPayout>> GetAllAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<ClubPayout>>(_items.ToList());
        public void Add(ClubPayout payout) => _items.Add(payout);
    }

    private sealed class MemoryTransactions : IPassTransactionStore
    {
        private readonly List<PassTransaction> _items = [];
        public Task<IReadOnlyList<PassTransaction>> GetByClubAsync(Guid clubId, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PassTransaction>>(_items.Where(t => t.ClubId == clubId).ToList());
        public Task<IReadOnlyList<PassTransaction>> GetInRangeAsync(PassHistoryFilter filter, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PassTransaction>>(_items.ToList());
        public Task<IReadOnlyList<PassLedgerLine>> GetLinesAsync(IEnumerable<Guid> clubIds, CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyList<PassLedgerLine>>(_items.Select(t => new PassLedgerLine(t.Id, t.ClubId, t.OccurredAt, t.Kind, t.ClubCents)).ToList());
        public Task<IReadOnlyDictionary<Guid, int>> GetBalancesAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult<IReadOnlyDictionary<Guid, int>>(_items.GroupBy(t => t.ClubId).ToDictionary(g => g.Key, g => g.Sum(t => t.ClubCents)));
        public void Add(PassTransaction transaction) => _items.Add(transaction);
    }

    private static T Stub<T>(Func<string, object?[]?, object?> call) where T : class
    {
        var stub = DispatchProxy.Create<T, PlayerInvitationTests.StoreProxy>();
        ((PlayerInvitationTests.StoreProxy)(object)stub).Call = call;
        return stub;
    }
}
