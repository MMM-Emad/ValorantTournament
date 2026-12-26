using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MatchRoomPrivateChannels : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_MatchRooms_MatchId",
                table: "MatchRooms");

            migrationBuilder.AddColumn<int>(
                name: "TeamId",
                table: "MatchRooms",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_MatchRooms_MatchId",
                table: "MatchRooms",
                column: "MatchId",
                unique: true,
                filter: "[TeamId] IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MatchRooms_MatchId_TeamId",
                table: "MatchRooms",
                columns: new[] { "MatchId", "TeamId" },
                unique: true,
                filter: "[TeamId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_MatchRooms_TeamId",
                table: "MatchRooms",
                column: "TeamId");

            migrationBuilder.AddForeignKey(
                name: "FK_MatchRooms_Teams_TeamId",
                table: "MatchRooms",
                column: "TeamId",
                principalTable: "Teams",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_MatchRooms_Teams_TeamId",
                table: "MatchRooms");

            migrationBuilder.DropIndex(
                name: "IX_MatchRooms_MatchId",
                table: "MatchRooms");

            migrationBuilder.DropIndex(
                name: "IX_MatchRooms_MatchId_TeamId",
                table: "MatchRooms");

            migrationBuilder.DropIndex(
                name: "IX_MatchRooms_TeamId",
                table: "MatchRooms");

            migrationBuilder.DropColumn(
                name: "TeamId",
                table: "MatchRooms");

            migrationBuilder.CreateIndex(
                name: "IX_MatchRooms_MatchId",
                table: "MatchRooms",
                column: "MatchId",
                unique: true);
        }
    }
}
