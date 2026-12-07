using FlowerDelivery.Server;
using FlowerDelivery.Server.Middleware;
using FlowerDelivery.Shared;
using FlowerDelivery.Consensus;
using Npgsql;

var builder = WebApplication.CreateBuilder(args);
//int brokenBuild = "ошибка";
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<ApiExceptionHandler>();

var connectionString = builder.Configuration.GetConnectionString("Postgres")
    ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");
var replicaConnectionString = new NpgsqlConnectionStringBuilder(connectionString)
{
    Database = "flower_delivery_replica"
}.ConnectionString;

var replication = new ReplicationService(connectionString, replicaConnectionString);
builder.Services.AddSingleton(replication);

var service = new FlowerShopService(connectionString, replication);
builder.Services.AddSingleton(service);
builder.Services.AddSingleton<PubSubEventPipeline>();
builder.Services.AddSingleton<Cluster>(new Cluster(5));

var app = builder.Build();
app.UseExceptionHandler();
app.UseStatusCodePages();

await replication.InitializeAsync();
app.Logger.LogInformation("APP_MODE={Mode}", builder.Configuration["APP_MODE"] ?? "default");

app.MapGet("/", () => Results.Ok("Flower delivery server is running (Lab 10)"))
    .WithSummary("Проверка доступности сервера");

app.MapGet("/api/time", () => Results.Ok(new TimeResponse(DateTime.UtcNow)))
    .WithSummary("Получить время сервера");

app.MapGet("/api/orders", async (FlowerShopService shop, CancellationToken ct) =>
        Results.Ok(await shop.GetOrdersAsync(ct)))
    .WithSummary("Прочитать заказы из PostgreSQL");

app.MapGet("/api/db/status", async (FlowerShopService shop, CancellationToken ct) =>
        Results.Ok(await shop.GetDatabaseStatusAsync(ct)))
    .WithSummary("Проверить строки заказов и остаток в PostgreSQL");

app.MapPost("/api/reset", async (
    int? count,
    FlowerShopService shop,
    ReplicationService repl,
    CancellationToken ct) =>
{
    var quantity = count ?? 1;
    if (quantity < 0)
        return Results.BadRequest(new { Error = "Количество букетов не может быть отрицательным." });

    shop.ResetBouquets(quantity);
    await repl.ResetAsync(quantity, ct);
    return Results.Ok(new { Message = "Остаток обновлён в обеих копиях.", Quantity = quantity });
}).WithSummary("Установить остаток букетов в Primary и Replica");

app.MapPost("/api/flowers", async (
    FlowerRequest request,
    FlowerShopService shop,
    PubSubEventPipeline pubSub,
    HttpContext context,
    ILogger<Program> logger) =>
{
    var clientId = request.ClientId;
    Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Client {clientId} → START {request.Operation}");
    try
    {
        var result = await shop.HandleAsync(request, context.RequestAborted);

        result = pubSub.Publish(result, clientId);

        return result.StatusCode switch
        {
            200 => Results.Ok(result),
            400 => Results.BadRequest(result),
            404 => Results.NotFound(result),
            503 => Results.Json(result, statusCode: 503),
            _ => Results.StatusCode(result.StatusCode)
        };
    }
    catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Client {clientId} → CANCELED");
        return Results.StatusCode(499);
    }
    catch (Exception ex)
    {
        logger.LogError(ex, "Ошибка обработки запроса клиента {ClientId}", clientId);
        throw;
    }
    finally
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Client {clientId} → END");
    }
}).WithSummary("Выполнить операцию цветочного магазина");

app.MapGet("/api/pubsub/status", (PubSubEventPipeline pubSub) => Results.Ok(pubSub.GetStatus()))
    .WithSummary("Получить состояние Broker, очередей и Subscriber");

app.MapGet("/api/pubsub/journal", (PubSubEventPipeline pubSub) => Results.Ok(pubSub.GetJournal()))
    .WithSummary("Получить журналы публикации и доставки Pub/Sub");

