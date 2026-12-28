using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ValorantTournament.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class RemoveTeamTag : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Teams_TournamentId_Tag",
                table: "Teams");

            migrationBuilder.DropColumn(
                name: "Tag",
                table: "Teams");

            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Teams",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                collation: "SQL_Latin1_General_CP1_CI_AS",
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(
                name: "Name",
                table: "Teams",
                type: "nvarchar(50)",
                maxLength: 50,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(50)",
                oldMaxLength: 50,
                oldCollation: "SQL_Latin1_General_CP1_CI_AS");

            migrationBuilder.AddColumn<string>(
                name: "Tag",
                table: "Teams",
                type: "nvarchar(10)",
                maxLength: 10,
                nullable: false,
                defaultValue: "");

            // The original tags are gone; the column comes back filled
            // with the empty-string default, which would make the unique
            // index below fail for any tournament with two teams. Seed a
            // unique placeholder per team so the Down can complete.
            migrationBuilder.Sql(
                "UPDATE [Teams] SET [Tag] = LEFT(CAST([Id] AS nvarchar(10)), 10);");

            migrationBuilder.CreateIndex(
                name: "IX_Teams_TournamentId_Tag",
                table: "Teams",
                columns: new[] { "TournamentId", "Tag" },
                unique: true);
        }
    }
}
