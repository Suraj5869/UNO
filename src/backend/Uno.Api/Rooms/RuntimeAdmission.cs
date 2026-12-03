namespace Uno.Api.Rooms;

// Admission is closed before draining; no new work can enter while the
// final checkpoint is being saved. Each admitted operation owns a ticket.
public sealed class RuntimeAdmission(bool initiallyActive = true)
{
    private readonly object _sync = new();
    private bool _active = initiallyActive;
    private int _count;
    private readonly Dictionary<string, Action> _connections = new();
    public bool RegisterConnection(string id, Action abort)
    {
        lock (_sync) { if (!_active) return false; _connections[id] = abort; return true; }
    }
    public void UnregisterConnection(string id) { lock (_sync) _connections.Remove(id); }
    private TaskCompletionSource _empty = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool Active { get { lock (_sync) return _active; } }
    public void Activate() { lock (_sync) _active = true; }
    public IDisposable? TryEnter()
    {
        lock (_sync)
        {
            if (!_active) return null;
            if (_count++ == 0) _empty = new(TaskCreationOptions.RunContinuationsAsynchronously);
            return new Ticket(this);
        }
    }
    public Task DrainAsync()
    {
        Action[] connections;
        Task drained;
        lock (_sync)
        {
            _active = false;
            connections = _connections.Values.ToArray();
            _connections.Clear();
            drained = _count == 0 ? Task.CompletedTask : _empty.Task;
        }
        // Do not abort admitted invocations until their work has finished.
        return DisconnectAfterDrainAsync(drained, connections);
    }
    private static async Task DisconnectAfterDrainAsync(Task drained, Action[] connections)
    {
        await drained;
        foreach (var abort in connections) { try { abort(); } catch (ObjectDisposedException) { } }
    }
    private void Exit()
    {
        lock (_sync) { if (--_count == 0) _empty.TrySetResult(); }
    }
    private sealed class Ticket(RuntimeAdmission owner) : IDisposable
    {
        private RuntimeAdmission? _owner = owner;
        public void Dispose() => Interlocked.Exchange(ref _owner, null)?.Exit();
    }
}
