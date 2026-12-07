using FlowerDelivery.Shared;
using System.Collections.Concurrent;

namespace FlowerDelivery.PubSub;

public class Program
{
    static async Task Main(string[] args)
    {
        if (args.Length > 0 && int.TryParse(args[0], out var demo))
        {
            await RunDemoAsync(demo);
            return;
        }

        Console.WriteLine("=== Flower Delivery Pub/Sub ===");
        Console.WriteLine("Демонстрационные варианты Pub/Sub работают локально и не требуют сервера или PostgreSQL.");

        bool running = true;
        while (running)
        {
            Console.WriteLine("\n1 - Базовая доставка (Publisher → Broker → Subscriber)");
            Console.WriteLine("2 - Несколько Subscriber и типов событий");
            Console.WriteLine("3 - Асинхронная обработка + отказ Subscriber");
            Console.WriteLine("4 - Новый Subscriber (без изменения Publisher)");
            Console.WriteLine("5 - Несколько Broker, очередь и повторная доставка");
            Console.WriteLine("6 - Полный итоговый эксперимент");
            Console.WriteLine("7 - Асинхронность и искусственная задержка");
            Console.WriteLine("8 - Прямое взаимодействие и Pub/Sub");
            Console.WriteLine("0 - Выход");
            Console.Write("Select: ");

            var key = Console.ReadLine();
            switch (key)
            {
                case "1": await BasicDeliveryDemo(); break;
                case "2": await MultipleSubscribersDemo(); break;
                case "3": await FailureDemo(); break;
                case "4": await NewSubscriberDemo(); break;
                case "5": await MultipleBrokersDemo(); break;
                case "6": await FullPubSubDemo(); break;
                case "7": await AsyncProcessingDemo(); break;
                case "8": await DirectVsPubSubDemo(); break;
                case "0": running = false; break;
            }
        }
    }

    public static async Task RunDemoAsync(int demo)
    {
        switch (demo)
        {
            case 1: await BasicDeliveryDemo(); break;
            case 2: await MultipleSubscribersDemo(); break;
            case 3: await FailureDemo(); break;
            case 4: await NewSubscriberDemo(); break;
            case 5: await MultipleBrokersDemo(); break;
            case 6: await FullPubSubDemo(); break;
            case 7: await AsyncProcessingDemo(); break;
            case 8: await DirectVsPubSubDemo(); break;
            default: throw new ArgumentOutOfRangeException(nameof(demo), demo, "Неизвестный вариант Pub/Sub.");
        }
    }


    public sealed record Event
    {
        public string EventType { get; init; } = string.Empty;
        public int EntityId { get; init; }
        public DateTimeOffset Timestamp { get; init; } = DateTimeOffset.UtcNow;
        public int ClientId { get; init; }
        public string? Data { get; init; }
    }

    public static class EventTypes
    {
        public const string OrderCreated = "OrderCreated";
        public const string OrderCancelled = "OrderCancelled";
        public const string PaymentCompleted = "PaymentCompleted";
        public const string BouquetPrepared = "BouquetPrepared";
        public const string FloristAssigned = "FloristAssigned";
        public const string DeliveryArranged = "DeliveryArranged";

        private static readonly HashSet<string> Supported =
        [
            OrderCreated, OrderCancelled, PaymentCompleted,
            BouquetPrepared, FloristAssigned, DeliveryArranged
        ];

        public static bool IsKnown(string eventType) => Supported.Contains(eventType);
    }

public sealed class Broker
{
    private readonly Dictionary<string, List<Subscriber>> _subscriptions = new();
    private readonly object _lock = new();
    private readonly Dictionary<Guid, PendingDelivery> _pending = new();
    private readonly HashSet<Guid> _inFlight = new();
    private readonly HashSet<Task> _activeTasks = new();
    private readonly TimeSpan _retryDelay;
    private readonly int _maxAttempts;
    private volatile bool _available = true;
    public string Name { get; }

    public ConcurrentQueue<string> DeliveryLog { get; } = new();
    public bool IsAvailable => _available;
    public int PendingDeliveryCount
    {
        get { lock (_lock) return _pending.Count; }
    }

    public Broker(string name, int maxAttempts = 3, TimeSpan? retryDelay = null)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Имя Broker обязательно.", nameof(name));
        if (maxAttempts < 1)
            throw new ArgumentOutOfRangeException(nameof(maxAttempts));

        Name = name;
        _maxAttempts = maxAttempts;
        _retryDelay = retryDelay ?? TimeSpan.FromMilliseconds(100);
        if (_retryDelay < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(retryDelay));
    }

    public void Subscribe(string eventType, Subscriber subscriber)
    {
        ArgumentNullException.ThrowIfNull(subscriber);
        if (string.IsNullOrWhiteSpace(eventType))
            throw new ArgumentException("Тип события обязателен.", nameof(eventType));
        if (!EventTypes.IsKnown(eventType))
            throw new ArgumentException($"Неизвестный тип события: {eventType}.", nameof(eventType));

        lock (_lock)
        {
            if (!_subscriptions.TryGetValue(eventType, out var list))
            {
                list = new List<Subscriber>();
                _subscriptions[eventType] = list;
            }
            if (!list.Contains(subscriber))
                list.Add(subscriber);
        }
        DeliveryLog.Enqueue($"[{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Broker {Name} → {subscriber.Name}: SUBSCRIBE {eventType}");
    }

