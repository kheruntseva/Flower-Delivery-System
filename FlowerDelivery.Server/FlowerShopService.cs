using System.Text.Json;
using FlowerDelivery.Shared;

namespace FlowerDelivery.Server;

public sealed class FlowerShopService
{
    private readonly List<Order> _orders = [];
    private readonly List<Florist> _florists =
    [
        new(1, "Anna Petrova", true),
        new(2, "Maria Ivanova", true),
        new(3, "Olga Smirnova", false)
    ];

    private int _nextCustomerId = 1;
    private int _nextBouquetId = 1;
    private int _nextOrderId = 1;
    private int _nextDeliveryId = 1;

    public IReadOnlyCollection<Order> Orders => _orders.AsReadOnly();
    public IReadOnlyCollection<Florist> Florists => _florists.AsReadOnly();

    public FlowerResponse Handle(FlowerRequest request)
    {
        try
        {
            return request.Operation switch
            {
                FlowerOperations.CreateOrder => CreateOrder(Read<CreateOrderRequest>(request.Data)),
                FlowerOperations.CustomizeBouquet => CustomizeBouquet(Read<CustomizeBouquetRequest>(request.Data)),
                FlowerOperations.AssignFlorist => AssignFlorist(Read<AssignFloristRequest>(request.Data)),
                FlowerOperations.ArrangeDelivery => ArrangeDelivery(Read<ArrangeDeliveryRequest>(request.Data)),
                _ => new FlowerResponse(false, $"Unknown operation: {request.Operation}")
            };
        }
        catch (ArgumentException ex)
        {
            return new FlowerResponse(false, ex.Message);
        }
        catch (JsonException)
        {
            return new FlowerResponse(false, "Invalid JSON request data.");
        }
    }

    private FlowerResponse CreateOrder(CreateOrderRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerName))
        {
            throw new ArgumentException("Customer name is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Phone))
        {
            throw new ArgumentException("Phone is required.");
        }

        if (request.Price <= 0)
        {
            throw new ArgumentException("Bouquet price must be greater than zero.");
        }

        var customer = new Customer(_nextCustomerId++, request.CustomerName.Trim(), request.Phone.Trim());
        var bouquet = new Bouquet(
            _nextBouquetId++,
            request.BouquetName.Trim(),
            request.Flowers.Trim(),
            request.Price);

        var order = new Order(_nextOrderId++, customer, bouquet, "Created");
        _orders.Add(order);

        return new FlowerResponse(true, "Order was created.", order, FlowerEvents.OrderCreated);
    }

    private FlowerResponse CustomizeBouquet(CustomizeBouquetRequest request)
    {
        var order = FindOrder(request.OrderId);

        if (string.IsNullOrWhiteSpace(request.Flowers))
        {
            throw new ArgumentException("Flowers list is required.");
        }

        var bouquet = order.Bouquet with
        {
            Flowers = request.Flowers.Trim(),
            RibbonColor = string.IsNullOrWhiteSpace(request.RibbonColor) ? "White" : request.RibbonColor.Trim(),
            CardText = string.IsNullOrWhiteSpace(request.CardText) ? null : request.CardText.Trim()
        };

        var updated = order with { Bouquet = bouquet, Status = "Bouquet prepared" };
        ReplaceOrder(updated);

        return new FlowerResponse(true, "Bouquet was customized.", updated, FlowerEvents.BouquetPrepared);
    }

    private FlowerResponse AssignFlorist(AssignFloristRequest request)
    {
        var order = FindOrder(request.OrderId);
        var florist = _florists.FirstOrDefault(item => item.Id == request.FloristId);

        if (florist is null)
        {
            throw new ArgumentException($"Florist with id {request.FloristId} was not found.");
        }

        if (!florist.IsAvailable)
        {
            throw new ArgumentException($"Florist {florist.FullName} is not available.");
        }

        var updated = order with { Florist = florist, Status = "Florist assigned" };
        ReplaceOrder(updated);

        return new FlowerResponse(true, "Florist was assigned.", updated, FlowerEvents.FloristAssigned);
    }

    private FlowerResponse ArrangeDelivery(ArrangeDeliveryRequest request)
    {
        var order = FindOrder(request.OrderId);

        if (string.IsNullOrWhiteSpace(request.Address))
        {
            throw new ArgumentException("Delivery address is required.");
        }

        if (request.DeliveryDate < DateTime.Today)
        {
            throw new ArgumentException("Delivery date cannot be in the past.");
        }

        var delivery = new Delivery(_nextDeliveryId++, request.OrderId, request.Address.Trim(), request.DeliveryDate);
        var updated = order with { Delivery = delivery, Status = "Delivery arranged" };
        ReplaceOrder(updated);

        return new FlowerResponse(true, "Delivery was arranged.", updated, FlowerEvents.DeliveryArranged);
    }

    private Order FindOrder(int orderId)
    {
        return _orders.FirstOrDefault(item => item.Id == orderId)
            ?? throw new ArgumentException($"Order with id {orderId} was not found.");
    }

    private void ReplaceOrder(Order order)
    {
        var index = _orders.FindIndex(item => item.Id == order.Id);
        _orders[index] = order;
    }

    private static T Read<T>(JsonElement data)
    {
        return data.Deserialize<T>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new ArgumentException("Request data is empty.");
    }
}
