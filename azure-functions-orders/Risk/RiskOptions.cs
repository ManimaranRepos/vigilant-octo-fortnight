using System.Globalization;

namespace OrdersApp.Risk;

/// <summary>Rule thresholds and weights, read from app settings (RISK_*). All have sensible defaults.</summary>
public sealed class RiskOptions
{
    public decimal HighTotalThreshold { get; init; } = 50_000m;
    public int LargeQtyThreshold { get; init; } = 20;
    /// <summary>Comma-separated SKU allow-list. Empty = do not check against a catalog.</summary>
    public string[] KnownSkus { get; init; } = [];
    /// <summary>Regex a SKU must match. Empty = skip pattern check.</summary>
    public string SkuPattern { get; init; } = "^[A-Za-z0-9][A-Za-z0-9._-]{1,31}$";
    public int VelocityMaxOrders { get; init; } = 3;     // flag when this order makes >= N orders in the window
    public int VelocityWindowMinutes { get; init; } = 10;
    public decimal NewCustomerHighTotal { get; init; } = 25_000m;

    public int WeightHighTotal { get; init; } = 40;
    public int WeightLargeQty { get; init; } = 30;
    public int WeightInvalidItem { get; init; } = 30;
    public int WeightUnknownSku { get; init; } = 20;
    public int WeightVelocity { get; init; } = 40;
    public int WeightNewCustomerHighTotal { get; init; } = 20;

    public int MediumLevelMin { get; init; } = 30;  // score >= this => Medium
    public int HighLevelMin { get; init; } = 60;    // score >= this => High (order put OnHold)

    public static RiskOptions FromEnvironment(Func<string, string?>? get = null)
    {
        get ??= Environment.GetEnvironmentVariable;
        var d = new RiskOptions();
        return new RiskOptions
        {
            HighTotalThreshold = Dec(get("RISK_HIGH_TOTAL_THRESHOLD"), d.HighTotalThreshold),
            LargeQtyThreshold = Int(get("RISK_LARGE_QTY_THRESHOLD"), d.LargeQtyThreshold),
            KnownSkus = (get("RISK_KNOWN_SKUS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries),
            SkuPattern = get("RISK_SKU_PATTERN") ?? d.SkuPattern,
            VelocityMaxOrders = Int(get("RISK_VELOCITY_MAX_ORDERS"), d.VelocityMaxOrders),
            VelocityWindowMinutes = Int(get("RISK_VELOCITY_WINDOW_MINUTES"), d.VelocityWindowMinutes),
            NewCustomerHighTotal = Dec(get("RISK_NEW_CUSTOMER_HIGH_TOTAL"), d.NewCustomerHighTotal),
            WeightHighTotal = Int(get("RISK_WEIGHT_HIGH_TOTAL"), d.WeightHighTotal),
            WeightLargeQty = Int(get("RISK_WEIGHT_LARGE_QTY"), d.WeightLargeQty),
            WeightInvalidItem = Int(get("RISK_WEIGHT_INVALID_ITEM"), d.WeightInvalidItem),
            WeightUnknownSku = Int(get("RISK_WEIGHT_UNKNOWN_SKU"), d.WeightUnknownSku),
            WeightVelocity = Int(get("RISK_WEIGHT_VELOCITY"), d.WeightVelocity),
            WeightNewCustomerHighTotal = Int(get("RISK_WEIGHT_NEW_CUSTOMER_HIGH_TOTAL"), d.WeightNewCustomerHighTotal),
            MediumLevelMin = Int(get("RISK_LEVEL_MEDIUM_MIN"), d.MediumLevelMin),
            HighLevelMin = Int(get("RISK_LEVEL_HIGH_MIN"), d.HighLevelMin),
        };
    }

    private static int Int(string? s, int d) => int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : d;
    private static decimal Dec(string? s, decimal d) => decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var v) ? v : d;
}
