using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClubAttendance : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MatchAttendances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClubId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Spectators = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchAttendances", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchAttendances_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MatchAttendances_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchAttendances_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MatchTicketSales",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AttendanceId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    PriceCents = table.Column<int>(type: "int", nullable: false),
                    Sold = table.Column<int>(type: "int", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchTicketSales", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchTicketSales_MatchAttendances_AttendanceId",
                        column: x => x.AttendanceId,
                        principalTable: "MatchAttendances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "sheet.staff_only", "es" },
                column: "Message",
                value: "Solo el cuerpo técnico vigente de la plantilla puede registrar el acta.");

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "attendance.duplicate_ticket", "es", "Hay dos tipos de entrada con el mismo nombre: júntalos en una línea o cámbiale el nombre a uno." },
                    { "attendance.match_not_started", "es", "La taquilla se apunta cuando el partido ya ha empezado, y nunca la de un partido cancelado." },
                    { "squad.club_read_only", "es", "El club consulta la plantilla, pero la lleva su cuerpo técnico: esto lo hace él." },
                    { "squad.staff_only", "es", "Solo el cuerpo técnico vigente de la plantilla puede hacer esto." }
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendances_ClubId_MatchId",
                table: "MatchAttendances",
                columns: new[] { "ClubId", "MatchId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendances_MatchId",
                table: "MatchAttendances",
                column: "MatchId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendances_TeamId",
                table: "MatchAttendances",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchTicketSales_AttendanceId_Order",
                table: "MatchTicketSales",
                columns: new[] { "AttendanceId", "Order" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MatchTicketSales");

            migrationBuilder.DropTable(
                name: "MatchAttendances");

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.duplicate_ticket", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "attendance.match_not_started", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "squad.club_read_only", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "squad.staff_only", "es" });

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "sheet.staff_only", "es" },
                column: "Message",
                value: "Solo el club o el cuerpo técnico vigente de la plantilla pueden registrar el acta.");
        }
    }
}
