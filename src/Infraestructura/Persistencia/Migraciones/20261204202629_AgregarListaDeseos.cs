using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlackHellHeim.Infraestructura.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class AgregarListaDeseos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ListaDeseos",
                schema: "dbo",
                columns: table => new
                {
                    UsuarioId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisenoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ListaDeseos", x => new { x.UsuarioId, x.DisenoId });
                    table.ForeignKey(
                        name: "FK_ListaDeseos_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ListaDeseos_Disenos_DisenoId",
                        column: x => x.DisenoId,
                        principalSchema: "dbo",
                        principalTable: "Disenos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ListaDeseos_DisenoId",
                schema: "dbo",
                table: "ListaDeseos",
                column: "DisenoId");

            migrationBuilder.CreateIndex(
                name: "IX_ListaDeseos_UsuarioId_CreadoUtc",
                schema: "dbo",
                table: "ListaDeseos",
                columns: new[] { "UsuarioId", "CreadoUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ListaDeseos",
                schema: "dbo");
        }
    }
}
