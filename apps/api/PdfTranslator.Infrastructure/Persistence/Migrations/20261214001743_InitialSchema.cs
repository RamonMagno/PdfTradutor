using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PdfTranslator.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class InitialSchema : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "ia");

            migrationBuilder.EnsureSchema(
                name: "traducao");

            migrationBuilder.AlterDatabase()
                .Annotation("Npgsql:PostgresExtension:unaccent", ",,");

            migrationBuilder.CreateTable(
                name: "AiConnections",
                schema: "ia",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<string>(type: "text", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    Provider = table.Column<string>(type: "text", nullable: false),
                    BaseUrl = table.Column<string>(type: "text", nullable: true),
                    ProtectedApiKey = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiConnections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Traducoes",
                schema: "traducao",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Dono = table.Column<string>(type: "text", nullable: false),
                    Arquivo = table.Column<string>(type: "text", nullable: false),
                    IdiomaDestino = table.Column<string>(type: "text", nullable: false),
                    IdiomaOrigem = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    TotalPaginas = table.Column<int>(type: "integer", nullable: false),
                    PaginasTraduzidas = table.Column<int>(type: "integer", nullable: false),
                    Erro = table.Column<string>(type: "text", nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AtualizadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PriorizadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Traducoes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AiModels",
                schema: "ia",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    OwnerId = table.Column<string>(type: "text", nullable: false),
                    ConnectionId = table.Column<Guid>(type: "uuid", nullable: false),
                    Name = table.Column<string>(type: "text", nullable: false),
                    ModelId = table.Column<string>(type: "text", nullable: false),
                    IsDefault = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AiModels", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AiModels_AiConnections_ConnectionId",
                        column: x => x.ConnectionId,
                        principalSchema: "ia",
                        principalTable: "AiConnections",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Trechos",
                schema: "traducao",
                columns: table => new
                {
                    TraducaoId = table.Column<Guid>(type: "uuid", nullable: false),
                    Pagina = table.Column<int>(type: "integer", nullable: false),
                    Indice = table.Column<int>(type: "integer", nullable: false),
                    Texto = table.Column<string>(type: "text", nullable: false),
                    HashOriginal = table.Column<string>(type: "text", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Trechos", x => new { x.TraducaoId, x.Pagina, x.Indice });
                    table.ForeignKey(
                        name: "FK_Trechos_Traducoes_TraducaoId",
                        column: x => x.TraducaoId,
                        principalSchema: "traducao",
                        principalTable: "Traducoes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AiConnections_OwnerId",
                schema: "ia",
                table: "AiConnections",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_AiModels_ConnectionId",
                schema: "ia",
                table: "AiModels",
                column: "ConnectionId");

            migrationBuilder.CreateIndex(
                name: "IX_AiModels_OwnerId",
                schema: "ia",
                table: "AiModels",
                column: "OwnerId");

            migrationBuilder.CreateIndex(
                name: "IX_Traducoes_Dono",
                schema: "traducao",
                table: "Traducoes",
                column: "Dono");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AiModels",
                schema: "ia");

            migrationBuilder.DropTable(
                name: "Trechos",
                schema: "traducao");

            migrationBuilder.DropTable(
                name: "AiConnections",
                schema: "ia");

            migrationBuilder.DropTable(
                name: "Traducoes",
                schema: "traducao");
        }
    }
}
