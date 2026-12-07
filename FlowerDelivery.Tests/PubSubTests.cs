using FlowerDelivery.PubSub;
using FlowerDelivery.Server;
using FlowerDelivery.Shared;
using System.Collections.Concurrent;
using Xunit;

namespace FlowerDelivery.Tests;

public class PubSubTests
{
    [Fact]
    public void Event_CreationSetsRequiredProperties()
    {
        var evt = new Program.Event
        {
            EventType = Program.EventTypes.OrderCreated,
            EntityId = 125,
            ClientId = 7,
            Data = "test"
        };

        Assert.Equal(Program.EventTypes.OrderCreated, evt.EventType);
        Assert.Equal(125, evt.EntityId);
        Assert.Equal(7, evt.ClientId);
        Assert.Equal("test", evt.Data);
        Assert.Equal(TimeSpan.Zero, evt.Timestamp.Offset);
    }

    [Fact]
    public async Task Broker_SubscribeRegistersAndDelivers()
    {
        var broker = NewBroker();
        var sub = new RecordingSubscriber("TestSubscriber");
        broker.Subscribe(Program.EventTypes.OrderCreated, sub);

        var result = new Program.Publisher(broker).Publish(NewEvent());
        await broker.WaitForIdleAsync();

        Assert.True(result.Success);
        Assert.Equal(1, result.RecipientCount);
        Assert.Single(sub.HandledEvents);
    }

    [Fact]
    public async Task Subscriber_ReceivesOnlySubscribedEvents()
    {
        var broker = NewBroker();
        var publisher = new Program.Publisher(broker);
        var logger = new RecordingSubscriber("Logger");
        var stock = new RecordingSubscriber("StockService");

        broker.Subscribe(Program.EventTypes.OrderCreated, logger);
        broker.Subscribe(Program.EventTypes.OrderCancelled, stock);
        publisher.Publish(NewEvent(Program.EventTypes.OrderCreated, 1));
        publisher.Publish(NewEvent(Program.EventTypes.OrderCancelled, 2));
        await broker.WaitForIdleAsync();

        Assert.Equal(new[] { Program.EventTypes.OrderCreated }, logger.HandledEvents);
        Assert.Equal(new[] { Program.EventTypes.OrderCancelled }, stock.HandledEvents);
    }

    [Fact]
    public async Task OneEvent_IsDeliveredToMultipleSubscribers()
    {
        var broker = NewBroker();
        var logger = new RecordingSubscriber("Logger");
        var stock = new RecordingSubscriber("StockService");
        var notify = new RecordingSubscriber("NotificationService");
        broker.Subscribe(Program.EventTypes.OrderCreated, logger);
        broker.Subscribe(Program.EventTypes.OrderCreated, stock);
        broker.Subscribe(Program.EventTypes.OrderCreated, notify);

        var result = new Program.Publisher(broker).Publish(NewEvent());
        await broker.WaitForIdleAsync();

        Assert.Equal(3, result.RecipientCount);
        Assert.Single(logger.HandledEvents);
        Assert.Single(stock.HandledEvents);
        Assert.Single(notify.HandledEvents);
    }

    [Fact]
    public async Task Publisher_DoesNotKnowSubscriber()
    {
        var broker = NewBroker();
        var publisher = new Program.Publisher(broker);
        broker.Subscribe(Program.EventTypes.OrderCreated, new RecordingSubscriber("LateSubscriber"));

        var result = publisher.Publish(NewEvent());
        await broker.WaitForIdleAsync();

        Assert.True(result.Success);
        Assert.Equal(1, result.RecipientCount);
    }

    [Fact]
    public async Task UnavailableSubscriber_IsQueuedAndDoesNotBlockOthers()
    {
        var broker = NewBroker();
        var publisher = new Program.Publisher(broker);
        var logger = new RecordingSubscriber("Logger");
        var stock = new RecordingSubscriber("StockService");
        var notify = new RecordingSubscriber("NotificationService");
        broker.Subscribe(Program.EventTypes.OrderCreated, logger);
        broker.Subscribe(Program.EventTypes.OrderCreated, stock);
        broker.Subscribe(Program.EventTypes.OrderCreated, notify);
        broker.MarkUnavailable("StockService");

        publisher.Publish(NewEvent());
        await broker.WaitForIdleAsync();

        Assert.Single(logger.HandledEvents);
        Assert.Single(notify.HandledEvents);
        Assert.Empty(stock.HandledEvents);
        Assert.Equal(1, broker.PendingDeliveryCount);

        broker.MarkAvailable("StockService");
        await broker.WaitForIdleAsync();

        Assert.Single(stock.HandledEvents);
        Assert.Equal(0, broker.PendingDeliveryCount);
    }

