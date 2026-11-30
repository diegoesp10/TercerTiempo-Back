using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PassPriceNeedsPayoutAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "pass.club_cannot_charge", "es", "El club no puede cobrar pases ahora mismo porque su cuenta de cobro no está activa. Pídele que la revise o que te dé el pase gratis." },
                    { "pass.price_needs_payout_account", "es", "Para poner precio a los pases, el club tiene que dar de alta su cuenta de cobro (en «Pases» → «Cobros»). Mientras tanto, solo se pueden dar pases gratis." },
                    { "pass.price_payout_account_pending", "es", "La pasarela de pagos aún está revisando la cuenta de cobro del club: hasta que la active, solo se pueden dar pases gratis." },
                    { "pass.price_payout_account_restricted", "es", "La pasarela de pagos necesita más datos de la cuenta de cobro del club: hasta completarlos (en «Pases» → «Cobros»), solo se pueden dar pases gratis." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.club_cannot_charge", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.price_needs_payout_account", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.price_payout_account_pending", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.price_payout_account_restricted", "es" });
        }
    }
}
