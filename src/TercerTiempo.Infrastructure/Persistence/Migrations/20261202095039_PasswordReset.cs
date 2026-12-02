using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PasswordReset : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "auth.reset_link_invalid", "es", "Este enlace ya no vale: caduca a la hora y solo se puede usar una vez. Pide otro en «¿Has olvidado tu contraseña?»." },
                    { "auth.reset_too_many", "es", "Demasiados intentos seguidos para recuperar la contraseña. Vuelve a intentarlo dentro de {0} minutos." },
                    { "email.unavailable", "es", "Ahora mismo no podemos enviar correos. Vuelve a intentarlo más tarde." },
                    { "title.unavailable", "es", "Servicio no disponible" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.reset_link_invalid", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.reset_too_many", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "email.unavailable", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "title.unavailable", "es" });
        }
    }
}
