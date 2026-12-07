using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Xunit;

namespace FlowerDelivery.Tests;

[Collection("Database")]
public class IntegrationTests : IDisposable
{
    private readonly HttpClient _client;
    private static string BaseUrl => Environment.GetEnvironmentVariable("SERVER_URL") ?? "http://localhost:5000";

    public IntegrationTests()
    {
        _client = new HttpClient { BaseAddress = new Uri(BaseUrl) };
    }

    [Fact]
    public async Task Server_ShouldBeReachable()
    {
        var response = await _client.GetAsync("/");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var content = await response.Content.ReadAsStringAsync();
        Assert.Contains("Flower delivery server is running", content);
    }

    [Fact]
    public async Task GetTime_ShouldReturnCurrentTime()
    {
        var response = await _client.GetAsync("/api/time");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<TimeResponse>();
        Assert.NotNull(result);
        Assert.True(result.ServerTime > DateTime.UtcNow.AddMinutes(-1));
    }

    [Fact]
    public async Task GetDbStatus_WithDatabase_ShouldReturnData()
    {
        var response = await _client.GetAsync("/api/db/status");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<DbStatusRow[]>();
        Assert.NotNull(result);
        Assert.Contains(result, row => row.Table == "stock" && row.Item == "bouquet");
    }

    [Fact]
    public async Task Reset_WithValidCount_ShouldUpdateStock()
    {
        var count = 15;
        var response = await _client.PostAsync($"/api/reset?count={count}", null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var result = await response.Content.ReadFromJsonAsync<ResetResponse>();
        Assert.NotNull(result);
        Assert.Equal(count, result.Quantity);
    }

    [Fact]
    public async Task Reset_WithNegativeCount_ShouldReturnBadRequest()
    {
        var response = await _client.PostAsync("/api/reset?count=-5", null);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetOrders_ShouldReturnList()
    {
        var response = await _client.GetAsync("/api/orders");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task CreateOrder_WithoutData_ShouldReturnBadRequest()
    {
        using var response = await _client.PostAsJsonAsync("/api/flowers", new { Operation = "CreateOrder" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task Order_CanBeCreatedCustomizedAndScheduled()
    {
        var created = await OrderOperation("CreateOrder", new
        {
            CustomerName = "Integration test",
            Phone = "123",
            BouquetName = "Roses",
            Flowers = "Roses",
            Price = 10
        });
        var orderId = created.GetProperty("id").GetInt32();
        var customized = await OrderOperation("CustomizeBouquet", new
        {
            OrderId = orderId,
            Flowers = "Tulips",
            RibbonColor = "Blue"
        });
        Assert.Equal("Tulips", customized.GetProperty("bouquet").GetProperty("flowers").GetString());

        var delivery = await OrderOperation("ArrangeDelivery", new
        {
            OrderId = orderId,
            Address = "Integration test address",
            DeliveryDate = DateTime.UtcNow.AddDays(1)
        });
        Assert.Equal("Delivery arranged", delivery.GetProperty("status").GetString());
    }

    private async Task<JsonElement> OrderOperation(string operation, object data)
    {
        using var response = await _client.PostAsJsonAsync("/api/flowers", new { Operation = operation, Data = data });
        var result = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(response.IsSuccessStatusCode, result.ToString());
        return result.GetProperty("data");
    }

    public void Dispose()
    {
        _client?.Dispose();
    }
}

public record TimeResponse(DateTime ServerTime);
public record DbStatusRow(string Table, string Item);
public record ResetResponse(string Message, int Quantity);
