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
            migrationBuilder.CreateTable(
                name: "Traducoes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    Arquivo = table.Column<string>(type: "text", nullable: false),
                    IdiomaDestino = table.Column<string>(type: "text", nullable: false),
                    IdiomaOrigem = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<string>(type: "text", nullable: false),
                    TotalPaginas = table.Column<int>(type: "integer", nullable: false),
                    PaginasTraduzidas = table.Column<int>(type: "integer", nullable: false),
                    Erro = table.Column<string>(type: "text", nullable: true),
                    CriadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    AtualizadoEm = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Traducoes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Trechos",
                columns: table => new
                {
                    TraducaoId = table.Column<Guid>(type: "uuid", nullable: false),
                    Pagina = table.Column<int>(type: "integer", nullable: false),
                    Indice = table.Column<int>(type: "integer", nullable: false),
                    Texto = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Trechos", x => new { x.TraducaoId, x.Pagina, x.Indice });
                    table.ForeignKey(
                        name: "FK_Trechos_Traducoes_TraducaoId",
                        column: x => x.TraducaoId,
                        principalTable: "Traducoes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Trechos");

            migrationBuilder.DropTable(
                name: "Traducoes");
        }
    }
}
