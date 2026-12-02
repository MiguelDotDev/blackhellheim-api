using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlackHellHeim.Infraestructura.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class AgregarIntentosPago : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "IntentosPago",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PedidoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    SesionStripeId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: false),
                    Url = table.Column<string>(type: "varchar(2048)", unicode: false, maxLength: 2048, nullable: false),
                    Estado = table.Column<string>(type: "varchar(12)", unicode: false, maxLength: 12, nullable: false),
                    Metodo = table.Column<string>(type: "varchar(30)", unicode: false, maxLength: 30, nullable: true),
                    MontoCentavos = table.Column<long>(type: "bigint", nullable: false),
                    Alerta = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: true),
                    MontoCobradoCentavos = table.Column<long>(type: "bigint", nullable: true),
                    MonedaCobrada = table.Column<string>(type: "varchar(3)", unicode: false, maxLength: 3, nullable: true),
                    PaymentIntentId = table.Column<string>(type: "varchar(100)", unicode: false, maxLength: 100, nullable: true),
                    CreadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ExpiraUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActualizadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_IntentosPago", x => x.Id);
                    table.ForeignKey(
                        name: "FK_IntentosPago_Pedidos_PedidoId",
                        column: x => x.PedidoId,
                        principalSchema: "dbo",
                        principalTable: "Pedidos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_IntentosPago_PedidoId_Estado",
                schema: "dbo",
                table: "IntentosPago",
                columns: new[] { "PedidoId", "Estado" });

            migrationBuilder.CreateIndex(
                name: "IX_IntentosPago_SesionStripeId",
                schema: "dbo",
                table: "IntentosPago",
                column: "SesionStripeId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_IntentosPago_Vigente",
                schema: "dbo",
                table: "IntentosPago",
                column: "PedidoId",
                unique: true,
                filter: "[Estado] IN ('Creado','Pendiente')");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "IntentosPago",
                schema: "dbo");
        }
    }
}
