using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignMy2257.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddImageEditing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BrowserHash",
                table: "StagedImages",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Edit",
                table: "StagedImages",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "SourceFileId",
                table: "StagedImages",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BrowserHash",
                table: "StagedImages");

            migrationBuilder.DropColumn(
                name: "Edit",
                table: "StagedImages");

            migrationBuilder.DropColumn(
                name: "SourceFileId",
                table: "StagedImages");
        }
    }
}
