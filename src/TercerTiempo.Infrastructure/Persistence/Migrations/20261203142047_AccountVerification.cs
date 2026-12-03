using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountVerification : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "VerifiedAt",
                table: "Players",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "VerifiedAt",
                table: "Coaches",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "auth.already_verified", "es", "La cuenta ya está verificada." },
                    { "auth.verification_link_invalid", "es", "Este enlace para verificar la cuenta ya no vale: caduca a los 7 días y deja de valer si cambias la contraseña. Entra en tu cuenta y pide otro correo." },
                    { "auth.verification_too_soon", "es", "El correo para verificar la cuenta se acaba de mandar: espera un par de minutos antes de pedir otro (como mucho 5 al día)." }
                });

            // Verificar es aceptar el correo: las cuentas de verdad que había (también los clubes que la migración
            // ClubVerification dio por verificados) lo piden desde su cuenta. Las inventadas de FakeDatos, verificadas
            // desde su alta.
            migrationBuilder.Sql("""
                UPDATE c SET [VerifiedAt] = NULL
                FROM [Clubs] c JOIN [AspNetUsers] u ON u.[Id] = c.[UserId]
                WHERE u.[Email] NOT LIKE N'%@datosfake.test';

                UPDATE c SET [VerifiedAt] = c.[RegisteredAt]
                FROM [Clubs] c JOIN [AspNetUsers] u ON u.[Id] = c.[UserId]
                WHERE u.[Email] LIKE N'%@datosfake.test' AND c.[VerifiedAt] IS NULL;

                UPDATE p SET [VerifiedAt] = p.[RegisteredAt]
                FROM [Players] p JOIN [AspNetUsers] u ON u.[Id] = p.[UserId]
                WHERE u.[Email] LIKE N'%@datosfake.test';

                UPDATE c SET [VerifiedAt] = c.[RegisteredAt]
                FROM [Coaches] c JOIN [AspNetUsers] u ON u.[Id] = c.[UserId]
                WHERE u.[Email] LIKE N'%@datosfake.test';

                UPDATE [AspNetUsers] SET [EmailConfirmed] = 1 WHERE [Email] LIKE N'%@datosfake.test';
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.already_verified", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.verification_link_invalid", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.verification_too_soon", "es" });

            migrationBuilder.DropColumn(
                name: "VerifiedAt",
                table: "Players");

            migrationBuilder.DropColumn(
                name: "VerifiedAt",
                table: "Coaches");
        }
    }
}
