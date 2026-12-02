using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlackHellHeim.Infraestructura.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class AgregarPedidos : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "MensajesSalida",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Tipo = table.Column<string>(type: "varchar(60)", unicode: false, maxLength: 60, nullable: false),
                    Carga = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ProcesadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Intentos = table.Column<int>(type: "int", nullable: false),
                    ProximoIntentoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Error = table.Column<string>(type: "varchar(500)", unicode: false, maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MensajesSalida", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Pedidos",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Estado = table.Column<string>(type: "varchar(16)", unicode: false, maxLength: 16, nullable: false),
                    ClaveIdempotencia = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    HuellaCuerpo = table.Column<string>(type: "char(64)", nullable: false),
                    SubtotalMxn = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    EnvioMxn = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    TotalMxn = table.Column<decimal>(type: "decimal(18,2)", nullable: false),
                    MetodoEnvioId = table.Column<string>(type: "varchar(60)", unicode: false, maxLength: 60, nullable: false),
                    MetodoEnvioNombre = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    DiasEnvioMin = table.Column<int>(type: "int", nullable: false),
                    DiasEnvioMax = table.Column<int>(type: "int", nullable: false),
                    DestinatarioNombre = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Telefono = table.Column<string>(type: "varchar(20)", unicode: false, maxLength: 20, nullable: false),
                    Calle = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Ciudad = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    EstadoDomicilio = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    CodigoPostal = table.Column<string>(type: "char(5)", nullable: false),
                    CreadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PagadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ActualizadoUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pedidos", x => x.Id);
                    table.CheckConstraint("CK_Pedidos_Total", "[TotalMxn] = [SubtotalMxn] + [EnvioMxn]");
                    table.ForeignKey(
                        name: "FK_Pedidos_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LineasPedido",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    PedidoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisenoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    VarianteId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Cantidad = table.Column<byte>(type: "tinyint", nullable: false),
                    PrecioUnitarioMxn = table.Column<decimal>(type: "decimal(18,2)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LineasPedido", x => x.Id);
                    table.CheckConstraint("CK_LineasPedido_Cantidad", "[Cantidad] BETWEEN 1 AND 10");
                    table.ForeignKey(
                        name: "FK_LineasPedido_DisenosVariantes_DisenoId_VarianteId",
                        columns: x => new { x.DisenoId, x.VarianteId },
                        principalSchema: "dbo",
                        principalTable: "DisenosVariantes",
                        principalColumns: new[] { "DisenoId", "VarianteId" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineasPedido_Disenos_DisenoId",
                        column: x => x.DisenoId,
                        principalSchema: "dbo",
                        principalTable: "Disenos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_LineasPedido_Pedidos_PedidoId",
                        column: x => x.PedidoId,
                        principalSchema: "dbo",
                        principalTable: "Pedidos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_LineasPedido_Variantes_VarianteId",
                        column: x => x.VarianteId,
                        principalSchema: "dbo",
                        principalTable: "Variantes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_LineasPedido_DisenoId_VarianteId",
                schema: "dbo",
                table: "LineasPedido",
                columns: new[] { "DisenoId", "VarianteId" });

            migrationBuilder.CreateIndex(
                name: "IX_LineasPedido_PedidoId_DisenoId_VarianteId",
                schema: "dbo",
                table: "LineasPedido",
                columns: new[] { "PedidoId", "DisenoId", "VarianteId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_LineasPedido_VarianteId",
                schema: "dbo",
                table: "LineasPedido",
                column: "VarianteId");

            migrationBuilder.CreateIndex(
                name: "IX_MensajesSalida_ProcesadoUtc_CreadoUtc",
                schema: "dbo",
                table: "MensajesSalida",
                columns: new[] { "ProcesadoUtc", "CreadoUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_UsuarioId_ClaveIdempotencia",
                schema: "dbo",
                table: "Pedidos",
                columns: new[] { "UsuarioId", "ClaveIdempotencia" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Pedidos_UsuarioId_CreadoUtc",
                schema: "dbo",
                table: "Pedidos",
                columns: new[] { "UsuarioId", "CreadoUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "LineasPedido",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "MensajesSalida",
                schema: "dbo");

            migrationBuilder.DropTable(
                name: "Pedidos",
                schema: "dbo");
        }
    }
}
