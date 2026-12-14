using System;
using Lottery.DB.Entities.Ref;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lottery.DB.Migrations;

/// <inheritdoc />
public partial class _20261214084459_AddGameDraw : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(
            name: "game_draw",
            schema: "dbo",
            columns: table => new
            {
                id = table.Column<Guid>(type: "uuid", nullable: false, defaultValueSql: "gen_random_uuid()"),
                game_id = table.Column<Guid>(type: "uuid", nullable: false),
                algorithm_version = table.Column<int>(type: "integer", nullable: false),
                commitment = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                encrypted_seed = table.Column<byte[]>(type: "bytea", nullable: false),
                beacon_round = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                revealed_seed = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                beacon_randomness = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                beacon_signature = table.Column<string>(type: "character varying(512)", maxLength: 512, nullable: true),
                created_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                created_by_id = table.Column<Guid>(type: "uuid", nullable: false),
                state = table.Column<ItemState>(type: "item_state", nullable: false, defaultValue: ItemState.Enabled),
                state_last_updated_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP"),
                updated_on_utc = table.Column<DateTime>(type: "timestamp with time zone", nullable: false, defaultValueSql: "CURRENT_TIMESTAMP")
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_game_draw", x => x.id);
                table.ForeignKey(
                    name: "FK_game_draw_app_user_created_by_id",
                    column: x => x.created_by_id,
                    principalSchema: "idt",
                    principalTable: "app_user",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "FK_game_draw_game_game_id",
                    column: x => x.game_id,
                    principalSchema: "dbo",
                    principalTable: "game",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateIndex(
            name: "IX_game_draw_created_by_id",
            schema: "dbo",
            table: "game_draw",
            column: "created_by_id");

        migrationBuilder.CreateIndex(
            name: "IX_game_draw_game_id",
            schema: "dbo",
            table: "game_draw",
            column: "game_id",
            unique: true);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "game_draw",
            schema: "dbo");
    }
}