app.MapPost("/api/pubsub/subscribers/{name}/availability", (
    string name,
    bool available,
    PubSubEventPipeline pubSub) =>
{
    if (!pubSub.SetSubscriberAvailability(name, available))
        return Results.NotFound(new { Error = $"Subscriber '{name}' не зарегистрирован." });
    return Results.Ok(new { Subscriber = name, Available = available });
}).WithSummary("Смоделировать отказ или восстановление Subscriber");

app.MapPost("/api/pubsub/brokers/{name}/availability", (
    string name,
    bool available,
    PubSubEventPipeline pubSub) =>
{
    if (!pubSub.SetBrokerAvailability(name, available))
        return Results.NotFound(new { Error = $"Broker '{name}' не зарегистрирован." });
    return Results.Ok(new { Broker = name, Available = available });
}).WithSummary("Смоделировать отказ или восстановление Broker");

app.MapPost("/api/pubsub/retry", (PubSubEventPipeline pubSub) =>
{
    pubSub.RetryPending();
    return Results.Ok(new { Message = "Запрошена повторная доставка доступным Subscriber." });
}).WithSummary("Повторить доставку событий из очередей Broker");

app.MapPost("/api/db/experiment", async (
        TransactionDemoRequest request,
        FlowerShopService shop,
        CancellationToken ct) =>
        Results.Ok(await shop.RunTransactionExperimentAsync(request, ct)))
    .WithSummary("Сравнить выполнение операции с транзакцией и без неё");

app.MapGet("/api/replication/status", async (ReplicationService repl, CancellationToken ct) =>
        Results.Ok(await repl.StatusAsync(ct)))
    .WithSummary("Состояние Primary и Replica");

app.MapGet("/api/replication/journal", (ReplicationService repl) => Results.Ok(repl.Journal))
    .WithSummary("Журнал репликации и переключения");

app.MapPost("/api/replication/fail", (string? instance, ReplicationService repl) =>
{
    if (instance is not ("primary" or "replica"))
        return Results.BadRequest(new { Error = "Укажите instance=primary или instance=replica." });
    return Results.Ok(repl.Fail(instance));
}).WithSummary("Смоделировать отказ Primary или Replica");

app.MapPost("/api/replication/recover", async (string? instance, ReplicationService repl, CancellationToken ct) =>
{
    if (instance is not ("primary" or "replica"))
        return Results.BadRequest(new { Error = "Укажите instance=primary или instance=replica." });
    try
    {
        return Results.Ok(await repl.RecoverAsync(instance, ct));
    }
    catch (NpgsqlException ex)
    {
        return Results.Json(new { Error = $"Синхронизация не выполнена: {ex.Message}" }, statusCode: 503);
    }
}).WithSummary("Восстановить экземпляр и синхронизировать данные");

app.MapPost("/api/replication/update-primary", async (
    int? quantity,
    int? clientId,
    ReplicationService repl,
    CancellationToken ct) =>
{
    var q = quantity ?? 1;
    var client = clientId ?? 1;
    if (q <= 0)
        return Results.BadRequest(new { Error = "Количество должно быть больше нуля." });
    try
    {
        var result = await repl.UpdatePrimaryAsync(q, client, ct);
        return result.StatusCode switch
        {
            200 => Results.Ok(result),
            400 => Results.BadRequest(result),
            503 => Results.Json(result, statusCode: 503),
            _ => Results.StatusCode(result.StatusCode)
        };
    }
    catch (ArgumentException ex)
    {
        return Results.BadRequest(new { Error = ex.Message });
    }
}).WithSummary("Изменить остаток только в Primary (без репликации)");

app.MapPost("/api/replication/replicate", async (ReplicationService repl, CancellationToken ct) =>
{
    try
    {
        var result = await repl.ReplicateAsync(ct);
        return result.StatusCode switch
        {
            200 => Results.Ok(result),
            503 => Results.Json(result, statusCode: 503),
            _ => Results.StatusCode(result.StatusCode)
        };
    }
    catch (Exception ex)
    {
        return Results.Json(new { Error = ex.Message }, statusCode: 503);
    }
}).WithSummary("Передать изменения из Primary в Replica");

