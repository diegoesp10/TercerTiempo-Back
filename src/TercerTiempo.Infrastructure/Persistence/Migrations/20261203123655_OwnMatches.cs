using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class OwnMatches : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MatchAttendances_ClubId_MatchId",
                table: "MatchAttendances");

            migrationBuilder.AlterColumn<Guid>(
                name: "MatchId",
                table: "MatchAttendances",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "OwnMatchId",
                table: "MatchAttendances",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "OwnMatches",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ClubId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Opponent = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    Title = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    KickoffAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Venue = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OwnMatches", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OwnMatches_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_OwnMatches_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "own_match.box_office_open", "es", "La taquilla de este partido está abierta: ciérrala antes de cambiar o borrar el partido." },
                    { "own_match.date_out_of_range", "es", "La fecha del partido tiene que estar entre hace un año y dentro de un año." },
                    { "own_match.name_required", "es", "Pon contra quién se juega o, si no hay rival (un torneo, una fiesta...), cómo se llama." }
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendances_ClubId_MatchId",
                table: "MatchAttendances",
                columns: new[] { "ClubId", "MatchId" },
                unique: true,
                filter: "[MatchId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendances_ClubId_OwnMatchId",
                table: "MatchAttendances",
                columns: new[] { "ClubId", "OwnMatchId" },
                unique: true,
                filter: "[OwnMatchId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendances_OwnMatchId",
                table: "MatchAttendances",
                column: "OwnMatchId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_MatchAttendances_OneMatch",
                table: "MatchAttendances",
                sql: "([MatchId] IS NOT NULL AND [OwnMatchId] IS NULL) OR ([MatchId] IS NULL AND [OwnMatchId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_OwnMatches_ClubId_KickoffAt",
                table: "OwnMatches",
                columns: new[] { "ClubId", "KickoffAt" });

            migrationBuilder.CreateIndex(
                name: "IX_OwnMatches_TeamId",
                table: "OwnMatches",
                column: "TeamId");

            migrationBuilder.AddForeignKey(
                name: "FK_MatchAttendances_OwnMatches_OwnMatchId",
                table: "MatchAttendances",
                column: "OwnMatchId",
                principalTable: "OwnMatches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MatchAttendances_OwnMatches_OwnMatchId",
                table: "MatchAttendances");

            migrationBuilder.DropTable(
                name: "OwnMatches");

            migrationBuilder.DropIndex(
                name: "IX_MatchAttendances_ClubId_MatchId",
                table: "MatchAttendances");

            migrationBuilder.DropIndex(
                name: "IX_MatchAttendances_ClubId_OwnMatchId",
                table: "MatchAttendances");

            migrationBuilder.DropIndex(
                name: "IX_MatchAttendances_OwnMatchId",
                table: "MatchAttendances");

            migrationBuilder.DropCheckConstraint(
                name: "CK_MatchAttendances_OneMatch",
                table: "MatchAttendances");

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "own_match.box_office_open", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "own_match.date_out_of_range", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "own_match.name_required", "es" });

            migrationBuilder.DropColumn(
                name: "OwnMatchId",
                table: "MatchAttendances");

            migrationBuilder.AlterColumn<Guid>(
                name: "MatchId",
                table: "MatchAttendances",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatchAttendances_ClubId_MatchId",
                table: "MatchAttendances",
                columns: new[] { "ClubId", "MatchId" },
                unique: true);
        }
    }
}
