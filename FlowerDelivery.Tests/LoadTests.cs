using System.Diagnostics;
using Xunit;
using Xunit.Abstractions;

namespace FlowerDelivery.Tests;

public class LoadTests
{
    private readonly ITestOutputHelper _output;
    private static string BaseUrl => Environment.GetEnvironmentVariable("SERVER_URL") ?? "http://localhost:5000";

    public LoadTests(ITestOutputHelper output)
    {
        _output = output;
    }

    [Fact]
    public async Task LoadTest_100SequentialRequests_ShouldComplete()
    {
        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl) };
        var sw = Stopwatch.StartNew();
        var errors = 0;

        for (int i = 0; i < 100; i++)
        {
            try
            {
                var response = await client.GetAsync("/api/time");
                if (!response.IsSuccessStatusCode)
                    errors++;
            }
            catch
            {
                errors++;
            }
        }

        sw.Stop();
        _output.WriteLine($"100 requests completed in {sw.ElapsedMilliseconds}ms");
        _output.WriteLine($"Average: {sw.ElapsedMilliseconds / 100}ms per request");
        _output.WriteLine($"Errors: {errors}");

        Assert.True(errors < 5, $"Too many errors: {errors}/100");
        Assert.True(sw.ElapsedMilliseconds < 10000, "Requests took too long");
    }

    [Fact]
    public async Task LoadTest_50ConcurrentRequests_ShouldComplete()
    {
        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl) };
        var sw = Stopwatch.StartNew();

        var tasks = Enumerable.Range(0, 50).Select(async i =>
        {
            try
            {
                var response = await client.GetAsync("/api/time");
                return response.IsSuccessStatusCode;
            }
            catch
            {
                return false;
            }
        });

        var results = await Task.WhenAll(tasks);
        sw.Stop();

        var successCount = results.Count(r => r);
        _output.WriteLine($"50 concurrent requests completed in {sw.ElapsedMilliseconds}ms");
        _output.WriteLine($"Success: {successCount}/50");
        _output.WriteLine($"Failed: {50 - successCount}/50");

        Assert.True(successCount >= 45, $"Too many failures: {50 - successCount}/50");
    }

    [Fact]
    public async Task LoadTest_MultipleEndpoints_ShouldHandleLoad()
    {
        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl) };
        var sw = Stopwatch.StartNew();
        var errors = 0;

        var endpoints = new[] { "/api/time", "/api/db/status", "/api/orders" };

        for (int i = 0; i < 30; i++)
        {
            foreach (var endpoint in endpoints)
            {
                try
                {
                    var response = await client.GetAsync(endpoint);
                    if (!response.IsSuccessStatusCode)
                        errors++;
                }
                catch
                {
                    errors++;
                }
            }
        }

        sw.Stop();
        _output.WriteLine($"90 requests (3 endpoints × 30) completed in {sw.ElapsedMilliseconds}ms");
        _output.WriteLine($"Errors: {errors}");

        Assert.True(errors < 10, $"Too many errors: {errors}/90");
    }

    [Fact]
    public async Task LoadTest_DatabaseOperations_ShouldHandleReads()
    {
        using var client = new HttpClient { BaseAddress = new Uri(BaseUrl) };
        var sw = Stopwatch.StartNew();
        var errors = 0;

        for (int i = 0; i < 50; i++)
        {
            try
            {
                var response = await client.GetAsync("/api/db/status");
                if (!response.IsSuccessStatusCode)
                    errors++;
            }
            catch
            {
                errors++;
            }
        }

        sw.Stop();
        _output.WriteLine($"50 DB read requests completed in {sw.ElapsedMilliseconds}ms");
        _output.WriteLine($"Average: {sw.ElapsedMilliseconds / 50}ms per request");
        _output.WriteLine($"Errors: {errors}");

        Assert.True(errors < 3, $"Too many DB errors: {errors}/50");
    }
}
