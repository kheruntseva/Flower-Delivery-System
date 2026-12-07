using System.Text.Json;
using System.Text.Json.Serialization;

namespace FlowerDelivery.Shared;

public sealed record FlowerRequest(string Operation, JsonElement Data, int ClientId = 0);

public sealed record TimeResponse(DateTime ServerTime);

public sealed record FlowerResponse(
    int StatusCode,
    bool Success,
    string Message,
    object? Data = null,
    string? EventName = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    bool? EventPublished = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? EventBroker = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    int? EventRecipients = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    string? EventError = null);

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

public sealed record BookBouquetRequest(int Quantity);

public sealed record TransactionDemoRequest(bool UseTransaction, bool SimulateError);

public sealed record ConsensusOrderRequest(int OrderId, string CustomerName);

public static class TimeSync
{
    public static TimeSpan GetOffset(DateTime serverTime, DateTime clientTime)
        => serverTime - clientTime;

    public static DateTime Correct(DateTime localTime, TimeSpan offset)
        => localTime + offset;

    public static TimeSpan EstimateNetworkDelay(TimeSpan rtt)
        => TimeSpan.FromTicks(rtt.Ticks / 2);
}
