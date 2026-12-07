using System.Diagnostics;
using System.Net.Http.Json;
using System.Text.Json;
using FlowerDelivery.Consensus;
using FlowerDelivery.Shared;
using PubSubProgram = FlowerDelivery.PubSub.Program;

class Program
{
    static async Task Main(string[] args)
    {
        if (args is ["--order-demo"])
        {
            Environment.ExitCode = await OrderDemo() ? 0 : 1;
            return;
        }

        while (true)
        {
            Console.WriteLine("\n=== Flower Delivery: демонстрации ===");
            Console.WriteLine("1 - Два параллельных клиента");
            Console.WriteLine("2 - Начальное состояние Primary и Replica");
            Console.WriteLine("3 - Изменение данных и репликация");
            Console.WriteLine("4 - Состояние экземпляров и журнал");
            Console.WriteLine("5 - Отказ Primary и Failover");
            Console.WriteLine("6 - Работа через Replica после отказа");
            Console.WriteLine("7 - Восстановление Primary и синхронизация");
            Console.WriteLine("8 - Полный цикл отказоустойчивости");
            Console.WriteLine("9 - Обработка ошибок");
            Console.WriteLine("10 - Pub/Sub: базовая доставка");
            Console.WriteLine("11 - Pub/Sub: несколько Subscriber и типов событий");
            Console.WriteLine("12 - Pub/Sub: асинхронность и искусственная задержка");
            Console.WriteLine("13 - Pub/Sub: отказ Subscriber и повторная доставка");
            Console.WriteLine("14 - Pub/Sub: добавление нового Subscriber");
            Console.WriteLine("15 - Pub/Sub: несколько Broker и failover");
            Console.WriteLine("16 - Pub/Sub: полный показ заданий и журналы в конце");
            Console.WriteLine("17 - Pub/Sub: событие от реальной операции сервера (нужен запущенный сервер)");
            Console.WriteLine("18 - Сравнение прямого взаимодействия и Pub/Sub");
            Console.WriteLine("19 - L7: Узлы и выбор лидера");
            Console.WriteLine("20 - L7: Отказ лидера и повторный выбор");
            Console.WriteLine("21 - L7: Предложение и голосование");
            Console.WriteLine("22 - L7: Эксперимент 1 (все узлы)");
            Console.WriteLine("23 - L7: Эксперимент 2 (один отказал)");
            Console.WriteLine("24 - L7: Эксперимент 3 (два отказали)");
            Console.WriteLine("25 - L7: Эксперимент 4 (три отказали)");
            Console.WriteLine("26 - L7: Показать журнал");
            Console.WriteLine("27 - L7: Заказ букета через консенсус (все узлы)");
            Console.WriteLine("28 - L7: Заказ букета через консенсус (с отказами)");
            Console.WriteLine("29 - ЛР №9: Создать заказ, изменить букет и оформить доставку");
            Console.WriteLine("0 - Выход");
            Console.Write("Выберите вариант: ");

            switch (Console.ReadLine())
            {
                case "1": await TwoClientsDemo(); break;
                case "2": await InitialStateDemo(); break;
                case "3": await ReplicationDemo(); break;
                case "4": await StatusAndJournalDemo(); break;
                case "5": await FailoverDemo(); break;
                case "6": await ReplicaWorkDemo(); break;
                case "7": await RecoveryDemo(); break;
                case "8": await FullCycleDemo(); break;
                case "9": await ErrorHandlingDemo(); break;
                case "10": await RunPubSubDemo(1); break;
                case "11": await RunPubSubDemo(2); break;
                case "12": await RunPubSubDemo(7); break;
                case "13": await RunPubSubDemo(3); break;
                case "14": await RunPubSubDemo(4); break;
                case "15": await RunPubSubDemo(5); break;
                case "16": await RunPubSubDemo(6); break;
                case "17": await CreateOrderAndPublishDemo(); break;
                case "18": await RunPubSubDemo(8); break;
                case "19": L7NodesAndElection(); break;
                case "20": L7LeaderFailureAndReelection(); break;
                case "21": L7ProposeAndVote(); break;
                case "22": L7Experiment1(); break;
                case "23": L7Experiment2(); break;
                case "24": L7Experiment3(); break;
                case "25": L7Experiment4(); break;
                case "26": L7ShowJournal(); break;
                case "27": L7SimulateLeaderFailAndRecover(); break;
                case "28": L7ShowReVote(); break;
                case "29": await OrderDemo(); break;
                case "0": return;
                default: Console.WriteLine("Нет такого варианта."); break;
            }
        }
    }