app.MapPost("/api/consensus/order", async (
    ConsensusOrderRequest request,
    Cluster cluster,
    IConfiguration config,
    CancellationToken ct) =>
{
    var accepted = cluster.ProposeOrder(request.OrderId, request.CustomerName);

    if (!accepted)
    {
        return Results.BadRequest(new
        {
            Success = false,
            Message = "Консенсус не достигнут. Заказ не добавлен в базу данных."
        });
    }

    var connectionString = config.GetConnectionString("Postgres")
        ?? throw new InvalidOperationException("ConnectionStrings:Postgres is not configured.");

    await using var connection = new NpgsqlConnection(connectionString);
    await connection.OpenAsync(ct);

    await using (var cmd = new NpgsqlCommand(
        "INSERT INTO customers(id, full_name, phone) VALUES (@id, @name, @phone) ON CONFLICT (id) DO NOTHING", connection))
    {
        cmd.Parameters.AddWithValue("id", request.OrderId);
        cmd.Parameters.AddWithValue("name", request.CustomerName);
        cmd.Parameters.AddWithValue("phone", "000");
        await cmd.ExecuteNonQueryAsync(ct);
    }

    await using (var cmd = new NpgsqlCommand(
        "INSERT INTO bouquets(id, name, flowers, price, ribbon_color) VALUES (@id, @name, @flowers, @price, @color) ON CONFLICT (id) DO NOTHING", connection))
    {
        cmd.Parameters.AddWithValue("id", 1);
        cmd.Parameters.AddWithValue("name", "Consensus Bouquet");
        cmd.Parameters.AddWithValue("flowers", "Roses");
        cmd.Parameters.AddWithValue("price", 100m);
        cmd.Parameters.AddWithValue("color", "White");
        await cmd.ExecuteNonQueryAsync(ct);
    }

    await using (var cmd = new NpgsqlCommand(
        "INSERT INTO orders(id, customer_id, bouquet_id, status, created_at) VALUES (@id, @cid, @bid, @status, NOW()) ON CONFLICT (id) DO NOTHING", connection))
    {
        cmd.Parameters.AddWithValue("id", request.OrderId);
        cmd.Parameters.AddWithValue("cid", request.OrderId);
        cmd.Parameters.AddWithValue("bid", 1);
        cmd.Parameters.AddWithValue("status", "Created");
        await cmd.ExecuteNonQueryAsync(ct);
    }

    return Results.Ok(new
    {
        Success = true,
        Message = "Консенсус достигнут. Заказ добавлен в базу данных.",
        OrderId = request.OrderId,
        Customer = request.CustomerName
    });
});

app.MapPost("/api/consensus/fail", (int? id, Cluster cluster) =>
{
    if (!id.HasValue)
        return Results.BadRequest(new { Error = "Укажите id узла." });

    cluster.FailNode(id.Value);
    return Results.Ok(new { NodeId = id.Value, State = "FAILED" });
});

app.MapGet("/api/consensus/status", (Cluster cluster) =>
{
    return Results.Ok(cluster.Nodes.Select(n => new
    {
        n.Id,
        Status = n.Status.ToString(),
        Role = n.Role.ToString(),
        OrderAccepted = n.OrderAccepted,
        LastDecision = n.LastDecision
    }));
});

app.MapPost("/api/consensus/reset", (Cluster cluster) =>
{
    foreach (var node in cluster.Nodes)
    {
        node.Status = NodeStatus.Available;
        node.Role = NodeRole.Follower;
        node.OrderAccepted = false;
        node.LastDecision = null;
        node.ConfigurationVersion = null;
    }
    Journal.Clear();
    return Results.Ok(new { Message = "Все узлы восстановлены и сброшены." });
});

app.Run();
