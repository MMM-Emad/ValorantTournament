using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class UniqueGuestTokenHashIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_GuestTokenHash",
                table: "SupportTickets");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_GuestTokenHash",
                table: "SupportTickets",
                column: "GuestTokenHash",
                unique: true,
                filter: "[GuestTokenHash] IS NOT NULL");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SupportTickets_GuestTokenHash",
                table: "SupportTickets");

            migrationBuilder.CreateIndex(
                name: "IX_SupportTickets_GuestTokenHash",
                table: "SupportTickets",
                column: "GuestTokenHash");
        }
    }
}
