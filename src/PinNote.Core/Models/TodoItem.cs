namespace PinNote.Core.Models;

public sealed class TodoItem
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid GroupId { get; set; }

    public Guid? ParentId { get; set; }

    public string Title { get; set; } = "新待办";

    public TodoCreationKind Kind { get; set; }

    public int SortOrder { get; set; }

    public bool IsCompleted { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset? ReminderAt { get; set; }

    public long? CountdownDurationSeconds { get; set; }

    public TimeSpan? CountdownPauseRemaining { get; set; }

    public ReminderLevel ReminderLevel { get; set; } = ReminderLevel.Normal;

    public ReminderState ReminderState { get; set; } = ReminderState.Scheduled;

    public DateTimeOffset? LastTriggeredAt { get; set; }

    public DateTimeOffset? DeletedAt { get; set; }

    public bool IsOverdue(DateTimeOffset now) =>
        !IsCompleted && ReminderAt is { } due && due <= now;

    public TodoItem Clone() => new()
    {
        Id = Id,
        GroupId = GroupId,
        ParentId = ParentId,
        Title = Title,
        Kind = Kind,
        SortOrder = SortOrder,
        IsCompleted = IsCompleted,
        CompletedAt = CompletedAt,
        ReminderAt = ReminderAt,
        CountdownDurationSeconds = CountdownDurationSeconds,
        CountdownPauseRemaining = CountdownPauseRemaining,
        ReminderLevel = ReminderLevel,
        ReminderState = ReminderState,
        LastTriggeredAt = LastTriggeredAt,
        DeletedAt = DeletedAt
    };

    public void Normalize()
    {
        Title = string.IsNullOrWhiteSpace(Title) ? "未命名待办" : Title.Trim();
        if (!Enum.IsDefined(Kind)) Kind = TodoCreationKind.Todo;
        var maxDurationSeconds = DateTime.MaxValue.Ticks / TimeSpan.TicksPerSecond + 1;
        if (Kind != TodoCreationKind.Countdown || CountdownDurationSeconds is <= 0 || CountdownDurationSeconds > maxDurationSeconds)
            CountdownDurationSeconds = null;
        if (CountdownPauseRemaining is { } remaining)
        {
            if (Kind != TodoCreationKind.Countdown || IsCompleted || ReminderAt is not null ||
                remaining.Ticks is <= 0 || remaining.Ticks > DateTime.MaxValue.Ticks)
            {
                CountdownPauseRemaining = null;
            }
            else
            {
                if (DeletedAt is null) ReminderState = ReminderState.Scheduled;
                LastTriggeredAt = null;
            }
        }
        CompletedAt = IsCompleted ? CompletedAt ?? DateTimeOffset.Now : null;
    }
}
