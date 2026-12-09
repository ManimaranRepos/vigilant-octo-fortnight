# Azure Functions Orders Demo (.NET 10 isolated worker)

Order-processing pipeline on Azure Functions (Flex Consumption), Storage Queue and Table Storage.

> Targets **.NET 10** (LTS). .NET 8 reached end-of-life on 2026-11-10 and the Azure CLI/platform now refuses to create new .NET 8 apps. The code is plain C#, so it ports to .NET 8 by changing `TargetFramework`.

## Architecture

```mermaid
flowchart LR
    C[Client] -- "POST /api/orders" --> CO[CreateOrder<br/>HTTP, function key]
    CO -- "202 + orderId" --> C
    CO -- enqueue --> Q[(Queue: orders)]
    Q -- trigger --> PO[ProcessOrder<br/>Queue trigger]
    PO -- "customer history (last 30 days)" --> T
    PO -- "rule-based risk score" --> RS{RiskScorer<br/>rules}
    RS -- "Low/Medium -> Processed<br/>High -> OnHold" --> T
    PO -- upsert --> T[(Table: Orders<br/>PK=yyyyMMdd, RK=orderId)]
    Q -. "3 failed attempts" .-> PQ[(Queue: orders-poison)]
    C -- "GET /api/orders/{id}" --> GO[GetOrder<br/>HTTP, function key]
    GO -- read --> T
    TM[DailySummary<br/>Timer 18:30 UTC = 00:00 IST] -- aggregate previous IST day --> T
    TM -- write --> S[(Table: DailySummaries)]
```

| Function | Trigger | Purpose |
|---|---|---|
| CreateOrder | HTTP POST `/api/orders` | Validates JSON, assigns GUID, enqueues, returns 202 |
| ProcessOrder | Queue `orders` | Computes total, status `Processed`, writes to table `Orders` |
| GetOrder | HTTP GET `/api/orders/{id}` | Returns stored order or 404 |
| DailySummary | Timer `0 30 18 * * *` | Count and revenue for the previous IST day into `DailySummaries` |

Bad queue messages: `host.json` sets `maxDequeueCount=3`; after 3 failures the runtime moves the message to `orders-poison`.

Design notes: nullable enabled; DI for `TableServiceClient` and `QueueClient` (Base64 message encoding as the trigger expects); structured `ILogger` templates; Application Insights enabled.

## Run locally

Prereqs: .NET 10 SDK, Azure Functions Core Tools v4, Azurite (`npm i -g azurite && azurite`).

```bash
func start   # uses local.settings.json -> UseDevelopmentStorage=true
# local functions need no key (AuthorizationLevel.Function is relaxed in dev)
curl -X POST http://localhost:7071/api/orders -H 'Content-Type: application/json' \
  -d '{"customerName":"Asha Rao","items":[{"sku":"BOOK-001","qty":2,"price":499.5}]}'
```

## Deployed instance

Base URL: `https://func-grokbot-orders-243778.azurewebsites.net`

Get a key (do not commit it):
```bash
KEY=$(az functionapp keys list -g rg-grokbot-functions -n func-grokbot-orders-243778 --query functionKeys.default -o tsv)
BASE=https://func-grokbot-orders-243778.azurewebsites.net

curl -i -X POST "$BASE/api/orders?code=$KEY" -H 'Content-Type: application/json' \
  -d '{"customerName":"Asha Rao","items":[{"sku":"BOOK-001","qty":2,"price":499.50},{"sku":"PEN-010","qty":5,"price":20}]}'

# wait a few seconds, then use the orderId from the response
curl -s "$BASE/api/orders/<orderId>?code=$KEY"
```

## Build and deploy

```bash
dotnet publish -c Release -o publish
(cd publish && zip -r ../deploy.zip .)
az functionapp deployment source config-zip -g rg-grokbot-functions -n func-grokbot-orders-243778 --src deploy.zip
```
(`az functionapp deploy --type zip` returned HTTP 415 for Flex Consumption with CLI 2.94.1; `config-zip` works.)


## Rule-based risk scoring (no AI, ₹0)

`ProcessOrder` scores every order with `RuleBasedRiskScorer` (pure C#, unit-tested in `../azure-functions-orders.Tests`).
It stores `RiskScore` (0–100), `RiskLevel` (Low/Medium/High) and `RiskFlags` (comma-separated rule names) on the order.
`GET /api/orders/{id}` returns them. **High** risk orders are saved with status `OnHold` instead of `Processed` and a structured warning is logged.
The daily summary counts only `Processed` orders, so OnHold orders are excluded from revenue.

| Rule (flag) | Triggers when | Default weight |
|---|---|---|
| HighTotal | order total > 50,000 | 40 |
| LargeQuantity | any line qty > 20 | 30 |
| InvalidPrice | any line price <= 0 | 30 |
| UnknownSku | SKU fails pattern `^[A-Za-z0-9][A-Za-z0-9._-]{1,31}$`, or not in `RISK_KNOWN_SKUS` if set | 20 |
| Velocity | this order makes >= 3 orders by the same customer within 10 minutes | 40 |
| NewCustomerHighTotal | customer has no orders in the previous 30 days and total > 25,000 | 20 |

Levels: Low < 30, Medium >= 30, High >= 60. Score is capped at 100.

Customer history is one Table query over the day-partitions of the last 30 days filtered by `CustomerName` (case-sensitive), so it stays cheap.

### Tuning via app settings (Function App > Settings > Environment variables)

| Setting | Default |
|---|---|
| RISK_HIGH_TOTAL_THRESHOLD | 50000 |
| RISK_LARGE_QTY_THRESHOLD | 20 |
| RISK_KNOWN_SKUS | (empty = pattern check only) |
| RISK_SKU_PATTERN | ^[A-Za-z0-9][A-Za-z0-9._-]{1,31}$ |
| RISK_VELOCITY_MAX_ORDERS | 3 |
| RISK_VELOCITY_WINDOW_MINUTES | 10 |
| RISK_NEW_CUSTOMER_HIGH_TOTAL | 25000 |
| RISK_WEIGHT_HIGH_TOTAL / _LARGE_QTY / _INVALID_ITEM / _UNKNOWN_SKU / _VELOCITY / _NEW_CUSTOMER_HIGH_TOTAL | 40 / 30 / 30 / 20 / 40 / 20 |
| RISK_LEVEL_MEDIUM_MIN | 30 |
| RISK_LEVEL_HIGH_MIN | 60 |

Changing app settings restarts the app; no redeploy needed.

### Tests
```bash
dotnet test ../azure-functions-orders.Tests
```
