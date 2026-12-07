using PubSubProgram = FlowerDelivery.PubSub.Program;

namespace FlowerDelivery.Server;

public sealed class PubSubEventPipeline
{
    private readonly PubSubProgram.Broker[] _brokers;
    private readonly PubSubProgram.Publisher _publisher;
    private readonly PubSubProgram.Subscriber[] _subscribers;
    public int PendingDeliveryCount => _brokers.Sum(broker => broker.PendingDeliveryCount);

    public PubSubEventPipeline(int? subscriberDelayMilliseconds = null)
    {
        _brokers = [new PubSubProgram.Broker("Broker-A"), new PubSubProgram.Broker("Broker-B")];
        _publisher = new PubSubProgram.Publisher(new PubSubProgram.BrokerCluster(_brokers));
        var logger = new PubSubProgram.LoggerService(subscriberDelayMilliseconds ?? 1000);
        var stock = new PubSubProgram.StockService(subscriberDelayMilliseconds ?? 3000);
        var notifications = new PubSubProgram.NotificationService(subscriberDelayMilliseconds ?? 2000);
        var analytics = new PubSubProgram.AnalyticsService(subscriberDelayMilliseconds ?? 500);
        _subscribers = [logger, stock, notifications, analytics];

        foreach (var broker in _brokers)
        {
            foreach (var eventType in DomainEventTypes)
                broker.Subscribe(eventType, logger);

            broker.Subscribe(PubSubProgram.EventTypes.OrderCreated, stock);
            broker.Subscribe(PubSubProgram.EventTypes.BouquetPrepared, stock);
            broker.Subscribe(PubSubProgram.EventTypes.OrderCreated, notifications);
            broker.Subscribe(PubSubProgram.EventTypes.FloristAssigned, notifications);
            broker.Subscribe(PubSubProgram.EventTypes.DeliveryArranged, notifications);

            foreach (var eventType in DomainEventTypes)
                broker.Subscribe(eventType, analytics);
        }
    }

    private static readonly string[] DomainEventTypes =
    [
        PubSubProgram.EventTypes.OrderCreated,
        PubSubProgram.EventTypes.BouquetPrepared,
        PubSubProgram.EventTypes.FloristAssigned,
        PubSubProgram.EventTypes.DeliveryArranged
    ];

    public FlowerDelivery.Shared.FlowerResponse Publish(FlowerDelivery.Shared.FlowerResponse operation, int clientId)
    {
        if (!operation.Success || operation.EventName is null)
            return operation;
        if (operation.Data is not FlowerDelivery.Shared.Order order)
        {
            return operation with
            {
                EventPublished = false,
                EventError = "Для публикации события сервер не вернул идентификатор заказа."
            };
        }

        var publication = Publish(
            operation.EventName,
            order.Id,
            clientId,
            $"OrderId={order.Id};Status={order.Status}");
        return operation with
        {
            EventPublished = publication.Success,
            EventBroker = publication.BrokerName,
            EventRecipients = publication.RecipientCount,
            EventError = publication.Error
        };
    }

    public PubSubProgram.PublishResult Publish(string eventType, int entityId, int clientId, string? data)
    {
        var evt = new PubSubProgram.Event
        {
            EventType = eventType,
            EntityId = entityId,
            ClientId = clientId,
            Data = data
        };
        return _publisher.Publish(evt);
    }

    public bool SetSubscriberAvailability(string name, bool available)
    {
        var subscriber = _subscribers.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (subscriber is null)
            return false;

        foreach (var broker in _brokers)
        {
            if (available)
                broker.MarkAvailable(subscriber.Name);
            else
                broker.MarkUnavailable(subscriber.Name);
        }
        return true;
    }

    public bool SetBrokerAvailability(string name, bool available)
    {
        var broker = _brokers.FirstOrDefault(candidate =>
            string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        if (broker is null)
            return false;

        broker.SetBrokerAvailability(available);
        return true;
    }

    public void RetryPending()
    {
        foreach (var broker in _brokers)
            broker.RetryPending();
    }

    public Task WaitForIdleAsync(CancellationToken cancellationToken = default) =>
        Task.WhenAll(_brokers.Select(broker => broker.WaitForIdleAsync(cancellationToken)));

    public object GetStatus() => new
    {
        brokers = _brokers.Select(broker => new
        {
            broker.Name,
            broker.IsAvailable,
            broker.PendingDeliveryCount
        }),
        subscribers = _subscribers.Select(subscriber => new
        {
            subscriber.Name,
            subscriber.Available
        })
    };

    public object GetJournal() => new
    {
        publications = _publisher.PublishLog.ToArray(),
        deliveries = _brokers.Select(broker => new
        {
            broker.Name,
            entries = broker.GetLog()
        })
    };
}
