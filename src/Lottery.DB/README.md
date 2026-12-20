# Lottery.DB

This project houses the various components required for interacting with the database via Entity Framework.

## Deploying the database

Migrations and seed data are deployed by [Lottery.DB.Bootstrap](../Lottery.DB.Bootstrap/Program.cs), which runs 
automatically whenever the application is started. See the [main README](../../README.md#running-locally).

## Adding a migration

```
dotnet ef migrations add SomeNewMigration  \
    --project src/Lottery.DB \
    --context LotteryDBContext
```