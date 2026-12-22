using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PdfTranslator.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RemoveOwners : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Cada usuário tinha o seu modelo padrão; sem usuários só pode haver um: fica o mais antigo.
            migrationBuilder.Sql("""
                UPDATE ia."AiModels" SET "IsDefault" = false
                WHERE "IsDefault" AND "Id" <> (SELECT "Id" FROM ia."AiModels" WHERE "IsDefault" ORDER BY "CreatedAt" LIMIT 1);
                """);

            migrationBuilder.DropIndex(
                name: "IX_Traducoes_Dono",
                schema: "traducao",
                table: "Traducoes");

            migrationBuilder.DropIndex(
                name: "IX_AiModels_OwnerId",
                schema: "ia",
                table: "AiModels");

            migrationBuilder.DropIndex(
                name: "IX_AiConnections_OwnerId",
                schema: "ia",
                table: "AiConnections");

            migrationBuilder.DropColumn(
                name: "Dono",
                schema: "traducao",
                table: "Traducoes");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                schema: "ia",
                table: "AiModels");

            migrationBuilder.DropColumn(
                name: "OwnerId",
                schema: "ia",
                table: "AiConnections");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Dono",
                schema: "traducao",
                table: "Traducoes",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "OwnerId",
                schema: "ia",
                table: "AiModels",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "OwnerId",
                schema: "ia",
                table: "AiConnections",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_Traducoes_Dono",
                schema: "traducao",
                table: "Traducoes",
                column: "Dono");

            migrationBuilder.CreateIndex(
                name: "IX_AiModels_OwnerId",
                schema: "ia",
                table: "AiModels",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_AiConnections_OwnerId",
                schema: "ia",
                table: "AiConnections",
                column: "OwnerId");
        }
    }
}
