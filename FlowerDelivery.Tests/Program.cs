using System.Net.Http.Json;
using System.Text.Json;
using FlowerDelivery.Server;
using FlowerDelivery.Shared;

var tests = new (string Name, Func<Task> Run)[]
{
    ("successful create order scenario", TestSuccessfulCreateOrder),
    ("unknown operation scenario", TestUnknownOperation),
    ("invalid input data scenario", TestInvalidInputData),
    ("unavailable server scenario", TestUnavailableServer)
};

var failed = 0;

foreach (var test in tests)
{
    try
    {
        await test.Run();
        Console.WriteLine($"PASS: {test.Name}");
    }
    catch (Exception ex)
    {
        failed++;
        Console.WriteLine($"FAIL: {test.Name}");
        Console.WriteLine(ex.Message);
    }
}

Console.WriteLine();
Console.WriteLine(failed == 0 ? "All tests passed." : $"Failed tests: {failed}");

if (failed > 0)
{
    Environment.Exit(1);
}

static Task TestSuccessfulCreateOrder()
{
    var service = new FlowerShopService();
    var response = service.Handle(MakeRequest(
        FlowerOperations.CreateOrder,
        new CreateOrderRequest("Elena Sidorova", "+375291112233", "Spring mix", "Tulips, roses", 95)));

    Assert(response.Success, "Expected successful response.");
    Assert(response.EventName == FlowerEvents.OrderCreated, "Expected OrderCreated event.");
    Assert(service.Orders.Count == 1, "Expected one saved order.");

    return Task.CompletedTask;
}

static Task TestUnknownOperation()
{
    var service = new FlowerShopService();
    var response = service.Handle(MakeRequest("BadOperation", new { }));

    Assert(!response.Success, "Expected failed response.");
    Assert(response.Message.Contains("Unknown operation", StringComparison.OrdinalIgnoreCase), "Expected unknown operation message.");

    return Task.CompletedTask;
}

static Task TestInvalidInputData()
{
    var service = new FlowerShopService();
    var response = service.Handle(MakeRequest(
        FlowerOperations.CreateOrder,
        new CreateOrderRequest("", "+375291112233", "Spring mix", "Tulips", 50)));

    Assert(!response.Success, "Expected failed response.");
    Assert(response.Message.Contains("Customer name", StringComparison.OrdinalIgnoreCase), "Expected validation message.");

    return Task.CompletedTask;
}

static async Task TestUnavailableServer()
{
    using var client = new HttpClient
    {
        BaseAddress = new Uri("http://127.0.0.1:59999"),
        Timeout = TimeSpan.FromSeconds(2)
    };

    try
    {
        await client.PostAsJsonAsync(
            "/api/flowers",
            MakeRequest(FlowerOperations.CreateOrder, new CreateOrderRequest("Test", "123", "Test", "Roses", 10)));
    }
    catch (HttpRequestException)
    {
        return;
    }
    catch (TaskCanceledException)
    {
        return;
    }

    throw new InvalidOperationException("Expected network error when server is unavailable.");
}

static FlowerRequest MakeRequest(string operation, object data)
{
    return new FlowerRequest(operation, JsonSerializer.SerializeToElement(data));
}

static void Assert(bool condition, string message)
{
    if (!condition)
    {
        throw new InvalidOperationException(message);
    }
}
