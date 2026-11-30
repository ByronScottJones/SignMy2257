using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignMy2257.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CoProducers : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CoProducerInvitations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProductionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    NormalizedEmail = table.Column<string>(type: "TEXT", nullable: false),
                    TokenHash = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    ExpiresUtc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    UsedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    RevokedUtc = table.Column<DateTime>(type: "TEXT", nullable: true),
                    MessageId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoProducerInvitations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CoProducerInvitations_Productions_ProductionId",
                        column: x => x.ProductionId,
                        principalTable: "Productions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoProducerInvitations_NormalizedEmail",
                table: "CoProducerInvitations",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "IX_CoProducerInvitations_ProductionId",
                table: "CoProducerInvitations",
                column: "ProductionId");

            migrationBuilder.CreateIndex(
                name: "IX_CoProducerInvitations_TokenHash",
                table: "CoProducerInvitations",
                column: "TokenHash",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoProducerInvitations");
        }
    }
}
