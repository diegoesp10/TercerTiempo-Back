using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClubPayouts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ClubPayoutAccounts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClubId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ProviderAccountId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    BankLast4 = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActivatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastPayoutAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClubPayoutAccounts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ClubPayoutAccounts_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ClubPayouts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClubId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AmountCents = table.Column<int>(type: "int", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Automatic = table.Column<bool>(type: "bit", nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    ProviderReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    BankLast4 = table.Column<string>(type: "nvarchar(4)", maxLength: 4, nullable: true),
                    RequestedByUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    RequestedByName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    RequestedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ExpectedArrivalAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    PaidAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FailedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FailureReason = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ClubPayouts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PassTransactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ClubId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClubName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: false),
                    PassId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PassCode = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    PassSaleId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    PayoutId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    GrossCents = table.Column<int>(type: "int", nullable: false),
                    ClubCents = table.Column<int>(type: "int", nullable: false),
                    PlatformCents = table.Column<int>(type: "int", nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ActorUserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ActorName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PassTransactions", x => x.Id);
                });

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "payout.account_pending", "es", "La pasarela de pagos aún está revisando la cuenta de cobro del club: podrás cobrar en cuanto la active." },
                    { "payout.account_required", "es", "Da de alta la cuenta de cobro del club para poder cobrar lo acumulado." },
                    { "payout.account_restricted", "es", "La pasarela de pagos necesita más datos de la cuenta de cobro del club: complétalos para poder cobrar." },
                    { "payout.below_minimum", "es", "Se puede cobrar a partir de {0}; ahora hay {1} acumulados." },
                    { "payout.rejected", "es", "La pasarela de pagos no ha aceptado el cobro ({0}): el importe sigue en el saldo del club." }
                });

            migrationBuilder.CreateIndex(
                name: "IX_ClubPayoutAccounts_ClubId",
                table: "ClubPayoutAccounts",
                column: "ClubId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ClubPayouts_ClubId",
                table: "ClubPayouts",
                column: "ClubId");

            migrationBuilder.CreateIndex(
                name: "IX_ClubPayouts_Status",
                table: "ClubPayouts",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_PassTransactions_ClubId_OccurredAt",
                table: "PassTransactions",
                columns: new[] { "ClubId", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PassTransactions_OccurredAt",
                table: "PassTransactions",
                column: "OccurredAt");

            migrationBuilder.CreateIndex(
                name: "IX_PassTransactions_PassSaleId",
                table: "PassTransactions",
                column: "PassSaleId",
                unique: true,
                filter: "[PassSaleId] IS NOT NULL");

            // Las ventas que ya había pasan al libro de movimientos: cada una suma su parte al saldo de su club, con los
            // nombres de ahora (el libro nace hoy) y la fecha del partido en la hora de aquí.
            migrationBuilder.Sql("""
                INSERT INTO [PassTransactions] ([Id], [OccurredAt], [Kind], [ClubId], [ClubName], [Description], [PassId], [PassCode],
                    [PassSaleId], [PayoutId], [GrossCents], [ClubCents], [PlatformCents], [Currency], [Provider], [Reference],
                    [ActorUserId], [ActorName])
                SELECT NEWID(), s.[PaidAt], N'Sale', s.[ClubId], LEFT(COALESCE(c.[Name], N'Club'), 150),
                    LEFT(CONCAT(
                        CASE WHEN m.[Id] IS NULL THEN N'Pase'
                             ELSE CONCAT(COALESCE(ht.[Name], N'Local'), N' - ', COALESCE(aw.[Name], N'Visitante'),
                                  N' (', FORMAT(m.[KickoffAt] AT TIME ZONE 'Romance Standard Time', 'dd-MM-yyyy'), N')') END,
                        N' · ',
                        CASE WHEN p.[IncludesSheet] = 1 AND p.[IncludesVideo] = 1 THEN N'acta interna y vídeo'
                             WHEN p.[IncludesSheet] = 1 THEN N'acta interna'
                             ELSE N'vídeo' END), 300),
                    s.[PassId], p.[Code], s.[Id], NULL, s.[AmountCents], s.[ClubShareCents], s.[PlatformShareCents], s.[Currency],
                    s.[Provider], s.[PaymentReference], s.[BuyerUserId], p.[RedeemedByName]
                FROM [PassSales] s
                LEFT JOIN [MatchPasses] p ON p.[Id] = s.[PassId]
                LEFT JOIN [Clubs] c ON c.[Id] = s.[ClubId]
                LEFT JOIN [Matches] m ON m.[Id] = s.[MatchId]
                LEFT JOIN [Teams] ht ON ht.[Id] = m.[HomeTeamId]
                LEFT JOIN [Teams] aw ON aw.[Id] = m.[AwayTeamId]
                WHERE NOT EXISTS (SELECT 1 FROM [PassTransactions] t WHERE t.[PassSaleId] = s.[Id]);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ClubPayoutAccounts");

            migrationBuilder.DropTable(
                name: "ClubPayouts");

            migrationBuilder.DropTable(
                name: "PassTransactions");

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "payout.account_pending", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "payout.account_required", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "payout.account_restricted", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "payout.below_minimum", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "payout.rejected", "es" });
        }
    }
}
