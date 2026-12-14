using Lottery.Common.Helpers;
using Lottery.DB.Context;

using Microsoft.EntityFrameworkCore;

namespace Lottery.DB.Bootstrap.Seeding;

public static class DatabaseUsers
{
    public static async Task SeedAsync(LotteryDBContext context)
    {
        var db = Env.GetRequiredEnvVar("LOTTERY_POSTGRES_DB");
        // Create user & role for API
        var apiDBUser = Env.GetRequiredEnvVar("LOTTERY_API_DB_USER");
        var apiDBUserRole = $"{apiDBUser}_Role";
        await IdempotentCreateRole(context, db, apiDBUserRole, Schemas);
        await GrantTablePrivileges(context, apiDBUserRole, ["SELECT", "INSERT", "UPDATE", "DELETE"], Schemas);
        // The API creates and replaces draw secrets, but must not be able to read the seed.
        // It can read game_id, which UPDATE and DELETE need in order to find the rows to change.
        // It can replace the seed, with the id of the key it was encrypted with, but can't move a secret to another game.
        await GrantDrawSecretPrivileges(context, apiDBUserRole, "SELECT (game_id), INSERT, UPDATE (encrypted_seed, key_id), DELETE");
        await IdempotentCreateUser(context, apiDBUser, Env.GetRequiredEnvVar("LOTTERY_API_DB_PASSWORD"));
        await GrantRoleToUser(context, apiDBUserRole, apiDBUser);

        // Create user & role for result service
        var resultsDBUser = Env.GetRequiredEnvVar("LOTTERY_RESULTS_DB_USER");
        var resultsDBUserRole = $"{resultsDBUser}_Role";
        await IdempotentCreateRole(context, db, resultsDBUserRole, Schemas);
        await GrantTablePrivileges(context, resultsDBUserRole, ["SELECT", "INSERT", "UPDATE", "DELETE"], Schemas);
        // The result service reads the seed at draw time, and deletes the secret once the seed is revealed.
        // It never creates or changes one.
        await GrantDrawSecretPrivileges(context, resultsDBUserRole, "SELECT, DELETE");
        await IdempotentCreateUser(context, resultsDBUser, Env.GetRequiredEnvVar("LOTTERY_RESULTS_DB_PASSWORD"));
        await GrantRoleToUser(context, resultsDBUserRole, resultsDBUser);
    }

    static readonly string[] Schemas = ["dbo", "idt"];

    /// <summary>
    /// Grants the privileges on every table in the schemas.
    ///
    /// Runs every time, not only when the role is created: <c>ALL TABLES</c> means the tables that
    /// exist now, so tables added by later migrations would otherwise not be accessible. GRANT is
    /// idempotent.
    /// </summary>
    static async Task GrantTablePrivileges(LotteryDBContext context, string roleName, string[] privileges, string[] schemas)
    {
        // The privileges and schemas can be trusted; the role name is provided externally, so is
        // passed to format() as an identifier.
#pragma warning disable EF1002
        await context.Database.ExecuteSqlRawAsync($@"
            DO
            $$
            BEGIN
                EXECUTE format('GRANT {string.Join(',', privileges)} ON ALL TABLES IN SCHEMA {string.Join(',', schemas)} TO %I', '{roleName}');
            END
            $$
        ");
#pragma warning restore EF1002
    }

    /// <summary>
    /// Replaces the role's privileges on <c>dbo.game_draw_secret</c> with exactly the ones given.
    ///
    /// Must run after <see cref="GrantTablePrivileges"/>, which grants the role everything on the
    /// table along with every other table. Revoking privileges on a table also revokes any privileges
    /// on its columns, so this resets column privileges too.
    /// </summary>
    static async Task GrantDrawSecretPrivileges(LotteryDBContext context, string roleName, string privileges)
    {
#pragma warning disable EF1002
        await context.Database.ExecuteSqlRawAsync($@"
            DO
            $$
            BEGIN
                EXECUTE format('REVOKE ALL ON dbo.game_draw_secret FROM %I', '{roleName}');
                EXECUTE format('GRANT {privileges} ON dbo.game_draw_secret TO %I', '{roleName}');
            END
            $$
        ");
#pragma warning restore EF1002
    }

    static async Task GrantRoleToUser(LotteryDBContext context, string role, string user)
    {
#pragma warning disable EF1002
        await context.Database.ExecuteSqlRawAsync(@$"
        DO
        $$
        BEGIN
            EXECUTE format('GRANT %I to %I', '{role}', '{user}');
        END
        $$
    ");
#pragma warning restore EF1002
    }

    static async Task IdempotentCreateRole(LotteryDBContext context, string database, string roleName, string[] schemas)
    {
        // TODO: This fails to find a role that already exists
        // possibly something to do with t
        var exists = context.Database.SqlQuery<bool>($"SELECT true FROM pg_catalog.pg_roles WHERE rolname = {roleName}");

        // We have to use raw SQL here since the values are parameterized but are identifiers, not SQL values.
        // The privileges and schemas can be trusted, but everything else is provided externally.
#pragma warning disable EF1002
        if (!exists.Any())
        {
            await context.Database.ExecuteSqlRawAsync($@"
            DO
            $$
            BEGIN
                EXECUTE format('CREATE ROLE %I', '{roleName}');
                EXECUTE format('GRANT CONNECT ON DATABASE %I TO %I', '{database}', '{roleName}');
                EXECUTE format('GRANT USAGE ON SCHEMA {string.Join(',', schemas)} TO  %I', '{roleName}');
            END
            $$
        ");
        }
#pragma warning restore EF1002
    }
    static async Task IdempotentCreateUser(LotteryDBContext context, string username, string password)
    {
        var exists = context.Database.SqlQuery<bool>($"SELECT true FROM pg_catalog.pg_user WHERE usename = {username}");
        // We have to use raw SQL here since the values are parameterized but are identifiers, not SQL values
#pragma warning disable EF1002
        if (!exists.Any())
        {
            await context.Database.ExecuteSqlRawAsync(@$"
            DO
            $$
            BEGIN
                EXECUTE format('CREATE USER %I WITH PASSWORD %L', '{username}', '{password}');
            END
            $$
        ");
        }
#pragma warning restore EF1002
    }

}