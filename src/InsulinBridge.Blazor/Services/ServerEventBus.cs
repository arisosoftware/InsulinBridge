using System.Collections.Concurrent;
using System.Text.Json;
using InsulinBridge.Core;

namespace InsulinBridge.Blazor.Services;

public sealed class ServerEventBus
{
    private long _seq;
    private readonly ConcurrentQueue<BridgeEvent> _history = new();
    private readonly List<Action<BridgeEvent>> _subs = [];
    private readonly object _lock = new();

    public BridgeEvent Publish(string type , string patientId , object payload)
    {
        var evt = new BridgeEvent(Interlocked.Increment(ref _seq) , type , patientId , JsonSerializer.Serialize(payload) , DateTimeOffset.UtcNow);
        _history.Enqueue(evt);
        while (_history.Count > 500 && _history.TryDequeue(out _))
        { }
        List<Action<BridgeEvent>> copy;
        lock (_lock)
            copy = [.. _subs];
        foreach (var cb in copy)
            cb(evt);
        return evt;
    }

    public IReadOnlyList<BridgeEvent> GetSince(long lastEventId) => _history.Where(e => e.EventId > lastEventId).ToList();
    public IDisposable Subscribe(Action<BridgeEvent> handler) { lock (_lock) _subs.Add(handler); return new Sub(() => { lock (_lock) _subs.Remove(handler); }); }
    private sealed class Sub(Action d) : IDisposable { public void Dispose() => d(); }
}
