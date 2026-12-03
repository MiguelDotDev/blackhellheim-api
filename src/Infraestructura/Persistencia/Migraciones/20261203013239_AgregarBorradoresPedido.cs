using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlackHellHeim.Infraestructura.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class AgregarBorradoresPedido : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "BorradoresPedido",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PedidoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PrintfulOrderId = table.Column<string>(type: "varchar(60)", unicode: false, maxLength: 60, nullable: true),
                    Estado = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    Motivo = table.Column<string>(type: "varchar(300)", unicode: false, maxLength: 300, nullable: true),
                    CreadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActualizadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BorradoresPedido", x => x.Id);
                    table.ForeignKey(
                        name: "FK_BorradoresPedido_Pedidos_PedidoId",
                        column: x => x.PedidoId,
                        principalSchema: "dbo",
                        principalTable: "Pedidos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_BorradoresPedido_PedidoId",
                schema: "dbo",
                table: "BorradoresPedido",
                column: "PedidoId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_BorradoresPedido_PrintfulOrderId",
                schema: "dbo",
                table: "BorradoresPedido",
                column: "PrintfulOrderId",
                unique: true,
                filter: "[PrintfulOrderId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "BorradoresPedido",
                schema: "dbo");
        }
    }
}