    [Fact]
    public async Task MultipleUnavailableSubscribers_AreRetainedIndependently()
    {
        var broker = NewBroker();
        var first = new RecordingSubscriber("FirstSubscriber");
        var second = new RecordingSubscriber("SecondSubscriber");
        var healthy = new RecordingSubscriber("HealthySubscriber");
        broker.Subscribe(Program.EventTypes.OrderCreated, first);
        broker.Subscribe(Program.EventTypes.OrderCreated, second);
        broker.Subscribe(Program.EventTypes.OrderCreated, healthy);
        broker.MarkUnavailable(first.Name);
        broker.MarkUnavailable(second.Name);

        new Program.Publisher(broker).Publish(NewEvent());
        await broker.WaitForIdleAsync();

        Assert.Equal(2, broker.PendingDeliveryCount);
        Assert.Single(healthy.HandledEvents);

        broker.MarkAvailable(first.Name);
        await broker.WaitForIdleAsync();
        Assert.Equal(1, broker.PendingDeliveryCount);
        broker.MarkAvailable(second.Name);
        await broker.WaitForIdleAsync();
        Assert.Equal(0, broker.PendingDeliveryCount);
    }

    [Fact]
    public async Task NewSubscriber_ReceivesEventWithoutChangingPublisher()
    {
        var broker = NewBroker();
        var publisher = new Program.Publisher(broker);
        var analytics = new Program.AnalyticsService(0);
        broker.Subscribe(Program.EventTypes.OrderCreated, analytics);

        var result = publisher.Publish(NewEvent());
        await broker.WaitForIdleAsync();

        Assert.True(result.Success);
        Assert.Equal(1, analytics.EventsProcessed);
        Assert.Contains(Program.EventTypes.OrderCreated, analytics.HandledEvents);
    }

    [Fact]
    public void Broker_WithNoSubscribersReturnsClearFailure()
    {
        var result = new Program.Publisher(NewBroker()).Publish(NewEvent(Program.EventTypes.OrderCancelled));

        Assert.False(result.Success);
        Assert.Equal(0, result.RecipientCount);
        Assert.Contains("Нет подписчиков", result.Error);
    }

    [Fact]
    public void Broker_RejectsUnknownEventTypes()
    {
        var result = new Program.Publisher(NewBroker()).Publish(NewEvent("Unknown"));

        Assert.False(result.Success);
        Assert.Contains("Неизвестный тип события", result.Error);
    }

    [Fact]
    public void Broker_RejectsMalformedEvents()
    {
        var broker = NewBroker();
        var publisher = new Program.Publisher(broker);

        var missingType = publisher.Publish(new Program.Event { EntityId = 1 });
        var missingId = publisher.Publish(new Program.Event { EventType = Program.EventTypes.OrderCreated });

        Assert.False(missingType.Success);
        Assert.False(missingId.Success);
        Assert.Contains("некорректные данные", missingType.Error);
        Assert.Contains("некорректные данные", missingId.Error);
    }

    [Fact]
    public async Task MultipleEventTypes_AreRoutedToMatchingSubscribers()
    {
        var broker = NewBroker();
        var logger = new RecordingSubscriber("Logger");
        broker.Subscribe(Program.EventTypes.OrderCreated, logger);
        broker.Subscribe(Program.EventTypes.PaymentCompleted, logger);
        broker.Subscribe(Program.EventTypes.OrderCancelled, logger);
        var publisher = new Program.Publisher(broker);

        publisher.Publish(NewEvent(Program.EventTypes.OrderCreated, 1));
        publisher.Publish(NewEvent(Program.EventTypes.PaymentCompleted, 2));
        publisher.Publish(NewEvent(Program.EventTypes.OrderCancelled, 3));
        await broker.WaitForIdleAsync();

        Assert.Equal(3, logger.HandledEvents.Count);
        Assert.Contains(Program.EventTypes.OrderCreated, logger.HandledEvents);
        Assert.Contains(Program.EventTypes.PaymentCompleted, logger.HandledEvents);
        Assert.Contains(Program.EventTypes.OrderCancelled, logger.HandledEvents);
    }

    [Fact]
    public async Task Broker_RetriesFailedDeliveryAndAcknowledgesSuccess()
    {
        var broker = NewBroker();
        var flaky = new FailsTwiceSubscriber();
        broker.Subscribe(Program.EventTypes.OrderCreated, flaky);

        var result = new Program.Publisher(broker).Publish(NewEvent());
        await broker.WaitForIdleAsync();

        Assert.True(result.Success);
        Assert.Equal(3, flaky.Attempts);
        Assert.Equal(0, broker.PendingDeliveryCount);
        Assert.Contains(broker.DeliveryLog, entry => entry.Contains("ERROR") && entry.Contains("ATTEMPT 1"));
    }

    [Fact]
    public async Task Publisher_FailsOverToAnotherBroker()
    {
        var first = NewBroker("Broker-A");
        var second = NewBroker("Broker-B");
        first.SetBrokerAvailability(false);
        second.Subscribe(Program.EventTypes.OrderCreated, new RecordingSubscriber("Logger"));
        var publisher = new Program.Publisher(new Program.BrokerCluster([first, second]));

        var result = publisher.Publish(NewEvent());
        await second.WaitForIdleAsync();

        Assert.True(result.Success);
        Assert.Equal("Broker-B", result.BrokerName);
    }

