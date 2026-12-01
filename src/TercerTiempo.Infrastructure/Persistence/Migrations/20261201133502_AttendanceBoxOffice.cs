using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AttendanceBoxOffice : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ClosedAt",
                table: "MatchAttendances",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CorrectedAt",
                table: "MatchAttendances",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DoorToken",
                table: "MatchAttendances",
                type: "varchar(24)",
                unicode: false,
                maxLength: 24,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "FreeEntries",
                table: "MatchAttendances",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OpenedAt",
                table: "MatchAttendances",
                type: "datetimeoffset",
                nullable: true);

            // Lo apuntado hasta ahora era a mano: las personas sin entrada son las que sobran de las vendidas (nunca menos de
            // cero; sin asistentes, ninguna) y cuenta como corregida a mano en su última modificación.
            migrationBuilder.Sql("""
                UPDATE a
                SET FreeEntries = CASE WHEN a.Spectators > ISNULL(t.Sold, 0) THEN a.Spectators - ISNULL(t.Sold, 0) ELSE 0 END,
                    CorrectedAt = a.UpdatedAt
                FROM MatchAttendances a
                OUTER APPLY (SELECT SUM(s.Sold) AS Sold FROM MatchTicketSales s WHERE s.AttendanceId = a.Id) t;
                """);

            migrationBuilder.DropColumn(
                name: "Spectators",
                table: "MatchAttendances");

            migrationBuilder.CreateTable(
                name: "MatchAttendanceEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AttendanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TicketId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    DeviceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MadeAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RecordedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UndoneAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchAttendanceEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchAttendanceEntries_MatchAttendances_AttendanceId",
                        column: x => x.AttendanceId,
                        principalTable: "MatchAttendances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "CookieDefinitions",
                columns: new[] { "Id", "Category", "Duration", "Name", "Provider", "Purpose", "SortOrder", "Storage" },
                values: new object[] { new Guid("01a16f00-0000-7000-8000-000000000119"), "Necessary", "Lo apuntado, hasta que llega al servidor; lo que distingue al móvil, hasta que lo borres", "tt.box-office.*", "Tercer Tiempo", "En la taquilla en directo de un partido: distingue este móvil de las otras puertas y guarda los que entran mientras no hay cobertura, para mandarlos en cuanto vuelva y no perder ninguno.", 80, "LocalStorage" });

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.match_not_started", "es" },
                column: "Message",
                value: "La taquilla de un partido se apunta desde el día del partido, y nunca la de un partido cancelado.");

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "attendance.away_match", "es", "La taquilla es la de los partidos en casa: fuera no se cobra entrada." },
                    { "attendance.box_office_closed", "es", "La taquilla ya está cerrada." },
                    { "attendance.box_office_open", "es", "La taquilla está abierta: ciérrala antes de corregirla o de borrarla." },
                    { "attendance.changed", "es", "La taquilla ha cambiado mientras la corregías (han entrado más personas o se ha corregido en otro sitio): vuelve a abrirla para ver las cifras al día." },
                    { "attendance.door_link_invalid", "es", "Este enlace de la taquilla ya no vale: el club lo ha quitado o el partido ya pasó. Pídele al club uno nuevo." },
                    { "attendance.not_match_day", "es", "La taquilla en directo se abre el día del partido, y nunca la de un partido aplazado o cancelado." },
                    { "attendance.not_opened", "es", "La taquilla de este partido todavía no se ha abierto." },
                    { "attendance.ticket_in_use", "es", "«{0}» ya tiene entradas apuntadas y no se puede quitar: déjala o corrígela cuando cierres la taquilla." },
                    { "attendance.unknown_entry", "es", "Esa entrada no es de la taquilla de este partido." },
                    { "attendance.unknown_ticket", "es", "Ese tipo de entrada ya no está en la taquilla de este partido." }
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendances_DoorToken",
                table: "MatchAttendances",
                column: "DoorToken",
                unique: true,
                filter: "[DoorToken] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendanceEntries_AttendanceId_RecordedAt",
                table: "MatchAttendanceEntries",
                columns: new[] { "AttendanceId", "RecordedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendanceEntries_AttendanceId_TicketId",
                table: "MatchAttendanceEntries",
                columns: new[] { "AttendanceId", "TicketId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MatchAttendanceEntries");

            migrationBuilder.DropIndex(
                name: "IX_MatchAttendances_DoorToken",
                table: "MatchAttendances");

            migrationBuilder.DeleteData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000119"));

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.away_match", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.box_office_closed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.box_office_open", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.changed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.door_link_invalid", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.not_match_day", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.not_opened", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.ticket_in_use", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.unknown_entry", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.unknown_ticket", "es" });

            migrationBuilder.AddColumn<int>(
                name: "Spectators",
                table: "MatchAttendances",
                type: "int",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE a
                SET Spectators = a.FreeEntries + ISNULL(t.Sold, 0)
                FROM MatchAttendances a
                OUTER APPLY (SELECT SUM(s.Sold) AS Sold FROM MatchTicketSales s WHERE s.AttendanceId = a.Id) t;
                """);

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                table: "MatchAttendances");

            migrationBuilder.DropColumn(
                name: "CorrectedAt",
                table: "MatchAttendances");

            migrationBuilder.DropColumn(
                name: "DoorToken",
                table: "MatchAttendances");

            migrationBuilder.DropColumn(
                name: "FreeEntries",
                table: "MatchAttendances");

            migrationBuilder.DropColumn(
                name: "OpenedAt",
                table: "MatchAttendances");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.match_not_started", "es" },
                column: "Message",
                value: "La taquilla se apunta cuando el partido ya ha empezado, y nunca la de un partido cancelado.");
        }
    }
}
