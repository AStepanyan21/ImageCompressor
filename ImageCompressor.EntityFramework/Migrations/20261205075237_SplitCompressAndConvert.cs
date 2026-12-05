using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ImageCompressor.EntityFramework.Migrations
{
    /// <summary>
    /// CompressedImages becomes ProcessedImages with an Operation column (Compress | Convert).
    /// Everything is renamed in place, so existing history and S3 keys are kept.
    /// </summary>
    public partial class SplitCompressAndConvert : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CompressedImages_Users_UserId",
                table: "CompressedImages");

            migrationBuilder.DropPrimaryKey(
                name: "PK_CompressedImages",
                table: "CompressedImages");

            migrationBuilder.RenameTable(
                name: "CompressedImages",
                newName: "ProcessedImages");

            migrationBuilder.RenameColumn(
                name: "CompressedImageId",
                table: "ProcessedImages",
                newName: "ProcessedImageId");

            migrationBuilder.RenameColumn(
                name: "StorageKey",
                table: "ProcessedImages",
                newName: "ResultStorageKey");

            migrationBuilder.RenameColumn(
                name: "ContentType",
                table: "ProcessedImages",
                newName: "ResultContentType");

            migrationBuilder.RenameColumn(
                name: "CompressedSize",
                table: "ProcessedImages",
                newName: "ResultSize");

            migrationBuilder.RenameIndex(
                name: "IX_CompressedImages_UserId",
                table: "ProcessedImages",
                newName: "IX_ProcessedImages_UserId");

            migrationBuilder.AlterColumn<int>(
                name: "Quality",
                table: "ProcessedImages",
                type: "integer",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "integer");

            migrationBuilder.AddColumn<string>(
                name: "Operation",
                table: "ProcessedImages",
                type: "character varying(16)",
                maxLength: 16,
                nullable: false,
                defaultValue: "Compress");

            // Before the split a target format meant "compress and convert": those rows are conversions.
            migrationBuilder.Sql(
                "UPDATE \"ProcessedImages\" SET \"Operation\" = 'Convert' WHERE \"TargetFormat\" IS NOT NULL;");

            migrationBuilder.AddPrimaryKey(
                name: "PK_ProcessedImages",
                table: "ProcessedImages",
                column: "ProcessedImageId");

            migrationBuilder.AddForeignKey(
                name: "FK_ProcessedImages_Users_UserId",
                table: "ProcessedImages",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ProcessedImages_Users_UserId",
                table: "ProcessedImages");

            migrationBuilder.DropPrimaryKey(
                name: "PK_ProcessedImages",
                table: "ProcessedImages");

            migrationBuilder.DropColumn(
                name: "Operation",
                table: "ProcessedImages");

            // Lossless conversions have no quality; they were encoded at max quality.
            migrationBuilder.Sql("UPDATE \"ProcessedImages\" SET \"Quality\" = 100 WHERE \"Quality\" IS NULL;");

            migrationBuilder.AlterColumn<int>(
                name: "Quality",
                table: "ProcessedImages",
                type: "integer",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "integer",
                oldNullable: true);

            migrationBuilder.RenameIndex(
                name: "IX_ProcessedImages_UserId",
                table: "ProcessedImages",
                newName: "IX_CompressedImages_UserId");

            migrationBuilder.RenameColumn(
                name: "ResultSize",
                table: "ProcessedImages",
                newName: "CompressedSize");

            migrationBuilder.RenameColumn(
                name: "ResultContentType",
                table: "ProcessedImages",
                newName: "ContentType");

            migrationBuilder.RenameColumn(
                name: "ResultStorageKey",
                table: "ProcessedImages",
                newName: "StorageKey");

            migrationBuilder.RenameColumn(
                name: "ProcessedImageId",
                table: "ProcessedImages",
                newName: "CompressedImageId");

            migrationBuilder.RenameTable(
                name: "ProcessedImages",
                newName: "CompressedImages");

            migrationBuilder.AddPrimaryKey(
                name: "PK_CompressedImages",
                table: "CompressedImages",
                column: "CompressedImageId");

            migrationBuilder.AddForeignKey(
                name: "FK_CompressedImages_Users_UserId",
                table: "CompressedImages",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
