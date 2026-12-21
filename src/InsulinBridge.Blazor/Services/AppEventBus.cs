namespace InsulinBridge.Blazor.Services;

public sealed class AppEventBus
{
    public event Action<string>? DataChanged;
    public void Notify(string reason) => DataChanged?.Invoke(reason);
}
