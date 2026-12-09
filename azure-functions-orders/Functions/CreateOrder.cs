using System.Text.Json;
using Azure.Storage.Queues;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Extensions.Logging;
using OrdersApp.Models;

namespace OrdersApp.Functions;

public sealed class CreateOrder(QueueClient queue, ILogger<CreateOrder> logger)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Function(nameof(CreateOrder))]
    public async Task<IActionResult> Run(
        [HttpTrigger(AuthorizationLevel.Function, "post", Route = "orders")] HttpRequest req,
        CancellationToken ct)
    {
        CreateOrderRequest? body;
        try
        {
            body = await JsonSerializer.DeserializeAsync<CreateOrderRequest>(req.Body, Json, ct);
        }
        catch (JsonException ex)
        {
            logger.LogWarning(ex, "Rejected order: malformed JSON");
            return new BadRequestObjectResult(new { error = "Malformed JSON body." });
        }

        var errors = Validate(body);
        if (errors.Count > 0)
        {
            logger.LogWarning("Rejected order: {ErrorCount} validation errors", errors.Count);
            return new BadRequestObjectResult(new { error = "Validation failed.", details = errors });
        }

        var orderId = Guid.NewGuid().ToString("N");
        var message = new OrderMessage(orderId, body!.CustomerName!.Trim(), body.Items!, DateTimeOffset.UtcNow);
        await queue.SendMessageAsync(JsonSerializer.Serialize(message, Json), ct);

        logger.LogInformation("Accepted order {OrderId} for {Customer} with {ItemCount} items",
            orderId, message.CustomerName, message.Items.Count);

        return new AcceptedResult($"/api/orders/{orderId}", new { orderId, status = "Accepted" });
    }

    private static List<string> Validate(CreateOrderRequest? r)
    {
        var errors = new List<string>();
        if (r is null) { errors.Add("Body is required."); return errors; }
        if (string.IsNullOrWhiteSpace(r.CustomerName)) errors.Add("customerName is required.");
        if (r.Items is null || r.Items.Count == 0) { errors.Add("items must contain at least one item."); return errors; }
        for (var i = 0; i < r.Items.Count; i++)
        {
            var it = r.Items[i];
            if (string.IsNullOrWhiteSpace(it.Sku)) errors.Add($"items[{i}].sku is required.");
            if (it.Qty <= 0) errors.Add($"items[{i}].qty must be > 0.");
            if (it.Price < 0) errors.Add($"items[{i}].price must be >= 0.");
        }
        return errors;
    }
}
