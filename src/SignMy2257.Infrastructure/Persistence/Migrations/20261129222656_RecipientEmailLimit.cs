using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignMy2257.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class RecipientEmailLimit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PerformerEmailsPerDay",
                table: "AspNetUsers",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "EmailRefusals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Utc = table.Column<DateTime>(type: "TEXT", nullable: false),
                    OrgId = table.Column<Guid>(type: "TEXT", nullable: false),
                    MemberUserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RecipientUserId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailRefusals", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_EmailRefusals_Utc",
                table: "EmailRefusals",
                column: "Utc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "EmailRefusals");

            migrationBuilder.DropColumn(
                name: "PerformerEmailsPerDay",
                table: "AspNetUsers");
        }
    }
}
