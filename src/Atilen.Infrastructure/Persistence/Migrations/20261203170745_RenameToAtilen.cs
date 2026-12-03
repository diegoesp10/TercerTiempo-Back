using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Atilen.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RenameToAtilen : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000101"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000102"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000103"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000104"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000105"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000106"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000107"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000108"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000109"),
                columns: new[] { "Provider", "Purpose" },
                values: new object[] { "Atilen", "Identificador anónimo de tu navegador para contar visitantes, páginas vistas, búsquedas y clics. Los datos se quedan en Atilen: no se envían a terceros." });

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000110"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000111"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000112"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000113"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000114"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000115"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000116"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000117"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000118"),
                columns: new[] { "Provider", "Purpose" },
                values: new object[] { "Atilen", "Renueva tu sesión sin volver a escribir la contraseña. Solo la lee el servidor de Atilen: el código de la web no puede acceder a ella y se cambia por otra en cada renovación." });

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000119"),
                column: "Provider",
                value: "Atilen");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000120"),
                columns: new[] { "Provider", "Purpose" },
                values: new object[] { "Atilen", "Programa de la web que el navegador deja instalado: permite añadir Atilen a la pantalla de inicio como una app y recibir las notificaciones que actives. Solo guarda la página que sale cuando no hay conexión; no guarda datos tuyos ni lo que haces." });

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000121"),
                columns: new[] { "Provider", "Purpose" },
                values: new object[] { "Atilen", "Solo si activas las notificaciones: la suscripción de tu navegador a su servicio de notificaciones (Google, Mozilla, Apple o Microsoft, según el navegador) y las claves para cifrarlas, de modo que ese servicio no puede leerlas. Atilen guarda la misma suscripción unida a tu cuenta para mandarte tus avisos." });

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.club_already_registered", "es" },
                column: "Message",
                value: "{0} ya tiene cuenta en Atilen.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.club_not_in_catalog", "es" },
                column: "Message",
                value: "Elige tu club de la lista: solo pueden darse de alta los clubes de las ligas que sigue Atilen.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.required", "es" },
                column: "Message",
                value: "Este equipo no tiene licencia vigente en Atilen. Sus datos se conservan, pero el club debe renovar la licencia para que el cuerpo técnico y los jugadores vuelvan a verlos.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.no_club", "es" },
                column: "Message",
                value: "Este equipo no tiene club en Atilen: sin club no hay pases ni solicitudes.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.service_not_allowed", "es" },
                column: "Message",
                value: "Tu navegador usa un servicio de notificaciones que Atilen no admite. Prueba con Chrome, Edge, Firefox o Safari.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.other_team_unavailable", "es" },
                column: "Message",
                value: "{0} no tiene una cuenta de club con licencia en Atilen: el cambio de horario tendrás que hablarlo con ellos por otra vía.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "video.club_required", "es" },
                column: "Message",
                value: "Los vídeos se guardan en el espacio del club: este equipo no tiene un club en Atilen.");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000101"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000102"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000103"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000104"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000105"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000106"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000107"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000108"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000109"),
                columns: new[] { "Provider", "Purpose" },
                values: new object[] { "Tercer Tiempo", "Identificador anónimo de tu navegador para contar visitantes, páginas vistas, búsquedas y clics. Los datos se quedan en Tercer Tiempo: no se envían a terceros." });

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000110"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000111"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000112"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000113"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000114"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000115"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000116"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000117"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000118"),
                columns: new[] { "Provider", "Purpose" },
                values: new object[] { "Tercer Tiempo", "Renueva tu sesión sin volver a escribir la contraseña. Solo la lee el servidor de Tercer Tiempo: el código de la web no puede acceder a ella y se cambia por otra en cada renovación." });

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000119"),
                column: "Provider",
                value: "Tercer Tiempo");

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000120"),
                columns: new[] { "Provider", "Purpose" },
                values: new object[] { "Tercer Tiempo", "Programa de la web que el navegador deja instalado: permite añadir Tercer Tiempo a la pantalla de inicio como una app y recibir las notificaciones que actives. Solo guarda la página que sale cuando no hay conexión; no guarda datos tuyos ni lo que haces." });

            migrationBuilder.UpdateData(
                table: "CookieDefinitions",
                keyColumn: "Id",
                keyValue: new Guid("01a16f00-0000-7000-8000-000000000121"),
                columns: new[] { "Provider", "Purpose" },
                values: new object[] { "Tercer Tiempo", "Solo si activas las notificaciones: la suscripción de tu navegador a su servicio de notificaciones (Google, Mozilla, Apple o Microsoft, según el navegador) y las claves para cifrarlas, de modo que ese servicio no puede leerlas. Tercer Tiempo guarda la misma suscripción unida a tu cuenta para mandarte tus avisos." });

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.club_already_registered", "es" },
                column: "Message",
                value: "{0} ya tiene cuenta en Tercer Tiempo.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "auth.club_not_in_catalog", "es" },
                column: "Message",
                value: "Elige tu club de la lista: solo pueden darse de alta los clubes de las ligas que sigue Tercer Tiempo.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "license.required", "es" },
                column: "Message",
                value: "Este equipo no tiene licencia vigente en Tercer Tiempo. Sus datos se conservan, pero el club debe renovar la licencia para que el cuerpo técnico y los jugadores vuelvan a verlos.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "pass.no_club", "es" },
                column: "Message",
                value: "Este equipo no tiene club en Tercer Tiempo: sin club no hay pases ni solicitudes.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "push.service_not_allowed", "es" },
                column: "Message",
                value: "Tu navegador usa un servicio de notificaciones que Tercer Tiempo no admite. Prueba con Chrome, Edge, Firefox o Safari.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "reschedule.other_team_unavailable", "es" },
                column: "Message",
                value: "{0} no tiene una cuenta de club con licencia en Tercer Tiempo: el cambio de horario tendrás que hablarlo con ellos por otra vía.");

            migrationBuilder.UpdateData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "video.club_required", "es" },
                column: "Message",
                value: "Los vídeos se guardan en el espacio del club: este equipo no tiene un club en Tercer Tiempo.");
        }
    }
}
