namespace FlowerDelivery.Shared;

public sealed record Customer(int Id, string FullName, string Phone);

public sealed record Bouquet(
    int Id,
    string Name,
    string Flowers,
    decimal Price,
    string RibbonColor = "White",
    string? CardText = null);

public sealed record Florist(int Id, string FullName, bool IsAvailable);

public sealed record Delivery(int Id, int OrderId, string Address, DateTime DeliveryDate);

public sealed record Order(
    int Id,
    Customer Customer,
    Bouquet Bouquet,
    string Status,
    Florist? Florist = null,
    Delivery? Delivery = null);

public static class FlowerOperations
{
    public const string CreateOrder = "CreateOrder";
    public const string CustomizeBouquet = "CustomizeBouquet";
    public const string AssignFlorist = "AssignFlorist";
    public const string ArrangeDelivery = "ArrangeDelivery";
    public const string BookBouquet = "BookBouquet";
    public const string GetStatus = "GetStatus";
    public const string GetTime = "GetTime";
}

public static class FlowerEvents
{
    public const string OrderCreated = "OrderCreated";
    public const string BouquetPrepared = "BouquetPrepared";
    public const string FloristAssigned = "FloristAssigned";
    public const string DeliveryArranged = "DeliveryArranged";
}
