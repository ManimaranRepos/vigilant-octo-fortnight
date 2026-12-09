namespace OrdersApp.Models;

public sealed record OrderItem(string Sku, int Qty, decimal Price);

public sealed record CreateOrderRequest(string? CustomerName, List<OrderItem>? Items);

/// <summary>Message placed on the "orders" queue.</summary>
public sealed record OrderMessage(string OrderId, string CustomerName, List<OrderItem> Items, DateTimeOffset ReceivedAt);

/// <summary>Order shape returned by GET /api/orders/{id}.</summary>
public sealed record OrderResponse(
    string OrderId, string CustomerName, string Status, decimal Total,
    List<OrderItem> Items, DateTimeOffset ReceivedAt, DateTimeOffset ProcessedAt,
    int RiskScore = 0, string RiskLevel = "Low", IReadOnlyList<string>? RiskFlags = null);
