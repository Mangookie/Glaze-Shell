namespace GlazeShell.Core.Workspaces;

public enum ModuleState { Created, Ready, Running, Suspended, Disposed }

public sealed class ModuleLifetime(Action start, Action stop) : IDisposable
{
    public ModuleState State { get; private set; }

    public void Initialize()
    {
        ObjectDisposedException.ThrowIf(State == ModuleState.Disposed, this);
        if (State == ModuleState.Created) State = ModuleState.Ready;
    }

    public void Start()
    {
        Initialize();
        if (State == ModuleState.Running) return;
        start();
        State = ModuleState.Running;
    }

    public void Suspend()
    {
        if (State != ModuleState.Running) return;
        stop();
        State = ModuleState.Suspended;
    }

    public void Resume()
    {
        if (State == ModuleState.Suspended) Start();
    }

    public void Stop()
    {
        if (State == ModuleState.Running) stop();
        if (State is ModuleState.Running or ModuleState.Suspended) State = ModuleState.Ready;
    }

    public void Dispose()
    {
        Stop();
        State = ModuleState.Disposed;
    }
}
