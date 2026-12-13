using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PdfTranslator.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOwner : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Dono",
                table: "Traducoes",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "OwnerId",
                table: "AiModels",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "OwnerId",
                table: "AiConnections",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Traducoes_Dono",
                table: "Traducoes",
                column: "Dono");

            migrationBuilder.CreateIndex(
                name: "IX_AiModels_OwnerId",
                table: "AiModels",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_AiConnections_OwnerId",
                table: "AiConnections",
                column: "OwnerId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Traducoes_Dono",
                table: "Traducoes");

            migrationBuilder.DropIndex(
                name: "IX_AiModels_OwnerId",
                table: "AiModels");

            migrationBuilder.DropIndex(
                name: "IX_AiConnections_OwnerId",
                table: "AiConnections");

            migrationBuilder.DropColumn(
                name: "Dono",
                table: "Traducoes");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "AiModels");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                table: "AiConnections");
        }
    }
}
