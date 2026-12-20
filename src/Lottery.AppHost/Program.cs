using Microsoft.Extensions.Configuration;

const string dbName = "lottery";
const string migratorDbUser = "Lottery.Migration.Service";
const string apiDbUser = "Lottery.Api.Service";
const string resultsDbUser = "Lottery.Result.Service";

var builder = DistributedApplication.CreateBuilder(args);

var uiPort = builder.Configuration.GetValue<int>("Ports:UI");
var apiPort = builder.Configuration.GetValue<int>("Ports:Api");
var dbPort = builder.Configuration.GetValue<int>("Ports:DB");

// Values for these are stored in this project's user secrets. See the main README.
var postgresPassword = builder.AddParameter("postgres-password", secret: true);
var migratorDbPassword = builder.AddParameter("migrator-db-password", secret: true);
var apiDbPassword = builder.AddParameter("api-db-password", secret: true);
var resultsDbPassword = builder.AddParameter("results-db-password", secret: true);
var systemAdminPassword = builder.AddParameter("system-admin-password", secret: true);
var gameAdminPassword = builder.AddParameter("game-admin-password", secret: true);
var emailApiKey = builder.AddParameter("email-api-key", secret: true);
var seedPublicKeyPath = builder.AddParameter("seed-public-key-path");
var seedPrivateKeyPath = builder.AddParameter("seed-private-key-path");

var db = builder.AddPostgres("db", password: postgresPassword, port: dbPort)
    // The image tag must be set before the data volume, as it determines where the volume is mounted
    .WithImageTag("18")
    .WithDataVolume("lottery-aspire-db")
    // Creates the user that db-bootstrap connects as. Only runs when the data volume is empty.
    .WithInitFiles("../../db")
    .WithEnvironment("POSTGRES_DB", dbName)
    .WithEnvironment("LOTTERY_MIGRATOR_DB_USER", migratorDbUser)
    .WithEnvironment("LOTTERY_MIGRATOR_DB_PASSWORD", migratorDbPassword);

// Every service connects as its own restricted user. Don't replace these with WithReference(db),
// which would connect as the postgres superuser and so let the API read the encrypted seeds.
ReferenceExpression ConnectionString(string user, IResourceBuilder<ParameterResource> password)
    => ReferenceExpression.Create(
        $"Host={db.Resource.PrimaryEndpoint.Property(EndpointProperty.Host)};Port={db.Resource.PrimaryEndpoint.Property(EndpointProperty.Port)};Database={dbName};Username={user};Password={password}");

// Runs the EF migrations, creates the other DB users, and seeds the initial data
var dbBootstrap = builder.AddDotnetProject("db-bootstrap", "../Lottery.DB.Bootstrap/Lottery.DB.Bootstrap.csproj")
    .WithEnvironment("ConnectionStrings__Default", ConnectionString(migratorDbUser, migratorDbPassword))
    .WithEnvironment("LOTTERY_POSTGRES_DB", dbName)
    .WithEnvironment("LOTTERY_API_DB_USER", apiDbUser)
    .WithEnvironment("LOTTERY_API_DB_PASSWORD", apiDbPassword)
    .WithEnvironment("LOTTERY_RESULTS_DB_USER", resultsDbUser)
    .WithEnvironment("LOTTERY_RESULTS_DB_PASSWORD", resultsDbPassword)
    .WithEnvironment("LOTTERY_SYSTEM_ADMIN_PASSWORD", systemAdminPassword)
    .WithEnvironment("LOTTERY_GAME_ADMIN_PASSWORD", gameAdminPassword)
    .WaitFor(db);

// The API should only be given the public key, not the private key
var api = builder.AddDotnetProject("api", "../Lottery.Api/Lottery.Api.csproj", options => options.LaunchProfileName = "http")
    .WithEndpoint("http", endpoint => endpoint.Port = apiPort)
    .WithEnvironment("ConnectionStrings__Default", ConnectionString(apiDbUser, apiDbPassword))
    .WithEnvironment("SeedEncryption__PublicKeyPath", seedPublicKeyPath)
    .WithEnvironment("EMAIL_API_KEY", emailApiKey)
    // Used for the links in account confirmation emails
    .WithEnvironment("LOTTERY_UI_PORT", uiPort.ToString())
    .WaitForCompletion(dbBootstrap);

// The result service only needs the private key
builder.AddDotnetProject("resulting", "../Lottery.ResultService/Lottery.ResultService.csproj")
    .WithEnvironment("ConnectionStrings__Default", ConnectionString(resultsDbUser, resultsDbPassword))
    .WithEnvironment("SeedEncryption__PrivateKeyPath", seedPrivateKeyPath)
    .WaitForCompletion(dbBootstrap);

builder.AddViteApp("ui", "../Lottery.UI")
    .WithEndpoint("http", endpoint => endpoint.Port = uiPort)
    .WithReference(api)
    .WaitFor(api);

builder.Build().Run();
