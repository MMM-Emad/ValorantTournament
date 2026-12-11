using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddMatchMapScores : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ResultEnteredAt",
                table: "MatchMaps",
                type: "datetime2",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ResultEnteredByAdminId",
                table: "MatchMaps",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TeamAScore",
                table: "MatchMaps",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TeamBScore",
                table: "MatchMaps",
                type: "int",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ResultEnteredAt",
                table: "MatchMaps");

            migrationBuilder.DropColumn(
                name: "ResultEnteredByAdminId",
                table: "MatchMaps");

            migrationBuilder.DropColumn(
                name: "TeamAScore",
                table: "MatchMaps");

            migrationBuilder.DropColumn(
                name: "TeamBScore",
                table: "MatchMaps");
        }
    }
}
