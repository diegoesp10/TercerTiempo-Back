using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PassSentToAccount : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ForUserName",
                table: "MatchPasses",
                type: "nvarchar(150)",
                maxLength: 150,
                nullable: true);

            // Los pases de las solicitudes ya aprobadas eran de una cuenta: la de quien la pidió, con el nombre de la solicitud.
            migrationBuilder.Sql("""
                UPDATE p SET p.ForUserName = r.RequesterName
                FROM MatchPasses p
                INNER JOIN MatchPassRequests r ON r.Id = p.RequestId
                WHERE p.ForUserId IS NOT NULL AND p.ForUserName IS NULL;
                """);

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.not_for_you", "es" },
                column: "Message",
                value: "Este pase es para otra cuenta: solo puede canjearlo la persona para la que es.");

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "pass.recipient_inside", "es", "Esa cuenta ya ve todo lo interno de este partido: es del club o de esta plantilla." },
                    { "pass.recipient_not_allowed", "es", "No puedes mandar el pase a esa cuenta: elige una de las que salen al buscarla." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.recipient_inside", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.recipient_not_allowed", "es" });

            migrationBuilder.DropColumn(
                name: "ForUserName",
                table: "MatchPasses");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.not_for_you", "es" },
                column: "Message",
                value: "Este pase es para la persona que lo solicitó.");
        }
    }
}
