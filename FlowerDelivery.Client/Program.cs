using System.Net.Http.Json;
using System.Text.Json;
using FlowerDelivery.Shared;

using var client = new HttpClient { BaseAddress = new Uri("http://localhost:5000") };

Console.WriteLine("Flower delivery client");
Console.WriteLine("Start FlowerDelivery.Server before sending requests.");

while (true)
{
    Console.WriteLine();
    Console.WriteLine("1 - Create order");
    Console.WriteLine("2 - Customize bouquet");
    Console.WriteLine("3 - Assign florist");
    Console.WriteLine("4 - Arrange delivery");
    Console.WriteLine("0 - Exit");
    Console.Write("Select operation: ");

    var choice = Console.ReadLine();
    if (choice == "0")
    {
        return;
    }

    try
    {
        var request = choice switch
        {
            "1" => MakeRequest(FlowerOperations.CreateOrder, ReadCreateOrder()),
            "2" => MakeRequest(FlowerOperations.CustomizeBouquet, ReadCustomizeBouquet()),
            "3" => MakeRequest(FlowerOperations.AssignFlorist, ReadAssignFlorist()),
            "4" => MakeRequest(FlowerOperations.ArrangeDelivery, ReadArrangeDelivery()),
            _ => MakeRequest("UnknownOperation", new { })
        };

        var response = await SendAsync(client, request);
        Console.WriteLine(response.Success ? "Success" : "Error");
        Console.WriteLine(response.Message);
        Console.WriteLine($"Event: {response.EventName ?? "-"}");

        if (response.Data is not null)
        {
            Console.WriteLine(JsonSerializer.Serialize(response.Data, new JsonSerializerOptions { WriteIndented = true }));
        }
    }
    catch (HttpRequestException)
    {
        Console.WriteLine("Error: server is unavailable or network interaction failed.");
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Error: {ex.Message}");
    }
}

static async Task<FlowerResponse> SendAsync(HttpClient client, FlowerRequest request)
{
    var httpResponse = await client.PostAsJsonAsync("/api/flowers", request);
    var response = await httpResponse.Content.ReadFromJsonAsync<FlowerResponse>();
    return response ?? new FlowerResponse(false, "Server returned empty response.");
}

static FlowerRequest MakeRequest(string operation, object data)
{
    return new FlowerRequest(operation, JsonSerializer.SerializeToElement(data));
}

static CreateOrderRequest ReadCreateOrder()
{
    Console.Write("Customer name: ");
    var customerName = Console.ReadLine() ?? "";
    Console.Write("Phone: ");
    var phone = Console.ReadLine() ?? "";
    Console.Write("Bouquet name: ");
    var bouquetName = Console.ReadLine() ?? "";
    Console.Write("Flowers: ");
    var flowers = Console.ReadLine() ?? "";
    Console.Write("Price: ");
    var price = decimal.Parse(Console.ReadLine() ?? "0");

    return new CreateOrderRequest(customerName, phone, bouquetName, flowers, price);
}

static CustomizeBouquetRequest ReadCustomizeBouquet()
{
    Console.Write("Order id: ");
    var orderId = int.Parse(Console.ReadLine() ?? "0");
    Console.Write("New flowers: ");
    var flowers = Console.ReadLine() ?? "";
    Console.Write("Ribbon color: ");
    var ribbonColor = Console.ReadLine() ?? "";
    Console.Write("Card text: ");
    var cardText = Console.ReadLine();

    return new CustomizeBouquetRequest(orderId, flowers, ribbonColor, cardText);
}

static AssignFloristRequest ReadAssignFlorist()
{
    Console.Write("Order id: ");
    var orderId = int.Parse(Console.ReadLine() ?? "0");
    Console.Write("Florist id (1 or 2 are available): ");
    var floristId = int.Parse(Console.ReadLine() ?? "0");

    return new AssignFloristRequest(orderId, floristId);
}

static ArrangeDeliveryRequest ReadArrangeDelivery()
{
    Console.Write("Order id: ");
    var orderId = int.Parse(Console.ReadLine() ?? "0");
    Console.Write("Delivery address: ");
    var address = Console.ReadLine() ?? "";
    Console.Write("Delivery date (yyyy-mm-dd): ");
    var deliveryDate = DateTime.Parse(Console.ReadLine() ?? "");

    return new ArrangeDeliveryRequest(orderId, address, deliveryDate);
}
