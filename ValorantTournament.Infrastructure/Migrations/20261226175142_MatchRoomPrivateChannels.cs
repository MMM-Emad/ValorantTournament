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
            // DESTRUCTIVE: the pre-private-channel schema allows one room
            // per match, so private admin-captain rooms and their messages
            // cannot survive a rollback. Delete them up front so the
            // unique MatchId index below can be recreated instead of the
            // Down failing halfway with duplicate keys. Screenshot assets
            // of deleted messages stay orphaned in Cloudinary.
            migrationBuilder.Sql(
                """
                DELETE [m]
                FROM [MatchMessages] AS [m]
                INNER JOIN [MatchRooms] AS [r] ON [r].[Id] = [m].[MatchRoomId]
                WHERE [r].[TeamId] IS NOT NULL;

                DELETE FROM [MatchRooms] WHERE [TeamId] IS NOT NULL;
                """);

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
