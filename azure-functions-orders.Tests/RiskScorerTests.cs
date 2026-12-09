using OrdersApp.Models;
using OrdersApp.Risk;
using Xunit;

namespace OrdersApp.Tests;

public class RiskScorerTests
{
    private static readonly RiskOptions Opts = new();
    private readonly RuleBasedRiskScorer _scorer = new(Opts);

    private static OrderMessage Order(string customer, params OrderItem[] items) =>
        new(Guid.NewGuid().ToString("N"), customer, items.ToList(), DateTimeOffset.UtcNow);

    private static decimal Total(OrderMessage o) => o.Items.Sum(i => i.Qty * i.Price);

    private RiskResult Score(OrderMessage o, int recent = 0, bool isNew = false) =>
        _scorer.Score(o, Total(o), recent, isNew);

    [Fact]
    public void Normal_order_is_low_risk_with_no_flags()
    {
        var r = Score(Order("Asha", new OrderItem("BOOK-001", 2, 499.50m), new OrderItem("PEN-010", 5, 20m)));
        Assert.Equal(0, r.Score);
        Assert.Equal("Low", r.Level);
        Assert.Empty(r.Flags);
    }

    [Fact]
    public void High_total_adds_flag_and_is_medium()
    {
        var r = Score(Order("Asha", new OrderItem("LAPTOP-X1", 1, 55999.99m)));
        Assert.Contains(RiskFlags.HighTotal, r.Flags);
        Assert.Equal(40, r.Score);
        Assert.Equal("Medium", r.Level);
    }

    [Fact]
    public void High_total_plus_large_quantity_is_high()
    {
        var r = Score(Order("Asha", new OrderItem("LAPTOP-X1", 25, 3000m)));
        Assert.Contains(RiskFlags.HighTotal, r.Flags);
        Assert.Contains(RiskFlags.LargeQuantity, r.Flags);
        Assert.Equal(70, r.Score);
        Assert.Equal("High", r.Level);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Zero_or_negative_price_is_flagged(int price)
    {
        var r = Score(Order("Asha", new OrderItem("FREE-1", 1, price)));
        Assert.Contains(RiskFlags.InvalidPrice, r.Flags);
    }

    [Theory]
    [InlineData("bad sku!")]
    [InlineData("")]
    [InlineData("<script>")]
    public void Malformed_sku_is_flagged(string sku)
    {
        var r = Score(Order("Asha", new OrderItem(sku, 1, 10m)));
        Assert.Contains(RiskFlags.UnknownSku, r.Flags);
    }

    [Fact]
    public void Known_sku_catalog_is_enforced_when_configured()
    {
        var scorer = new RuleBasedRiskScorer(new RiskOptions { KnownSkus = ["BOOK-001", "PEN-010"] });
        var ok = scorer.Score(Order("A", new OrderItem("book-001", 1, 10m)), 10m, 0, false);
        var bad = scorer.Score(Order("A", new OrderItem("TV-999", 1, 10m)), 10m, 0, false);
        Assert.DoesNotContain(RiskFlags.UnknownSku, ok.Flags);
        Assert.Contains(RiskFlags.UnknownSku, bad.Flags);
    }

    [Fact]
    public void Velocity_flags_on_third_order_in_window()
    {
        var o = Order("Ravi", new OrderItem("PEN-010", 1, 20m));
        Assert.DoesNotContain(RiskFlags.Velocity, Score(o, recent: 0).Flags);
        Assert.DoesNotContain(RiskFlags.Velocity, Score(o, recent: 1).Flags);
        var third = Score(o, recent: 2);
        Assert.Contains(RiskFlags.Velocity, third.Flags);
        Assert.Equal(40, third.Score);
        Assert.Equal("Medium", third.Level);
    }

    [Fact]
    public void New_customer_with_high_total_gets_combo_flag()
    {
        var o = Order("New", new OrderItem("LAPTOP-X1", 1, 30000m));
        var returning = Score(o, isNew: false);
        var fresh = Score(o, isNew: true);
        Assert.DoesNotContain(RiskFlags.NewCustomerHighTotal, returning.Flags);
        Assert.Contains(RiskFlags.NewCustomerHighTotal, fresh.Flags);
        Assert.Equal(20, fresh.Score);
    }

    [Fact]
    public void Score_is_capped_at_100()
    {
        var o = Order("X", new OrderItem("??", 50, 0m), new OrderItem("LAPTOP-X1", 1, 90000m));
        var r = Score(o, recent: 5, isNew: true);
        Assert.Equal(100, r.Score);
        Assert.Equal("High", r.Level);
    }

    [Fact]
    public void Thresholds_are_configurable()
    {
        var strict = new RuleBasedRiskScorer(new RiskOptions { HighTotalThreshold = 1000m, HighLevelMin = 40 });
        var r = strict.Score(Order("A", new OrderItem("PEN-010", 1, 1500m)), 1500m, 0, false);
        Assert.Contains(RiskFlags.HighTotal, r.Flags);
        Assert.Equal("High", r.Level);
    }

    [Fact]
    public void Options_read_from_environment_with_defaults_on_bad_values()
    {
        var env = new Dictionary<string, string?>
        {
            ["RISK_HIGH_TOTAL_THRESHOLD"] = "1234.5",
            ["RISK_LARGE_QTY_THRESHOLD"] = "notanumber",
            ["RISK_KNOWN_SKUS"] = "A-1, B-2",
        };
        var o = RiskOptions.FromEnvironment(k => env.GetValueOrDefault(k));
        Assert.Equal(1234.5m, o.HighTotalThreshold);
        Assert.Equal(20, o.LargeQtyThreshold);
        Assert.Equal(new[] { "A-1", "B-2" }, o.KnownSkus);
    }
}
