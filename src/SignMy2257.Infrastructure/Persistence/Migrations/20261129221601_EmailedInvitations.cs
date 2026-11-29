using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SignMy2257.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class EmailedInvitations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "EmailProtected",
                table: "Participations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "MessageId",
                table: "Participations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "RecipientHash",
                table: "Outbox",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "IssuedByUserId",
                table: "Invitations",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_Outbox_RecipientHash",
                table: "Outbox",
                column: "RecipientHash");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Outbox_RecipientHash",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "EmailProtected",
                table: "Participations");

            migrationBuilder.DropColumn(
                name: "MessageId",
                table: "Participations");

            migrationBuilder.DropColumn(
                name: "RecipientHash",
                table: "Outbox");

            migrationBuilder.DropColumn(
                name: "IssuedByUserId",
                table: "Invitations");
        }
    }
}