    [Fact]
    public void Publisher_ReportsWhenEveryBrokerIsUnavailable()
    {
        var first = NewBroker("Broker-A");
        var second = NewBroker("Broker-B");
        first.SetBrokerAvailability(false);
        second.SetBrokerAvailability(false);
        var publisher = new Program.Publisher(new Program.BrokerCluster([first, second]));

        var result = publisher.Publish(NewEvent());

        Assert.False(result.Success);
        Assert.Contains("Все Broker недоступны", result.Error);
    }

    [Fact]
    public async Task ConcurrentClientsKeepEventIdentityAndClientId()
    {
        var broker = NewBroker();
        var recorder = new RecordingSubscriber("Logger");
        broker.Subscribe(Program.EventTypes.OrderCreated, recorder);
        var publisher = new Program.Publisher(broker);

        var first = publisher.Publish(NewEvent(clientId: 1, entityId: 101));
        var second = publisher.Publish(NewEvent(clientId: 2, entityId: 202));
        await broker.WaitForIdleAsync();

        Assert.True(first.Success);
        Assert.True(second.Success);
        Assert.Contains("client=1;entity=101", recorder.Payloads);
        Assert.Contains("client=2;entity=202", recorder.Payloads);
        Assert.Equal(0, broker.PendingDeliveryCount);
    }

    [Fact]
    public async Task ServerEventPipeline_PublishesOperationAndQueuesUnavailableSubscriber()
    {
        var pipeline = new PubSubEventPipeline(subscriberDelayMilliseconds: 0);
        var order = new Order(
            125,
            new Customer(1, "Test Customer", "000"),
            new Bouquet(1, "Test Bouquet", "Roses", 10),
            "Created");
        var operation = new FlowerResponse(
            200, true, "Заказ создан.", order, FlowerEvents.OrderCreated);

        Assert.True(pipeline.SetSubscriberAvailability("StockService", available: false));
        var published = pipeline.Publish(operation, clientId: 7);
        await pipeline.WaitForIdleAsync();

        Assert.True(published.EventPublished);
        Assert.Equal(4, published.EventRecipients);
        Assert.Equal(1, pipeline.PendingDeliveryCount);

        Assert.True(pipeline.SetSubscriberAvailability("StockService", available: true));
        await pipeline.WaitForIdleAsync();
        Assert.Equal(0, pipeline.PendingDeliveryCount);
    }

    [Fact]
    public async Task ServerEventPipeline_ReportsBrokerFailover()
    {
        var pipeline = new PubSubEventPipeline(subscriberDelayMilliseconds: 0);
        Assert.True(pipeline.SetBrokerAvailability("Broker-A", available: false));
        var order = new Order(
            126,
            new Customer(1, "Test Customer", "000"),
            new Bouquet(1, "Test Bouquet", "Roses", 10),
            "Created");

        var published = pipeline.Publish(
            new FlowerResponse(200, true, "Заказ создан.", order, FlowerEvents.OrderCreated),
            clientId: 8);
        await pipeline.WaitForIdleAsync();

        Assert.True(published.EventPublished);
        Assert.Equal("Broker-B", published.EventBroker);
    }

    [Fact]
    public void ServerEventPipeline_ReportsPublicationFailureWithoutThrowing()
    {
        var pipeline = new PubSubEventPipeline(subscriberDelayMilliseconds: 0);
        Assert.True(pipeline.SetBrokerAvailability("Broker-A", available: false));
        Assert.True(pipeline.SetBrokerAvailability("Broker-B", available: false));
        var order = new Order(
            127,
            new Customer(1, "Test Customer", "000"),
            new Bouquet(1, "Test Bouquet", "Roses", 10),
            "Created");

        var result = pipeline.Publish(
            new FlowerResponse(200, true, "Заказ создан.", order, FlowerEvents.OrderCreated),
            clientId: 9);

        Assert.True(result.Success);
        Assert.False(result.EventPublished);
        Assert.Contains("Все Broker недоступны", result.EventError);
    }

    private static Program.Broker NewBroker(string name = "TestBroker") =>
        new(name, retryDelay: TimeSpan.Zero);

    private static Program.Event NewEvent(
        string eventType = Program.EventTypes.OrderCreated,
        int entityId = 1,
        int clientId = 0) =>
        new()
        {
            EventType = eventType,
            EntityId = entityId,
            ClientId = clientId,
            Data = $"client={clientId};entity={entityId}"
        };

    private sealed class RecordingSubscriber(string name) : Program.Subscriber(name)
    {
        public ConcurrentQueue<string> Payloads { get; } = new();

        public override Task<bool> HandleAsync(Program.Event evt)
        {
            Payloads.Enqueue(evt.Data ?? string.Empty);
            HandledEvents.Enqueue(evt.EventType);
            return Task.FromResult(true);
        }
    }

    private sealed class FailsTwiceSubscriber() : Program.Subscriber("FlakySubscriber")
    {
        public int Attempts { get; private set; }

        public override Task<bool> HandleAsync(Program.Event evt)
        {
            Attempts++;
            if (Attempts < 3)
                throw new InvalidOperationException("temporary failure");
            HandledEvents.Enqueue(evt.EventType);
            return Task.FromResult(true);
        }
    }
}
