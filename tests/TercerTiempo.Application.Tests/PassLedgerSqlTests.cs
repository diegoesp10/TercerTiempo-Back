using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using TercerTiempo.Application.Common;
using TercerTiempo.Domain.Common.Errors;
using TercerTiempo.Domain.Passes;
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
            var paidAt = now.AddHours(1);
            var (clubId, homeId, awayId, matchId, passId, saleId) = (Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid());
            var buyer = Guid.NewGuid();
            const string code = "VALTIT221126";
            // Las 23:30 UTC del 22 ya son el 23 en Asturias: el concepto lleva la fecha de aquí.
            var kickoff = new DateTimeOffset(2026, 11, 22, 23, 30, 0, TimeSpan.Zero);
            // Con SQL y no con el modelo de hoy: las filas como las guardaba la app antes del libro. El modelo ya trae
            // columnas que llegaron después (el nombre de la cuenta a la que se manda un pase) y que esta base aún no tiene.
            await db.Database.ExecuteSqlAsync($"""
                INSERT INTO [Clubs] ([Id], [UserId], [Name], [NormalizedName], [RegisteredAt], [SheetPassPriceCents], [VideoPassPriceCents])
                VALUES ({clubId}, {Guid.NewGuid()}, N'CD Vallobín', N'CD VALLOBIN', {now.AddDays(-30)}, 0, 0);
                INSERT INTO [Teams] ([Id], [Name], [ShortName], [CrestFromClub])
                VALUES ({homeId}, N'CD Vallobín', N'VAL', 0), ({awayId}, N'Real Titánico', N'TIT', 0);
                INSERT INTO [Matches] ([Id], [SeasonId], [Matchday], [HomeTeamId], [AwayTeamId], [KickoffAt], [Status])
                VALUES ({matchId}, {Guid.NewGuid()}, 1, {homeId}, {awayId}, {kickoff}, N'Scheduled');
                INSERT INTO [MatchPasses] ([Id], [SquadId], [TeamId], [MatchId], [ClubId], [Code], [IncludesSheet], [IncludesVideo],
                    [AllowsDownload], [PriceCents], [Currency], [CreatedByClubId], [CreatedAt], [ExpiresAt], [RedeemedAt],
                    [RedeemedByUserId], [RedeemedByName])
                VALUES ({passId}, {Guid.NewGuid()}, {homeId}, {matchId}, {clubId}, {code}, 1, 1, 0, 1000, N'EUR', {clubId}, {now},
                    {now.AddDays(30)}, {paidAt}, {buyer}, N'Analista del Llanes');
                INSERT INTO [PassSales] ([Id], [PassId], [ClubId], [MatchId], [BuyerUserId], [AmountCents], [ClubSharePercent],
                    [ClubShareCents], [PlatformShareCents], [Currency], [Provider], [PaymentReference], [PaidAt])
                VALUES ({saleId}, {passId}, {clubId}, {matchId}, {buyer}, 1000, 60, 600, 400, N'EUR', N'fake', N'fake_1', {paidAt});
                """);

            await db.Database.MigrateAsync();

            await using (var check = new AppDbContext(options))
            {
                var row = await check.PassTransactions.SingleAsync();
                Assert.Equal((PassTransactionKind.Sale, 1000, 600, 400), (row.Kind, row.GrossCents, row.ClubCents, row.PlatformCents));
                Assert.Equal((clubId, "CD Vallobín", passId, code, saleId), (row.ClubId, row.ClubName, row.PassId, row.PassCode, row.PassSaleId));
                Assert.Equal(("fake", "fake_1", buyer, "Analista del Llanes"), (row.Provider, row.Reference, row.ActorUserId, row.ActorName));
                Assert.Equal("CD Vallobín - Real Titánico (23-11-2026) · acta interna y vídeo", row.Description);
                Assert.Equal(paidAt, row.OccurredAt);

                var account = ClubPayoutAccount.Open(clubId, "fake", "acct_test", now);
                account.Update(PayoutAccountStatus.Active, "0000", now);
                var payout = ClubPayout.Request(account, 600, "EUR", null, "CD Vallobín", false, now.AddDays(1));
                check.AddRange(account, payout, PassTransaction.ForPayout(payout, "CD Vallobín", "Cobro a la cuenta •••• 0000"));
                await check.SaveChangesAsync();
            }

            await using (var read = new AppDbContext(options))
            {
                var ledger = new PassTransactionStore(read);
                Assert.Equal(0, (await ledger.GetBalancesAsync())[clubId]);
                Assert.Equal(
                    [(PassTransactionKind.Sale, 600), (PassTransactionKind.Payout, -600)],
                    (await ledger.GetLinesAsync([clubId, clubId])).OrderBy(l => l.OccurredAt).Select(l => (l.Kind, l.ClubCents)));
                Assert.Equal(PassTransactionKind.Payout, Assert.Single(await ledger.GetInRangeAsync(new PassHistoryFilter(clubId, now.AddDays(1), null))).Kind);
                Assert.Empty(await ledger.GetInRangeAsync(new PassHistoryFilter(Guid.NewGuid(), null, null)));

                var created = new PassHistoryFilter(clubId, now, now.AddMinutes(1));
                var old = Assert.Single(await new MatchPassStore(read).GetInRangeAsync(created));
                Assert.Equal(passId, old.Id);
                Assert.Null(old.ForUserName);
                Assert.Equal(saleId, Assert.Single(await new PassSaleStore(read).GetByPassFilterAsync(created)).Id);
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
