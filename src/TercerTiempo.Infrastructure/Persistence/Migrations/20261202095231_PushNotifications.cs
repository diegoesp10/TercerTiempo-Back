using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PushNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PushedAt",
                table: "Alerts",
                type: "datetimeoffset",
                nullable: true);

            // Los avisos que ya había no salen como notificación al publicar esta versión: cuentan como despachados.
            migrationBuilder.Sql("UPDATE [Alerts] SET [PushedAt] = [CreatedAt] WHERE [PushedAt] IS NULL;");

            migrationBuilder.CreateTable(
                name: "PushDevices",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Endpoint = table.Column<string>(type: "varchar(1000)", unicode: false, maxLength: 1000, nullable: false, collation: "Latin1_General_BIN2"),
                    P256dh = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    Auth = table.Column<string>(type: "varchar(200)", unicode: false, maxLength: 200, nullable: false),
                    Label = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastPushAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Failures = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PushDevices", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PushDevices_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PushSettings",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MutedKinds = table.Column<string>(type: "varchar(600)", unicode: false, maxLength: 600, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PushSettings", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PushSettings_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "CookieDefinitions",
                columns: new[] { "Id", "Category", "Duration", "Name", "Provider", "Purpose", "SortOrder", "Storage" },
                values: new object[,]
                {
                    { new Guid("01a16f00-0000-7000-8000-000000000120"), "Necessary", "Hasta que borres los datos del sitio en tu navegador", "sw.js", "Tercer Tiempo", "Programa de la web que el navegador deja instalado: permite añadir Tercer Tiempo a la pantalla de inicio como una app y recibir las notificaciones que actives. Solo guarda la página que sale cuando no hay conexión; no guarda datos tuyos ni lo que haces.", 90, "ServiceWorker" },
                    { new Guid("01a16f00-0000-7000-8000-000000000121"), "Preferences", "Hasta que las desactives, salgas de tu cuenta o quites el dispositivo en los ajustes", "push-subscription", "Tercer Tiempo", "Solo si activas las notificaciones: la suscripción de tu navegador a su servicio de notificaciones (Google, Mozilla, Apple o Microsoft, según el navegador) y las claves para cifrarlas, de modo que ese servicio no puede leerlas. Tercer Tiempo guarda la misma suscripción unida a tu cuenta para mandarte tus avisos.", 90, "PushSubscription" }
                });

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "push.device_not_found", "es", "Ese dispositivo no está entre los que reciben las notificaciones de tu cuenta." },
                    { "push.kind_invalid", "es", "Ese tipo de aviso no existe." },
                    { "push.no_device", "es", "Activa primero las notificaciones en este dispositivo." },
                    { "push.not_configured", "es", "Las notificaciones push no están disponibles en este servidor." },
                    { "push.service_not_allowed", "es", "Tu navegador usa un servicio de notificaciones que Tercer Tiempo no admite. Prueba con Chrome, Edge, Firefox o Safari." },
                    { "push.subscription_invalid", "es", "La suscripción del navegador a las notificaciones no es válida. Desactívalas y vuelve a activarlas." },
                    { "push.test_too_soon", "es", "Acabas de enviar una notificación de prueba. Espera unos segundos para mandar otra." }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_PushPending",
                table: "Alerts",
                column: "CreatedAt",
                filter: "[PushedAt] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PushDevices_Endpoint",
                table: "PushDevices",
                column: "Endpoint",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PushDevices_UserId",
                table: "PushDevices",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_PushSettings_UserId",
                table: "PushSettings",
                column: "UserId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PushDevices");

            migrationBuilder.DropTable(
                name: "PushSettings");

            migrationBuilder.DropIndex(
                name: "IX_Alerts_PushPending",
                table: "Alerts");

            migrationBuilder.DeleteData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000120"));

            migrationBuilder.DeleteData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000121"));

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.device_not_found", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.kind_invalid", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.no_device", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.not_configured", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.service_not_allowed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.subscription_invalid", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.test_too_soon", "es" });

            migrationBuilder.DropColumn(
                name: "PushedAt",
                table: "Alerts");
        }
    }
}