    public PublishResult Publish(Event evt)
    {
        if (evt is null)
            return PublishResult.Failed(string.Empty, Name, "Событие не задано.");
        if (string.IsNullOrWhiteSpace(evt.EventType) || evt.EntityId <= 0 || evt.Timestamp == default || evt.ClientId < 0)
            return PublishResult.Failed(evt.EventType, Name, "Событие содержит некорректные данные.");
        if (!EventTypes.IsKnown(evt.EventType))
            return PublishResult.Failed(evt.EventType, Name, $"Неизвестный тип события: {evt.EventType}.");

        List<Subscriber> recipients;
        lock (_lock)
        {
            if (!IsAvailable)
            {
                var unavailable = $"Broker {Name} недоступен.";
                DeliveryLog.Enqueue($"[{DateTimeOffset.UtcNow:HH:mm:ss.fff}] {unavailable} EVENT REJECTED");
                return PublishResult.Failed(evt.EventType, Name, unavailable);
            }

            if (!_subscriptions.TryGetValue(evt.EventType, out var registeredSubscribers))
            {
                var noSubscribers = $"Нет подписчиков на событие {evt.EventType}.";
                DeliveryLog.Enqueue($"[{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Broker {Name} → {evt.EventType}: NO SUBSCRIBERS");
                return PublishResult.Failed(evt.EventType, Name, noSubscribers);
            }
            recipients = new List<Subscriber>(registeredSubscribers);

            foreach (var subscriber in recipients)
            {
                var delivery = new PendingDelivery(Guid.NewGuid(), evt, subscriber);
                _pending.Add(delivery.Id, delivery);
                DeliveryLog.Enqueue(FormatEventLog(evt, $"EVENT QUEUED for {subscriber.Name}"));
            }
        }

        StartPendingDeliveries();
        return new PublishResult(evt.EventType, recipients.Count, Name);
    }

    private async Task Deliver(PendingDelivery delivery)
    {
        var delivered = false;
        var attemptsMade = 0;
        try
        {
            for (var attempt = 1; attempt <= _maxAttempts; attempt++)
            {
                if (!IsAvailable || !delivery.Subscriber.Available)
                {
                    DeliveryLog.Enqueue(FormatEventLog(delivery.Event,
                        $"{delivery.Subscriber.Name} unavailable; delivery retained"));
                    break;
                }

                attemptsMade = attempt;
                var processingTimer = System.Diagnostics.Stopwatch.StartNew();
                try
                {
                    DeliveryLog.Enqueue(FormatEventLog(delivery.Event,
                        $"Broker {Name} → {delivery.Subscriber.Name}: ATTEMPT {attempt} START"));
                    var succeeded = await delivery.Subscriber.HandleAsync(delivery.Event);
                    processingTimer.Stop();
                    DeliveryLog.Enqueue(FormatEventLog(delivery.Event,
                        $"{delivery.Subscriber.Name} → {(succeeded ? "SUCCESS" : "FAIL")} " +
                        $"(ATTEMPT {attempt}, PROCESSING {processingTimer.ElapsedMilliseconds} ms)"));
                    if (succeeded)
                    {
                        lock (_lock)
                            _pending.Remove(delivery.Id);
                        delivered = true;
                        return;
                    }
                }
                catch (Exception ex)
                {
                    processingTimer.Stop();
                    DeliveryLog.Enqueue(FormatEventLog(delivery.Event,
                        $"{delivery.Subscriber.Name} → ERROR (ATTEMPT {attempt}, " +
                        $"PROCESSING {processingTimer.ElapsedMilliseconds} ms): {ex.Message}"));
                }

                if (attempt < _maxAttempts)
                    await Task.Delay(_retryDelay);
            }
        }
        finally
        {
            if (!delivered)
                DeliveryLog.Enqueue(FormatEventLog(delivery.Event,
                    $"{delivery.Subscriber.Name} → RETAINED in queue after {attemptsMade} attempts"));
            lock (_lock)
            {
                _inFlight.Remove(delivery.Id);
                if (delivery.RetryRequested && _pending.ContainsKey(delivery.Id) &&
                    IsAvailable && delivery.Subscriber.Available)
                {
                    delivery.RetryRequested = false;
                    StartDeliveryLocked(delivery);
                }
            }
        }
    }

    public void MarkUnavailable(string subscriberName)
    {
        lock (_lock)
        {
            foreach (var list in _subscriptions.Values)
                foreach (var sub in list)
                    if (sub.Name == subscriberName)
                        sub.Available = false;
        }
        DeliveryLog.Enqueue($"[{DateTimeOffset.UtcNow:HH:mm:ss.fff}] {subscriberName} → UNAVAILABLE");
    }

    public void MarkAvailable(string subscriberName)
    {
        lock (_lock)
        {
            foreach (var list in _subscriptions.Values)
                foreach (var sub in list)
                    if (sub.Name == subscriberName)
                        sub.Available = true;
        }
        DeliveryLog.Enqueue($"[{DateTimeOffset.UtcNow:HH:mm:ss.fff}] {subscriberName} → AVAILABLE; retrying queued deliveries");
        StartPendingDeliveries(subscriberName, retryInFlight: true);
    }

    public void SetBrokerAvailability(bool available)
    {
        _available = available;
        DeliveryLog.Enqueue($"[{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Broker {Name} → {(available ? "AVAILABLE" : "UNAVAILABLE")}");
        if (available)
            StartPendingDeliveries(retryInFlight: true);
    }

    public void RetryPending()
    {
        StartPendingDeliveries(retryInFlight: true);
    }

