using Azure.Data.Tables;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using OrdersApp.Services;

namespace OrdersApp.Functions;

public sealed class DailySummary(TableServiceClient tables, ILogger<DailySummary> logger)
{
    // 18:30 UTC == 00:00 IST. Summarises the previous IST day.
    [Function(nameof(DailySummary))]
    public async Task Run([TimerTrigger("0 30 18 * * *")] TimerInfo timer, CancellationToken ct)
    {
        // The run happens at the start of a new IST day; the day that just ended is the IST day
        // that began 24h earlier. Orders are partitioned by UTC date, so we cover the matching UTC dates.
        var nowUtc = DateTimeOffset.UtcNow;
        var istDate = nowUtc.ToOffset(TimeSpan.FromHours(5.5)).Date.AddDays(-1);
        await SummariseAsync(istDate, ct);
    }

    internal async Task SummariseAsync(DateTime istDate, CancellationToken ct)
    {
        var fromUtc = new DateTimeOffset(istDate, TimeSpan.FromHours(5.5)).ToUniversalTime();
        var toUtc = fromUtc.AddDays(1);

        var orders = tables.GetTableClient(StorageNames.OrdersTable);
        await orders.CreateIfNotExistsAsync(ct);
        var summaries = tables.GetTableClient(StorageNames.SummariesTable);
        await summaries.CreateIfNotExistsAsync(ct);

        var p1 = fromUtc.UtcDateTime.ToString("yyyyMMdd");
        var p2 = toUtc.UtcDateTime.ToString("yyyyMMdd");
        var filter = $"(PartitionKey eq '{p1}' or PartitionKey eq '{p2}')";

        var count = 0;
        double revenue = 0;
        await foreach (var e in orders.QueryAsync<TableEntity>(filter, cancellationToken: ct))
        {
            var received = e.GetDateTimeOffset("ReceivedAt");
            if (received is null || received < fromUtc || received >= toUtc) continue;
            if (e.GetString("Status") != "Processed") continue;
            count++;
            revenue += e.GetDouble("Total") ?? 0;
        }

        var summary = new TableEntity("summary", istDate.ToString("yyyyMMdd"))
        {
            ["OrderCount"] = count,
            ["Revenue"] = revenue,
            ["WindowStartUtc"] = fromUtc,
            ["WindowEndUtc"] = toUtc,
            ["GeneratedAt"] = DateTimeOffset.UtcNow,
        };
        await summaries.UpsertEntityAsync(summary, TableUpdateMode.Replace, ct);

        logger.LogInformation("Daily summary for {Date:yyyy-MM-dd} (IST): {OrderCount} orders, revenue {Revenue}",
            istDate, count, revenue);
    }
}
