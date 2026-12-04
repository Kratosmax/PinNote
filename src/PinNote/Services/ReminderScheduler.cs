using PinNote.Core.Models;

namespace PinNote.Services;

internal sealed class ReminderScheduler : IDisposable
{
    private static readonly TimeSpan MaximumTimerPeriod = TimeSpan.FromDays(24);
    private readonly Action _onWake;
    private readonly System.Threading.Timer _timer;
    private bool _disposed;

    public ReminderScheduler(Action onWake)
    {
        _onWake = onWake;
        _timer = new System.Threading.Timer(OnTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
    }

    public void Refresh(IReadOnlyCollection<NoteDocument> notes, IReadOnlyCollection<TodoItem> todoItems)
    {
        if (_disposed)
        {
            return;
        }

        DateTimeOffset? next = null;
        foreach (var note in notes)
        {
            if (note.DeletedAt is null && note.ReminderState == ReminderState.Scheduled &&
                note.ReminderAt is { } due && (next is null || due < next))
                next = due;
        }
        foreach (var todo in todoItems)
        {
            if (todo.DeletedAt is null && !todo.IsCompleted && todo.ReminderState == ReminderState.Scheduled &&
                todo.ReminderAt is { } due && (next is null || due < next))
                next = due;
        }
        if (next is null)
        {
            _timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            return;
        }
        var delay = next.Value - DateTimeOffset.Now;
        if (delay < TimeSpan.Zero) delay = TimeSpan.Zero;
        if (delay > MaximumTimerPeriod) delay = MaximumTimerPeriod;
        _timer.Change(delay, Timeout.InfiniteTimeSpan);
    }

    private void OnTimer(object? state)
    {
        if (_disposed)
        {
            return;
        }

        _onWake();
    }

    public void Dispose()
    {
        _disposed = true;
        _timer.Dispose();
    }
}
