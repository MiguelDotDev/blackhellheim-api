using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlackHellHeim.Infraestructura.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class AgregarCodigosCreadora : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CodigoCreadora",
                schema: "dbo",
                table: "Pedidos",
                type: "varchar(20)",
                unicode: false,
                maxLength: 20,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "CodigosCreadora",
                schema: "dbo",
                columns: table => new
                {
                    Codigo = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    NombreCreadora = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Activo = table.Column<bool>(type: "bit", nullable: false),
                    CreadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CodigosCreadora", x => x.Codigo);
                    table.CheckConstraint("CK_CodigosCreadora_Codigo", "LEN([Codigo]) >= 4");
                });

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_CodigoCreadora",
                schema: "dbo",
                table: "Pedidos",
                column: "CodigoCreadora");

            migrationBuilder.CreateIndex(
                name: "IX_CodigosCreadora_CreadoUtc",
                schema: "dbo",
                table: "CodigosCreadora",
                column: "CreadoUtc");

            migrationBuilder.AddForeignKey(
                name: "FK_Pedidos_CodigosCreadora_CodigoCreadora",
                schema: "dbo",
                table: "Pedidos",
                column: "CodigoCreadora",
                principalSchema: "dbo",
                principalTable: "CodigosCreadora",
                principalColumn: "Codigo",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Pedidos_CodigosCreadora_CodigoCreadora",
                schema: "dbo",
                table: "Pedidos");

            migrationBuilder.DropTable(
                name: "CodigosCreadora",
                schema: "dbo");

            migrationBuilder.DropIndex(
                name: "IX_Pedidos_CodigoCreadora",
                schema: "dbo",
                table: "Pedidos");

            migrationBuilder.DropColumn(
                name: "CodigoCreadora",
                schema: "dbo",
                table: "Pedidos");
        }
    }
}
