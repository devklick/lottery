using Lottery.DB.Context;
using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;
using Lottery.Integration.Test.Data;
using Lottery.Resulting.ProvablyFair;
using Lottery.Resulting.ProvablyFair.Encryption;
using Lottery.Resulting.ProvablyFair.Seeding;
using Lottery.Test.Common;

using GameEntity = Lottery.DB.Entities.Dbo.Game;

namespace Lottery.Integration.Test.Resulting;

/// <summary>
/// Builds a game, and optionally its entries and results, and writes it directly to the database.
///
/// This allows arranging states that can't be produced through the API, such as a game that has
/// results but whose prizes were never assigned.
///
/// Defaults: a closed game (draw time passed, not resulted) with 50 enabled selections,
/// 5 selections per entry, and prizes for matching 5 (position 1) down to 1 (position 5).
/// </summary>
/// <remarks>
/// Times are relative to the given <see cref="TimeProvider"/>, so use the same time provider when
/// checking the game's status (<see cref="GameEntity.GetGameStatus"/>).
/// </remarks>
public class GameBuilder(TimeProvider timeProvider)
{
    /// <summary>
    /// The seed used by <see cref="WithDraw"/> unless another is given: the specification's vector 1 seed.
    /// </summary>
    public static byte[] DefaultSeed => Convert.FromHexString(
        "000102030405060708090a0b0c0d0e0f101112131415161718191a1b1c1d1e1f");

    private readonly Guid _id = Guid.NewGuid();
    private string _name = "Test Game";
    private Guid _createdById = TestUsers.GameAdminUser.Id;
    private ItemState _state = ItemState.Enabled;
    private int _selectionCount = 50;
    private HashSet<int> _disabledSelections = [];
    private int _selectionsRequiredForEntry = 5;
    private int _maxEntriesPerPlayer = 10;
    private List<(int Position, int NumberMatchCount)> _prizes = [(1, 5), (2, 4), (3, 3), (4, 2), (5, 1)];
    private readonly List<(Guid UserId, int[] Numbers)> _entries = [];
    private (int[] Numbers, ResultMode Mode)? _results;
    private HashSet<int> _disabledResults = [];
    private DateTime? _resultedAt;
    private (byte[] Seed, bool WithSecret)? _draw;

    private DateTime _startTime;
    private DateTime _closeTime;
    private DateTime _drawTime;

    private DateTime Now => timeProvider.GetUtcNow().UtcDateTime;

    public GameBuilder WithName(string name) { _name = name; return this; }
    public GameBuilder CreatedBy(Guid userId) { _createdById = userId; return this; }
    public GameBuilder WithState(ItemState state) { _state = state; return this; }
    public GameBuilder WithSelectionsRequiredForEntry(int count) { _selectionsRequiredForEntry = count; return this; }
    public GameBuilder WithMaxEntriesPerPlayer(int count) { _maxEntriesPerPlayer = count; return this; }

    /// <summary>Not yet open: start, close and draw times are all in the future.</summary>
    public GameBuilder Future() => WithTimes(Now.AddMinutes(5), Now.AddMinutes(10), Now.AddMinutes(15));

    /// <summary>Accepting entries: started, but not yet closed or drawn.</summary>
    public GameBuilder Open() => WithTimes(Now.AddMinutes(-5), Now.AddMinutes(5), Now.AddMinutes(10));

    /// <summary>Ready to be resulted: closed and draw time passed. This is the default.</summary>
    public GameBuilder Closed() => WithTimes(Now.AddMinutes(-15), Now.AddMinutes(-10), Now.AddMinutes(-5));

    public GameBuilder InferStatus(GameStatus status) => status switch
    {
        GameStatus.Future => Future(),
        GameStatus.Open => Open(),
        GameStatus.Closed => Closed(),
        GameStatus.Resulted => Resulted(),
        _ => throw new NotImplementedException("Unknown status"),
    };

    public GameBuilder WithTimes(DateTime startTime, DateTime closeTime, DateTime drawTime)
    {
        _startTime = startTime;
        _closeTime = closeTime;
        _drawTime = drawTime;
        return this;
    }

    /// <summary>
    /// Creates selections numbered 1 to <paramref name="count"/>, with any numbers in
    /// <paramref name="disabled"/> created in the disabled state.
    /// </summary>
    public GameBuilder WithSelections(int count, params int[] disabled)
    {
        _selectionCount = count;
        _disabledSelections = [.. disabled];
        return this;
    }

    public GameBuilder WithPrizes(params (int Position, int NumberMatchCount)[] prizes)
    {
        _prizes = [.. prizes];
        return this;
    }

    public GameBuilder WithEntry(Guid userId, params int[] selectionNumbers)
    {
        _entries.Add((userId, selectionNumbers));
        return this;
    }

