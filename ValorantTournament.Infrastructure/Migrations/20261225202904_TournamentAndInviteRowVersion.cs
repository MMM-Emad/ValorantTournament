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

            // Legacy cleanup so the filtered unique index below cannot
            // fail with SQL error 1505 on a database that predates the
            // invite expiry sweep: invites that lapsed while still
            // Pending are expired (Status 3, mirroring the app sweep,
            // which leaves RespondedAt untouched), then any remaining
            // duplicate pending invites for the same team/player keep
            // only the newest and cancel (Status 4) the older ones.
            // ExpiresAt/CreatedAt are UTC datetime2.
            migrationBuilder.Sql(
                """
                UPDATE [TeamInvites]
                SET [Status] = 3
                WHERE [Status] = 0 AND [ExpiresAt] <= SYSUTCDATETIME();

                WITH [Ranked] AS (
                    SELECT [Id],
                           ROW_NUMBER() OVER (
                               PARTITION BY [TeamId], [InvitedUserId]
                               ORDER BY [CreatedAt] DESC, [Id] DESC) AS [Rn]
                    FROM [TeamInvites]
                    WHERE [Status] = 0 AND [InvitedUserId] IS NOT NULL
                )
                UPDATE [i]
                SET [Status] = 4, [RespondedAt] = SYSUTCDATETIME()
                FROM [TeamInvites] AS [i]
                INNER JOIN [Ranked] AS [r] ON [r].[Id] = [i].[Id]
                WHERE [r].[Rn] > 1;
                """);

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
