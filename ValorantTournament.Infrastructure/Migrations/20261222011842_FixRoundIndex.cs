using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class FixRoundIndex : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Rounds_TournamentId_RoundNumber",
                table: "Rounds");

            migrationBuilder.CreateIndex(
                name: "IX_Rounds_TournamentId_IsLowerBracket_RoundNumber",
                table: "Rounds",
                columns: new[] { "TournamentId", "IsLowerBracket", "RoundNumber" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Rounds_TournamentId_IsLowerBracket_RoundNumber",
                table: "Rounds");

            migrationBuilder.CreateIndex(
                name: "IX_Rounds_TournamentId_RoundNumber",
                table: "Rounds",
                columns: new[] { "TournamentId", "RoundNumber" },
                unique: true);
        }
    }
}
