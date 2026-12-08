namespace ChatServer.Services;

// Wakes waiting long polls when something new happens
public class ChangeNotifier
{
    private readonly object _lock = new();
    private TaskCompletionSource _changed = NewSignal();
    private long _presenceVersion;
    private long _groupsVersion;

    public Task Changed { get { lock (_lock) return _changed.Task; } }
    public long PresenceVersion => Interlocked.Read(ref _presenceVersion);
    public long GroupsVersion => Interlocked.Read(ref _groupsVersion);

    public void MessagesChanged() => Wake();

    public void PresenceChanged()
    {
        Interlocked.Increment(ref _presenceVersion);
        Wake();
    }

    public void GroupsChanged()
    {
        Interlocked.Increment(ref _groupsVersion);
        Wake();
    }

    private void Wake()
    {
        TaskCompletionSource old;
        lock (_lock)
        {
            old = _changed;
            _changed = NewSignal();
        }
        old.TrySetResult();
    }

    private static TaskCompletionSource NewSignal() => new(TaskCreationOptions.RunContinuationsAsynchronously);
}
