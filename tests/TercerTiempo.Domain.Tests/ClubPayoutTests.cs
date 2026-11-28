using TercerTiempo.Domain.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Passes;

namespace TercerTiempo.Domain.Tests;

public class ClubPayoutTests
{
    private static ClubPayoutAccount ActiveAccount()
    {
        var account = ClubPayoutAccount.Open(Guid.NewGuid(), "fake", "acct_test", TestData.Now);
        account.Update(PayoutAccountStatus.Active, "0000", TestData.Now);
        return account;
    }

    [Fact]
    public void Account_starts_pending_and_only_an_active_one_receives_payouts()
    {
        var account = ClubPayoutAccount.Open(Guid.NewGuid(), "fake", "acct_test", TestData.Now);
        Assert.Equal(PayoutAccountStatus.Pending, account.Status);
        Assert.Equal(ErrorCode.PayoutAccountPending,
            Assert.Throws<DomainException>(() => ClubPayout.Request(account, 2000, "EUR", null, "Club", false, TestData.Now)).Code);

        Assert.True(account.Update(PayoutAccountStatus.Active, "1234", TestData.Now.AddMinutes(1)));
        Assert.False(account.Update(PayoutAccountStatus.Active, "1234", TestData.Now.AddMinutes(2)));
        Assert.Equal(TestData.Now.AddMinutes(1), account.ActivatedAt);

        account.Update(PayoutAccountStatus.Restricted, null, TestData.Now.AddDays(1));
        Assert.Equal("1234", account.BankLast4);
        Assert.Equal(ErrorCode.PayoutAccountRestricted,
            Assert.Throws<DomainException>(() => ClubPayout.Request(account, 2000, "EUR", null, "Club", false, TestData.Now)).Code);
    }

    [Fact]
    public void Payout_goes_from_requested_to_in_transit_to_paid_and_repeating_a_step_changes_nothing()
    {
        var account = ActiveAccount();
        var payout = ClubPayout.Request(account, 2500, "EUR", Guid.NewGuid(), "CD Vallobín", false, TestData.Now);
        Assert.Equal((ClubPayoutStatus.Requested, "0000", TestData.Now), (payout.Status, payout.BankLast4, account.LastPayoutAt));
        Assert.Throws<DomainException>(() => ClubPayout.Request(account, 0, "EUR", null, "Club", false, TestData.Now));

        payout.MarkSent("po_1", TestData.Now.AddDays(2), TestData.Now);
        payout.MarkSent("po_1", TestData.Now.AddDays(2), TestData.Now.AddMinutes(5));
        Assert.Equal((ClubPayoutStatus.InTransit, "po_1"), (payout.Status, payout.ProviderReference));

        payout.MarkPaid(TestData.Now.AddDays(2));
        payout.MarkPaid(TestData.Now.AddDays(3));
        Assert.Equal((ClubPayoutStatus.Paid, TestData.Now.AddDays(2)), (payout.Status, payout.PaidAt));
        Assert.Throws<InvalidOperationException>(() => payout.MarkFailed("tarde", TestData.Now.AddDays(4)));
    }

    [Fact]
    public void A_failed_payout_fails_once_and_its_amount_goes_back_to_the_balance()
    {
        var payout = ClubPayout.Request(ActiveAccount(), 3000, "EUR", null, "Cobro automático", true, TestData.Now);
        var debit = PassTransaction.ForPayout(payout, "CD Vallobín", "Cobro automático a la cuenta •••• 0000");
        Assert.Equal((PassTransactionKind.Payout, -3000, 0), (debit.Kind, debit.ClubCents, debit.PlatformCents));
        Assert.Throws<InvalidOperationException>(() => PassTransaction.ForReturnedPayout(payout, "CD Vallobín", "Devuelto", TestData.Now));

        Assert.True(payout.MarkFailed("cuenta cerrada", TestData.Now.AddDays(1)));
        Assert.False(payout.MarkFailed("otra vez", TestData.Now.AddDays(2)));
        Assert.Equal("cuenta cerrada", payout.FailureReason);

        var credit = PassTransaction.ForReturnedPayout(payout, "CD Vallobín", "Cobro devuelto al saldo: cuenta cerrada", TestData.Now.AddDays(1));
        Assert.Equal((PassTransactionKind.PayoutReturned, 3000), (credit.Kind, credit.ClubCents));
        Assert.Equal(0, debit.ClubCents + credit.ClubCents);
    }

    [Fact]
    public void A_sale_adds_the_club_share_to_its_balance_and_keeps_the_names_of_then()
    {
        var pass = MatchPass.Create(Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), true, true, false,
            1000, "EUR", null, null, Guid.NewGuid(), TestData.Now, TimeSpan.FromDays(30));
        var buyer = Guid.NewGuid();
        pass.Redeem(buyer, "Analista del Llanes", TestData.Now.AddHours(1));
        var sale = PassSale.Record(pass, buyer, 60, "fake", "fake_1", TestData.Now.AddHours(1));

        var row = PassTransaction.ForSale(sale, pass, "CD Vallobín", "CD Vallobín - Real Titánico (22-11-2026) · acta interna y vídeo", pass.RedeemedByName);

        Assert.Equal((PassTransactionKind.Sale, 1000, 600, 400), (row.Kind, row.GrossCents, row.ClubCents, row.PlatformCents));
        Assert.Equal((pass.Code, sale.Id, "Analista del Llanes", "fake_1"), (row.PassCode, row.PassSaleId, row.ActorName, row.Reference));
        Assert.Equal(sale.PaidAt, row.OccurredAt);
    }
}
