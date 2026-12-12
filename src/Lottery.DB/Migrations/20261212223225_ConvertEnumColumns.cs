using Microsoft.EntityFrameworkCore.Migrations;

#nullable enable

namespace Lottery.DB.Migrations;

/// <summary>
/// Converts the enum columns, which were previously stored as integers, to their PostgreSQL enum types.
///
/// PostgreSQL cannot implicitly cast integer to an enum, so each column is converted with an explicit
/// <c>USING</c> clause that maps the CLR enum's integer values to the enum labels. Any unexpected value
/// maps to NULL, which fails the NOT NULL constraint and aborts the migration rather than losing data.
///
/// Also drops the temporary default on <c>game_result.result_mode</c> that was only needed to backfill existing rows.
/// </summary>
public partial class _20261212223225_ConvertEnumColumns : Migration
{
    // Integer value -> enum label, matching the CLR enum definitions.
    private static readonly (int Value, string Label)[] ItemStateValues = [(1, "enabled"), (0, "disabled")];
    private static readonly (int Value, string Label)[] AccountTypeValues = [(0, "user"), (1, "service")];
    private static readonly (int Value, string Label)[] ResultModeValues = [(0, "automated"), (1, "manual")];

    private static readonly EnumColumn[] Columns =
    [
        new("dbo", "game", "state", "item_state", ItemStateValues, Default: "enabled"),
        new("dbo", "game_selection", "state", "item_state", ItemStateValues, Default: "enabled"),
        new("dbo", "game_prize", "state", "item_state", ItemStateValues, Default: "enabled"),
        new("dbo", "game_result", "state", "item_state", ItemStateValues, Default: "enabled"),
        new("dbo", "game_result", "result_mode", "result_mode", ResultModeValues, Default: null, OldDefault: "automated"),
        new("dbo", "entry", "state", "item_state", ItemStateValues, Default: "enabled"),
        new("dbo", "entry_selection", "state", "item_state", ItemStateValues, Default: "enabled"),
        new("dbo", "entry_prize", "state", "item_state", ItemStateValues, Default: "enabled"),
        new("idt", "app_user", "state", "item_state", ItemStateValues, Default: null),
        new("idt", "app_user", "account_type", "account_type", AccountTypeValues, Default: "user"),
        new("idt", "app_user_invite", "state", "item_state", ItemStateValues, Default: "enabled"),
        new("idt", "app_user_invite", "account_type", "account_type", AccountTypeValues, Default: null),
    ];

    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        // Label order differs only because of how the model now lists them; no SQL is generated for this.
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:account_type", "service,user")
            .Annotation("Npgsql:Enum:item_state", "disabled,enabled")
            .Annotation("Npgsql:Enum:result_mode", "automated,manual")
            .OldAnnotation("Npgsql:Enum:account_type", "user,service")
            .OldAnnotation("Npgsql:Enum:item_state", "enabled,disabled")
            .OldAnnotation("Npgsql:Enum:result_mode", "automated,manual");

        foreach (var column in Columns)
        {
            var cases = string.Join(" ", column.Values.Select(v => $"WHEN {v.Value} THEN '{v.Label}'"));
            var defaultSql = column.Default == null
                ? ""
                : $"\nALTER TABLE {column.Table} ALTER COLUMN {column.Name} SET DEFAULT '{column.Default}'::{column.EnumType};";

            migrationBuilder.Sql($"""
                ALTER TABLE {column.Table} ALTER COLUMN {column.Name} DROP DEFAULT;
                ALTER TABLE {column.Table} ALTER COLUMN {column.Name} TYPE {column.EnumType}
                    USING (CASE {column.Name} {cases} END)::{column.EnumType};{defaultSql}
                """);
        }
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:Enum:account_type", "user,service")
            .Annotation("Npgsql:Enum:item_state", "enabled,disabled")
            .Annotation("Npgsql:Enum:result_mode", "automated,manual")
            .OldAnnotation("Npgsql:Enum:account_type", "service,user")
            .OldAnnotation("Npgsql:Enum:item_state", "disabled,enabled")
            .OldAnnotation("Npgsql:Enum:result_mode", "automated,manual");

        foreach (var column in Columns)
        {
            var cases = string.Join(" ", column.Values.Select(v => $"WHEN '{v.Label}' THEN {v.Value}"));
            var oldDefault = column.OldDefault ?? column.Default;
            var defaultSql = oldDefault == null
                ? ""
                : $"\nALTER TABLE {column.Table} ALTER COLUMN {column.Name} SET DEFAULT {column.Values.Single(v => v.Label == oldDefault).Value};";

            migrationBuilder.Sql($"""
                ALTER TABLE {column.Table} ALTER COLUMN {column.Name} DROP DEFAULT;
                ALTER TABLE {column.Table} ALTER COLUMN {column.Name} TYPE integer
                    USING (CASE {column.Name} {cases} END);{defaultSql}
                """);
        }
    }

    /// <param name="Default">The default after this migration, as an enum label, or null for none.</param>
    /// <param name="OldDefault">The default before this migration, if it differs from <paramref name="Default"/>.</param>
    private sealed record EnumColumn(
        string Schema,
        string TableName,
        string Name,
        string EnumType,
        (int Value, string Label)[] Values,
        string? Default,
        string? OldDefault = null)
    {
        public string Table => $"{Schema}.{TableName}";
    }
}
