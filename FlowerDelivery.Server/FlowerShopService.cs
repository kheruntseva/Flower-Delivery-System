using System.Diagnostics;
using System.Text.Json;
using FlowerDelivery.Shared;
using Npgsql;

namespace FlowerDelivery.Server;

public sealed class FlowerShopService(string connectionString = "Host=localhost;Port=5432;Username=postgres;Database=flower_delivery",
    ReplicationService? replication = null)
{
    private readonly object _bouquetLock = new();
    private readonly ReplicationService? _replication = replication;
    private int _availableBouquets = 1;
    public int AvailableBouquets => _availableBouquets;

    public void ResetBouquets(int count = 1)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Количество букетов не может быть отрицательным.");
        lock (_bouquetLock)
            _availableBouquets = count;
    }

    public FlowerResponse Handle(FlowerRequest request)
    {
        try
        {
            return request.Operation switch
            {
                FlowerOperations.BookBouquet => BookBouquetInMemory(Read<BookBouquetRequest>(request.Data), request.ClientId),
                FlowerOperations.GetStatus => new(200, true, "Status retrieved.", new { AvailableBouquets = _availableBouquets }),
                _ => new(400, false, "Use the database-backed HTTP endpoint for this operation.")
            };
        }
        catch (ArgumentException ex)
        {
            return new(400, false, ex.Message);
        }
        catch (JsonException)
        {
            return new(400, false, "Invalid JSON request data.");
        }
    }

    public async Task<FlowerResponse> HandleAsync(FlowerRequest request, CancellationToken cancellationToken)
    {
        try
        {
            if (_replication is { PrimaryAvailable: false } &&
                request.Operation is not (FlowerOperations.GetStatus or FlowerOperations.BookBouquet or FlowerOperations.GetTime))
                return new(503, false, "Primary недоступен: операция возможна только через основной экземпляр.");

            return request.Operation switch
            {
                FlowerOperations.CreateOrder => await CreateOrderAsync(Read<CreateOrderRequest>(request.Data), cancellationToken),
                FlowerOperations.CustomizeBouquet => await CustomizeBouquetAsync(Read<CustomizeBouquetRequest>(request.Data), cancellationToken),
                FlowerOperations.AssignFlorist => await AssignFloristAsync(Read<AssignFloristRequest>(request.Data), cancellationToken),
                FlowerOperations.ArrangeDelivery => await ArrangeDeliveryAsync(Read<ArrangeDeliveryRequest>(request.Data), cancellationToken),
                FlowerOperations.BookBouquet => _replication is not null
                    ? await _replication.BookAsync(
                        Read<BookBouquetRequest>(request.Data).Quantity, request.ClientId, cancellationToken)
                    : BookBouquetInDatabase(Read<BookBouquetRequest>(request.Data), request.ClientId),
                FlowerOperations.GetTime => new(200, true, "Server time retrieved.", new TimeResponse(DateTime.UtcNow)),
                FlowerOperations.GetStatus => _replication is not null
                    ? await _replication.ReadAsync(request.ClientId, cancellationToken)
                    : new(200, true, "Status is available at /api/db/status."),
                _ => new(400, false, $"Unknown operation: {request.Operation}")
            };
        }
        catch (ArgumentException ex)
        {
            return new(400, false, ex.Message);
        }
        catch (KeyNotFoundException ex)
        {
            return new(404, false, ex.Message);
        }
        catch (JsonException)
        {
            return new(400, false, "Invalid JSON request data.");
        }
    }

    public async Task InitializeDatabaseAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(DbSchema.Sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    public void ResetBouquetsInDatabase(int count, CancellationToken cancellationToken)
    {
        if (count < 0)
            throw new ArgumentOutOfRangeException(nameof(count), "Количество букетов не может быть отрицательным.");

        lock (_bouquetLock)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using var connection = new NpgsqlConnection(connectionString);
            connection.Open();
            using var command = new NpgsqlCommand(
                "UPDATE stock SET quantity = @count WHERE name = 'bouquet';", connection);
            command.Parameters.AddWithValue("count", count);
            command.ExecuteNonQuery();
            _availableBouquets = count;
        }
    }

    public async Task<IReadOnlyList<object>> GetDatabaseStatusAsync(CancellationToken cancellationToken)
    {
        const string sql = """
            SELECT 'stock' AS table_name, name AS item, quantity::TEXT AS details
                FROM stock
            UNION ALL
            SELECT 'customers', id::TEXT, full_name || ', ' || phone
                FROM customers
            UNION ALL
            SELECT 'bouquets', id::TEXT, name || ', ' || flowers || ', ' || price::TEXT
                FROM bouquets
            UNION ALL
            SELECT 'orders', id::TEXT, status || ', ' || created_at::TEXT
                FROM orders
            UNION ALL
            SELECT 'florists', id::TEXT, full_name || ', available=' || is_available::TEXT
                FROM florists
            UNION ALL
            SELECT 'deliveries', id::TEXT, address || ', ' || delivery_date::TEXT
                FROM deliveries
            ORDER BY table_name, item;
            """;

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<object>();
        while (await reader.ReadAsync(cancellationToken))
            rows.Add(new { Table = reader.GetString(0), Item = reader.GetString(1), Details = reader.GetString(2) });
        return rows;
    }

    public async Task<IReadOnlyList<Order>> GetOrdersAsync(CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(OrderQuery, connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var orders = new List<Order>();
        while (await reader.ReadAsync(cancellationToken))
            orders.Add(ReadOrder(reader));
        return orders;
    }

    public async Task<object> RunTransactionExperimentAsync(
        TransactionDemoRequest request,
        CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        NpgsqlTransaction? transaction = request.UseTransaction
            ? await connection.BeginTransactionAsync(cancellationToken)
            : null;

        try
        {
            var customerId = await ExecuteReturningIdAsync(
                connection, transaction,
                "INSERT INTO customers(full_name, phone) VALUES ('Demo Customer', '000') RETURNING id;",
                cancellationToken);
            var bouquetId = await ExecuteReturningIdAsync(
                connection, transaction,
                "INSERT INTO bouquets(name, flowers, price) VALUES ('Demo Bouquet', 'Rose', 1500) RETURNING id;",
                cancellationToken);
            await ExecuteReturningIdAsync(
                connection, transaction,
                "INSERT INTO orders(customer_id, bouquet_id, status) VALUES (@customer, @bouquet, 'Created') RETURNING id;",
                cancellationToken,
                ("customer", customerId), ("bouquet", bouquetId));

            if (request.SimulateError)
                throw new InvalidOperationException("Искусственная ошибка перед изменением остатка.");

            await using (var update = new NpgsqlCommand(
                "UPDATE stock SET quantity = quantity - 1 WHERE name = 'bouquet' AND quantity > 0;",
                connection, transaction))
            {
                var affected = await update.ExecuteNonQueryAsync(cancellationToken);
                if (affected == 0)
                    throw new InvalidOperationException("Нет букетов для резервирования.");
            }

            if (transaction is not null)
                await transaction.CommitAsync(cancellationToken);

            return new
            {
                Transaction = request.UseTransaction,
                Result = request.UseTransaction ? "COMMIT" : "Без транзакции: обе операции выполнены",
                Database = await GetDatabaseStatusAsync(cancellationToken)
            };
        }
        catch (InvalidOperationException ex) when (request.SimulateError || ex.Message.StartsWith("Нет букетов"))
        {
            if (transaction is not null)
                await transaction.RollbackAsync(CancellationToken.None);

            return new
            {
                Transaction = request.UseTransaction,
                Result = request.UseTransaction ? "ROLLBACK" : "Частичное изменение без транзакции",
                Error = ex.Message,
                Database = await GetDatabaseStatusAsync(cancellationToken)
            };
        }
        catch
        {
            if (transaction is not null)
                await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
        finally
        {
            if (transaction is not null)
                await transaction.DisposeAsync();
        }
    }

    private async Task<FlowerResponse> CreateOrderAsync(CreateOrderRequest request, CancellationToken ct)
    {
        ValidateOrder(request);
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        try
        {
            var customerId = await ExecuteReturningIdAsync(connection, transaction,
                "INSERT INTO customers(full_name, phone) VALUES (@name, @phone) RETURNING id;", ct,
                ("name", request.CustomerName.Trim()), ("phone", request.Phone.Trim()));
            var bouquetId = await ExecuteReturningIdAsync(connection, transaction,
                "INSERT INTO bouquets(name, flowers, price) VALUES (@name, @flowers, @price) RETURNING id;", ct,
                ("name", request.BouquetName.Trim()), ("flowers", request.Flowers.Trim()), ("price", request.Price));
            var orderId = await ExecuteReturningIdAsync(connection, transaction,
                "INSERT INTO orders(customer_id, bouquet_id, status) VALUES (@customer, @bouquet, 'Created') RETURNING id;",
                ct, ("customer", customerId), ("bouquet", bouquetId));
            await transaction.CommitAsync(ct);
            return new(200, true, "Заказ создан в PostgreSQL.", await GetOrderAsync(orderId, ct), FlowerEvents.OrderCreated);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<FlowerResponse> CustomizeBouquetAsync(CustomizeBouquetRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Flowers))
            throw new ArgumentException("Список цветов обязателен.");
        await GetOrderAsync(request.OrderId, ct);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        try
        {
            await using var command = new NpgsqlCommand("""
                UPDATE bouquets SET flowers = @flowers, ribbon_color = @ribbon, card_text = @card
                FROM orders WHERE orders.id = @id AND bouquets.id = orders.bouquet_id;
                UPDATE orders SET status = 'Bouquet prepared' WHERE id = @id;
                """, connection, transaction);
            command.Parameters.AddWithValue("id", request.OrderId);
            command.Parameters.AddWithValue("flowers", request.Flowers.Trim());
            command.Parameters.AddWithValue("ribbon", string.IsNullOrWhiteSpace(request.RibbonColor) ? "White" : request.RibbonColor.Trim());
            command.Parameters.AddWithValue("card", (object?)request.CardText?.Trim() ?? DBNull.Value);
            await command.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
            return new(200, true, "Букет изменён.", await GetOrderAsync(request.OrderId, ct), FlowerEvents.BouquetPrepared);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private async Task<FlowerResponse> AssignFloristAsync(AssignFloristRequest request, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using (var check = new NpgsqlCommand("""
            SELECT f.is_available FROM orders o CROSS JOIN florists f
            WHERE o.id = @order AND f.id = @florist;
            """, connection))
        {
            check.Parameters.AddWithValue("order", request.OrderId);
            check.Parameters.AddWithValue("florist", request.FloristId);
            var available = await check.ExecuteScalarAsync(ct);
            if (available is not bool)
                throw new KeyNotFoundException("Заказ или флорист не найден.");
            if (!(bool)available)
                throw new ArgumentException("Флорист недоступен.");
        }

        await using var command = new NpgsqlCommand(
            "UPDATE orders SET florist_id = @florist, status = 'Florist assigned' WHERE id = @order;",
            connection);
        command.Parameters.AddWithValue("florist", request.FloristId);
        command.Parameters.AddWithValue("order", request.OrderId);
        if (await command.ExecuteNonQueryAsync(ct) == 0)
            throw new KeyNotFoundException("Заказ или доступный флорист не найден.");
        return new(200, true, "Флорист назначен.", await GetOrderAsync(request.OrderId, ct), FlowerEvents.FloristAssigned);
    }

    private async Task<FlowerResponse> ArrangeDeliveryAsync(ArrangeDeliveryRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Address))
            throw new ArgumentException("Адрес доставки обязателен.");
        if (request.DeliveryDate.Date < DateTime.Today)
            throw new ArgumentException("Дата доставки не может быть в прошлом.");
        await GetOrderAsync(request.OrderId, ct);

        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        try
        {
            await using var command = new NpgsqlCommand("""
                INSERT INTO deliveries(order_id, address, delivery_date) VALUES (@id, @address, @date)
                ON CONFLICT (order_id) DO UPDATE SET address = EXCLUDED.address, delivery_date = EXCLUDED.delivery_date;
                UPDATE orders SET status = 'Delivery arranged' WHERE id = @id;
                """, connection, transaction);
            command.Parameters.AddWithValue("id", request.OrderId);
            command.Parameters.AddWithValue("address", request.Address.Trim());
            command.Parameters.AddWithValue("date", request.DeliveryDate.Date);
            await command.ExecuteNonQueryAsync(ct);
            await transaction.CommitAsync(ct);
            return new(200, true, "Доставка оформлена.", await GetOrderAsync(request.OrderId, ct), FlowerEvents.DeliveryArranged);
        }
        catch
        {
            await transaction.RollbackAsync(CancellationToken.None);
            throw;
        }
    }

    private FlowerResponse BookBouquetInMemory(BookBouquetRequest request, int clientId)
    {
        if (request.Quantity <= 0)
            throw new ArgumentException("Количество должно быть больше нуля.");

        Log(clientId, "START Reserve");
        lock (_bouquetLock)
        {
            Log(clientId, "LOCK");
            try
            {
                if (_availableBouquets >= request.Quantity)
                {
                    _availableBouquets -= request.Quantity;
                    Log(clientId, $"SUCCESS, Available = {_availableBouquets}");
                    return new(200, true, $"Bouquet booked successfully. Available: {_availableBouquets}",
                        new { BookedQuantity = request.Quantity, RemainingBouquets = _availableBouquets });
                }

                Log(clientId, "FAIL, not enough bouquets");
                return new(400, false, "Not enough bouquets available.");
            }
            finally
            {
                Log(clientId, "UNLOCK");
            }
        }
    }

    private FlowerResponse BookBouquetInDatabase(BookBouquetRequest request, int clientId)
    {
        if (request.Quantity <= 0)
            throw new ArgumentException("Количество должно быть больше нуля.");

        Log(clientId, "START Reserve");
        lock (_bouquetLock)
        {
            Log(clientId, "LOCK");
            try
            {
                using var connection = new NpgsqlConnection(connectionString);
                connection.Open();
                using var command = new NpgsqlCommand(
                    "UPDATE stock SET quantity = quantity - @quantity WHERE name = 'bouquet' AND quantity >= @quantity RETURNING quantity;",
                    connection);
                command.Parameters.AddWithValue("quantity", request.Quantity);
                var remaining = command.ExecuteScalar();
                if (remaining is int count)
                {
                    _availableBouquets = count;
                    Log(clientId, $"SUCCESS, Available = {count}");
                    return new(200, true, $"Bouquet booked successfully. Available: {count}",
                        new { BookedQuantity = request.Quantity, RemainingBouquets = count });
                }

                Log(clientId, "FAIL, not enough bouquets");
                return new(400, false, "Not enough bouquets available.");
            }
            finally
            {
                Log(clientId, "UNLOCK");
            }
        }
    }

    private async Task<Order> GetOrderAsync(int id, CancellationToken ct)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(ct);
        await using var command = new NpgsqlCommand($"{OrderQuery} WHERE o.id = @id;", connection);
        command.Parameters.AddWithValue("id", id);
        await using var reader = await command.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
            throw new KeyNotFoundException($"Заказ {id} не найден.");
        return ReadOrder(reader);
    }

    private static async Task<int> ExecuteReturningIdAsync(
        NpgsqlConnection connection,
        NpgsqlTransaction? transaction,
        string sql,
        CancellationToken ct,
        params (string Name, object Value)[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var (name, value) in parameters)
            command.Parameters.AddWithValue(name, value);
        return (int)(await command.ExecuteScalarAsync(ct)
            ?? throw new InvalidOperationException("Запрос не вернул идентификатор."));
    }

    private static Order ReadOrder(NpgsqlDataReader reader)
    {
        var customer = new Customer(reader.GetInt32(1), reader.GetString(2), reader.GetString(3));
        var bouquet = new Bouquet(reader.GetInt32(4), reader.GetString(5), reader.GetString(6),
            reader.GetDecimal(7), reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9));
        Florist? florist = reader.IsDBNull(10) ? null : new Florist(reader.GetInt32(10), reader.GetString(11), true);
        Delivery? delivery = reader.IsDBNull(12) ? null :
            new Delivery(reader.GetInt32(12), reader.GetInt32(0), reader.GetString(13), reader.GetDateTime(14));
        return new Order(reader.GetInt32(0), customer, bouquet, reader.GetString(15), florist, delivery);
    }

    private static void ValidateOrder(CreateOrderRequest request)
    {
        if (string.IsNullOrWhiteSpace(request.CustomerName) || string.IsNullOrWhiteSpace(request.Phone) ||
            string.IsNullOrWhiteSpace(request.BouquetName) || string.IsNullOrWhiteSpace(request.Flowers) ||
            request.Price <= 0)
            throw new ArgumentException("Заполните имя, телефон, букет, цветы и укажите положительную цену.");
    }

    private static void Log(int clientId, string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] Client {clientId} → {message}";
        Debug.WriteLine(line);
        Console.WriteLine(line);
    }

    private static T Read<T>(JsonElement data) =>
        (data.ValueKind == JsonValueKind.Undefined
            ? default
            : data.Deserialize<T>(new JsonSerializerOptions { PropertyNameCaseInsensitive = true }))
        ?? throw new ArgumentException("Request data is empty.");

    private const string OrderQuery = """
        SELECT o.id, c.id, c.full_name, c.phone, b.id, b.name, b.flowers, b.price,
               b.ribbon_color, b.card_text, f.id, f.full_name,
               d.id, d.address, d.delivery_date, o.status
        FROM orders o
        JOIN customers c ON c.id = o.customer_id
        JOIN bouquets b ON b.id = o.bouquet_id
        LEFT JOIN florists f ON f.id = o.florist_id
        LEFT JOIN deliveries d ON d.order_id = o.id
        """;
}
