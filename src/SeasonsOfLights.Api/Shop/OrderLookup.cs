using System.ComponentModel;

namespace SeasonsOfLights.Api.Shop;

public sealed record Order(string OrderId, string Status, string Items, DateOnly? EstimatedDelivery);

/// <summary>A fake order system, so requests that need tools have something to call.</summary>
public sealed class OrderLookup
{
    private static readonly Dictionary<string, Order> Orders = new(StringComparer.OrdinalIgnoreCase)
    {
        ["1042"] = new("1042", "Shipped", "2 warm-white LED strands, 1 timer", new DateOnly(2026, 12, 15)),
        ["1043"] = new("1043", "Processing", "1 set of beeswax candles", new DateOnly(2026, 12, 18)),
        ["1044"] = new("1044", "Delivered", "1 solar path-light kit", null),
    };

    public Order? Find(string orderNumber) =>
        Orders.GetValueOrDefault(orderNumber.Trim().TrimStart('#'));

    [Description("Looks up the status of a Lamplighter Lights order by its order number.")]
    public string GetOrderStatus([Description("The order number, for example 1042.")] string orderNumber)
    {
        if (Find(orderNumber) is not { } order)
        {
            return $"No order found with number {orderNumber}.";
        }

        var delivery = order.EstimatedDelivery is { } date ? $" Estimated delivery: {date:MMMM d}." : "";
        return $"Order {order.OrderId}: {order.Status}. Items: {order.Items}.{delivery}";
    }
}
