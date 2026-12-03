using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ClubVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "VerifiedAt",
                table: "Clubs",
                type: "datetimeoffset",
                nullable: true);

            // Los clubes que ya tienen cuenta entraron con la invitación del administrador durante la beta cerrada:
            // verificados desde su alta.
            migrationBuilder.Sql("UPDATE [Clubs] SET [VerifiedAt] = [RegisteredAt] WHERE [VerifiedAt] IS NULL;");

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[] { "club.not_found", "es", "El club '{0}' no existe." });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "club.not_found", "es" });

            migrationBuilder.DropColumn(
                name: "VerifiedAt",
                table: "Clubs");
        }
    }
}
