using System.Text.Json;
using FlowerDelivery.Server;
using FlowerDelivery.Shared;
using Npgsql;
using Xunit;

namespace FlowerDelivery.Tests;

[Collection("Database")]
public class FlowerShopServiceTests
{
    private static readonly string ConnectionString =
        Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
        ?? "Host=localhost;Port=5432;Username=postgres;Database=flower_delivery";

    [Fact]
    public async Task ConcurrentBooking_ReservesSingleBouquetOnce()
    {
        var service = new FlowerShopService();
        service.ResetBouquets(1);
        var data = JsonSerializer.SerializeToElement(new BookBouquetRequest(1));
        var first = new FlowerRequest(FlowerOperations.BookBouquet, data, 1);
        var second = new FlowerRequest(FlowerOperations.BookBouquet, data, 2);

        var responses = await Task.WhenAll(
            Task.Run(() => service.Handle(first)),
            Task.Run(() => service.Handle(second)));

        Assert.Single(responses, response => response.Success);
        Assert.Equal(0, service.AvailableBouquets);
    }

    [Fact]
    public void BookingRejectsNonPositiveQuantity()
    {
        var service = new FlowerShopService();
        var request = new FlowerRequest(
            FlowerOperations.BookBouquet,
            JsonSerializer.SerializeToElement(new BookBouquetRequest(0)));

        var response = service.Handle(request);

        Assert.False(response.Success);
        //ТУТ ПОМЕНЯТЬ НА 401
        Assert.Equal(400, response.StatusCode);
    }

    [Fact]
    public void ResetRejectsNegativeStock()
    {
        var service = new FlowerShopService();

        Assert.Throws<ArgumentOutOfRangeException>(() => service.ResetBouquets(-1));
    }

    [Fact]
    public void TimeSyncCalculatesOffsetAndNetworkDelay()
    {
        var serverTime = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var clientTime = serverTime.AddSeconds(7);
        var offset = TimeSync.GetOffset(serverTime, clientTime);

        Assert.Equal(-7, offset.TotalSeconds);
        Assert.Equal(serverTime, TimeSync.Correct(clientTime, offset));
        Assert.Equal(1, TimeSync.EstimateNetworkDelay(TimeSpan.FromSeconds(2)).TotalSeconds);
    }

    [Fact]
    public async Task DatabaseBooking_ConcurrentClientsReserveBouquetOnlyOnce()
    {
        var service = await CreateDatabaseServiceAsync();
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
        var data = JsonSerializer.SerializeToElement(new BookBouquetRequest(1));
        var first = new FlowerRequest(FlowerOperations.BookBouquet, data, 1);
        var second = new FlowerRequest(FlowerOperations.BookBouquet, data, 2);

        var responses = await Task.WhenAll(
            Task.Run(() => service.HandleAsync(first, CancellationToken.None)),
            Task.Run(() => service.HandleAsync(second, CancellationToken.None)));

        Assert.Single(responses, response => response.Success);
        Assert.Equal(0, await ScalarAsync("SELECT quantity FROM stock WHERE name = 'bouquet';"));
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
    }

