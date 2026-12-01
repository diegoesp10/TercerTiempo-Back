using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace TercerTiempo.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class VideoViews : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MatchVideoViews",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VideoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UserId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PlayerId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CoachId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ClubId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ViaPass = table.Column<bool>(type: "bit", nullable: false),
                    FirstViewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    LastViewedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Times = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MatchVideoViews", x => x.Id);
                    table.CheckConstraint("CK_MatchVideoViews_Viewer", "([PlayerId] IS NOT NULL AND [CoachId] IS NULL AND [ClubId] IS NULL) OR ([PlayerId] IS NULL AND [CoachId] IS NOT NULL AND [ClubId] IS NULL) OR ([PlayerId] IS NULL AND [CoachId] IS NULL AND [ClubId] IS NOT NULL)");
                    table.ForeignKey(
                        name: "FK_MatchVideoViews_Clubs_ClubId",
                        column: x => x.ClubId,
                        principalTable: "Clubs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MatchVideoViews_Coaches_CoachId",
                        column: x => x.CoachId,
                        principalTable: "Coaches",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MatchVideoViews_MatchVideos_VideoId",
                        column: x => x.VideoId,
                        principalTable: "MatchVideos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_MatchVideoViews_Players_PlayerId",
                        column: x => x.PlayerId,
                        principalTable: "Players",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "ErrorMessages",
                columns: new[] { "Code", "Language", "Message" },
                values: new object[,]
                {
                    { "video.view_too_soon", "es", "Para contar como visualización hay que reproducir el vídeo unos segundos." },
                    { "video.viewers_owner_only", "es", "Quién ha visto un vídeo solo lo ven quien lo subió y el club del equipo; los demás ven cuántas personas lo han visto." }
                });

            migrationBuilder.CreateIndex(
                name: "IX_MatchVideoViews_ClubId",
                table: "MatchVideoViews",
                column: "ClubId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchVideoViews_CoachId",
                table: "MatchVideoViews",
                column: "CoachId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchVideoViews_PlayerId",
                table: "MatchVideoViews",
                column: "PlayerId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchVideoViews_VideoId_UserId",
                table: "MatchVideoViews",
                columns: new[] { "VideoId", "UserId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MatchVideoViews");

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "video.view_too_soon", "es" });

            migrationBuilder.DeleteData(
                table: "ErrorMessages",
                keyColumns: new[] { "Code", "Language" },
                keyValues: new object[] { "video.viewers_owner_only", "es" });
        }
    }
}