    /// <summary>
    /// Adds game results for the given numbers, without assigning any prizes or setting
    /// <see cref="GameEntity.ResultedAt"/>; combine with <see cref="Resulted"/> for that.
    /// On its own, this represents a game where resulting failed after the results were saved.
    /// </summary>
    /// <summary>
    /// Creates the results for the given numbers (added with <see cref="WithResults"/>) in the disabled state.
    /// </summary>
    public GameBuilder WithDisabledResults(params int[] selectionNumbers)
    {
        _disabledResults = [.. selectionNumbers];
        return this;
    }

    public GameBuilder WithResults(int[] selectionNumbers, ResultMode mode = ResultMode.Automated)
    {
        _results = (selectionNumbers, mode);
        return this;
    }

    /// <summary>
    /// Adds a provably fair draw, created the same way the API creates it: committed to <paramref name="seed"/>
    /// (default <see cref="DefaultSeed"/>), for the round at the draw time, with the seed encrypted using the
    /// test public key (see <see cref="TestSeedKeys"/>). Without this, the game is a legacy game, with no draw.
    /// </summary>
    /// <param name="seed">The seed to commit to.</param>
    /// <param name="withSecret">False to leave out the encrypted seed, as after it has been revealed.</param>
    public GameBuilder WithDraw(byte[]? seed = null, bool withSecret = true)
    {
        _draw = (seed ?? DefaultSeed, withSecret);
        return this;
    }

    /// <summary>Marks the game as resulted. Defaults to the current (fake) time.</summary>
    public GameBuilder Resulted(DateTime? resultedAt = null)
    {
        _resultedAt = resultedAt ?? Now;
        return this;
    }

    public async Task<GameEntity> BuildAsync(LotteryDBContext db, CancellationToken cancellationToken = default)
    {
        if (_drawTime == default) Closed();

        var game = new GameEntity
        {
            Id = _id,
            Name = _name,
            StartTime = _startTime,
            CloseTime = _closeTime,
            DrawTime = _drawTime,
            ResultedAt = _resultedAt,
            SelectionsRequiredForEntry = _selectionsRequiredForEntry,
            MaxEntriesPerPlayer = _maxEntriesPerPlayer,
            State = _state,
            CreatedById = _createdById,
            Selections = [.. Enumerable.Range(1, _selectionCount).Select(number => new GameSelection
            {
                Id = Guid.NewGuid(),
                GameId = _id,
                SelectionNumber = number,
                State = _disabledSelections.Contains(number) ? ItemState.Disabled : ItemState.Enabled,
                CreatedById = _createdById,
            })]
        };

        var selectionsByNumber = game.Selections.ToDictionary(s => s.SelectionNumber);
        GameSelection Selection(int number) => selectionsByNumber.TryGetValue(number, out var selection)
            ? selection
            : throw new ArgumentException($"Game has no selection number {number} (selections are 1 to {_selectionCount})");

        game.Prizes = [.. _prizes.Select(p => new GamePrize
        {
            Id = Guid.NewGuid(),
            GameId = _id,
            Position = p.Position,
            NumberMatchCount = p.NumberMatchCount,
            CreatedById = _createdById,
        })];

        game.Entries = [.. _entries.Select(e =>
        {
            var entryId = Guid.NewGuid();
            return new Entry
            {
                Id = entryId,
                GameId = _id,
                CreatedById = e.UserId,
                Selections = [.. e.Numbers.Select(number => new EntrySelection
                {
                    Id = Guid.NewGuid(),
                    EntryId = entryId,
                    GameSelectionId = Selection(number).Id,
                    CreatedById = e.UserId,
                })],
            };
        })];

        if (_results is { } results)
        {
            game.Results = [.. results.Numbers.Select(number => new GameResult
            {
                Id = Guid.NewGuid(),
                GameId = _id,
                SelectionId = Selection(number).Id,
                ResultMode = results.Mode,
                State = _disabledResults.Contains(number) ? ItemState.Disabled : ItemState.Enabled,
                CreatedById = TestUsers.ServiceUser.Id,
            })];
        }

        if (_draw is { } draw)
        {
            using var encryptor = new SeedEncryptor(TestSeedKeys.CreatePublicKey());
            game.Draw = new GameDrawFactory(new FixedSeedGenerator(draw.Seed), encryptor).Create(_id, _drawTime);
            game.Draw.CreatedById = _createdById;
            if (!draw.WithSecret) game.Draw.Secret = null;
        }

        db.Games.Add(game);
        await db.SaveChangesAsync(cancellationToken);
        return game;
    }

    /// <summary>
    /// Returns a copy of the given seed, as the factory wipes the seed it's given.
    /// </summary>
    private sealed class FixedSeedGenerator(byte[] seed) : ISeedGenerator
    {
        public byte[] GenerateSeed() => [.. seed];
    }
}
