using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lottery.DB.Migrations;

/// <inheritdoc />
public partial class _20261212221824_AddResultMode : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:account_type", "user,service")
            .Annotation("Npgsql:Enum:item_state", "enabled,disabled")
            .Annotation("Npgsql:Enum:result_mode", "automated,manual")
            .OldAnnotation("Npgsql:Enum:account_type", "user,service")
            .OldAnnotation("Npgsql:Enum:item_state", "enabled,disabled");

        migrationBuilder.AddColumn<int>(
            name: "result_mode",
            schema: "dbo",
            table: "game_result",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "result_mode",
            schema: "dbo",
            table: "game_result");

        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:account_type", "user,service")
            .Annotation("Npgsql:Enum:item_state", "enabled,disabled")
            .OldAnnotation("Npgsql:Enum:account_type", "user,service")
            .OldAnnotation("Npgsql:Enum:item_state", "enabled,disabled")
            .OldAnnotation("Npgsql:Enum:result_mode", "automated,manual");
    }
}
