using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlackHellHeim.Infraestructura.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class AgregarSeguimientosEnvio : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SeguimientosEnvio",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PedidoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EnvioIdExterno = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    Transportista = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Numero = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    UrlRastreo = table.Column<string>(type: "varchar(500)", unicode: false, maxLength: 500, nullable: true),
                    EnviadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SeguimientosEnvio", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SeguimientosEnvio_Pedidos_PedidoId",
                        column: x => x.PedidoId,
                        principalSchema: "dbo",
                        principalTable: "Pedidos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SeguimientosEnvio_PedidoId_EnvioIdExterno",
                schema: "dbo",
                table: "SeguimientosEnvio",
                columns: new[] { "PedidoId", "EnvioIdExterno" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SeguimientosEnvio",
                schema: "dbo");
        }
    }
}
