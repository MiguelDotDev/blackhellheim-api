using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BlackHellHeim.Infraestructura.Persistencia.Migraciones
{
    /// <inheritdoc />
    public partial class AgregarResenas : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Resenas",
                schema: "dbo",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    UsuarioId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DisenoId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Estrellas = table.Column<byte>(type: "tinyint", nullable: false),
                    Comentario = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Alias = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Oculta = table.Column<bool>(type: "bit", nullable: false),
                    CreadaUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ActualizadaUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EliminadaUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Resenas", x => x.Id);
                    table.CheckConstraint("CK_Resenas_Estrellas", "[Estrellas] BETWEEN 1 AND 5");
                    table.ForeignKey(
                        name: "FK_Resenas_AspNetUsers_UsuarioId",
                        column: x => x.UsuarioId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_Resenas_Disenos_DisenoId",
                        column: x => x.DisenoId,
                        principalSchema: "dbo",
                        principalTable: "Disenos",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Resenas_DisenoId_CreadaUtc",
                schema: "dbo",
                table: "Resenas",
                columns: new[] { "DisenoId", "CreadaUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_Resenas_UsuarioId_DisenoId",
                schema: "dbo",
                table: "Resenas",
                columns: new[] { "UsuarioId", "DisenoId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Resenas",
                schema: "dbo");
        }
    }
}