    public async Task WaitForIdleAsync(CancellationToken cancellationToken = default)
    {
        while (true)
        {
            Task[] tasks;
            lock (_lock)
                tasks = _activeTasks.ToArray();
            if (tasks.Length == 0)
                return;
            await Task.WhenAll(tasks).WaitAsync(cancellationToken);
        }
    }

    private void StartPendingDeliveries(string? subscriberName = null, bool retryInFlight = false)
    {
        lock (_lock)
        {
            foreach (var delivery in _pending.Values.ToArray())
            {
                if (subscriberName is not null && delivery.Subscriber.Name != subscriberName)
                    continue;
                if (_inFlight.Contains(delivery.Id))
                {
                    if (retryInFlight)
                        delivery.RetryRequested = true;
                    continue;
                }
                if (!IsAvailable || !delivery.Subscriber.Available)
                    continue;

                StartDeliveryLocked(delivery);
            }
        }
    }

    private void StartDeliveryLocked(PendingDelivery delivery)
    {
        _inFlight.Add(delivery.Id);
        var task = Task.Run(() => Deliver(delivery));
        _activeTasks.Add(task);
        _ = task.ContinueWith(completed =>
        {
            lock (_lock)
                _activeTasks.Remove(completed);
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private string FormatEventLog(Event evt, string message) =>
        $"[{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → {evt.EventType} → Broker {Name}: {message} (EntityId={evt.EntityId})";

    public IReadOnlyList<string> GetLog() => DeliveryLog.ToArray();

    public IReadOnlyList<string> GetSubscriberNames()
    {
        lock (_lock)
            return _subscriptions.Values.SelectMany(subscribers => subscribers)
                .Select(subscriber => subscriber.Name).Distinct().Order().ToArray();
    }

    public void PrintLog()
    {
        foreach (var line in DeliveryLog)
            Console.WriteLine(line);
    }

    private sealed class PendingDelivery(Guid id, Event evt, Subscriber subscriber)
    {
        public Guid Id { get; } = id;
        public Event Event { get; } = evt;
        public Subscriber Subscriber { get; } = subscriber;
        public bool RetryRequested { get; set; }
    }
}

public sealed class PublishResult
{
    public string EventType { get; }
    public int RecipientCount { get; }
    public bool Success { get; }
    public string? BrokerName { get; }
    public string? Error { get; }

    public PublishResult(string eventType, int recipientCount, string brokerName)
    {
        EventType = eventType;
        RecipientCount = recipientCount;
        BrokerName = brokerName;
        Success = recipientCount > 0;
    }

    private PublishResult(string eventType, string brokerName, string error)
    {
        EventType = eventType;
        RecipientCount = 0;
        BrokerName = brokerName;
        Error = error;
    }

    public static PublishResult Failed(string eventType, string brokerName, string error) =>
        new(eventType, brokerName, error);
}

public sealed class BrokerCluster
{
    private readonly Broker[] _brokers;
    private readonly object _lock = new();
    private int _nextBroker;

    public BrokerCluster(IEnumerable<Broker> brokers)
    {
        _brokers = brokers?.ToArray() ?? throw new ArgumentNullException(nameof(brokers));
        if (_brokers.Length == 0)
            throw new ArgumentException("Необходимо указать хотя бы один Broker.", nameof(brokers));
        if (_brokers.Any(broker => broker is null))
            throw new ArgumentException("Список Broker не может содержать null.", nameof(brokers));
    }

    public IReadOnlyList<Broker> Brokers => _brokers;

    public PublishResult Publish(Event evt)
    {
        int start;
        lock (_lock)
        {
            start = _nextBroker;
            _nextBroker = (_nextBroker + 1) % _brokers.Length;
        }

        var errors = new List<string>();
        for (var offset = 0; offset < _brokers.Length; offset++)
        {
            var broker = _brokers[(start + offset) % _brokers.Length];
            var result = broker.Publish(evt);
            if (result.Success)
                return result;
            errors.Add(result.Error ?? $"Broker {broker.Name} отклонил событие.");
        }

        return PublishResult.Failed(evt?.EventType ?? string.Empty, string.Empty,
            $"Все Broker недоступны или не приняли событие: {string.Join("; ", errors)}");
    }
}


public abstract class Subscriber
{
    public string Name { get; }
    private volatile bool _available = true;
    public bool Available { get => _available; set => _available = value; }
    public ConcurrentQueue<string> HandledEvents { get; } = new();

    protected Subscriber(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
            throw new ArgumentException("Имя Subscriber обязательно.", nameof(name));
        Name = name;
    }

    protected static int ValidateDelay(int milliseconds)
    {
        if (milliseconds < 0)
            throw new ArgumentOutOfRangeException(nameof(milliseconds));
        return milliseconds;
    }

    public abstract Task<bool> HandleAsync(Event evt);

    protected async Task SimulateDelay(int milliseconds)
    {
        await Task.Delay(milliseconds);
    }
}

public sealed class LoggerService : Subscriber
{
    private readonly int _delayMilliseconds;
    public LoggerService(int delayMilliseconds = 1000) : base("Logger") =>
        _delayMilliseconds = ValidateDelay(delayMilliseconds);
    public override async Task<bool> HandleAsync(Event evt)
    {
        if (!Available) throw new InvalidOperationException("Logger недоступен");
        Console.WriteLine($"  [{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → Logger START {evt.EventType}");
        await SimulateDelay(_delayMilliseconds);
        Console.WriteLine($"  [{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → Logger SUCCESS {evt.EventType} (EntityId={evt.EntityId})");
        HandledEvents.Enqueue(evt.EventType);
        return true;
    }
}

public sealed class StockService : Subscriber
{
    private readonly int _delayMilliseconds;
    public StockService(int delayMilliseconds = 3000) : base("StockService") =>
        _delayMilliseconds = ValidateDelay(delayMilliseconds);
    public override async Task<bool> HandleAsync(Event evt)
    {
        if (!Available) throw new InvalidOperationException("StockService недоступен");
        Console.WriteLine($"  [{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → StockService START {evt.EventType}");
        await SimulateDelay(_delayMilliseconds);
        Console.WriteLine($"  [{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → StockService SUCCESS {evt.EventType} (EntityId={evt.EntityId})");
        HandledEvents.Enqueue(evt.EventType);
        return true;
    }
}

public sealed class NotificationService : Subscriber
{
    private readonly int _delayMilliseconds;
    public NotificationService(int delayMilliseconds = 2000) : base("NotificationService") =>
        _delayMilliseconds = ValidateDelay(delayMilliseconds);
    public override async Task<bool> HandleAsync(Event evt)
    {
        if (!Available) throw new InvalidOperationException("NotificationService недоступен");
        Console.WriteLine($"  [{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → NotificationService START {evt.EventType}");
        await SimulateDelay(_delayMilliseconds);
        Console.WriteLine($"  [{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → NotificationService SUCCESS {evt.EventType} (EntityId={evt.EntityId})");
        HandledEvents.Enqueue(evt.EventType);
        return true;
    }
}

public sealed class AnalyticsService : Subscriber
{
    private readonly int _delayMilliseconds;
    public AnalyticsService(int delayMilliseconds = 500) : base("AnalyticsService") =>
        _delayMilliseconds = ValidateDelay(delayMilliseconds);
    public int EventsProcessed => HandledEvents.Count;
    public override async Task<bool> HandleAsync(Event evt)
    {
        if (!Available) throw new InvalidOperationException("AnalyticsService недоступен");
        Console.WriteLine($"  [{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → AnalyticsService START {evt.EventType}");
        await SimulateDelay(_delayMilliseconds);
        Console.WriteLine($"  [{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt.ClientId} → AnalyticsService SUCCESS {evt.EventType} (EntityId={evt.EntityId})");
        HandledEvents.Enqueue(evt.EventType);
        return true;
    }
}

public sealed class Publisher
{
    private readonly Func<Event, PublishResult> _publish;

    public ConcurrentQueue<string> PublishLog { get; } = new();

    public Publisher(Broker broker)
    {
        ArgumentNullException.ThrowIfNull(broker);
        _publish = broker.Publish;
    }

    public Publisher(BrokerCluster cluster)
    {
        ArgumentNullException.ThrowIfNull(cluster);
        _publish = cluster.Publish;
    }

    public PublishResult Publish(Event evt)
    {
        var result = _publish(evt);
        PublishLog.Enqueue($"[{DateTimeOffset.UtcNow:HH:mm:ss.fff}] Client {evt?.ClientId} → Publisher → {(result.Success ? "PUBLISHED" : "FAILED")} {evt?.EventType} via {result.BrokerName ?? "none"} (EntityId={evt?.EntityId}, recipients={result.RecipientCount}){(result.Error is null ? string.Empty : $": {result.Error}")}");
        return result;
    }
}


static async Task BasicDeliveryDemo()
{
    Console.WriteLine("\n--- 1. Базовая доставка ---");
    var broker = new Broker("Broker-1");
    var publisher = new Publisher(broker);
    var logger = new LoggerService(0);

    broker.Subscribe(EventTypes.OrderCreated, logger);

    var evt = new Event
    {
        EventType = EventTypes.OrderCreated,
        EntityId = 125,
        Data = "Заказ создан клиентом 1"
    };

    var result = publisher.Publish(evt);
    Console.WriteLine($"Результат публикации: получателей={result.RecipientCount}, успех={result.Success}");
    await broker.WaitForIdleAsync();
    Console.WriteLine($"Доказательство доставки: Logger обработал {logger.HandledEvents.Count} событие(й).");
}

static async Task MultipleSubscribersDemo()
{
    Console.WriteLine("\n--- 2. Несколько Subscriber и типов событий ---");
    var broker = new Broker("Broker-1");
    var publisher = new Publisher(broker);

    var logger = new LoggerService(0);
    var stock = new StockService(0);
    var notify = new NotificationService(0);

    broker.Subscribe(EventTypes.OrderCreated, logger);
    broker.Subscribe(EventTypes.OrderCreated, stock);
    broker.Subscribe(EventTypes.OrderCreated, notify);
    broker.Subscribe(EventTypes.OrderCancelled, logger);
    broker.Subscribe(EventTypes.PaymentCompleted, logger);
    broker.Subscribe(EventTypes.PaymentCompleted, notify);

    Console.WriteLine("Подписки:");
    Console.WriteLine("  Logger: OrderCreated, OrderCancelled, PaymentCompleted");
    Console.WriteLine("  StockService: OrderCreated");
    Console.WriteLine("  NotificationService: OrderCreated, PaymentCompleted");

    var evt1 = new Event { EventType = EventTypes.OrderCreated, EntityId = 101, Data = "Новый заказ" };
    Console.WriteLine("\nПубликуем OrderCreated (EntityId=101):");
    var orderResult = publisher.Publish(evt1);
    await broker.WaitForIdleAsync();
    Console.WriteLine($"Доказательство: OrderCreated → получателей {orderResult.RecipientCount}; " +
        $"Logger={logger.HandledEvents.Count}, StockService={stock.HandledEvents.Count}, " +
        $"NotificationService={notify.HandledEvents.Count}.");

    var evt2 = new Event { EventType = EventTypes.OrderCancelled, EntityId = 102, Data = "Заказ отменён" };
    Console.WriteLine("\nПубликуем OrderCancelled (EntityId=102):");
    var cancelResult = publisher.Publish(evt2);
    await broker.WaitForIdleAsync();
    Console.WriteLine($"Доказательство маршрутизации: OrderCancelled → получателей {cancelResult.RecipientCount}; " +
        $"Logger обработал {logger.HandledEvents.Count} события(й), остальные не подписаны.");
}

static async Task FailureDemo()
{
    Console.WriteLine("\n--- 3. Асинхронная обработка + отказ Subscriber ---");
    var broker = new Broker("Broker-1", retryDelay: TimeSpan.FromMilliseconds(20));
    var publisher = new Publisher(broker);

    var logger = new LoggerService(50);
    var stock = new StockService(50);
    var notify = new NotificationService(50);

    broker.Subscribe(EventTypes.OrderCreated, logger);
    broker.Subscribe(EventTypes.OrderCreated, stock);
    broker.Subscribe(EventTypes.OrderCreated, notify);

    Console.WriteLine("StockService помечен как НЕДОСТУПЕН");
    broker.MarkUnavailable("StockService");

    var evt = new Event { EventType = EventTypes.OrderCreated, EntityId = 201, Data = "Проверка отказа" };
    Console.WriteLine("\nПубликуем OrderCreated (EntityId=201):");
    publisher.Publish(evt);
    await broker.WaitForIdleAsync();

    Console.WriteLine($"Доказательство независимости: Logger={logger.HandledEvents.Count}, " +
        $"NotificationService={notify.HandledEvents.Count}; StockService не обработал событие.");
    Console.WriteLine($"Ожидающие доставки до восстановления StockService: {broker.PendingDeliveryCount}");
    broker.MarkAvailable("StockService");
    await broker.WaitForIdleAsync();
    Console.WriteLine($"Доказательство повтора: StockService обработал {stock.HandledEvents.Count}; " +
        $"ожидающих доставок после восстановления: {broker.PendingDeliveryCount}.");
}

static async Task NewSubscriberDemo()
{
    Console.WriteLine("\n--- 4. Новый Subscriber (без изменения Publisher) ---");
    var broker = new Broker("Broker-1");
    var publisher = new Publisher(broker);

    var logger = new LoggerService(0);

    broker.Subscribe(EventTypes.OrderCreated, logger);
    publisher.Publish(new Event { EventType = EventTypes.OrderCreated, EntityId = 300, Data = "До добавления AnalyticsService" });
    await broker.WaitForIdleAsync();

    var analytics = new AnalyticsService(0);
    Console.WriteLine("Добавляем AnalyticsService после первой публикации и регистрируем Subscribe(OrderCreated).");
    broker.Subscribe(EventTypes.OrderCreated, analytics);
    Console.WriteLine("Publisher не менялся: используется тот же экземпляр Publisher.");

    publisher.Publish(new Event { EventType = EventTypes.OrderCreated, EntityId = 301, Data = "Событие после подписки" });
    await broker.WaitForIdleAsync();

    Console.WriteLine($"Доказательство: новый AnalyticsService обработал {analytics.EventsProcessed} событие(й) " +
        "после регистрации подписки.");
    Console.WriteLine("Сравнение: при прямых вызовах Publisher сам перечислял бы Subscriber; в Pub/Sub " +
        "Publisher вызывает Broker, а получатели определяются подписками.");
}

static async Task AsyncProcessingDemo()
{
    Console.WriteLine("\n--- 7. Асинхронность и искусственная задержка ---");
    var broker = new Broker("Broker-Async");
    var publisher = new Publisher(broker);
    var logger = new LoggerService(800);
    var stock = new StockService(1200);
    broker.Subscribe(EventTypes.OrderCreated, logger);
    broker.Subscribe(EventTypes.OrderCreated, stock);

    var timer = System.Diagnostics.Stopwatch.StartNew();
    var result = publisher.Publish(new Event
    {
        EventType = EventTypes.OrderCreated,
        EntityId = 350,
        ClientId = 1,
        Data = "Публикация возвращается до завершения обработчиков"
    });
    timer.Stop();
    Console.WriteLine($"Publish вернулся за {timer.ElapsedMilliseconds} мс; " +
        $"подписчиков запущено: {result.RecipientCount}; ожидание доставки пока не выполнялось.");
    Console.WriteLine($"В момент возврата Publish: Logger завершил {logger.HandledEvents.Count}, " +
        $"StockService завершил {stock.HandledEvents.Count} обработку(й).");
    await broker.WaitForIdleAsync();
    Console.WriteLine($"После WaitForIdleAsync: Logger={logger.HandledEvents.Count}, " +
        $"StockService={stock.HandledEvents.Count}; задержки были заданы через Task.Delay.");
}

static async Task DirectVsPubSubDemo()
{
    Console.WriteLine("\n--- Прямое взаимодействие и Pub/Sub: рабочее сравнение ---");
    Console.WriteLine("Один и тот же тип события обрабатывается двумя реально выполняемыми способами.");
    var comparison = await RunDirectVsPubSubScenario();

    Console.WriteLine("\nЖурналы Pub/Sub для этого сравнения:");
    Console.WriteLine("--- PublishLog ---");
    foreach (var line in comparison.Publisher.PublishLog)
        Console.WriteLine(line);
    Console.WriteLine("--- DeliveryLog ---");
    comparison.Broker.PrintLog();
}

static async Task<(Publisher Publisher, Broker Broker)> RunDirectVsPubSubScenario()
{
    var evt = new Event
    {
        EventType = EventTypes.OrderCreated,
        EntityId = 701,
        ClientId = 1,
        Data = "Сравнение способов доставки"
    };

    Console.WriteLine("\n1. Прямое взаимодействие:");
    var directLogger = new LoggerService(0);
    var directNotifications = new NotificationService(0);
    Console.WriteLine("   Код отправителя явно вызывает Logger.HandleAsync и NotificationService.HandleAsync.");
    await Task.WhenAll(
        directLogger.HandleAsync(evt),
        directNotifications.HandleAsync(evt));
    Console.WriteLine($"   Результат: Logger обработал {directLogger.HandledEvents.Count}, " +
        $"NotificationService обработал {directNotifications.HandledEvents.Count}; " +
        "вызовы получателей перечислены непосредственно в отправителе.");

    var directAnalytics = new AnalyticsService(0);
    Console.WriteLine("   Добавляем AnalyticsService: для прямого варианта отправитель должен добавить ещё один вызов.");
    await Task.WhenAll(
        directLogger.HandleAsync(evt with { EntityId = 702 }),
        directNotifications.HandleAsync(evt with { EntityId = 702 }),
        directAnalytics.HandleAsync(evt with { EntityId = 702 }));
    Console.WriteLine($"   После изменения отправителя AnalyticsService обработал " +
        $"{directAnalytics.EventsProcessed} событие(й).");

    Console.WriteLine("\n2. Pub/Sub:");
    var broker = new Broker("Broker-Comparison");
    var publisher = new Publisher(broker);
    var logger = new LoggerService(0);
    var notifications = new NotificationService(0);
    broker.Subscribe(EventTypes.OrderCreated, logger);
    broker.Subscribe(EventTypes.OrderCreated, notifications);
    var firstResult = publisher.Publish(evt);
    await broker.WaitForIdleAsync();
    Console.WriteLine($"   Publisher вызвал Broker.Publish; Broker доставил событие " +
        $"{firstResult.RecipientCount} подписчикам.");
    Console.WriteLine($"   Результат: Logger={logger.HandledEvents.Count}, " +
        $"NotificationService={notifications.HandledEvents.Count}.");

    var analytics = new AnalyticsService(0);
    broker.Subscribe(EventTypes.OrderCreated, analytics);
    Console.WriteLine("   Добавляем AnalyticsService через Broker.Subscribe; Publisher не изменяется.");
    var secondResult = publisher.Publish(evt with { EntityId = 703 });
    await broker.WaitForIdleAsync();
    Console.WriteLine($"   Следующая публикация тем же Publisher принята для {secondResult.RecipientCount} подписчиков; " +
        $"AnalyticsService обработал {analytics.EventsProcessed} событие(й).");

    Console.WriteLine("\nВывод: при прямом взаимодействии отправитель вызывает известные ему обработчики; " +
        "в Pub/Sub отправитель публикует в Broker, а получатели определяются зарегистрированными подписками.");
    return (publisher, broker);
}

static async Task MultipleBrokersDemo()
{
    Console.WriteLine("\n--- 5. Несколько Broker, очередь и повторная доставка ---");

    var broker1 = new Broker("Broker-A", retryDelay: TimeSpan.FromMilliseconds(100));
    var broker2 = new Broker("Broker-B", retryDelay: TimeSpan.FromMilliseconds(100));
    var brokers = new[] { broker1, broker2 };
    var publisher = new Publisher(new BrokerCluster(brokers));
    var analytics = new AnalyticsService();

    foreach (var broker in brokers)
    {
        broker.Subscribe(EventTypes.OrderCreated, new LoggerService());
        broker.Subscribe(EventTypes.OrderCreated, analytics);
    }

    Console.WriteLine("Два клиента публикуют одновременно; Publisher распределяет события между Broker.");
    var timer = System.Diagnostics.Stopwatch.StartNew();
    var publishTimer = System.Diagnostics.Stopwatch.StartNew();
    var publishResults = await Task.WhenAll(
        Task.Run(() => publisher.Publish(new Event
        {
            EventType = EventTypes.OrderCreated,
            EntityId = 401,
            ClientId = 1,
            Data = "Заказ клиента 1"
        })),
        Task.Run(() => publisher.Publish(new Event
        {
            EventType = EventTypes.OrderCreated,
            EntityId = 402,
            ClientId = 2,
            Data = "Заказ клиента 2"
        })));
    publishTimer.Stop();
    Console.WriteLine($"Время публикации двух событий: {publishTimer.ElapsedMilliseconds} мс.");

    await Task.WhenAll(brokers.Select(broker => broker.WaitForIdleAsync()));
    Console.WriteLine($"Время до завершения всех обработчиков: {timer.ElapsedMilliseconds} мс.");
    Console.WriteLine($"Опубликовано: {publishResults.Count(result => result.Success)}; AnalyticsService обработал {analytics.EventsProcessed} событий.");

    Console.WriteLine("\nОтключаем Broker-A и публикуем ещё одно событие:");
    broker1.SetBrokerAvailability(false);
    var failover = publisher.Publish(new Event
    {
        EventType = EventTypes.OrderCreated,
        EntityId = 403,
        ClientId = 3,
        Data = "Публикация при отказе Broker-A"
    });
    Console.WriteLine($"Результат failover: {(failover.Success ? "SUCCESS" : "FAIL")} через {failover.BrokerName ?? "нет Broker"}.");
    await broker2.WaitForIdleAsync();

    Console.WriteLine("\nСобытие не теряется при недоступности Subscriber:");
    broker1.SetBrokerAvailability(true);
    var unavailableSubscriber = new LoggerService();
    broker1.Subscribe(EventTypes.OrderCancelled, unavailableSubscriber);
    broker1.MarkUnavailable(unavailableSubscriber.Name);
    new Publisher(broker1).Publish(new Event
    {
        EventType = EventTypes.OrderCancelled,
        EntityId = 404,
        ClientId = 4,
        Data = "Повторная доставка после восстановления"
    });
    await broker1.WaitForIdleAsync();
    Console.WriteLine($"Ожидает в очереди: {broker1.PendingDeliveryCount}");
    broker1.MarkAvailable(unavailableSubscriber.Name);
    await broker1.WaitForIdleAsync();
    Console.WriteLine($"После повторной доставки: в очереди {broker1.PendingDeliveryCount}, обработано {unavailableSubscriber.HandledEvents.Count}.");

    Console.WriteLine("\nАнализ: несколько Broker дают распределение нагрузки и резервный маршрут; при отказе Broker " +
        "Publisher переключается на другой. Без общей постоянной очереди отказ самого процесса Broker " +
        "теряет только его оперативные данные; для production нужен durable storage/replication.");
}

static async Task FullPubSubDemo()
{
    Console.WriteLine("\n--- 6. Полный показ работы Pub/Sub ---");
    Console.WriteLine("Демонстрация работает в памяти и не требует запущенного сервера или PostgreSQL.");
    Console.WriteLine("В каждом шаге выводятся результаты поведения; полный журнал будет показан один раз в конце.");

    var brokerA = new Broker("Broker-A", retryDelay: TimeSpan.FromMilliseconds(20));
    var brokerB = new Broker("Broker-B", retryDelay: TimeSpan.FromMilliseconds(20));
    var brokers = new[] { brokerA, brokerB };
    var publisher = new Publisher(new BrokerCluster(brokers));
    var logger = new LoggerService(250);
    var stock = new StockService(300);
    var notifications = new NotificationService(200);

    foreach (var broker in brokers)
    {
        broker.Subscribe(EventTypes.OrderCreated, logger);
        broker.Subscribe(EventTypes.OrderCancelled, logger);
        broker.Subscribe(EventTypes.PaymentCompleted, logger);
        broker.Subscribe(EventTypes.OrderCreated, stock);
        broker.Subscribe(EventTypes.OrderCreated, notifications);
        broker.Subscribe(EventTypes.PaymentCompleted, notifications);
    }

    Console.WriteLine("\n1. Архитектура и структура Event:");
    Console.WriteLine("   Клиент-сценарий → Publisher → BrokerCluster → выбранный Broker → подписанные Subscriber.");
    var firstEvent = CreateEvent(EventTypes.OrderCreated, 601, 1, "Первый заказ");
    Console.WriteLine($"   Event: EventType={firstEvent.EventType}, EntityId={firstEvent.EntityId}, " +
        $"ClientId={firstEvent.ClientId}, Timestamp={firstEvent.Timestamp:O}, Data={firstEvent.Data}.");
    Console.WriteLine("   Подписки: OrderCreated → Logger, StockService, NotificationService; " +
        "OrderCancelled → Logger; PaymentCompleted → Logger, NotificationService.");

    Console.WriteLine("\n2. Publisher публикует событие; несколько Broker распределяют события:");
    var firstTimer = System.Diagnostics.Stopwatch.StartNew();
    var firstResult = publisher.Publish(firstEvent);
    firstTimer.Stop();
    Console.WriteLine($"   Client 1 → {firstResult.EventType}: Broker={firstResult.BrokerName}, " +
        $"получателей={firstResult.RecipientCount}, Publish={firstTimer.ElapsedMilliseconds} мс.");
    await brokerA.WaitForIdleAsync();
    Console.WriteLine($"   Доказательство: Logger={logger.HandledEvents.Count}, StockService={stock.HandledEvents.Count}, " +
        $"NotificationService={notifications.HandledEvents.Count} обработок.");

    var secondResult = publisher.Publish(CreateEvent(EventTypes.OrderCreated, 602, 2, "Второй заказ"));
    await brokerB.WaitForIdleAsync();
    Console.WriteLine($"   Client 2 → {secondResult.EventType}: Broker={secondResult.BrokerName}; " +
        "видно распределение между Broker-A и Broker-B.");

    Console.WriteLine("\n3. Отказ Broker-A и резервная публикация через Broker-B:");
    brokerA.SetBrokerAvailability(false);
    var failoverResult = publisher.Publish(CreateEvent(EventTypes.OrderCreated, 603, 3, "Failover"));
    await brokerB.WaitForIdleAsync();
    Console.WriteLine($"   Broker-A недоступен; публикация принята={failoverResult.Success}, " +
        $"фактический Broker={failoverResult.BrokerName}, получателей={failoverResult.RecipientCount}.");
    brokerA.SetBrokerAvailability(true);

    Console.WriteLine("\n4. Несколько типов событий маршрутизируются только к своим подписчикам:");
    var cancelled = publisher.Publish(CreateEvent(EventTypes.OrderCancelled, 604, 1, "Отмена"));
    var payment = publisher.Publish(CreateEvent(EventTypes.PaymentCompleted, 605, 2, "Оплата"));
    await Task.WhenAll(brokers.Select(broker => broker.WaitForIdleAsync()));
    Console.WriteLine($"   OrderCancelled: {cancelled.RecipientCount} получатель (Logger); " +
        $"PaymentCompleted: {payment.RecipientCount} получателя (Logger и NotificationService).");

    Console.WriteLine("\n5. Новый Subscriber регистрируется после запуска Publisher:");
    var analytics = new AnalyticsService(100);
    foreach (var broker in brokers)
        broker.Subscribe(EventTypes.OrderCreated, analytics);
    Console.WriteLine("   Добавлен AnalyticsService; существующий Publisher не изменялся.");
    var analyticsBefore = analytics.EventsProcessed;
    var newSubscriberResult = publisher.Publish(CreateEvent(EventTypes.OrderCreated, 606, 3, "После подписки"));
    await Task.WhenAll(brokers.Select(broker => broker.WaitForIdleAsync()));
    Console.WriteLine($"   Доказательство получения: AnalyticsService {analyticsBefore} → " +
        $"{analytics.EventsProcessed} обработанных событий; получателей публикации={newSubscriberResult.RecipientCount}.");

    Console.WriteLine("\n6. Отказ одного Subscriber, продолжение остальных и повторная доставка:");
    foreach (var broker in brokers)
        broker.MarkUnavailable(stock.Name);
    var loggerBeforeFailure = logger.HandledEvents.Count;
    var stockBeforeFailure = stock.HandledEvents.Count;
    var notificationsBeforeFailure = notifications.HandledEvents.Count;
    var failureResult = publisher.Publish(CreateEvent(EventTypes.OrderCreated, 607, 4, "StockService временно недоступен"));
    await Task.WhenAll(brokers.Select(broker => broker.WaitForIdleAsync()));
    var pendingBeforeRecovery = brokers.Sum(broker => broker.PendingDeliveryCount);
    Console.WriteLine($"   Пока StockService недоступен: Logger +{logger.HandledEvents.Count - loggerBeforeFailure}, " +
        $"NotificationService +{notifications.HandledEvents.Count - notificationsBeforeFailure}, " +
        $"ожидающих доставок={pendingBeforeRecovery}.");
    foreach (var broker in brokers)
        broker.MarkAvailable(stock.Name);
    await Task.WhenAll(brokers.Select(broker => broker.WaitForIdleAsync()));
    Console.WriteLine($"   После восстановления: StockService обработал ещё " +
        $"{stock.HandledEvents.Count - stockBeforeFailure} событие(й); " +
        $"очередь={brokers.Sum(broker => broker.PendingDeliveryCount)}.");

    Console.WriteLine("\n7. Параллельные клиенты, статистика и обработка некорректного события:");
    var concurrentResults = await Task.WhenAll(
        Task.Run(() => publisher.Publish(CreateEvent(EventTypes.OrderCreated, 608, 10, "Параллельный клиент 10"))),
        Task.Run(() => publisher.Publish(CreateEvent(EventTypes.OrderCreated, 609, 20, "Параллельный клиент 20"))));
    await Task.WhenAll(brokers.Select(broker => broker.WaitForIdleAsync()));
    Console.WriteLine($"   Клиенты 10 и 20: успешных публикаций={concurrentResults.Count(result => result.Success)}; " +
        $"AnalyticsService обработал {analytics.EventsProcessed} событий.");
    var invalidResult = publisher.Publish(CreateEvent("UnknownEvent", 610, 30, "Неизвестный тип"));
    Console.WriteLine($"   UnknownEvent отклонён: успех={invalidResult.Success}; причина: {invalidResult.Error}");
    Console.WriteLine("   Очередь в этой реализации находится в памяти процесса; после его перезапуска не сохраняется.");

    Console.WriteLine("\n8. Реальное сравнение прямого взаимодействия и Pub/Sub:");
    var comparison = await RunDirectVsPubSubScenario();

    Console.WriteLine("\nПолный журнал публикаций и доставок (единственный вывод журнала в этом показе):");
    Console.WriteLine("--- PublishLog ---");
    foreach (var line in publisher.PublishLog)
        Console.WriteLine(line);
    foreach (var broker in brokers)
    {
        Console.WriteLine($"--- DeliveryLog: {broker.Name} ---");
        broker.PrintLog();
    }
    Console.WriteLine("--- PublishLog: сравнение прямого взаимодействия и Pub/Sub ---");
    foreach (var line in comparison.Publisher.PublishLog)
        Console.WriteLine(line);
    Console.WriteLine($"--- DeliveryLog: {comparison.Broker.Name} ---");
    comparison.Broker.PrintLog();
    Console.WriteLine($"Итоговая проверка: публикация с отказом Subscriber принята={failureResult.Success}; " +
        $"ожидающих доставок={brokers.Sum(broker => broker.PendingDeliveryCount)}.");

    static Event CreateEvent(string eventType, int entityId, int clientId, string data) => new()
    {
        EventType = eventType,
        EntityId = entityId,
        ClientId = clientId,
        Data = data
    };
}
}
