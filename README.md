# Order processing on Azure Functions

A .NET 10 isolated Azure Functions app that accepts orders over HTTP, scores them with deterministic rules, and stores the result in Azure Storage. It targets **Flex Consumption**, uses a **Storage Queue** for work and **Table Storage** for orders and daily summaries, and sends telemetry to **Application Insights**.

Risk scoring is rule-based (order total, quantity, price, SKU shape, customer velocity, and new-customer high totals). High-risk orders are stored as `OnHold`; the rest are `Processed`. There is no model call and no stored credentials in this repository.

## Layout

| Path | What it is |
|---|---|
| [`azure-functions-orders/`](azure-functions-orders/) | Function app: `CreateOrder` (HTTP POST), `ProcessOrder` (queue), `GetOrder` (HTTP GET), `DailySummary` (timer) |
| [`azure-functions-orders.Tests/`](azure-functions-orders.Tests/) | xUnit tests for `RuleBasedRiskScorer` |
| `Orders.slnx` | Solution that builds and tests both projects from the repo root |

Architecture, risk-rule weights, and the deployed-app notes live in [azure-functions-orders/README.md](azure-functions-orders/README.md).

## Build and test

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
dotnet test
```

`dotnet build` and `dotnet test` from the repository root use `Orders.slnx`.

## Run locally

Requires the .NET 10 SDK, [Azure Functions Core Tools](https://learn.microsoft.com/azure/azure-functions/functions-run-local) v4, and [Azurite](https://learn.microsoft.com/azure/storage/common/storage-use-azurite) for the storage emulator.

```bash
npm install -g azurite
azurite --silent &

cd azure-functions-orders
cp local.settings.sample.json local.settings.json
func start
```

`local.settings.json` is gitignored. The sample points `AzureWebJobsStorage` at the development storage emulator (`UseDevelopmentStorage=true`) and contains no keys or connection strings. Copy it and replace the Application Insights placeholder only if you want local telemetry.

```bash
curl -X POST http://localhost:7071/api/orders \
  -H 'Content-Type: application/json' \
  -d '{"customerName":"Asha Rao","items":[{"sku":"BOOK-001","qty":2,"price":499.5}]}'
```

In the local host, function-key authorization is not enforced. Do not commit `local.settings.json`, `.function-key`, or any real connection string.
