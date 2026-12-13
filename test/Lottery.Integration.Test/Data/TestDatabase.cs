using Lottery.DB.Context;
using Lottery.DB.Entities.Idt;
using Lottery.DB.Extensions;

using Microsoft.EntityFrameworkCore;

using Npgsql;

using Respawn;

namespace Lottery.Integration.Test.Data;

/// <summary>
/// Database helpers shared by every kind of integration test context (API and resulting).
/// </summary>
public static class TestDatabase
{
    /// <summary>
    /// Creates a standalone context against the test database, with the same enum mappings as the apps.
    /// </summary>
    public static LotteryDBContext CreateDbContext(string connectionString)
        => new(new DbContextOptionsBuilder<LotteryDBContext>()
            .UseNpgsql(connectionString, o => o.MapLotteryEnums())
            .Options);

    /// <summary>
    /// Seeds the users and roles that are required by most (if not all) integration tests.
    ///
    /// <see cref="TestUsers.ServiceUser"/> is named after the DB user the tests connect as,
    /// which is how <c>RepositoryBase.GetServiceUserId</c> resolves the service account.
    /// </summary>
    public static async Task SeedCoreDataAsync(string connectionString)
    {
        await using var db = CreateDbContext(connectionString);

        await db.Users.AddRangeAsync(TestUsers.ServiceUser, TestUsers.AppUser1, TestUsers.AppUser2, TestUsers.GameAdminUser);
        await db.Roles.AddRangeAsync(TestUsers.ServiceRole, TestUsers.BasicRole, TestUsers.GameAdminRole);
        await db.UserRoles.AddRangeAsync(
            new AppUserRole { RoleId = TestUsers.ServiceRole.Id, UserId = TestUsers.ServiceUser.Id },
            new AppUserRole { RoleId = TestUsers.BasicRole.Id, UserId = TestUsers.AppUser1.Id },
            new AppUserRole { RoleId = TestUsers.BasicRole.Id, UserId = TestUsers.AppUser2.Id },
            new AppUserRole { RoleId = TestUsers.GameAdminRole.Id, UserId = TestUsers.GameAdminUser.Id }
        );

        await db.SaveChangesAsync();
    }

    /// <summary>
    /// Deletes all data from the test database, leaving the schema and migration history in place.
    /// </summary>
    public static async Task ResetAsync(string connectionString)
    {
        await using var dbConnection = new NpgsqlConnection(connectionString);
        await dbConnection.OpenAsync();

        var respawner = await Respawner.CreateAsync(
            dbConnection,
            new RespawnerOptions
            {
                DbAdapter = DbAdapter.Postgres,
                TablesToIgnore = ["__EFMigrationsHistory"],
            });

        await respawner.ResetAsync(dbConnection);
    }
}
