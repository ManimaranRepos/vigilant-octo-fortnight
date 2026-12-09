using System.Text.Json;
using Azure.Data.Tables;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using OrdersApp.Models;
using OrdersApp.Risk;
using OrdersApp.Services;

namespace OrdersApp.Functions;

public sealed class ProcessOrder(
    TableServiceClient tables, IRiskScorer scorer, ICustomerHistory history, ILogger<ProcessOrder> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    // Throwing => the runtime retries (maxDequeueCount=3, see host.json), then moves the
    // message to the "orders-poison" queue automatically.
    [Function(nameof(ProcessOrder))]
    public async Task Run([QueueTrigger(StorageNames.OrdersQueue)] string messageText, CancellationToken ct)
    {
        var msg = JsonSerializer.Deserialize<OrderMessage>(messageText, Json)
            ?? throw new InvalidOperationException("Queue message deserialized to null.");
        if (string.IsNullOrWhiteSpace(msg.OrderId) || msg.Items is null || msg.Items.Count == 0)
            throw new InvalidOperationException("Queue message is missing orderId or items.");

        var total = msg.Items.Sum(i => i.Qty * i.Price);
        var processedAt = DateTimeOffset.UtcNow;

        // Rule-based risk scoring (no model calls).
        var hist = await history.GetAsync(msg.CustomerName, msg.ReceivedAt, msg.OrderId, ct);
        var risk = scorer.Score(msg, total, hist.RecentOrders, hist.IsNewCustomer);
        var status = risk.Level == "High" ? "OnHold" : "Processed";

        var table = tables.GetTableClient(StorageNames.OrdersTable);
        await table.CreateIfNotExistsAsync(ct);

        var entity = new TableEntity(msg.ReceivedAt.UtcDateTime.ToString("yyyyMMdd"), msg.OrderId)
        {
            ["CustomerName"] = msg.CustomerName,
            ["Status"] = status,
            ["RiskScore"] = risk.Score,
            ["RiskLevel"] = risk.Level,
            ["RiskFlags"] = string.Join(",", risk.Flags),
            ["Total"] = (double)total,
            ["ItemsJson"] = JsonSerializer.Serialize(msg.Items, Json),
            ["ReceivedAt"] = msg.ReceivedAt,
            ["ProcessedAt"] = processedAt,
        };
        await table.UpsertEntityAsync(entity, TableUpdateMode.Replace, ct);

        if (status == "OnHold")
        {
            logger.LogWarning("Order {OrderId} placed ON HOLD: risk {RiskScore} ({RiskLevel}), flags {RiskFlags}, total {Total}",
                msg.OrderId, risk.Score, risk.Level, string.Join(",", risk.Flags), total);
        }
        else
        {
            logger.LogInformation("Processed order {OrderId}: {ItemCount} items, total {Total}, risk {RiskScore} ({RiskLevel}) flags {RiskFlags}",
                msg.OrderId, msg.Items.Count, total, risk.Score, risk.Level, string.Join(",", risk.Flags));
        }
    }
}
