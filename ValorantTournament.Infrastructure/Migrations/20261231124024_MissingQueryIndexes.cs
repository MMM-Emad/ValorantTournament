using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class MissingQueryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_VetoSessions_State",
                table: "VetoSessions");

            migrationBuilder.DropIndex(
                name: "IX_TeamInvites_InvitedUserId",
                table: "TeamInvites");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_TournamentId",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_MatchResultLogs_MatchId_CreatedAt",
                table: "MatchResultLogs");

            migrationBuilder.DropIndex(
                name: "IX_MatchMaps_MatchId_MapNumber",
                table: "MatchMaps");

            migrationBuilder.DropIndex(
                name: "IX_Matches_TournamentId",
                table: "Matches");

            migrationBuilder.CreateIndex(
                name: "IX_VetoSessions_State",
                table: "VetoSessions",
                column: "State")
                .Annotation("SqlServer:Include", new[] { "MatchId" });

            migrationBuilder.CreateIndex(
                name: "IX_Teams_TournamentId_Status",
                table: "Teams",
                columns: new[] { "TournamentId", "Status" })
                .Annotation("SqlServer:Include", new[] { "Name", "CaptainUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_TeamInvites_InvitedUserId_Status_ExpiresAt",
                table: "TeamInvites",
                columns: new[] { "InvitedUserId", "Status", "ExpiresAt" })
                .Annotation("SqlServer:Include", new[] { "TeamId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_TeamInvites_TeamId_Status_ExpiresAt",
                table: "TeamInvites",
                columns: new[] { "TeamId", "Status", "ExpiresAt" })
                .Annotation("SqlServer:Include", new[] { "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_Status_ClosedAt",
                table: "SupportTickets",
                columns: new[] { "Status", "ClosedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_TournamentId_Status_LastMessageAt",
                table: "SupportTickets",
                columns: new[] { "TournamentId", "Status", "LastMessageAt" });

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_UserId_Status_ClosedAt",
                table: "SupportTickets",
                columns: new[] { "UserId", "Status", "ClosedAt" })
                .Annotation("SqlServer:Include", new[] { "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchRooms_MatchId_TeamId_Lookup",
                table: "MatchRooms",
                columns: new[] { "MatchId", "TeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchResultLogs_MatchId_CreatedAt_Id",
                table: "MatchResultLogs",
                columns: new[] { "MatchId", "CreatedAt", "Id" },
                descending: new[] { false, true, true })
                .Annotation("SqlServer:Include", new[] { "TeamAScore", "TeamBScore", "WinnerTeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchMaps_MatchId_MapNumber",
                table: "MatchMaps",
                columns: new[] { "MatchId", "MapNumber" },
                unique: true)
                .Annotation("SqlServer:Include", new[] { "MapId", "MapName", "WinnerTeamId", "TeamAScore", "TeamBScore", "SidePickedByTeamId", "PickedSide" });

            migrationBuilder.CreateIndex(
                name: "IX_Matches_TournamentId",
                table: "Matches",
                column: "TournamentId",
                filter: "[NextMatchId] IS NULL AND [LoserNextMatchId] IS NULL AND [WinnerTeamId] IS NOT NULL")
                .Annotation("SqlServer:Include", new[] { "WinnerTeamId" });

            migrationBuilder.CreateIndex(
                name: "IX_Matches_TournamentId_Status",
                table: "Matches",
                columns: new[] { "TournamentId", "Status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_VetoSessions_State",
                table: "VetoSessions");

            migrationBuilder.DropIndex(
                name: "IX_Teams_TournamentId_Status",
                table: "Teams");

            migrationBuilder.DropIndex(
                name: "IX_TeamInvites_InvitedUserId_Status_ExpiresAt",
                table: "TeamInvites");

            migrationBuilder.DropIndex(
                name: "IX_TeamInvites_TeamId_Status_ExpiresAt",
                table: "TeamInvites");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_Status_ClosedAt",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_TournamentId_Status_LastMessageAt",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_UserId_Status_ClosedAt",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_MatchRooms_MatchId_TeamId_Lookup",
                table: "MatchRooms");

            migrationBuilder.DropIndex(
                name: "IX_MatchResultLogs_MatchId_CreatedAt_Id",
                table: "MatchResultLogs");

            migrationBuilder.DropIndex(
                name: "IX_MatchMaps_MatchId_MapNumber",
                table: "MatchMaps");

            migrationBuilder.DropIndex(
                name: "IX_Matches_TournamentId",
                table: "Matches");

            migrationBuilder.DropIndex(
                name: "IX_Matches_TournamentId_Status",
                table: "Matches");

            migrationBuilder.CreateIndex(
                name: "IX_VetoSessions_State",
                table: "VetoSessions",
                column: "State");

            migrationBuilder.CreateIndex(
                name: "IX_TeamInvites_InvitedUserId",
                table: "TeamInvites",
                column: "InvitedUserId");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_TournamentId",
                table: "SupportTickets",
                column: "TournamentId");

            migrationBuilder.CreateIndex(
                name: "IX_MatchResultLogs_MatchId_CreatedAt",
                table: "MatchResultLogs",
                columns: new[] { "MatchId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_MatchMaps_MatchId_MapNumber",
                table: "MatchMaps",
                columns: new[] { "MatchId", "MapNumber" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Matches_TournamentId",
                table: "Matches",
                column: "TournamentId");
        }
    }
}
