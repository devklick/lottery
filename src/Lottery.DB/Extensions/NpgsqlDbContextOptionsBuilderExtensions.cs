using Lottery.DB.Entities.Dbo;
using Lottery.DB.Entities.Ref;

using Npgsql.EntityFrameworkCore.PostgreSQL.Infrastructure;

namespace Lottery.DB.Extensions;

public static class NpgsqlDbContextOptionsBuilderExtensions
{
    /// <summary>
    /// Maps the application's CLR enums to their PostgreSQL enum types.
    ///
    /// This must be applied everywhere a <see cref="Context.LotteryDBContext"/> is configured
    /// (runtime, design-time and tests), otherwise EF treats the enum columns as integers.
    /// </summary>
    public static NpgsqlDbContextOptionsBuilder MapLotteryEnums(this NpgsqlDbContextOptionsBuilder options)
        => options
            .MapEnum<ItemState>("item_state")
            .MapEnum<AccountType>("account_type")
            .MapEnum<ResultMode>("result_mode");
    // DrawAlgorithmVersion is deliberately not mapped: it's stored as an integer, the published version number.
}
