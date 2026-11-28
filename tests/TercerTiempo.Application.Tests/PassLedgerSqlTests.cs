using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Clubs;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Matches;
using TercerTiempo.Domain.Passes;
using TercerTiempo.Domain.Teams;
using TercerTiempo.Infrastructure.Persistence;
using TercerTiempo.Infrastructure.Persistence.Stores;

namespace TercerTiempo.Application.Tests;

// El libro de movimientos en SQL Server: la migración pasa al libro las ventas que ya había, el saldo y las líneas se
// calculan en la base y dos «Cobrar» a la vez del mismo club no pueden salir los dos.
public class PassLedgerSqlTests
{
    private const string BeforeLedger = "20261126170741_FrameworkErrorMessages";

    [LocalSqlFact]
    public async Task Old_sales_move_to_the_ledger_and_the_ledger_runs_on_sql_server()
    {
        var database = $"TercerTiempo_PassLedger_{Guid.NewGuid():N}";
        var options = new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(
            $"Server=localhost;Database={database};Integrated Security=True;TrustServerCertificate=True;Connect Timeout=10").Options;
        await using var db = new AppDbContext(options);
        try
        {
            await db.GetService<IMigrator>().MigrateAsync(BeforeLedger);
            // Sin usuarios, temporada ni plantilla de verdad: aquí solo importan el pase, su venta y su partido.
            await db.Database.ExecuteSqlRawAsync(
                "ALTER TABLE [Clubs] NOCHECK CONSTRAINT ALL; ALTER TABLE [Matches] NOCHECK CONSTRAINT ALL; " +
                "ALTER TABLE [MatchPasses] NOCHECK CONSTRAINT ALL; ALTER TABLE [PassSales] NOCHECK CONSTRAINT ALL");

            var now = new DateTimeOffset(2026, 11, 22, 16, 30, 0, TimeSpan.Zero);
            var club = Club.Register(Guid.NewGuid(), "CD Vallobín", now.AddDays(-30));
            var home = Team.Create("CD Vallobín", "VAL", null);
            var away = Team.Create("Real Titánico", "TIT", null);
            // Las 23:30 UTC del 22 ya son el 23 en Asturias: el concepto lleva la fecha de aquí.
            var match = Match.Schedule(Guid.NewGuid(), 1, home.Id, away.Id, new DateTimeOffset(2026, 11, 22, 23, 30, 0, TimeSpan.Zero), null, null);
            var pass = MatchPass.Create(Guid.NewGuid(), home.Id, match.Id, club.Id, true, true, false, 1000, "EUR", null, null, club.Id, now, TimeSpan.FromDays(30));
            var buyer = Guid.NewGuid();
            pass.Redeem(buyer, "Analista del Llanes", now.AddHours(1));
            var sale = PassSale.Record(pass, buyer, 60, "fake", "fake_1", now.AddHours(1));
            db.AddRange(club, home, away, match, pass, sale);
            await db.SaveChangesAsync();

            await db.Database.MigrateAsync();

            await using (var check = new AppDbContext(options))
            {
                var row = await check.PassTransactions.SingleAsync();
                Assert.Equal((PassTransactionKind.Sale, 1000, 600, 400), (row.Kind, row.GrossCents, row.ClubCents, row.PlatformCents));
                Assert.Equal((club.Id, "CD Vallobín", pass.Id, pass.Code, sale.Id), (row.ClubId, row.ClubName, row.PassId, row.PassCode, row.PassSaleId));
                Assert.Equal(("fake", "fake_1", "Analista del Llanes"), (row.Provider, row.Reference, row.ActorName));
                Assert.Equal("CD Vallobín - Real Titánico (23-11-2026) · acta interna y vídeo", row.Description);
                Assert.Equal(sale.PaidAt, row.OccurredAt);

                var account = ClubPayoutAccount.Open(club.Id, "fake", "acct_test", now);
                account.Update(PayoutAccountStatus.Active, "0000", now);
                var payout = ClubPayout.Request(account, 600, "EUR", null, "CD Vallobín", false, now.AddDays(1));
                check.AddRange(account, payout, PassTransaction.ForPayout(payout, "CD Vallobín", "Cobro a la cuenta •••• 0000"));
                await check.SaveChangesAsync();
            }

            await using (var read = new AppDbContext(options))
            {
                var ledger = new PassTransactionStore(read);
                Assert.Equal(0, (await ledger.GetBalancesAsync())[club.Id]);
                Assert.Equal(
                    [(PassTransactionKind.Sale, 600), (PassTransactionKind.Payout, -600)],
                    (await ledger.GetLinesAsync([club.Id, club.Id])).OrderBy(l => l.OccurredAt).Select(l => (l.Kind, l.ClubCents)));
                Assert.Equal(PassTransactionKind.Payout, Assert.Single(await ledger.GetInRangeAsync(new PassHistoryFilter(club.Id, now.AddDays(1), null))).Kind);
                Assert.Empty(await ledger.GetInRangeAsync(new PassHistoryFilter(Guid.NewGuid(), null, null)));

                var created = new PassHistoryFilter(club.Id, now, now.AddMinutes(1));
                Assert.Equal(pass.Id, Assert.Single(await new MatchPassStore(read).GetInRangeAsync(created)).Id);
                Assert.Equal(sale.Id, Assert.Single(await new PassSaleStore(read).GetByPassFilterAsync(created)).Id);
                Assert.Empty(await new PassSaleStore(read).GetByPassFilterAsync(created with { From = now.AddMinutes(1), Until = null }));
            }

            await using var first = new AppDbContext(options);
            await using var second = new AppDbContext(options);
            var one = await first.ClubPayoutAccounts.SingleAsync();
            var two = await second.ClubPayoutAccounts.SingleAsync();
            first.Add(ClubPayout.Request(one, 100, "EUR", null, "CD Vallobín", false, now.AddDays(2)));
            second.Add(ClubPayout.Request(two, 100, "EUR", null, "CD Vallobín", false, now.AddDays(2)));
            await first.SaveChangesAsync();
            var late = await Assert.ThrowsAsync<ConflictException>(() => second.SaveChangesAsync());
            Assert.Equal(ErrorCode.CommonConcurrentChange, late.Code);

            await using var final = new AppDbContext(options);
            Assert.Equal(2, await final.ClubPayouts.CountAsync());
        }
        finally
        {
            await db.Database.EnsureDeletedAsync();
        }
    }
}
