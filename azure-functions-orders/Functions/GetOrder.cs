using System.Text.Json;
using Azure.Data.Tables;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using OrdersApp.Models;
using OrdersApp.Services;

namespace OrdersApp.Functions;

public sealed class GetOrder(TableServiceClient tables, ILogger<GetOrder> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Function(nameof(GetOrder))]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Function, "get", Route = "orders/{id}")] HttpRequest req,
        string id, CancellationToken ct)
    {
        var table = tables.GetTableClient(StorageNames.OrdersTable);
        await table.CreateIfNotExistsAsync(ct);

        // RowKey = orderId; PartitionKey = date, so filter by RowKey across partitions.
        var safeId = id.Replace("'", "''");
        await foreach (var e in table.QueryAsync<TableEntity>($"RowKey eq '{safeId}'", maxPerPage: 1, cancellationToken: ct))
        {
            var items = JsonSerializer.Deserialize<List<OrderItem>>(e.GetString("ItemsJson") ?? "[]", Json) ?? [];
            var order = new OrderResponse(e.RowKey, e.GetString("CustomerName") ?? "", e.GetString("Status") ?? "",
                (decimal)(e.GetDouble("Total") ?? 0), items,
                e.GetDateTimeOffset("ReceivedAt") ?? default, e.GetDateTimeOffset("ProcessedAt") ?? default,
                e.GetInt32("RiskScore") ?? 0, e.GetString("RiskLevel") ?? "Low",
                (e.GetString("RiskFlags") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries));
            logger.LogInformation("Order {OrderId} found", id);
            return new OkObjectResult(order);
        }

        logger.LogInformation("Order {OrderId} not found (yet)", id);
        return new NotFoundObjectResult(new { error = "Order not found. It may still be processing." });
    }
}
