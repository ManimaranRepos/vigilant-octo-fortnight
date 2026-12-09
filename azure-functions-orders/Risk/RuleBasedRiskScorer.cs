using System.Text.RegularExpressions;
using OrdersApp.Models;

namespace OrdersApp.Risk;

public sealed record RiskResult(int Score, string Level, IReadOnlyList<string> Flags);

public interface IRiskScorer
{
    /// <param name="recentOrdersForCustomer">Orders by the same customer within the velocity window (excluding this one).</param>
    /// <param name="isNewCustomer">True if the customer has no earlier orders at all.</param>
    RiskResult Score(OrderMessage order, decimal total, int recentOrdersForCustomer, bool isNewCustomer);
}

public static class RiskFlags
{
    public const string HighTotal = "HighTotal";
    public const string LargeQuantity = "LargeQuantity";
    public const string InvalidPrice = "InvalidPrice";
    public const string UnknownSku = "UnknownSku";
    public const string Velocity = "Velocity";
    public const string NewCustomerHighTotal = "NewCustomerHighTotal";
}

/// <summary>Pure, deterministic rule engine. No I/O, so it is trivially unit-testable.</summary>
public sealed class RuleBasedRiskScorer(RiskOptions options) : IRiskScorer
{
    private readonly Regex? _skuRegex = string.IsNullOrWhiteSpace(options.SkuPattern)
        ? null
        : new Regex(options.SkuPattern, RegexOptions.Compiled | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

    public RiskResult Score(OrderMessage order, decimal total, int recentOrdersForCustomer, bool isNewCustomer)
    {
        var flags = new List<string>();
        var score = 0;

        if (total > options.HighTotalThreshold)
        { flags.Add(RiskFlags.HighTotal); score += options.WeightHighTotal; }

        if (order.Items.Any(i => i.Qty > options.LargeQtyThreshold))
        { flags.Add(RiskFlags.LargeQuantity); score += options.WeightLargeQty; }

        if (order.Items.Any(i => i.Price <= 0))
        { flags.Add(RiskFlags.InvalidPrice); score += options.WeightInvalidItem; }

        if (order.Items.Any(IsUnknownSku))
        { flags.Add(RiskFlags.UnknownSku); score += options.WeightUnknownSku; }

        if (recentOrdersForCustomer + 1 >= options.VelocityMaxOrders)
        { flags.Add(RiskFlags.Velocity); score += options.WeightVelocity; }

        if (isNewCustomer && total > options.NewCustomerHighTotal)
        { flags.Add(RiskFlags.NewCustomerHighTotal); score += options.WeightNewCustomerHighTotal; }

        score = Math.Clamp(score, 0, 100);
        var level = score >= options.HighLevelMin ? "High" : score >= options.MediumLevelMin ? "Medium" : "Low";
        return new RiskResult(score, level, flags);
    }

    private bool IsUnknownSku(OrderItem item)
    {
        if (string.IsNullOrWhiteSpace(item.Sku)) return true;
        if (options.KnownSkus.Length > 0)
            return !options.KnownSkus.Contains(item.Sku, StringComparer.OrdinalIgnoreCase);
        if (_skuRegex is null) return false;
        try { return !_skuRegex.IsMatch(item.Sku); }
        catch (RegexMatchTimeoutException) { return true; }
    }
}