    static void L7NodesAndElection()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.ShowStatus();
        cluster.ElectLeader();
    }

    static void L7LeaderFailureAndReelection()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        cluster.FailNode(5);
    }

    static void L7ProposeAndVote()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        cluster.ProposeAndVote("Version=10");
    }

    static void L7Experiment1()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        cluster.ProposeAndVote("Version=10");
    }

    static void L7Experiment2()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        cluster.FailNode(5);
        cluster.ElectLeader();
        cluster.ProposeAndVote("Version=11");
    }

    static void L7Experiment3()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.FailNode(4);
        cluster.FailNode(5);
        cluster.ElectLeader();
        cluster.ProposeAndVote("Version=12");
    }

    static void L7Experiment4()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.FailNode(3);
        cluster.FailNode(4);
        cluster.FailNode(5);
        cluster.ElectLeader();
        cluster.ProposeAndVote("Version=13");
    }

    static void L7ShowJournal()
    {
        foreach (var line in Journal.Entries)
            Console.WriteLine(line);
    }

    static void L7SimulateLeaderFailAndRecover()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        cluster.SimulateLeaderFailAndRecover();
    }

    static void L7ShowReVote()
    {
        Journal.Clear();
        var cluster = new Cluster(5);
        cluster.ElectLeader();
        cluster.ProposeAndVote("Version=10");
        Journal.Add("--- Now changing vote preference and re-voting ---");
        foreach (var node in cluster.Nodes.Where(n => n.Id != 5))
            node.VotePreference = true;
        cluster.ProposeAndVote("Version=11");
        Console.WriteLine("\n=== Journal ===");
        foreach (var line in Journal.Entries)
            Console.WriteLine(line);
    }

    static async Task L7OrderConsensus()
    {
        Console.WriteLine("\n=== L7: Заказ букета через консенсус (сервер + БД) ===\n");
        using var client = NewClient();
        try
        {
            await client.PostAsync("/api/consensus/reset", null);

            var response = await client.PostAsJsonAsync("/api/consensus/order", new
            {
                OrderId = 101,
                CustomerName = "Иван Петров"
            });

            using var result = await response.Content.ReadFromJsonAsync<JsonDocument>();
            Console.WriteLine(result?.RootElement.GetProperty("message").GetString());
            Console.WriteLine($">>> {(response.IsSuccessStatusCode ? "ЗАКАЗ ПРИНЯТ" : "ЗАКАЗ ОТКЛОНЕН")}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Ошибка: {ex.Message}");
        }
    }

    static async Task L7OrderConsensusWithFailures()
    {
        Console.WriteLine("\n=== L7: Заказ букета через консенсус (с отказами узлов) ===\n");
        using var client = NewClient();
        try
        {
            await client.PostAsync("/api/consensus/fail?id=4", null);
            await client.PostAsync("/api/consensus/fail?id=5", null);
            Console.WriteLine("Узлы 4 и 5 помечены как FAILED.\n");

            var response = await client.PostAsJsonAsync("/api/consensus/order", new
            {
                OrderId = 102,
                CustomerName = "Мария Сидорова"
            });

            using var result = await response.Content.ReadFromJsonAsync<JsonDocument>();
            Console.WriteLine(result?.RootElement.GetProperty("message").GetString());
            Console.WriteLine($">>> {(response.IsSuccessStatusCode ? "ЗАКАЗ ПРИНЯТ" : "ЗАКАЗ ОТКЛОНЕН")}");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Ошибка: {ex.Message}");
        }
    }

    static async Task RunPubSubDemo(int demoNumber)
    {
        await PubSubProgram.RunDemoAsync(demoNumber);
    }

    static HttpClient NewClient()
    {
        var serverUrl = Environment.GetEnvironmentVariable("SERVER_URL") ?? "http://localhost:5000";
        return new HttpClient { BaseAddress = new Uri(serverUrl) };
    }

    static Task<HttpResponseMessage> Book(HttpClient client, int quantity, int clientId) =>
        client.PostAsJsonAsync("/api/flowers",
            new FlowerRequest(FlowerOperations.BookBouquet,
                JsonSerializer.SerializeToElement(new BookBouquetRequest(quantity)), clientId));

    static Task<HttpResponseMessage> CreateOrder(HttpClient client, int clientId) =>
        client.PostAsJsonAsync("/api/flowers",
            new FlowerRequest(FlowerOperations.CreateOrder,
                JsonSerializer.SerializeToElement(new CreateOrderRequest(
                    "Pub/Sub Demo", "+70000000000", "Demo bouquet", "Roses", 2500m)), clientId));

    static async Task<bool> OrderDemo()
    {
        using var client = NewClient();
        try
        {
            using var created = await CreateOrder(client, 1);
            await ShowOperation(FlowerOperations.CreateOrder, created);
            if (!created.IsSuccessStatusCode)
                return false;

            using var order = JsonDocument.Parse(await created.Content.ReadAsStringAsync());
            var id = order.RootElement.GetProperty("data").GetProperty("id").GetInt32();
            return await Send(FlowerOperations.CustomizeBouquet, new CustomizeBouquetRequest(id, "Tulips", "Blue", null))
                && await Send(FlowerOperations.ArrangeDelivery, new ArrangeDeliveryRequest(id, "Demo address", DateTime.UtcNow.AddDays(1)));
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Ошибка: {ex.Message}");
            return false;
        }

        async Task<bool> Send(string operation, object data)
        {
            using var response = await client.PostAsJsonAsync("/api/flowers",
                new FlowerRequest(operation, JsonSerializer.SerializeToElement(data), 1));
            await ShowOperation(operation, response);
            return response.IsSuccessStatusCode;
        }
    }

    static Task<HttpResponseMessage> UpdatePrimary(HttpClient client, int quantity, int clientId) =>
        client.PostAsync($"/api/replication/update-primary?quantity={quantity}&clientId={clientId}", null);

    static Task<HttpResponseMessage> Replicate(HttpClient client) =>
        client.PostAsync("/api/replication/replicate", null);

    static Task<HttpResponseMessage> ReadStock(HttpClient client, int clientId) =>
        client.PostAsJsonAsync("/api/flowers",
            new FlowerRequest(FlowerOperations.GetStatus,
                JsonSerializer.SerializeToElement(new { }), clientId));

    static async Task<JsonElement> StatusRoot(HttpClient client)
    {
        using var document = JsonDocument.Parse(await client.GetStringAsync("/api/replication/status"));
        return document.RootElement.Clone();
    }

    static async Task PrintStatus(HttpClient client)
    {
        var root = await StatusRoot(client);
        Console.WriteLine($"  Primary: {Describe(root.GetProperty("primary"))}");
        Console.WriteLine($"  Replica: {Describe(root.GetProperty("replica"))}");
        Console.WriteLine($"  Согласованность: {Sync(root)}");

        static string Sync(JsonElement root)
        {
            if (root.GetProperty("inSync").GetBoolean())
                return "данные совпадают";
            var known = root.GetProperty("primary").GetProperty("stock").ValueKind != JsonValueKind.Null &&
                        root.GetProperty("replica").GetProperty("stock").ValueKind != JsonValueKind.Null;
            return known ? "расхождение данных" : "проверка невозможна: экземпляр недоступен";
        }

        static string Describe(JsonElement instance) =>
            instance.GetProperty("state").GetString() == "AVAILABLE"
                ? $"AVAILABLE, остаток = {instance.GetProperty("stock").GetInt32()}"
                : "UNAVAILABLE";
    }

    static async Task<int?> StockOf(HttpClient client, string instance)
    {
        var node = (await StatusRoot(client)).GetProperty(instance);
        return node.GetProperty("state").GetString() == "AVAILABLE"
            ? node.GetProperty("stock").GetInt32()
            : null;
    }

    static bool IsDown(JsonElement status, string instance) =>
        status.GetProperty(instance).GetProperty("state").GetString() != "AVAILABLE";

    static async Task ShowOperation(string title, HttpResponseMessage response)
    {
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var root = document.RootElement;
        if (!response.IsSuccessStatusCode)
        {
            var detail = root.TryGetProperty("message", out var message)
                ? message.GetString()
                : root.TryGetProperty("detail", out var problemDetail)
                    ? problemDetail.GetString()
                    : response.ReasonPhrase;
            Console.WriteLine($"  {title}: HTTP {(int)response.StatusCode} — {detail}");
            return;
        }

        var success = root.TryGetProperty("success", out var successValue) &&
                      successValue.ValueKind == JsonValueKind.True;
        var operationMessage = root.TryGetProperty("message", out var operationMessageValue)
            ? operationMessageValue.GetString()
            : "Ответ получен.";
        Console.WriteLine($"  {title}: {(success ? "SUCCESS" : "FAIL")} — {operationMessage}");
        if (success && root.TryGetProperty("data", out var data) &&
            data.ValueKind == JsonValueKind.Object &&
            data.TryGetProperty("instance", out var instance))
        {
            var replication = data.TryGetProperty("replication", out var state) ? state.GetString() : null;
            Console.WriteLine($"    экземпляр: {instance.GetString()}" +
                (replication is null ? "" : $", репликация: {replication}"));
        }
        if (root.TryGetProperty("eventName", out var eventName) &&
            eventName.ValueKind == JsonValueKind.String)
        {
            var eventPublished = root.TryGetProperty("eventPublished", out var published) &&
                                 published.ValueKind == JsonValueKind.True;
            var broker = root.TryGetProperty("eventBroker", out var brokerName)
                ? brokerName.GetString()
                : null;
            var recipients = root.TryGetProperty("eventRecipients", out var recipientCount)
                ? recipientCount.ToString()
                : "0";
            var error = root.TryGetProperty("eventError", out var eventError)
                ? eventError.GetString()
                : null;
            Console.WriteLine($"    Pub/Sub {eventName.GetString()}: {(eventPublished ? "PUBLISHED" : "FAILED")} " +
                $"via {broker ?? "none"}, подписчиков={recipients}" +
                (error is null ? string.Empty : $"; ошибка: {error}"));
        }
    }

    static async Task SetPubSubAvailability(HttpClient client, string resource, string name, bool available)
    {
        var response = await client.PostAsync(
            $"/api/pubsub/{resource}/{Uri.EscapeDataString(name)}/availability?available={available.ToString().ToLowerInvariant()}",
            null);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Не удалось изменить доступность {name}: HTTP {(int)response.StatusCode}.");
        Console.WriteLine($"  {name}: {(available ? "AVAILABLE" : "UNAVAILABLE")}");
    }

    static async Task<JsonElement> GetPubSubStatus(HttpClient client)
    {
        using var document = JsonDocument.Parse(await client.GetStringAsync("/api/pubsub/status"));
        return document.RootElement.Clone();
    }

    static int PendingPubSubDeliveries(JsonElement status) =>
        status.GetProperty("brokers").EnumerateArray()
            .Sum(broker => broker.GetProperty("pendingDeliveryCount").GetInt32());

    static async Task WaitForPubSubIdle(HttpClient client, TimeSpan timeout)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (DateTime.UtcNow < deadline)
        {
            if (PendingPubSubDeliveries(await GetPubSubStatus(client)) == 0)
                return;
            await Task.Delay(250);
        }
        throw new TimeoutException("Pub/Sub-очереди не опустели за отведённое время.");
    }

    static async Task PrintPubSubStatus(HttpClient client)
    {
        var status = await GetPubSubStatus(client);
        Console.WriteLine("  Текущее состояние Pub/Sub:");
        foreach (var broker in status.GetProperty("brokers").EnumerateArray())
        {
            Console.WriteLine($"    {broker.GetProperty("name").GetString()}: " +
                $"{(broker.GetProperty("isAvailable").GetBoolean() ? "AVAILABLE" : "UNAVAILABLE")}, " +
                $"ожидающих доставок={broker.GetProperty("pendingDeliveryCount").GetInt32()}");
        }
        Console.WriteLine("    Subscriber: " + string.Join(", ",
            status.GetProperty("subscribers").EnumerateArray().Select(subscriber =>
                $"{subscriber.GetProperty("name").GetString()}=" +
                $"{(subscriber.GetProperty("available").GetBoolean() ? "AVAILABLE" : "UNAVAILABLE")}")));
    }

    static async Task PrintPubSubJournal(HttpClient client)
    {
        using var document = JsonDocument.Parse(await client.GetStringAsync("/api/pubsub/journal"));
        Console.WriteLine("  Журнал публикации и доставки:");
        Console.WriteLine(JsonSerializer.Serialize(document.RootElement, new JsonSerializerOptions { WriteIndented = true }));
    }

    static async Task CreateOrderAndPublishDemo()
    {
        Console.WriteLine("\nПолная проверка серверного Pub/Sub — все результаты будут показаны здесь.");
        using var client = NewClient();
        try
        {
            Console.WriteLine("\n[1/5] Проверка доступности сервера и текущего Pub/Sub:");
            using (var health = await client.GetAsync("/"))
            {
                if (!health.IsSuccessStatusCode)
                    throw new HttpRequestException($"Сервер ответил HTTP {(int)health.StatusCode}.");
                Console.WriteLine("  Сервер доступен.");
            }
            await PrintPubSubStatus(client);

            Console.WriteLine("\n[2/5] Отказ StockService и создание заказа:");
            await SetPubSubAvailability(client, "subscribers", "StockService", available: false);
            using (var response = await CreateOrder(client, 1))
                await ShowOperation("Client 1 → CreateOrder", response);
            await Task.Delay(TimeSpan.FromSeconds(2.5));
            await PrintPubSubStatus(client);

            Console.WriteLine("\n[3/5] Восстановление StockService и ожидание повторной доставки:");
            await SetPubSubAvailability(client, "subscribers", "StockService", available: true);
            await WaitForPubSubIdle(client, TimeSpan.FromSeconds(20));
            Console.WriteLine("  Все доставки завершены; очередь пуста.");
            await PrintPubSubStatus(client);

            Console.WriteLine("\n[4/5] Отказ Broker-A и автоматическое переключение на другой Broker:");
            await SetPubSubAvailability(client, "brokers", "Broker-A", available: false);
            using (var response = await CreateOrder(client, 2))
                await ShowOperation("Client 2 → CreateOrder", response);
            await SetPubSubAvailability(client, "brokers", "Broker-A", available: true);
            await WaitForPubSubIdle(client, TimeSpan.FromSeconds(20));

            Console.WriteLine("\n[5/5] Два клиента одновременно создают заказы:");
            await Task.WhenAll(
                CreateAndShow(client, "Client 3", 3),
                CreateAndShow(client, "Client 4", 4));
            await WaitForPubSubIdle(client, TimeSpan.FromSeconds(20));
            await PrintPubSubStatus(client);
            Console.WriteLine("\nПолный журнал публикации и доставки (один вывод в конце):");
            await PrintPubSubJournal(client);
            Console.WriteLine("\nПроверка завершена. Все результаты, включая публикации и доставки, показаны в этой консоли.");
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Не удалось выполнить проверку: {ex.Message}");
            Console.WriteLine("  Проверьте, что сервер запущен, а PostgreSQL доступен.");
        }
        catch (TimeoutException ex)
        {
            Console.WriteLine($"  Тайм-аут ожидания доставки: {ex.Message}");
            await PrintPubSubStatus(client);
            await PrintPubSubJournal(client);
        }

        static async Task CreateAndShow(HttpClient client, string title, int clientId)
        {
            using var response = await CreateOrder(client, clientId);
            await ShowOperation(title + " → CreateOrder", response);
        }
    }

    static async Task Fail(HttpClient client, string instance)
    {
        var root = JsonDocument.Parse(
            await (await client.PostAsync($"/api/replication/fail?instance={instance}", null))
                .Content.ReadAsStringAsync()).RootElement;
        Console.WriteLine($"  Отказ: {root.GetProperty("instance").GetString()} → {root.GetProperty("state").GetString()}");
    }

    static async Task Recover(HttpClient client, string instance)
    {
        var response = await client.PostAsync($"/api/replication/recover?instance={instance}", null);
        var root = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        if (!response.IsSuccessStatusCode)
        {
            Console.WriteLine($"  Ошибка восстановления: {root.GetProperty("error").GetString()}");
            return;
        }
        Console.WriteLine($"  {root.GetProperty("message").GetString()}");
        Console.WriteLine($"  Primary = {root.GetProperty("primaryStock").GetInt32()}, " +
            $"Replica = {root.GetProperty("replicaStock").GetInt32()}, " +
            $"источник: {root.GetProperty("syncSource").GetString()}");
    }

    static async Task PrintJournal(HttpClient client)
    {
        using var journal = JsonDocument.Parse(await client.GetStringAsync("/api/replication/journal"));
        foreach (var line in journal.RootElement.EnumerateArray())
            Console.WriteLine($"  {line.GetString()}");
    }

    static async Task<bool> TryReset(HttpClient client, int quantity)
    {
        try
        {
            using var response = await client.PostAsync($"/api/reset?count={quantity}", null);
            if (!response.IsSuccessStatusCode)
            {
                await ShowOperation("Не удалось установить остаток", response);
                return false;
            }

            Console.WriteLine($"  Остаток установлен: {quantity} в обеих копиях");
            return true;
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Сервер недоступен: {ex.Message}");
            return false;
        }
    }

        static async Task TwoClientsDemo()
    {
        Console.WriteLine("\nДва параллельных клиента");
        using var client1 = NewClient();
        using var client2 = NewClient();
        if (!await TryReset(client1, 1))
            return;

        Console.WriteLine("  Два клиента бронируют по 1 букету при остатке 1:");
        await Task.WhenAll(Send(client1, 1), Send(client2, 2));

        static async Task Send(HttpClient client, int clientId)
        {
            try
            {
                await ShowOperation($"Client {clientId}", await Book(client, 1, clientId));
            }
            catch (HttpRequestException ex)
            {
                Console.WriteLine($"  Client {clientId}: {ex.Message}");
            }
        }
    }

        static async Task InitialStateDemo()
    {
        Console.WriteLine("\nНачальное состояние Primary и Replica");
        using var client = NewClient();
        if (!await TryReset(client, 10))
            return;
        await PrintStatus(client);
    }

        static async Task ReplicationDemo()
    {
        Console.WriteLine("\nИзменение данных и репликация");
        using var client = NewClient();
        if (!await TryReset(client, 10))
            return;

        for (var operation = 1; operation <= 3; operation++)
        {
            var primaryBefore = await StockOf(client, "primary");
            var replicaBefore = await StockOf(client, "replica");
            await ShowOperation($"Client 1 → Update (операция {operation})", await UpdatePrimary(client, 1, 1));
            await ShowOperation($"  Репликация (операция {operation})", await Replicate(client));
            Console.WriteLine($"  Операция {operation}: Primary {primaryBefore} → {await StockOf(client, "primary")}, " +
                $"Replica {replicaBefore} → {await StockOf(client, "replica")}");
        }
        await PrintStatus(client);
    }

        static async Task StatusAndJournalDemo()
    {
        Console.WriteLine("\nСостояние экземпляров и журнал");
        using var client = NewClient();
        try
        {
            await PrintStatus(client);
            await PrintJournal(client);
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Сервер недоступен: {ex.Message}");
        }
    }

        static async Task FailoverDemo()
    {
        Console.WriteLine("\nОтказ Primary и Failover");
        using var client = NewClient();
        try
        {
            if (!IsDown(await StatusRoot(client), "primary"))
                await Fail(client, "primary");
            Console.WriteLine("  Состояние после отказа:");
            await PrintStatus(client);
            Console.WriteLine("  Запрос клиента после отказа:");
            await ShowOperation("Client 1 → Read", await ReadStock(client, 1));
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Сервер недоступен: {ex.Message}");
        }
    }

        static async Task ReplicaWorkDemo()
    {
        Console.WriteLine("\nРабота через Replica после отказа Primary");
        using var client1 = NewClient();
        using var client2 = NewClient();
        try
        {
            if (IsDown(await StatusRoot(client1), "primary"))
                await Recover(client1, "primary");
            await TryReset(client1, 5);
            await Fail(client1, "primary");

            Console.WriteLine("  Параллельные запросы Client 1 (Read) и Client 2 (Update):");
            await Task.WhenAll(Read(), Update());
            await PrintStatus(client1);

            async Task Read() =>
                await ShowOperation("Client 1 → Read", await ReadStock(client1, 1));

            async Task Update() =>
                await ShowOperation("Client 2 → Update", await Book(client2, 1, 2));
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Сервер недоступен: {ex.Message}");
        }
    }

        static async Task RecoveryDemo()
    {
        Console.WriteLine("\nВосстановление Primary и синхронизация");
        using var client = NewClient();
        try
        {
            if (!IsDown(await StatusRoot(client), "primary"))
            {
                Console.WriteLine("  Primary доступен: моделируем отказ и изменение через Replica");
                await Fail(client, "primary");
                await ShowOperation("Client 1 → Update", await Book(client, 1, 1));
            }

            Console.WriteLine("  Состояние до восстановления:");
            await PrintStatus(client);
            await Recover(client, "primary");
            Console.WriteLine("  Состояние после синхронизации:");
            await PrintStatus(client);
            Console.WriteLine("  Контрольная операция после восстановления:");
            await ShowOperation("Client 1 → Update", await Book(client, 1, 1));
            await PrintStatus(client);
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Сервер недоступен: {ex.Message}");
        }
    }

        static async Task FullCycleDemo()
    {
        Console.WriteLine("\nПолный цикл отказоустойчивости");
        using var client = NewClient();
        try
        {
            if (IsDown(await StatusRoot(client), "primary"))
                await Recover(client, "primary");

            Console.WriteLine("1. Штатное состояние системы:");
            await PrintStatus(client);

            await TryReset(client, 10);
            Console.WriteLine("2. Изменение данных и репликация:");
            await ShowOperation("Client 1 → Update", await Book(client, 2, 1));
            await PrintStatus(client);

            Console.WriteLine("3. Отказ Primary:");
            await Fail(client, "primary");
            await PrintStatus(client);

            Console.WriteLine("4. Запросы через Replica (Failover):");
            await ShowOperation("Client 1 → Read", await ReadStock(client, 1));
            await ShowOperation("Client 2 → Update", await Book(client, 1, 2));
            await PrintStatus(client);

            Console.WriteLine("5. Восстановление Primary и синхронизация:");
            await Recover(client, "primary");
            await PrintStatus(client);

            Console.WriteLine("6. Контрольная операция после восстановления:");
            await ShowOperation("Client 1 → Update", await Book(client, 1, 1));
            await PrintStatus(client);
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Сервер недоступен: {ex.Message}");
        }
    }

        static async Task ErrorHandlingDemo()
    {
        Console.WriteLine("\nОбработка ошибок");
        using var unavailable = new HttpClient { BaseAddress = new Uri("http://localhost:5999") };
        try
        {
            await unavailable.GetAsync("/");
            Console.WriteLine("  Сервер на порту 5999 доступен");
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Сервер недоступен: {ex.Message}");
        }

        using var client = NewClient();
        try
        {
            Console.WriteLine("  Некорректный запрос (количество 0):");
            await ShowOperation("Client 1 → Update", await Book(client, 0, 1));

            Console.WriteLine("  Оба экземпляра данных недоступны:");
            await Fail(client, "primary");
            await Fail(client, "replica");
            await ShowOperation("Client 1 → Update", await Book(client, 1, 1));

            Console.WriteLine("  Восстановление обоих экземпляров:");
            await Recover(client, "primary");
            await Recover(client, "replica");
            await PrintStatus(client);
        }
        catch (HttpRequestException ex)
        {
            Console.WriteLine($"  Сервер недоступен: {ex.Message}");
        }
    }
}
