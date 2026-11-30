using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AuthSessions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AuthSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TokenHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    PreviousTokenHash = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: true),
                    RotatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    SessionStamp = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Persistent = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastUsedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AbsoluteExpiresAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RevokedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RevokedReason = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AuthSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AuthSessions_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000101"),
                column: "Purpose",
                value: "Token de acceso de tu sesión: caduca a los 15 minutos y se renueva solo mientras usas la web.");

            migrationBuilder.InsertData(
                table: "CookieDefinitions",
                columns: new[] { "Id", "Category", "Duration", "Name", "Provider", "Purpose", "SortOrder", "Storage" },
                values: new object[] { new Guid("01a16f00-0000-7000-8000-000000000118"), "Necessary", "30 días sin entrar con «Mantener la sesión iniciada»; si no, al cerrar el navegador", "tt.refresh", "Tercer Tiempo", "Renueva tu sesión sin volver a escribir la contraseña. Solo la lee el servidor de Tercer Tiempo: el código de la web no puede acceder a ella y se cambia por otra en cada renovación.", 15, "Cookie" });

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_PreviousTokenHash",
                table: "AuthSessions",
                column: "PreviousTokenHash");

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_TokenHash",
                table: "AuthSessions",
                column: "TokenHash",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AuthSessions_UserId_ExpiresAt",
                table: "AuthSessions",
                columns: new[] { "UserId", "ExpiresAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AuthSessions");

            migrationBuilder.DeleteData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000118"));

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000101"),
                column: "Purpose",
                value: "Mantiene la sesión iniciada (token de acceso).");
        }
    }
}
