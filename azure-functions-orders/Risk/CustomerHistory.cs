using Azure.Data.Tables;
using OrdersApp.Services;

namespace OrdersApp.Risk;

public sealed record CustomerHistory(int RecentOrders, bool IsNewCustomer);

public interface ICustomerHistory
{
    Task<CustomerHistory> GetAsync(string customerName, DateTimeOffset orderTime, string currentOrderId, CancellationToken ct);
}

/// <summary>
/// Cheap lookup: Orders are partitioned by UTC day (yyyyMMdd), so we read only the partition(s) covering
/// the velocity window (plus the previous day to detect a returning customer is NOT attempted for older history;
/// we look back a configurable number of days for "new customer").
/// </summary>
public sealed class TableCustomerHistory(TableServiceClient tables, RiskOptions options) : ICustomerHistory
{
    private const int NewCustomerLookbackDays = 30;

    public async Task<CustomerHistory> GetAsync(string customerName, DateTimeOffset orderTime, string currentOrderId, CancellationToken ct)
    {
        var table = tables.GetTableClient(StorageNames.OrdersTable);
        await table.CreateIfNotExistsAsync(ct);

        var windowStart = orderTime.AddMinutes(-options.VelocityWindowMinutes);
        var lookbackStart = orderTime.AddDays(-NewCustomerLookbackDays);

        // Build partition list (UTC dates) from lookbackStart..orderTime
        var partitions = new List<string>();
        for (var d = lookbackStart.UtcDateTime.Date; d <= orderTime.UtcDateTime.Date; d = d.AddDays(1))
            partitions.Add(d.ToString("yyyyMMdd"));
        var pkFilter = string.Join(" or ", partitions.Select(p => $"PartitionKey eq '{p}'"));
        var safeName = customerName.Replace("'", "''");
        var filter = $"({pkFilter}) and CustomerName eq '{safeName}'";

        var recent = 0;
        var earlier = 0;
        await foreach (var e in table.QueryAsync<TableEntity>(filter, select: ["RowKey", "ReceivedAt"], cancellationToken: ct))
        {
            if (e.RowKey == currentOrderId) continue;
            var received = e.GetDateTimeOffset("ReceivedAt");
            if (received is null || received > orderTime) continue;
            earlier++;
            if (received >= windowStart) recent++;
        }
        return new CustomerHistory(recent, earlier == 0);
    }
}
