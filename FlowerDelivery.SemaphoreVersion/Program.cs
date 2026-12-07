using System.Text.Json;

Console.WriteLine("SemaphoreSlim version of the booking service (in-process demo)");

var semaphore = new SemaphoreSlim(1, 1);
var availableBouquets = 1;
var logLock = new object();

void Log(int clientId, string message)
{
    lock (logLock)
    {
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss.fff}] Client {clientId} -> {message}");
    }
}

async Task<bool> BookBouquetAsync(int clientId, int quantity)
{
    Log(clientId, "START Reserve");

    await semaphore.WaitAsync();
    try
    {
        Log(clientId, "SEMAPHORE ENTER");
        var available = availableBouquets;
        Log(clientId, $"Available = {available}");

        if (available >= quantity)
        {
            await Task.Delay(500);
            availableBouquets = available - quantity;
            Log(clientId, $"SUCCESS, Available = {availableBouquets}");
            return true;
        }

        Log(clientId, "FAIL, not enough bouquets");
        return false;
    }
    finally
    {
        Log(clientId, "SEMAPHORE EXIT");
        semaphore.Release();
    }
}

var task1 = Task.Run(() => BookBouquetAsync(1, 1));
var task2 = Task.Run(() => BookBouquetAsync(2, 1));

await Task.WhenAll(task1, task2);

Console.WriteLine($"Client 1: {(task1.Result ? "SUCCESS" : "FAIL")}");
Console.WriteLine($"Client 2: {(task2.Result ? "SUCCESS" : "FAIL")}");
Console.WriteLine($"Available bouquets: {availableBouquets}");
