using FlowerDelivery.Server;
using Npgsql;
using Xunit;

namespace FlowerDelivery.Tests;

[Collection("Database")]
public class ReplicationServiceTests
{
    private static readonly string PrimaryConnectionString =
        Environment.GetEnvironmentVariable("ConnectionStrings__Postgres")
        ?? "Host=localhost;Port=5432;Username=postgres;Database=flower_delivery";

    private static string ReplicaConnectionString =>
        new NpgsqlConnectionStringBuilder(PrimaryConnectionString) { Database = "flower_delivery_replica" }.ConnectionString;

    private static async Task<ReplicationService> CreateAsync()
    {
        var replication = new ReplicationService(PrimaryConnectionString, ReplicaConnectionString);
        await replication.InitializeAsync();
        await replication.ResetAsync(10, CancellationToken.None);
        return replication;
    }

    [Fact]
    public async Task Initialize_SetsIdenticalStateOnBothInstances()
    {
        var replication = await CreateAsync();

        var status = await replication.StatusAsync();

        Assert.Equal("AVAILABLE", status.Primary.State);
        Assert.Equal("AVAILABLE", status.Replica.State);
        Assert.Equal(10, status.Primary.Stock);
        Assert.Equal(status.Primary.Stock, status.Replica.Stock);
        Assert.True(status.InSync);
    }

    [Fact]
    public async Task Book_ReplicatesChangeToReplica()
    {
        var replication = await CreateAsync();

        var response = await replication.BookAsync(2, 1);

        Assert.True(response.Success);
        var status = await replication.StatusAsync();
        Assert.Equal(8, status.Primary.Stock);
        Assert.Equal(8, status.Replica.Stock);
        Assert.True(status.InSync);
    }

    [Fact]
    public async Task Book_RejectsInvalidQuantityAndInsufficientStock()
    {
        var replication = await CreateAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => replication.BookAsync(0, 1));
        await replication.ResetAsync(0, CancellationToken.None);
        var response = await replication.BookAsync(1, 1);

        Assert.False(response.Success);
        Assert.Equal(400, response.StatusCode);
        Assert.Equal(0, (await replication.StatusAsync()).Primary.Stock);
    }

    [Fact]
    public async Task Fail_MarksPrimaryUnavailableAndKeepsReplicaAvailable()
    {
        var replication = await CreateAsync();

        replication.Fail("primary");
        var status = await replication.StatusAsync();

        Assert.Equal("UNAVAILABLE", status.Primary.State);
        Assert.Equal("AVAILABLE", status.Replica.State);
        Assert.False(replication.PrimaryAvailable);
    }

    [Fact]
    public async Task Failover_ServesRequestsFromReplica()
    {
        var replication = await CreateAsync();
        replication.Fail("primary");

        var read = await replication.ReadAsync(1);
        var book = await replication.BookAsync(2, 2);

        Assert.True(read.Success);
        Assert.Contains("Replica", read.Message);
        Assert.True(book.Success);
        Assert.Contains("Replica", book.Message);
        var status = await replication.StatusAsync();
        Assert.Equal("UNAVAILABLE", status.Primary.State);
        Assert.Null(status.Primary.Stock);
        Assert.Equal(8, status.Replica.Stock);
        Assert.False(status.InSync);
    }

    [Fact]
    public async Task BothInstancesUnavailable_ReturnsErrorWithoutCrash()
    {
        var replication = await CreateAsync();
        replication.Fail("primary");
        replication.Fail("replica");

        var read = await replication.ReadAsync(1);
        var book = await replication.BookAsync(1, 1);

        Assert.Equal(503, read.StatusCode);
        Assert.False(read.Success);
        Assert.Equal(503, book.StatusCode);
        Assert.False(book.Success);
    }

    [Fact]
    public async Task Recover_SynchronizesDataAfterFailure()
    {
        var replication = await CreateAsync();
        replication.Fail("primary");
        await replication.BookAsync(2, 1);

        var report = await replication.RecoverAsync("primary");

        Assert.True(report.Diverged);
        Assert.Equal("Replica", report.SyncSource);
        Assert.Equal(8, report.PrimaryStock);
        Assert.Equal(8, report.ReplicaStock);
        var status = await replication.StatusAsync();
        Assert.Equal("AVAILABLE", status.Primary.State);
        Assert.True(status.InSync);
    }

    [Fact]
    public async Task Recover_WithoutChanges_ReportsNoDivergence()
    {
        var replication = await CreateAsync();
        replication.Fail("primary");

        var report = await replication.RecoverAsync("primary");

        Assert.False(report.Diverged);
        Assert.True((await replication.StatusAsync()).InSync);
    }

    [Fact]
    public async Task Journal_RecordsReplicationAndFailoverEvents()
    {
        var replication = await CreateAsync();
        await replication.BookAsync(1, 1);
        replication.Fail("primary");
        await replication.ReadAsync(1);

        Assert.Contains(replication.Journal, line => line.Contains("Replication → SUCCESS"));
        Assert.Contains(replication.Journal, line => line.Contains("Primary → UNAVAILABLE"));
        Assert.Contains(replication.Journal, line => line.Contains("Failover → START"));
    }
}