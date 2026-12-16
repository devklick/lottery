using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lottery.DB.Migrations;

/// <inheritdoc />
public partial class _20261216165517_AddGameResultDrawPosition : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<int>(
            name: "draw_position",
            schema: "dbo",
            table: "game_result",
            type: "integer",
            nullable: true);

        migrationBuilder.CreateIndex(
            name: "IX_game_result_game_id_draw_position",
            schema: "dbo",
            table: "game_result",
            columns: new[] { "game_id", "draw_position" },
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropIndex(
            name: "IX_game_result_game_id_draw_position",
            schema: "dbo",
            table: "game_result");

        migrationBuilder.DropColumn(
            name: "draw_position",
            schema: "dbo",
            table: "game_result");
    }
}
