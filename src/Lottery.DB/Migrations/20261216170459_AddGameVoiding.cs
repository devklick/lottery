using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lottery.DB.Migrations;

/// <inheritdoc />
public partial class _20261216170459_AddGameVoiding : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<DateTime>(
            name: "close_checked_at",
            schema: "dbo",
            table: "game_draw",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "open_checked_at",
            schema: "dbo",
            table: "game_draw",
            type: "timestamp with time zone",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "void_reason",
            schema: "dbo",
            table: "game",
            type: "integer",
            nullable: true);

        migrationBuilder.AddColumn<DateTime>(
            name: "voided_at",
            schema: "dbo",
            table: "game",
            type: "timestamp with time zone",
            nullable: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "close_checked_at",
            schema: "dbo",
            table: "game_draw");

        migrationBuilder.DropColumn(
            name: "open_checked_at",
            schema: "dbo",
            table: "game_draw");

        migrationBuilder.DropColumn(
            name: "void_reason",
            schema: "dbo",
            table: "game");

        migrationBuilder.DropColumn(
            name: "voided_at",
            schema: "dbo",
            table: "game");
    }
}
