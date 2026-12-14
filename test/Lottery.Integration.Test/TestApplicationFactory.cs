using Lottery.Api;
using Lottery.Api.Services.Email;
using Lottery.DB.Context;
using Lottery.DB.Extensions;
using Lottery.Integration.Test.Abstractions;
using Lottery.Test.Common;

using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

using Testcontainers.PostgreSql;

namespace Lottery.Integration.Test;

public class TestApplicationFactory(
    PostgreSqlContainer postgres,
    TimeProvider timeProvider,
    ICollection<Action<IServiceCollection>> serviceOverrides)
    : WebApplicationFactory<Program>
{
    public TestApplicationFactory(PostgreSqlContainer postgres, TimeProvider timeProvider)
     : this(postgres, timeProvider, [])
    { }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Program reads these directly from the process environment (not IConfiguration),
        // so they can't be stubbed through the in-memory configuration below.
        Environment.SetEnvironmentVariable("LOTTERY_UI_PORT", "3000");

        builder.ConfigureServices(services =>
        {
            // Never send real emails from tests. This also means EMAIL_API_KEY is not required.
            services.Remove(services.Single(s => s.ServiceType == typeof(IEmailService)));
            services.AddScoped<IEmailService, FakeEmailService>();

            // Replace the API's DB configuration. AddDbContext also registers its configuration action
            // separately, so that must be removed too, otherwise both configurations are applied.
            services.RemoveAll<DbContextOptions<LotteryDBContext>>();
            services.RemoveAll<IDbContextOptionsConfiguration<LotteryDBContext>>();
            services.AddDbContext<LotteryDBContext>(options => options.UseNpgsql(postgres.GetConnectionString(), o => o.MapLotteryEnums()));

            services.Remove(services.Single(s => s.ServiceType == typeof(TimeProvider)));
            services.AddSingleton(timeProvider);

            foreach (var serviceOverride in serviceOverrides)
            {
                serviceOverride(services);
            }
        });

        builder.ConfigureAppConfiguration((context, config) =>
            config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                // stub basic env vars
                ["LOTTERY_POSTGRES_DB"] = "lottery",
                ["LOTTERY_API_DB_USER"] = "mock-api-db-user",
                ["LOTTERY_API_DB_PASSWORD"] = "mock-api-db-pass",
                ["LOTTERY_RESULTS_DB_USER"] = "mock-results-db-user",
                ["LOTTERY_RESULTS_DB_PASSWORD"] = "mock-results-db-pass",
                ["LOTTERY_SYSTEM_ADMIN_PASSWORD"] = "mock-system-admin-pass",
                ["LOTTERY_GAME_ADMIN_PASSWORD"] = "mock-game-admin-pass",
                // The API only ever has the public key
                ["SeedEncryption:PublicKeyPath"] = TestSeedKeys.PublicKeyPath,
            }));
    }
}