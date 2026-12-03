namespace Uno.Api.Rooms;

// Admission is closed before draining; no new work can enter while the
// final checkpoint is being saved. Each admitted operation owns a ticket.
public sealed class RuntimeAdmission(bool initiallyActive = true)
{
    private readonly object _sync = new();
    private bool _active = initiallyActive;
    private int _count;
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
        lock (_sync) { _active = false; return _count == 0 ? Task.CompletedTask : _empty.Task; }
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
