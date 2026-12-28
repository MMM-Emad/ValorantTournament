using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GuestSupportTickets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_UserId",
                table: "SupportTickets");

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "SupportTickets",
                type: "nvarchar(450)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.AddColumn<string>(
                name: "GuestEmail",
                table: "SupportTickets",
                type: "nvarchar(256)",
                maxLength: 256,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuestName",
                table: "SupportTickets",
                type: "nvarchar(60)",
                maxLength: 60,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "GuestTokenHash",
                table: "SupportTickets",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SenderUserId",
                table: "SupportTicketMessages",
                type: "nvarchar(450)",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "nvarchar(450)");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_GuestEmail",
                table: "SupportTickets",
                column: "GuestEmail",
                unique: true,
                filter: "[Status] = 0 AND [GuestEmail] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_GuestTokenHash",
                table: "SupportTickets",
                column: "GuestTokenHash");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_UserId",
                table: "SupportTickets",
                column: "UserId",
                unique: true,
                filter: "[Status] = 0 AND [UserId] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // DESTRUCTIVE: guest tickets have no account, so they cannot
            // survive UserId becoming non-nullable again. Delete them and
            // their messages up front so the Down succeeds deterministically
            // instead of failing on the NOT NULL alter (or silently
            // reassigning them to the empty-string default). Screenshot
            // assets of deleted messages stay orphaned in Cloudinary.
            migrationBuilder.Sql(
                """
                DELETE [m]
                FROM [SupportTicketMessages] AS [m]
                INNER JOIN [SupportTickets] AS [t] ON [t].[Id] = [m].[SupportTicketId]
                WHERE [t].[UserId] IS NULL;

                DELETE FROM [SupportTickets] WHERE [UserId] IS NULL;
                """);

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_GuestEmail",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_GuestTokenHash",
                table: "SupportTickets");

            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_UserId",
                table: "SupportTickets");

            migrationBuilder.DropColumn(
                name: "GuestEmail",
                table: "SupportTickets");

            migrationBuilder.DropColumn(
                name: "GuestName",
                table: "SupportTickets");

            migrationBuilder.DropColumn(
                name: "GuestTokenHash",
                table: "SupportTickets");

            migrationBuilder.AlterColumn<string>(
                name: "UserId",
                table: "SupportTickets",
                type: "nvarchar(450)",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(450)",
                oldNullable: true);

            migrationBuilder.AlterColumn<string>(
                name: "SenderUserId",
                table: "SupportTicketMessages",
                type: "nvarchar(450)",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "nvarchar(450)",
                oldNullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_UserId",
                table: "SupportTickets",
                column: "UserId",
                unique: true,
                filter: "[Status] = 0");
        }
    }
}
