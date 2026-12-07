using FlowerDelivery.Shared;
using Npgsql;

namespace FlowerDelivery.Server;

public sealed record InstanceStatus(string State, int? Stock, string? Error = null);

public sealed record ReplicationStatus(InstanceStatus Primary, InstanceStatus Replica, bool InSync);

public sealed record RecoveryReport(
    string Instance,
    int PrimaryStock,
    int ReplicaStock,
    bool Diverged,
    string SyncSource,
    string Message);

public sealed class ReplicationService(string primaryConnectionString, string replicaConnectionString)
{
    private const string Available = "AVAILABLE";
    private const string Unavailable = "UNAVAILABLE";

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly List<string> _journal = [];
    private bool _primaryDown;
    private bool _replicaDown;
    private string _lastWrite = "Primary";

    public bool PrimaryAvailable => !_primaryDown;

    public IReadOnlyList<string> Journal
    {
        get
        {
            lock (_journal)
                return _journal.ToArray();
        }
    }

    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        var lockConnectionString = new NpgsqlConnectionStringBuilder(primaryConnectionString) { Pooling = false };
        await using var connection = new NpgsqlConnection(lockConnectionString.ConnectionString);
        await connection.OpenAsync(cancellationToken);
        await using var initializationLock = new NpgsqlCommand("SELECT pg_advisory_lock(901);", connection);
        await initializationLock.ExecuteNonQueryAsync(cancellationToken);

