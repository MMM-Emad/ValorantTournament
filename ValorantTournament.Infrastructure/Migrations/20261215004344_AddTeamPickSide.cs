using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddTeamPickSide : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDeciderSide",
                table: "VetoSteps",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "Side",
                table: "VetoSteps",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PickedSide",
                table: "MatchMaps",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsDeciderSide",
                table: "VetoSteps");

            migrationBuilder.DropColumn(
                name: "Side",
                table: "VetoSteps");

            migrationBuilder.DropColumn(
                name: "PickedSide",
                table: "MatchMaps");
        }
    }
}
