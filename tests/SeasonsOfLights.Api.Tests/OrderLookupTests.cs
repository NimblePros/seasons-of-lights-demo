using SeasonsOfLights.Api.Shop;

namespace SeasonsOfLights.Api.Tests;

public class OrderLookupTests
{
    private readonly OrderLookup _orders = new();

    [Theory]
    [InlineData("1042")]
    [InlineData("#1042")]
    [InlineData(" 1042 ")]
    public void Finds_orders_by_number(string orderNumber) =>
        _orders.Find(orderNumber)!.Status.ShouldBe("Shipped");

    [Fact]
    public void Order_status_includes_the_estimated_delivery() =>
        _orders.GetOrderStatus("1042").ShouldContain("Estimated delivery: December 15.");

    [Fact]
    public void Unknown_orders_say_so() =>
        _orders.GetOrderStatus("9999").ShouldBe("No order found with number 9999.");
}
