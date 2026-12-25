using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TournamentAndInviteRowVersion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TeamInvites_TeamId_InvitedUserId",
                table: "TeamInvites");

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "Tournaments",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.AddColumn<byte[]>(
                name: "RowVersion",
                table: "TeamInvites",
                type: "rowversion",
                rowVersion: true,
                nullable: false,
                defaultValue: new byte[0]);

            migrationBuilder.CreateIndex(
                name: "IX_TeamInvites_TeamId_InvitedUserId",
                table: "TeamInvites",
                columns: new[] { "TeamId", "InvitedUserId" },
                unique: true,
                filter: "[Status] = 0 AND [InvitedUserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TeamInvites_TeamId_InvitedUserId",
                table: "TeamInvites");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "Tournaments");

            migrationBuilder.DropColumn(
                name: "RowVersion",
                table: "TeamInvites");

            migrationBuilder.CreateIndex(
                name: "IX_TeamInvites_TeamId_InvitedUserId",
                table: "TeamInvites",
                columns: new[] { "TeamId", "InvitedUserId" });
        }
    }
}
