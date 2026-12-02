using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VideoStorageQuota : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "IncludedStorageGb",
                table: "LicensingSettings",
                type: "int",
                nullable: false,
                defaultValue: 50);

            migrationBuilder.AddColumn<int>(
                name: "MaxStoragePacks",
                table: "LicensingSettings",
                type: "int",
                nullable: false,
                defaultValue: 40);

            migrationBuilder.AddColumn<int>(
                name: "StoragePackGb",
                table: "LicensingSettings",
                type: "int",
                nullable: false,
                defaultValue: 50);

            migrationBuilder.AddColumn<int>(
                name: "StoragePacks",
                table: "LicensePayments",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "NextStoragePacks",
                table: "AccountLicenses",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "StoragePacks",
                table: "AccountLicenses",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "license.storage_club_only", "es", "El espacio de vídeo va con la licencia de club." },
                    { "license.storage_contract_required", "es", "El espacio de vídeo se amplía una vez contratada la licencia de club; durante la prueba tienes el espacio que incluye." },
                    { "license.storage_packs_range", "es", "Un club puede tener entre 0 y {0} ampliaciones de espacio." },
                    { "license.storage_too_small", "es", "Los vídeos del club ocupan {0} y el espacio se quedaría en {1}. Borra vídeos antes de reducirlo." },
                    { "video.club_required", "es", "Los vídeos se guardan en el espacio del club: este equipo no tiene un club en Tercer Tiempo." },
                    { "video.club_storage_full", "es", "El vídeo ocupa {0} y al club le quedan {1} libres de {2}. Borra vídeos que ya no necesitéis o amplía el espacio desde la licencia del club." }
                });

            migrationBuilder.InsertData(
                table: "LicensePrices",
                columns: new[] { "Id", "Item", "MonthlyPriceCents", "SettingsId", "StripeMonthlyPriceId", "StripeYearlyPriceId", "YearlyPriceCents" },
                values: new object[] { new Guid("01a16f00-0000-7000-8000-000000000015"), "StoragePack", 150, new Guid("01a16f00-0000-7000-8000-000000000001"), null, null, 1500 });

            migrationBuilder.UpdateData(
                table: "LicensingSettings",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000001"),
                columns: new[] { "IncludedStorageGb", "MaxStoragePacks", "StoragePackGb" },
                values: new object[] { 50, 40, 50 });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.storage_club_only", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.storage_contract_required", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.storage_packs_range", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.storage_too_small", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "video.club_required", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "video.club_storage_full", "es" });

            migrationBuilder.DeleteData(
                table: "LicensePrices",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000015"));

            migrationBuilder.DropColumn(
                name: "IncludedStorageGb",
                table: "LicensingSettings");

            migrationBuilder.DropColumn(
                name: "MaxStoragePacks",
                table: "LicensingSettings");

            migrationBuilder.DropColumn(
                name: "StoragePackGb",
                table: "LicensingSettings");

            migrationBuilder.DropColumn(
                name: "StoragePacks",
                table: "LicensePayments");

            migrationBuilder.DropColumn(
                name: "NextStoragePacks",
                table: "AccountLicenses");

            migrationBuilder.DropColumn(
                name: "StoragePacks",
                table: "AccountLicenses");
        }
    }
}
