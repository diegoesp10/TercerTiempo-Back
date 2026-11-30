using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JobRunErrorsReview : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ErrorsReview",
                table: "JobRuns",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "ErrorsReviewedAt",
                table: "JobRuns",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "job.run_not_found", "es", "Esa ejecución ya no está en el historial." },
                    { "job.run_still_running", "es", "Esa ejecución sigue en marcha: se podrá borrar cuando acabe." }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "job.run_not_found", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "job.run_still_running", "es" });

            migrationBuilder.DropColumn(
                name: "ErrorsReview",
                table: "JobRuns");

            migrationBuilder.DropColumn(
                name: "ErrorsReviewedAt",
                table: "JobRuns");
        }
    }
}
