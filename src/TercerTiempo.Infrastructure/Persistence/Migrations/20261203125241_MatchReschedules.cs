using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MatchReschedules : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "FederationContacts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TerritoryId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FederationContacts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_FederationContacts_Territories_TerritoryId",
                        column: x => x.TerritoryId,
                        principalTable: "Territories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "MatchReschedules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RequestedByTeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RespondingTeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    OriginalKickoffAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AgreedKickoffAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    AgreedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FederationSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    FederationSentTo = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ClosedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchReschedules", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchReschedules_Matches_MatchId",
                        column: x => x.MatchId,
                        principalTable: "Matches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MatchReschedules_Teams_RequestedByTeamId",
                        column: x => x.RequestedByTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_MatchReschedules_Teams_RespondingTeamId",
                        column: x => x.RespondingTeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "MatchRescheduleEntries",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RescheduleId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Sequence = table.Column<int>(type: "int", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClubId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    AuthorName = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    AuthorStaffRole = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: true),
                    KickoffAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Text = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchRescheduleEntries", x => x.Id);
                    table.ForeignKey(
                        name: "FK_MatchRescheduleEntries_MatchReschedules_RescheduleId",
                        column: x => x.RescheduleId,
                        principalTable: "MatchReschedules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "federation_contact.territory_not_found", "es", "Ese ámbito no existe." },
                    { "reschedule.already_agreed", "es", "Esta solicitud ya tiene acuerdo: si hay que cambiarlo, anula el acuerdo y abre otra." },
                    { "reschedule.already_open", "es", "Este partido ya tiene una solicitud de cambio de horario abierta: contéstala o ciérrala antes de abrir otra." },
                    { "reschedule.already_sent", "es", "Este acuerdo ya se ha enviado a la federación." },
                    { "reschedule.closed", "es", "Esta solicitud de cambio de horario ya está cerrada." },
                    { "reschedule.federation_unavailable", "es", "La app no puede mandar ahora el acuerdo a la federación (sin correo de la federación para esta liga o sin envío de correo): imprímelo y preséntalo tú." },
                    { "reschedule.license_required", "es", "Pedir o contestar un cambio de horario necesita la licencia de tu club vigente." },
                    { "reschedule.match_not_upcoming", "es", "Solo se puede pedir un cambio de horario de un partido que todavía no ha empezado, o que está aplazado." },
                    { "reschedule.not_agreed", "es", "Esta solicitud de cambio de horario no tiene un acuerdo pendiente de la federación." },
                    { "reschedule.not_allowed", "es", "Los cambios de horario los piden y los contestan la cuenta del club o un técnico con licencia de uno de los dos equipos del partido." },
                    { "reschedule.not_confirmed", "es", "Confirma que lo aceptas: el acuerdo se manda a la federación." },
                    { "reschedule.not_found", "es", "Esa solicitud de cambio de horario no existe o no es de este partido." },
                    { "reschedule.other_team_unavailable", "es", "{0} no tiene una cuenta de club con licencia en Tercer Tiempo: el cambio de horario tendrás que hablarlo con ellos por otra vía." },
                    { "reschedule.own_proposal", "es", "Esa propuesta es de tu equipo: la tiene que aceptar el otro equipo." },
                    { "reschedule.proposal_changed", "es", "La propuesta ha cambiado mientras la mirabas: revisa la nueva antes de aceptarla." },
                    { "reschedule.proposal_past", "es", "La hora de esa propuesta ya ha pasado: propón otra." },
                    { "reschedule.same_time", "es", "Esa es la fecha y la hora que ya tiene el partido." },
                    { "reschedule.text_not_allowed", "es", "No se permiten palabras malsonantes ni insultos ({0}): escribe con respeto al otro equipo." },
                    { "reschedule.time_in_past", "es", "La fecha y la hora nuevas tienen que ser posteriores a este momento." },
                    { "reschedule.time_too_far", "es", "La fecha nueva no puede estar a más de {0} días." }
                });

            migrationBuilder.CreateIndex(
                name: "IX_FederationContacts_TerritoryId",
                table: "FederationContacts",
                column: "TerritoryId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatchRescheduleEntries_RescheduleId_Sequence",
                table: "MatchRescheduleEntries",
                columns: new[] { "RescheduleId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatchReschedules_MatchId_CreatedAt",
                table: "MatchReschedules",
                columns: new[] { "MatchId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchReschedules_MatchId_Open",
                table: "MatchReschedules",
                column: "MatchId",
                unique: true,
                filter: "[Status] IN ('Negotiating', 'Agreed')");

            migrationBuilder.CreateIndex(
                name: "IX_MatchReschedules_RequestedByTeamId_Status",
                table: "MatchReschedules",
                columns: new[] { "RequestedByTeamId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchReschedules_RespondingTeamId_Status",
                table: "MatchReschedules",
                columns: new[] { "RespondingTeamId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchReschedules_Status",
                table: "MatchReschedules",
                column: "Status");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "FederationContacts");

            migrationBuilder.DropTable(
                name: "MatchRescheduleEntries");

            migrationBuilder.DropTable(
                name: "MatchReschedules");

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "federation_contact.territory_not_found", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.already_agreed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.already_open", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.already_sent", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.closed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.federation_unavailable", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.license_required", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.match_not_upcoming", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.not_agreed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.not_allowed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.not_confirmed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.not_found", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.other_team_unavailable", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.own_proposal", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.proposal_changed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.proposal_past", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.same_time", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.text_not_allowed", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.time_in_past", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.time_too_far", "es" });
        }
    }
}
