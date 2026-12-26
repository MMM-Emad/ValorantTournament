using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class TournamentBannerPublicId : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BannerPublicId",
                table: "Tournaments",
                type: "nvarchar(200)",
                maxLength: 200,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "BannerPublicId",
                table: "Tournaments");
        }
    }
}
