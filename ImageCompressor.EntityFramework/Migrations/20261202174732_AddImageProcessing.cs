using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImageCompressor.EntityFramework.Migrations
{
    /// <inheritdoc />
    public partial class AddImageProcessing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "StorageKey",
                table: "CompressedImages",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");

            migrationBuilder.AddColumn<string>(
                name: "ErrorMessage",
                table: "CompressedImages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalContentType",
                table: "CompressedImages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OriginalStorageKey",
                table: "CompressedImages",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ProcessedAt",
                table: "CompressedImages",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Status",
                table: "CompressedImages",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                // Images uploaded before the worker existed were compressed synchronously.
                defaultValue: "Completed");

            migrationBuilder.AddColumn<string>(
                name: "TargetFormat",
                table: "CompressedImages",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ErrorMessage",
                table: "CompressedImages");

            migrationBuilder.DropColumn(
                name: "OriginalContentType",
                table: "CompressedImages");

            migrationBuilder.DropColumn(
                name: "OriginalStorageKey",
                table: "CompressedImages");

            migrationBuilder.DropColumn(
                name: "ProcessedAt",
                table: "CompressedImages");

            migrationBuilder.DropColumn(
                name: "Status",
                table: "CompressedImages");

            migrationBuilder.DropColumn(
                name: "TargetFormat",
                table: "CompressedImages");

            // Unfinished images have no compressed file and cannot exist in the old schema.
            migrationBuilder.Sql("DELETE FROM \"CompressedImages\" WHERE \"StorageKey\" IS NULL;");

            migrationBuilder.AlterColumn<string>(
                name: "StorageKey",
                table: "CompressedImages",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);
        }
    }
}
