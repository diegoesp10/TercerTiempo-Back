using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class IndependentAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_LicensePayments_ClubLicenses_LicenseId",
                table: "LicensePayments");

            migrationBuilder.DropForeignKey(
                name: "FK_LicensePayments_Clubs_ClubId",
                table: "LicensePayments");

            migrationBuilder.DropIndex(
                name: "IX_LicensePayments_ClubId",
                table: "LicensePayments");

            migrationBuilder.DropColumn(
                name: "ClubId",
                table: "LicensePayments");

            migrationBuilder.AlterColumn<Guid>(
                name: "SquadId",
                table: "Exercises",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<Guid>(
                name: "CoachId",
                table: "Exercises",
                type: "uniqueidentifier",
                nullable: true);

            // La licencia de club pasa a ser la de cualquier cuenta (club, jugador o entrenador): la tabla se renombra y
            // conserva sus filas, que son todas de club.
            migrationBuilder.DropForeignKey(
                name: "FK_ClubLicenses_Clubs_ClubId",
                table: "ClubLicenses");

            migrationBuilder.DropIndex(
                name: "IX_ClubLicenses_ClubId",
                table: "ClubLicenses");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ClubLicenses",
                table: "ClubLicenses");

            migrationBuilder.RenameTable(
                name: "ClubLicenses",
                newName: "AccountLicenses");

            migrationBuilder.RenameIndex(
                name: "IX_ClubLicenses_SubscriptionRef",
                table: "AccountLicenses",
                newName: "IX_AccountLicenses_SubscriptionRef");

            migrationBuilder.AddPrimaryKey(
                name: "PK_AccountLicenses",
                table: "AccountLicenses",
                column: "Id");

            migrationBuilder.AlterColumn<Guid>(
                name: "ClubId",
                table: "AccountLicenses",
                type: "uniqueidentifier",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier");

            migrationBuilder.AddColumn<string>(
                name: "Holder",
                table: "AccountLicenses",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "Club");

            migrationBuilder.AddColumn<Guid>(
                name: "PlayerId",
                table: "AccountLicenses",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "CoachId",
                table: "AccountLicenses",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddCheckConstraint(
                name: "CK_AccountLicenses_Holder",
                table: "AccountLicenses",
                sql: "([Holder] = 'Club' AND [ClubId] IS NOT NULL AND [PlayerId] IS NULL AND [CoachId] IS NULL) OR ([Holder] = 'Player' AND [PlayerId] IS NOT NULL AND [ClubId] IS NULL AND [CoachId] IS NULL) OR ([Holder] = 'Coach' AND [CoachId] IS NOT NULL AND [ClubId] IS NULL AND [PlayerId] IS NULL)");

            migrationBuilder.AddForeignKey(
                name: "FK_AccountLicenses_Clubs_ClubId",
                table: "AccountLicenses",
                column: "ClubId",
                principalTable: "Clubs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountLicenses_Coaches_CoachId",
                table: "AccountLicenses",
                column: "CoachId",
                principalTable: "Coaches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_AccountLicenses_Players_PlayerId",
                table: "AccountLicenses",
                column: "PlayerId",
                principalTable: "Players",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.CreateTable(
                name: "Follows",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlayerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    TeamId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    RosterEntryId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Follows", x => x.Id);
                    table.CheckConstraint("CK_Follows_Owner", "([PlayerId] IS NOT NULL AND [CoachId] IS NULL) OR ([PlayerId] IS NULL AND [CoachId] IS NOT NULL)");
                    table.CheckConstraint("CK_Follows_Target", "([Kind] = 'Team' AND [RosterEntryId] IS NULL) OR ([Kind] = 'Player' AND [RosterEntryId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_Follows_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Follows_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Follows_RosterEntries_RosterEntryId",
                        column: x => x.RosterEntryId,
                        principalTable: "RosterEntries",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Follows_Teams_TeamId",
                        column: x => x.TeamId,
                        principalTable: "Teams",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PlannedSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    StartsAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DurationMinutes = table.Column<int>(type: "int", nullable: false),
                    Location = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlannedSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlannedSessions_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PlannedSessionItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SessionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Order = table.Column<int>(type: "int", nullable: false),
                    ExerciseId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Type = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    DurationMinutes = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Groups = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PlannedSessionItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PlannedSessionItems_Exercises_ExerciseId",
                        column: x => x.ExerciseId,
                        principalTable: "Exercises",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_PlannedSessionItems_PlannedSessions_SessionId",
                        column: x => x.SessionId,
                        principalTable: "PlannedSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "auth.independent_not_for_clubs", "es", "Solo los jugadores y los entrenadores pueden darse de alta sin club." },
                    { "follow.account_only", "es", "Seguir equipos y jugadores es para las cuentas de jugador y de entrenador." },
                    { "follow.limit", "es", "Puedes seguir hasta {0} equipos y jugadores. Deja de seguir alguno para añadir otro." },
                    { "follow.not_found", "es", "El seguimiento '{0}' no existe." },
                    { "follow.note_too_long", "es", "La nota no puede superar los {0} caracteres." },
                    { "license.account_required", "es", "Necesitas una licencia vigente para usar esto: la de tu club o tu licencia individual." },
                    { "license.covered_by_club", "es", "Ya te cubre la licencia de tu club: no necesitas la individual mientras sigas en un equipo con licencia." },
                    { "license.individual_only", "es", "La licencia individual es para cuentas de jugador o de entrenador." },
                    { "license.staff_seats_club_only", "es", "Las licencias de técnico van solo con la licencia de club." },
                    { "personal.coach_only", "es", "La biblioteca y la planificación propias son para las cuentas de entrenador." },
                    { "planned_session.not_found", "es", "La sesión planificada '{0}' no existe." }
                });

            migrationBuilder.InsertData(
                table: "LicensePrices",
                columns: new[] { "Id", "Item", "MonthlyPriceCents", "SettingsId", "StripeMonthlyPriceId", "StripeYearlyPriceId", "YearlyPriceCents" },
                values: new object[,]
                {
                    { new Guid("01a16f00-0000-7000-8000-000000000013"), "IndividualPlayer", 490, new Guid("01a16f00-0000-7000-8000-000000000001"), null, null, 4900 },
                    { new Guid("01a16f00-0000-7000-8000-000000000014"), "IndividualCoach", 990, new Guid("01a16f00-0000-7000-8000-000000000001"), null, null, 9900 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_Exercises_CoachId",
                table: "Exercises",
                column: "CoachId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Exercises_Owner",
                table: "Exercises",
                sql: "([SquadId] IS NOT NULL AND [CoachId] IS NULL) OR ([SquadId] IS NULL AND [CoachId] IS NOT NULL)");

            migrationBuilder.CreateIndex(
                name: "IX_AccountLicenses_ClubId",
                table: "AccountLicenses",
                column: "ClubId",
                unique: true,
                filter: "[ClubId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccountLicenses_CoachId",
                table: "AccountLicenses",
                column: "CoachId",
                unique: true,
                filter: "[CoachId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AccountLicenses_PlayerId",
                table: "AccountLicenses",
                column: "PlayerId",
                unique: true,
                filter: "[PlayerId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Follows_CoachId_RosterEntryId",
                table: "Follows",
                columns: new[] { "CoachId", "RosterEntryId" },
                unique: true,
                filter: "[CoachId] IS NOT NULL AND [RosterEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Follows_CoachId_TeamId",
                table: "Follows",
                columns: new[] { "CoachId", "TeamId" },
                unique: true,
                filter: "[CoachId] IS NOT NULL AND [RosterEntryId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Follows_PlayerId_RosterEntryId",
                table: "Follows",
                columns: new[] { "PlayerId", "RosterEntryId" },
                unique: true,
                filter: "[PlayerId] IS NOT NULL AND [RosterEntryId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Follows_PlayerId_TeamId",
                table: "Follows",
                columns: new[] { "PlayerId", "TeamId" },
                unique: true,
                filter: "[PlayerId] IS NOT NULL AND [RosterEntryId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Follows_RosterEntryId",
                table: "Follows",
                column: "RosterEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_Follows_TeamId",
                table: "Follows",
                column: "TeamId");

            migrationBuilder.CreateIndex(
                name: "IX_PlannedSessionItems_ExerciseId",
                table: "PlannedSessionItems",
                column: "ExerciseId");

            migrationBuilder.CreateIndex(
                name: "IX_PlannedSessionItems_SessionId_Order",
                table: "PlannedSessionItems",
                columns: new[] { "SessionId", "Order" });

            migrationBuilder.CreateIndex(
                name: "IX_PlannedSessions_CoachId_StartsAt",
                table: "PlannedSessions",
                columns: new[] { "CoachId", "StartsAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_Exercises_Coaches_CoachId",
                table: "Exercises",
                column: "CoachId",
                principalTable: "Coaches",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_LicensePayments_AccountLicenses_LicenseId",
                table: "LicensePayments",
                column: "LicenseId",
                principalTable: "AccountLicenses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Exercises_Coaches_CoachId",
                table: "Exercises");

            migrationBuilder.DropForeignKey(
                name: "FK_LicensePayments_AccountLicenses_LicenseId",
                table: "LicensePayments");

            // Lo que no existía antes: las licencias individuales (y sus pagos) se van; las de club vuelven a su tabla.
            migrationBuilder.Sql("DELETE p FROM [LicensePayments] p JOIN [AccountLicenses] l ON l.[Id] = p.[LicenseId] WHERE l.[Holder] <> 'Club';");

            migrationBuilder.Sql("DELETE FROM [AccountLicenses] WHERE [Holder] <> 'Club';");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountLicenses_Clubs_ClubId",
                table: "AccountLicenses");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountLicenses_Coaches_CoachId",
                table: "AccountLicenses");

            migrationBuilder.DropForeignKey(
                name: "FK_AccountLicenses_Players_PlayerId",
                table: "AccountLicenses");

            migrationBuilder.DropIndex(
                name: "IX_AccountLicenses_ClubId",
                table: "AccountLicenses");

            migrationBuilder.DropIndex(
                name: "IX_AccountLicenses_CoachId",
                table: "AccountLicenses");

            migrationBuilder.DropIndex(
                name: "IX_AccountLicenses_PlayerId",
                table: "AccountLicenses");

            migrationBuilder.DropCheckConstraint(
                name: "CK_AccountLicenses_Holder",
                table: "AccountLicenses");

            migrationBuilder.DropColumn(
                name: "Holder",
                table: "AccountLicenses");

            migrationBuilder.DropColumn(
                name: "PlayerId",
                table: "AccountLicenses");

            migrationBuilder.DropColumn(
                name: "CoachId",
                table: "AccountLicenses");

            migrationBuilder.AlterColumn<Guid>(
                name: "ClubId",
                table: "AccountLicenses",
                type: "uniqueidentifier",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.DropPrimaryKey(
                name: "PK_AccountLicenses",
                table: "AccountLicenses");

            migrationBuilder.RenameTable(
                name: "AccountLicenses",
                newName: "ClubLicenses");

            migrationBuilder.RenameIndex(
                name: "IX_AccountLicenses_SubscriptionRef",
                table: "ClubLicenses",
                newName: "IX_ClubLicenses_SubscriptionRef");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ClubLicenses",
                table: "ClubLicenses",
                column: "Id");

            migrationBuilder.AddForeignKey(
                name: "FK_ClubLicenses_Clubs_ClubId",
                table: "ClubLicenses",
                column: "ClubId",
                principalTable: "Clubs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.DropTable(
                name: "Follows");

            migrationBuilder.DropTable(
                name: "PlannedSessionItems");

            migrationBuilder.DropTable(
                name: "PlannedSessions");

            migrationBuilder.DropIndex(
                name: "IX_Exercises_CoachId",
                table: "Exercises");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Exercises_Owner",
                table: "Exercises");

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.independent_not_for_clubs", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "follow.account_only", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "follow.limit", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "follow.not_found", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "follow.note_too_long", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.account_required", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.covered_by_club", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.individual_only", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.staff_seats_club_only", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "personal.coach_only", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "planned_session.not_found", "es" });

            migrationBuilder.DeleteData(
                table: "LicensePrices",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000013"));

            migrationBuilder.DeleteData(
                table: "LicensePrices",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000014"));

            // Los ejercicios de las bibliotecas propias no tienen plantilla: se van con la columna.
            migrationBuilder.Sql("DELETE FROM [Exercises] WHERE [SquadId] IS NULL;");

            migrationBuilder.DropColumn(
                name: "CoachId",
                table: "Exercises");

            migrationBuilder.AlterColumn<Guid>(
                name: "SquadId",
                table: "Exercises",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            // Cada pago vuelve a llevar su club, que es el de su licencia.
            migrationBuilder.AddColumn<Guid>(
                name: "ClubId",
                table: "LicensePayments",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.Sql("UPDATE p SET p.[ClubId] = l.[ClubId] FROM [LicensePayments] p JOIN [ClubLicenses] l ON l.[Id] = p.[LicenseId];");

            migrationBuilder.AlterColumn<Guid>(
                name: "ClubId",
                table: "LicensePayments",
                type: "uniqueidentifier",
                nullable: false,
                oldClrType: typeof(Guid),
                oldType: "uniqueidentifier",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_LicensePayments_ClubId",
                table: "LicensePayments",
                column: "ClubId");

            migrationBuilder.CreateIndex(
                name: "IX_ClubLicenses_ClubId",
                table: "ClubLicenses",
                column: "ClubId",
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_LicensePayments_ClubLicenses_LicenseId",
                table: "LicensePayments",
                column: "LicenseId",
                principalTable: "ClubLicenses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_LicensePayments_Clubs_ClubId",
                table: "LicensePayments",
                column: "ClubId",
                principalTable: "Clubs",
                principalColumn: "Id");
        }
    }
}
