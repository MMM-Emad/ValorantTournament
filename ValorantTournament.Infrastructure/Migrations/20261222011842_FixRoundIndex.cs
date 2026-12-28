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

            // Not unique, unlike the original: once a double-elimination
            // bracket exists, upper and lower rounds share round numbers
            // within a tournament, so recreating the old unique index
            // would fail. The rolled-back schema keeps the index for
            // lookups without the constraint the data can no longer meet.
            migrationBuilder.CreateIndex(
                name: "IX_Rounds_TournamentId_RoundNumber",
                table: "Rounds",
                columns: new[] { "TournamentId", "RoundNumber" });
        }
    }
}
