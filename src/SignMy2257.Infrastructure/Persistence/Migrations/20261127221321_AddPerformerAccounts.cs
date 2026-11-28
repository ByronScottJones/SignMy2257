using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignMy2257.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPerformerAccounts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "PerformerUserId",
                table: "Submissions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PerformerProfiles",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DetailsProtected = table.Column<string>(type: "TEXT", nullable: false),
                    UpdatedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PerformerProfiles", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_PerformerProfiles_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "SavedImages",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    UserId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    FileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Size = table.Column<long>(type: "INTEGER", nullable: false),
                    Sha256 = table.Column<string>(type: "TEXT", nullable: false),
                    Width = table.Column<int>(type: "INTEGER", nullable: false),
                    Height = table.Column<int>(type: "INTEGER", nullable: false),
                    UploadedUtc = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedImages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SavedImages_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Submissions_PerformerUserId",
                table: "Submissions",
                column: "PerformerUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SavedImages_UserId_Kind",
                table: "SavedImages",
                columns: new[] { "UserId", "Kind" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Submissions_AspNetUsers_PerformerUserId",
                table: "Submissions",
                column: "PerformerUserId",
                principalTable: "AspNetUsers",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Submissions_AspNetUsers_PerformerUserId",
                table: "Submissions");

            migrationBuilder.DropTable(
                name: "PerformerProfiles");

            migrationBuilder.DropTable(
                name: "SavedImages");

            migrationBuilder.DropIndex(
                name: "IX_Submissions_PerformerUserId",
                table: "Submissions");

            migrationBuilder.DropColumn(
                name: "PerformerUserId",
                table: "Submissions");
        }
    }
}
