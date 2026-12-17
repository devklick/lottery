using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lottery.DB.Migrations;

/// <inheritdoc />
public partial class _20261214094843_SplitGameDrawSecret : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddUniqueConstraint(
            name: "AK_game_draw_game_id",
            schema: "dbo",
            table: "game_draw",
            column: "game_id");

        migrationBuilder.CreateTable(
            name: "game_draw_secret",
            schema: "dbo",
            columns: table => new
            {
                game_id = table.Column<Guid>(type: "uuid", nullable: false),
                encrypted_seed = table.Column<byte[]>(type: "bytea", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("PK_game_draw_secret", x => x.game_id);
                table.ForeignKey(
                    name: "FK_game_draw_secret_game_draw_game_id",
                    column: x => x.game_id,
                    principalSchema: "dbo",
                    principalTable: "game_draw",
                    principalColumn: "game_id",
                    onDelete: ReferentialAction.Restrict);
            });

        // Move any existing seeds to the new table before dropping the column. Empty seeds (only left by
        // the Down migration, for secrets that had been deleted) aren't secrets, so aren't moved.
        migrationBuilder.Sql("""
            INSERT INTO dbo.game_draw_secret (game_id, encrypted_seed)
            SELECT game_id, encrypted_seed FROM dbo.game_draw
            WHERE length(encrypted_seed) > 0;
            """);

        migrationBuilder.DropColumn(
            name: "encrypted_seed",
            schema: "dbo",
            table: "game_draw");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<byte[]>(
            name: "encrypted_seed",
            schema: "dbo",
            table: "game_draw",
            type: "bytea",
            nullable: true);

        // Move the seeds back. Draws whose secret was deleted (after the seed was revealed) get an empty value,
        // as the column is required; their seed is in revealed_seed.
        migrationBuilder.Sql("""
            UPDATE dbo.game_draw d
            SET encrypted_seed = s.encrypted_seed
            FROM dbo.game_draw_secret s
            WHERE s.game_id = d.game_id;

            UPDATE dbo.game_draw SET encrypted_seed = '\x' WHERE encrypted_seed IS NULL;
            """);

        migrationBuilder.AlterColumn<byte[]>(
            name: "encrypted_seed",
            schema: "dbo",
            table: "game_draw",
            type: "bytea",
            nullable: false,
            oldClrType: typeof(byte[]),
            oldType: "bytea",
            oldNullable: true);

        migrationBuilder.DropTable(
            name: "game_draw_secret",
            schema: "dbo");

        migrationBuilder.DropUniqueConstraint(
            name: "AK_game_draw_game_id",
            schema: "dbo",
            table: "game_draw");
    }
}
