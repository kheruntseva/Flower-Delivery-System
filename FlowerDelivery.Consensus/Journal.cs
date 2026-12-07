namespace FlowerDelivery.Consensus;

public static class Journal
{
    private static readonly List<string> _entries = new();
    private static readonly object _lock = new();

    public static IReadOnlyList<string> Entries
    {
        get
        {
            lock (_lock)
                return _entries.ToArray();
        }
    }

    public static void Add(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        lock (_lock)
            _entries.Add(line);
        Console.WriteLine(line);
    }

    public static void Clear()
    {
        lock (_lock)
            _entries.Clear();
    }
}