        await CreateReplicaDatabaseAsync(cancellationToken);
        await ExecuteAsync(primaryConnectionString, DbSchema.Sql, cancellationToken);
        await ExecuteAsync(replicaConnectionString, DbSchema.Sql, cancellationToken);
        await CopyStockAsync(primaryConnectionString, replicaConnectionString, cancellationToken);
        var stock = await StockAsync(primaryConnectionString, cancellationToken);
        Log($"Начальное состояние: Primary {Available} ({stock}), Replica {Available} ({stock})");
    }

    public async Task<ReplicationStatus> StatusAsync(CancellationToken cancellationToken = default)
    {
        var primary = await ProbeAsync("Primary", _primaryDown, primaryConnectionString, cancellationToken);
        var replica = await ProbeAsync("Replica", _replicaDown, replicaConnectionString, cancellationToken);
        var inSync = primary.Stock is not null && replica.Stock is not null &&
                     await StockEqualsAsync(primaryConnectionString, replicaConnectionString, cancellationToken);
        return new ReplicationStatus(primary, replica, inSync);
    }

    public object Fail(string instance)
    {
        SetState(instance, down: true);
        Log($"{Cap(instance)} → {Unavailable}");
        return new { Instance = instance, State = Unavailable };
    }

    public async Task<RecoveryReport> RecoverAsync(string instance, CancellationToken cancellationToken = default)
    {
        SetState(instance, down: false);
        Log($"{Cap(instance)} → {Available}");

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            var primary = await StockAsync(primaryConnectionString, cancellationToken);
            var replica = await StockAsync(replicaConnectionString, cancellationToken);
            if (await StockEqualsAsync(primaryConnectionString, replicaConnectionString, cancellationToken))
            {
                Log($"Synchronization → данные совпадают ({primary})");
                return new(instance, primary, replica, false, "-", "Расхождений нет, синхронизация не требуется.");
            }

            Log($"Synchronization → START: Primary = {primary}, Replica = {replica}");
            var toPrimary = _lastWrite != "Primary";
            if (toPrimary)
                await CopyStockAsync(replicaConnectionString, primaryConnectionString, cancellationToken);
            else
                await CopyStockAsync(primaryConnectionString, replicaConnectionString, cancellationToken);
            var value = await StockAsync(primaryConnectionString, cancellationToken);
            Log($"Synchronization → SUCCESS из {_lastWrite}: Primary = {value}, Replica = {value}");
            return new(instance, value, value, true, _lastWrite, $"Синхронизация выполнена из {_lastWrite}.");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<FlowerResponse> ReadAsync(int clientId, CancellationToken cancellationToken = default)
    {
        Log($"Client {clientId} → Read Stock");
        var name = ResolveActive();
        if (name is null)
            return new(503, false, "Оба экземпляра данных недоступны. Failover невозможен.");

        try
        {
            var stock = await StockAsync(ConnectionOf(name), cancellationToken);
            Log($"{name} → READ Available = {stock}");
            return new(200, true, $"Данные прочитаны из {name}. Available = {stock}.",
                new { Instance = name, Available = stock });
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            Log($"{name} → READ FAIL: {ex.Message}");
            return new(503, false, $"Ошибка чтения данных из {name}: {ex.Message}");
        }
    }

    public async Task<FlowerResponse> UpdatePrimaryAsync(int quantity, int clientId, CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new ArgumentException("Количество должно быть больше нуля.");

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            Log($"Client {clientId} → Update Stock ({quantity})");
            if (_primaryDown)
            {
                Log("Primary → UNAVAILABLE");
                return new(503, false, "Primary недоступен.");
            }

            Log("Primary → UPDATE");
            int? remaining;
            try
            {
                remaining = await DecrementAsync(primaryConnectionString, quantity, cancellationToken);
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                Log($"Primary → UPDATE FAIL: {ex.Message}");
                return new(503, false, $"Ошибка изменения данных в Primary: {ex.Message}");
            }

            if (remaining is null)
            {
                Log("Primary → FAIL: недостаточно букетов");
                return new(400, false, "Not enough bouquets available.");
            }

            _lastWrite = "Primary";
            Log($"Primary → SUCCESS Available = {remaining}");
            return new(200, true, $"Остаток изменён в Primary. Available: {remaining}.",
                new
                {
                    BookedQuantity = quantity,
                    RemainingBouquets = remaining,
                    Instance = "Primary",
                    Replication = "PENDING"
                });
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<FlowerResponse> ReplicateAsync(CancellationToken cancellationToken = default)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            if (_primaryDown || _replicaDown)
                return new(503, false, "Оба экземпляра должны быть доступны для репликации.");

            Log("Replication → START");
            try
            {
                await CopyStockAsync(primaryConnectionString, replicaConnectionString, cancellationToken);
                var stock = await StockAsync(primaryConnectionString, cancellationToken);
                Log("Replication → SUCCESS");
                return new(200, true, $"Репликация выполнена. Available: {stock}.",
                    new
                    {
                        Primary = stock,
                        Replica = stock,
                        Replication = "SUCCESS"
                    });
            }
            catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
            {
                Log($"Replication → FAIL: {ex.Message}");
                return new(503, false, $"Ошибка репликации: {ex.Message}");
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<FlowerResponse> BookAsync(int quantity, int clientId, CancellationToken cancellationToken = default)
    {
        if (quantity <= 0)
            throw new ArgumentException("Количество должно быть больше нуля.");

        if (_primaryDown)
        {
            if (_replicaDown)
            {
                Log("Replica → UNAVAILABLE");
                return new(503, false, "Оба экземпляра данных недоступны. Failover невозможен.");
            }

            await _writeLock.WaitAsync(cancellationToken);
            try
            {
                Log($"Client {clientId} → Update Stock ({quantity})");
                Log("Replica → UPDATE");
                int? remaining;
                try
                {
                    remaining = await DecrementAsync(replicaConnectionString, quantity, cancellationToken);
                }
                catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
                {
                    Log($"Replica → UPDATE FAIL: {ex.Message}");
                    return new(503, false, $"Ошибка изменения данных в Replica: {ex.Message}");
                }

                if (remaining is null)
                {
                    Log("Replica → FAIL: недостаточно букетов");
                    return new(400, false, "Not enough bouquets available.");
                }

                _lastWrite = "Replica";
                Log($"Replica → SUCCESS Available = {remaining}");
                Log("Request → SUCCESS через Replica");
                return new(200, true, $"Букет зарезервирован через Replica. Available: {remaining}.",
                    new
                    {
                        BookedQuantity = quantity,
                        RemainingBouquets = remaining,
                        Instance = "Replica",
                        Replication = "SKIPPED (Primary недоступен)"
                    });
            }
            finally
            {
                _writeLock.Release();
            }
        }

        var update = await UpdatePrimaryAsync(quantity, clientId, cancellationToken);
        if (!update.Success)
            return update;

        var primaryStock = await StockAsync(primaryConnectionString, cancellationToken);
        var repl = await ReplicateAsync(cancellationToken);
        var replicationState = repl.Success ? "SUCCESS" : "FAIL";

        return new(200, true, $"Букет зарезервирован в Primary. Available: {primaryStock}.",
            new
            {
                BookedQuantity = quantity,
                RemainingBouquets = primaryStock,
                Instance = "Primary",
                Replication = replicationState
            });
    }

    public async Task ResetAsync(int quantity, CancellationToken cancellationToken = default)
    {
        if (quantity < 0)
            throw new ArgumentOutOfRangeException(nameof(quantity), "Количество букетов не может быть отрицательным.");

        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await SetStockAsync(primaryConnectionString, quantity, cancellationToken);
            await CopyStockAsync(primaryConnectionString, replicaConnectionString, cancellationToken);
            _lastWrite = "Primary";
            Log($"Reset → Primary = {quantity}, Replica = {quantity}");
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task<InstanceStatus> ProbeAsync(string name, bool markedDown, string connectionString, CancellationToken cancellationToken)
    {
        if (markedDown)
            return new InstanceStatus(Unavailable, null);

        try
        {
            return new InstanceStatus(Available, await StockAsync(connectionString, cancellationToken));
        }
        catch (Exception ex) when (ex is NpgsqlException or TimeoutException)
        {
            Log($"{name} → {Unavailable}: {ex.Message}");
            return new InstanceStatus(Unavailable, null, ex.Message);
        }
    }

    private string? ResolveActive()
    {
        Log("Primary → CHECK");
        if (!_primaryDown)
        {
            Log("Primary → AVAILABLE");
            return "Primary";
        }

        Log("Primary → UNAVAILABLE");
        if (_replicaDown)
        {
            Log("Failover → FAIL: доступных экземпляров нет");
            return null;
        }

        Log("Failover → START");
        Log("Replica → CHECK");
        Log("Replica → AVAILABLE");
        return "Replica";
    }

    private void SetState(string instance, bool down)
    {
        if (instance == "primary")
            _primaryDown = down;
        else if (instance == "replica")
            _replicaDown = down;
        else
            throw new ArgumentException("Допустимые экземпляры: primary, replica.", nameof(instance));
    }

    private string ConnectionOf(string name) =>
        name == "Primary" ? primaryConnectionString : replicaConnectionString;

    private static string Cap(string instance) =>
        instance.Length == 0 ? instance : char.ToUpperInvariant(instance[0]) + instance[1..];

    private async Task CreateReplicaDatabaseAsync(CancellationToken cancellationToken)
    {
        var database = new NpgsqlConnectionStringBuilder(replicaConnectionString).Database;
        var admin = new NpgsqlConnectionStringBuilder(primaryConnectionString) { Database = "postgres" };
        await using var connection = new NpgsqlConnection(admin.ConnectionString);
        await connection.OpenAsync(cancellationToken);

        await using var check = new NpgsqlCommand("SELECT 1 FROM pg_database WHERE datname = @db;", connection);
        check.Parameters.AddWithValue("db", database!);
        if (await check.ExecuteScalarAsync(cancellationToken) is not null)
            return;

        try
        {
            await using var create = new NpgsqlCommand($"CREATE DATABASE \"{database}\";", connection);
            await create.ExecuteNonQueryAsync(cancellationToken);
        }
        catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.DuplicateDatabase)
        {
        }
    }

    private static async Task<int> StockAsync(string connectionString, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "SELECT quantity FROM stock WHERE name = 'bouquet';", connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync(cancellationToken));
    }

    private static async Task SetStockAsync(string connectionString, int quantity, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE stock SET quantity = @quantity WHERE name = 'bouquet';", connection);
        command.Parameters.AddWithValue("quantity", quantity);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task<int?> DecrementAsync(string connectionString, int quantity, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(
            "UPDATE stock SET quantity = quantity - @quantity WHERE name = 'bouquet' AND quantity >= @quantity RETURNING quantity;",
            connection);
        command.Parameters.AddWithValue("quantity", quantity);
        return await command.ExecuteScalarAsync(cancellationToken) is int remaining ? remaining : null;
    }

    private static async Task<IReadOnlyList<(int Id, string Name, int Quantity)>> ReadStockRowsAsync(string connectionString, CancellationToken cancellationToken)
    {
        var rows = new List<(int Id, string Name, int Quantity)>();
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand("SELECT id, name, quantity FROM stock;", connection);
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
            rows.Add((reader.GetInt32(0), reader.GetString(1), reader.GetInt32(2)));
        return rows;
    }

    private static async Task CopyStockAsync(string from, string to, CancellationToken cancellationToken)
    {
        var rows = await ReadStockRowsAsync(from, cancellationToken);
        await using var connection = new NpgsqlConnection(to);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        await using (var delete = new NpgsqlCommand("DELETE FROM stock;", connection, transaction))
            await delete.ExecuteNonQueryAsync(cancellationToken);
        foreach (var (id, name, quantity) in rows)
        {
            await using var insert = new NpgsqlCommand(
                "INSERT INTO stock(id, name, quantity) VALUES (@id, @name, @quantity);", connection, transaction);
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("name", name);
            insert.Parameters.AddWithValue("quantity", quantity);
            await insert.ExecuteNonQueryAsync(cancellationToken);
        }
        if (rows.Count > 0)
        {
            await using var seq = new NpgsqlCommand("SELECT setval('stock_id_seq', (SELECT MAX(id) FROM stock));", connection, transaction);
            await seq.ExecuteNonQueryAsync(cancellationToken);
        }
        else
        {
            await using var seq = new NpgsqlCommand("SELECT setval('stock_id_seq', 1, false);", connection, transaction);
            await seq.ExecuteNonQueryAsync(cancellationToken);
        }
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<bool> StockEqualsAsync(string left, string right, CancellationToken cancellationToken)
    {
        var a = await ReadStockRowsAsync(left, cancellationToken);
        var b = await ReadStockRowsAsync(right, cancellationToken);
        if (a.Count != b.Count)
            return false;
        foreach (var (id, name, quantity) in a)
        {
            var found = false;
            foreach (var (otherId, otherName, otherQuantity) in b)
            {
                if (otherName == name)
                {
                    if (otherId != id || otherQuantity != quantity)
                        return false;
                    found = true;
                    break;
                }
            }
            if (!found)
                return false;
        }
        return true;
    }

    private static async Task ExecuteAsync(string connectionString, string sql, CancellationToken cancellationToken)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private void Log(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        lock (_journal)
            _journal.Add(line);
        Console.WriteLine(line);
    }
}