    [Fact]
    public async Task DatabaseBooking_RejectsRequestLargerThanRemainingStock()
    {
        var service = await CreateDatabaseServiceAsync();
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
        var request = new FlowerRequest(
            FlowerOperations.BookBouquet,
            JsonSerializer.SerializeToElement(new BookBouquetRequest(2)),
            1);

        var response = await service.HandleAsync(request, CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal(400, response.StatusCode);
        Assert.Equal(1, await ScalarAsync("SELECT quantity FROM stock WHERE name = 'bouquet';"));
    }

    [Fact]
    public async Task HandleAsync_ReturnsNotFoundForMissingOrder()
    {
        var service = await CreateDatabaseServiceAsync();
        var request = new FlowerRequest(
            FlowerOperations.CustomizeBouquet,
            JsonSerializer.SerializeToElement(
                new CustomizeBouquetRequest(int.MaxValue, "Roses", "Red", null)));

        var response = await service.HandleAsync(request, CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal(404, response.StatusCode);
    }

    [Fact]
    public async Task HandleAsync_RejectsUnknownOperation()
    {
        var service = new FlowerShopService();
        var response = await service.HandleAsync(
            new FlowerRequest("UnknownOperation", JsonSerializer.SerializeToElement(new { })),
            CancellationToken.None);

        Assert.False(response.Success);
        Assert.Equal(400, response.StatusCode);
    }

    [Fact]
    public async Task TransactionExperiment_WithoutTransactionLeavesPartialOrder()
    {
        var service = await CreateDatabaseServiceAsync();
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
        var ordersBefore = await ScalarAsync("SELECT COUNT(*) FROM orders;");

        var result = await service.RunTransactionExperimentAsync(
            new TransactionDemoRequest(false, true), CancellationToken.None);

        Assert.Equal(ordersBefore + 1, await ScalarAsync("SELECT COUNT(*) FROM orders;"));
        Assert.Equal(1, await ScalarAsync("SELECT quantity FROM stock WHERE name = 'bouquet';"));
        Assert.Contains("Частичное изменение", result.ToString());
    }

    [Fact]
    public async Task TransactionExperiment_ErrorRollsBackAllChanges()
    {
        var service = await CreateDatabaseServiceAsync();
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
        var ordersBefore = await ScalarAsync("SELECT COUNT(*) FROM orders;");
        var customersBefore = await ScalarAsync("SELECT COUNT(*) FROM customers;");
        var bouquetsBefore = await ScalarAsync("SELECT COUNT(*) FROM bouquets;");

        var result = await service.RunTransactionExperimentAsync(
            new TransactionDemoRequest(true, true), CancellationToken.None);

        Assert.Equal(ordersBefore, await ScalarAsync("SELECT COUNT(*) FROM orders;"));
        Assert.Equal(customersBefore, await ScalarAsync("SELECT COUNT(*) FROM customers;"));
        Assert.Equal(bouquetsBefore, await ScalarAsync("SELECT COUNT(*) FROM bouquets;"));
        Assert.Equal(1, await ScalarAsync("SELECT quantity FROM stock WHERE name = 'bouquet';"));
        Assert.Contains("ROLLBACK", result.ToString());
    }

    [Fact]
    public async Task TransactionExperiment_SuccessCommitsOrderAndStockUpdate()
    {
        var service = await CreateDatabaseServiceAsync();
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
        var ordersBefore = await ScalarAsync("SELECT COUNT(*) FROM orders;");

        var result = await service.RunTransactionExperimentAsync(
            new TransactionDemoRequest(true, false), CancellationToken.None);

        Assert.Equal(ordersBefore + 1, await ScalarAsync("SELECT COUNT(*) FROM orders;"));
        Assert.Equal(0, await ScalarAsync("SELECT quantity FROM stock WHERE name = 'bouquet';"));
        Assert.Contains("COMMIT", result.ToString());
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
    }

    [Fact]
    public async Task TransactionExperiment_SuccessWithoutTransactionRunsBothOperations()
    {
        var service = await CreateDatabaseServiceAsync();
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
        var ordersBefore = await ScalarAsync("SELECT COUNT(*) FROM orders;");

        var result = await service.RunTransactionExperimentAsync(
            new TransactionDemoRequest(false, false), CancellationToken.None);

        Assert.Equal(ordersBefore + 1, await ScalarAsync("SELECT COUNT(*) FROM orders;"));
        Assert.Equal(0, await ScalarAsync("SELECT quantity FROM stock WHERE name = 'bouquet';"));
        Assert.Contains("Без транзакции", result.ToString());
        service.ResetBouquetsInDatabase(1, CancellationToken.None);
    }

    private static async Task<FlowerShopService> CreateDatabaseServiceAsync()
    {
        var service = new FlowerShopService(ConnectionString);
        await service.InitializeDatabaseAsync();
        return service;
    }

    private static async Task<int> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(ConnectionString);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        return Convert.ToInt32(await command.ExecuteScalarAsync());
    }
}
