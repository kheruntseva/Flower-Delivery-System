using System.Text.Json;

namespace FlowerDelivery.Shared;

public sealed record FlowerRequest(string Operation, JsonElement Data);

public sealed record FlowerResponse(bool Success, string Message, object? Data = null, string? EventName = null);

public sealed record CreateOrderRequest(
    string CustomerName,
    string Phone,
    string BouquetName,
    string Flowers,
    decimal Price);

public sealed record CustomizeBouquetRequest(
    int OrderId,
    string Flowers,
    string RibbonColor,
    string? CardText);

public sealed record AssignFloristRequest(int OrderId, int FloristId);

public sealed record ArrangeDeliveryRequest(int OrderId, string Address, DateTime DeliveryDate);
