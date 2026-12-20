# Lottery

> [!WARNING]
> Project status: WIP
>
> A basic lottery game where users can pick numbers, the results are drawn at random, and the users could win a prize if their numbers come up.

> [!NOTE]
> This is not real game where players can submit genuine monetary bets and win real prizes, and there is no plan to make it this way. It's intended purely for education and fun.

## Running Locally

The application runs locally using [Aspire](https://aspire.dev). The [AppHost project](/src/Lottery.AppHost/Program.cs) 
defines the services, how they're configured, and the order they start in.

### Prerequisites

- The .NET 11 SDK
- Node.js (see [.nvmrc](/.nvmrc) for the version)
- Docker or Podman, which Postgres and the integration tests run in. To use Podman when Docker is also installed, set the `ASPIRE_CONTAINER_RUNTIME=podman` env var.

### First-time setup

Install the repo's .NET tools, which include the Aspire CLI:

```
dotnet tool restore
```

Create a key pair for encrypting each game's secret seed (used for generating provably fair results), if you don't already have one. 
Keep the private key outside the repository, and back it up.

```
openssl genpkey -algorithm RSA -pkeyopt rsa_keygen_bits:3072 -out /path/to/private-seed.pem
openssl pkey -in /path/to/private-seed.pem -pubout -out /path/to/public-seed.pem
```

Then store each of the following in the AppHost's user secrets:

```
dotnet user-secrets set "Parameters:postgres-password" "VALUE_HERE" --project src/Lottery.AppHost
```

| Secret | Description |
| --- | --- |
| `Parameters:postgres-password` | The master password for the DB |
| `Parameters:migrator-db-password` | Password for the DB user that runs the migrations |
| `Parameters:api-db-password` | Password for the API's DB user |
| `Parameters:results-db-password` | Password for the result service's DB user |
| `Parameters:system-admin-password` | Password for the `SystemAdmin` site user |
| `Parameters:game-admin-password` | Password for the `GameAdmin` site user |
| `Parameters:email-api-key` | API key for https://resend.com/ |
| `Parameters:seed-public-key-path` | Absolute path to the public key. Only given to the API. |
| `Parameters:seed-private-key-path` | Absolute path to the private key. Only given to the result service. |

> [!NOTE]
> The passwords are saved in the database when it's first created. If you change them later, you'll need to [reset the database](#resetting-the-database).

### Running

```
dotnet aspire run
```

This starts the database, deploys the migrations and seed data, then starts the API, result service and UI. 
It prints a link to the Aspire dashboard, where you can view the logs and restart individual services. Press `Ctrl+C` to stop everything.

The UI can be accessed from [http://localhost:3000](http://localhost:3000) and the API from 
[http://localhost:5000/swagger](http://localhost:5000/swagger). To use different ports, set `Ports:UI`, `Ports:Api` or `Ports:DB` in the AppHost's user secrets.

You can log into the UI as either `GameAdmin` or `SystemAdmin`, using the passwords you set above.

UI changes are applied automatically. After changing C# code, rebuild the service from the dashboard or restart Aspire.

### Debugging

In VSCode, install the [Aspire extension](https://aspire.dev/get-started/aspire-vscode-extension/) and run the `Aspire (Debug)` 
[launch config](.vscode/launch.json). Alternatively, run `dotnet aspire run` as normal and use the `.NET Core Attach` config 
to attach to the service you want to debug.

### Resetting the database

The data is kept in a volume between runs. To delete it and start again, stop Aspire and then run:

```
docker volume rm lottery-aspire-db
```
