using Microsoft.EntityFrameworkCore;

using GameEntity = Lottery.DB.Entities.Dbo.Game;

namespace Lottery.Integration.Test.Resulting;

/// <summary>
/// Base class for integration tests where <c>ResultService</c> is the entry point.
///
/// Derived classes must be in the <c>"Integration"</c> collection (<c>[Collection("Integration")]</c>).
/// That shares the Postgres container with the API tests, and because tests in one collection run
/// sequentially, it prevents tests from wiping each other's data when the database is reset.
/// </summary>
public abstract class ResultingTestBase(ITestContextAccessor testContextAccessor, IntegrationTestFixture fixture) : IAsyncLifetime
{
    protected ResultingTestContext Context { get; private set; } = null!;
    protected CancellationToken CancellationToken => testContextAccessor.Current.CancellationToken;

    /// <summary>
    /// Called before every test case.
    /// </summary>
    public async ValueTask InitializeAsync()
        => Context = await ResultingTestContext.CreateAsync(fixture.ConnectionString);

    /// <summary>
    /// Called after every test case.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        await Context.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    /// <summary>
    /// Writes a game directly to the database, using a separate DB context.
    /// </summary>
    /// <example>
    /// <code>
    /// var game = await ArrangeGameAsync(g => g
    ///     .Closed()
    ///     .WithEntry(TestUsers.AppUser1.Id, 1, 2, 3, 4, 5)
    ///     .WithResults([1, 2, 3, 4, 5]));
    /// </code>
    /// </example>
    protected async Task<GameEntity> ArrangeGameAsync(Func<GameBuilder, GameBuilder>? configure = null)
    {
        await using var db = Context.CreateDbContext();
        var builder = new GameBuilder(Context.TimeProvider);
        return await (configure?.Invoke(builder) ?? builder).BuildAsync(db, CancellationToken);
    }

    /// <summary>
    /// Loads a game and everything related to resulting it (selections, prizes, results,
    /// entries and their selections and prizes), using a separate, untracked DB context.
    /// </summary>
    protected async Task<GameEntity> LoadGameAsync(Guid gameId)
    {
        await using var db = Context.CreateDbContext();
        return await db.Games
            .AsNoTracking()
            .AsSplitQuery()
            .Include(g => g.Selections)
            .Include(g => g.Prizes)
            .Include(g => g.Results).ThenInclude(r => r.Selection)
            .Include(g => g.Entries).ThenInclude(e => e.Selections).ThenInclude(s => s.GameSelection)
            .Include(g => g.Entries).ThenInclude(e => e.Prize).ThenInclude(p => p!.GamePrize)
            .SingleAsync(g => g.Id == gameId, CancellationToken);
    }
}
