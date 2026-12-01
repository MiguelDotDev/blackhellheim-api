using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlackHellHeim.Infraestructura.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class AgregarCarrito : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Carritos",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActualizadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Carritos", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Carritos_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "LineasCarrito",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CarritoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisenoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VarianteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Cantidad = table.Column<byte>(type: "tinyint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LineasCarrito", x => x.Id);
                    table.CheckConstraint("CK_LineasCarrito_Cantidad", "[Cantidad] BETWEEN 1 AND 10");
                    table.ForeignKey(
                        name: "FK_LineasCarrito_Carritos_CarritoId",
                        column: x => x.CarritoId,
                        principalSchema: "dbo",
                        principalTable: "Carritos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LineasCarrito_DisenosVariantes_DisenoId_VarianteId",
                        columns: x => new { x.DisenoId, x.VarianteId },
                        principalSchema: "dbo",
                        principalTable: "DisenosVariantes",
                        principalColumns: new[] { "DisenoId", "VarianteId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineasCarrito_Disenos_DisenoId",
                        column: x => x.DisenoId,
                        principalSchema: "dbo",
                        principalTable: "Disenos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineasCarrito_Variantes_VarianteId",
                        column: x => x.VarianteId,
                        principalSchema: "dbo",
                        principalTable: "Variantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Carritos_UsuarioId",
                schema: "dbo",
                table: "Carritos",
                column: "UsuarioId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LineasCarrito_CarritoId_DisenoId_VarianteId",
                schema: "dbo",
                table: "LineasCarrito",
                columns: new[] { "CarritoId", "DisenoId", "VarianteId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LineasCarrito_DisenoId_VarianteId",
                schema: "dbo",
                table: "LineasCarrito",
                columns: new[] { "DisenoId", "VarianteId" });

            migrationBuilder.CreateIndex(
                name: "IX_LineasCarrito_VarianteId",
                schema: "dbo",
                table: "LineasCarrito",
                column: "VarianteId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LineasCarrito",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Carritos",
                schema: "dbo");
        }
    }
}
