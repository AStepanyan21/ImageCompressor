using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace ImageCompressor.EntityFramework.Migrations
{
    /// <inheritdoc />
    public partial class AddProcessedVideos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ProcessedVideos",
                columns: table => new
                {
                    ProcessedVideoId = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    OriginalStorageKey = table.Column<string>(type: "text", nullable: false),
                    ResultStorageKey = table.Column<string>(type: "text", nullable: true),
                    OriginalFileName = table.Column<string>(type: "text", nullable: false),
                    OriginalContentType = table.Column<string>(type: "text", nullable: false),
                    ResultContentType = table.Column<string>(type: "text", nullable: false),
                    OriginalSize = table.Column<long>(type: "bigint", nullable: false),
                    ResultSize = table.Column<long>(type: "bigint", nullable: false),
                    Preset = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    MaxResolution = table.Column<int>(type: "integer", nullable: true),
                    Status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    Progress = table.Column<int>(type: "integer", nullable: true),
                    ErrorMessage = table.Column<string>(type: "text", nullable: true),
                    DurationSeconds = table.Column<double>(type: "double precision", nullable: true),
                    OriginalWidth = table.Column<int>(type: "integer", nullable: true),
                    OriginalHeight = table.Column<int>(type: "integer", nullable: true),
                    ResultWidth = table.Column<int>(type: "integer", nullable: true),
                    ResultHeight = table.Column<int>(type: "integer", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    UserId = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProcessedVideos", x => x.ProcessedVideoId);
                    table.ForeignKey(
                        name: "FK_ProcessedVideos_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "UserId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ProcessedVideos_UserId",
                table: "ProcessedVideos",
                column: "UserId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProcessedVideos");
        }
    }
}
