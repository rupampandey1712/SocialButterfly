namespace SocialMediaWeb.Services.Rag;

// Coordinates index builds in one process. Versioned collections make parallel app instances safe.
public sealed class RagIndexCoordinator : IDisposable
{
    private readonly Dictionary<string, (string Id, int Count)> ready = new();
    public SemaphoreSlim Gate { get; } = new(1, 1);
    public bool TryGet(string name, out (string Id, int Count) collection) { lock (ready) return ready.TryGetValue(name, out collection); }
    public void Ready(string name, string id, int count)
    {
        lock (ready)
        {
            ready[name] = (id, count);
            while (ready.Count > 3) ready.Remove(ready.Keys.First(key => key != name));
        }
    }
    public void Forget(string name) { lock (ready) ready.Remove(name); }
    public void Dispose() => Gate.Dispose();
}
