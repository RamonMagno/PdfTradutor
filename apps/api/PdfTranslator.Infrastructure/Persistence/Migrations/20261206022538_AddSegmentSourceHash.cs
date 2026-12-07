using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PdfTranslator.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSegmentSourceHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "HashOriginal",
                table: "Trechos",
                type: "text",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "HashOriginal",
                table: "Trechos");
        }
    }
}
