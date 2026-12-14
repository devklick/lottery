using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Lottery.DB.Migrations;

/// <inheritdoc />
public partial class _20261214202234_AddGameDrawSecretKeyId : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "key_id",
            schema: "dbo",
            table: "game_draw_secret",
            type: "character varying(64)",
            maxLength: 64,
            nullable: false,
            defaultValue: "");

        // The default only fills existing rows (there should be none: nothing creates draws yet; any that exist
        // have no known key, and can't be decrypted). Drop it, so a secret can never be saved without its key id.
        migrationBuilder.Sql("ALTER TABLE dbo.game_draw_secret ALTER COLUMN key_id DROP DEFAULT;");
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "key_id",
            schema: "dbo",
            table: "game_draw_secret");
    }
}
