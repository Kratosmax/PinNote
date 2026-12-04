using System.Windows;
using PinNote.Core.Models;
using PinNote.Core.Reminders;

namespace PinNote.Windows;

internal static class TodoCreation
{
    public static string Label(TodoCreationKind kind) => kind switch
    {
        TodoCreationKind.Countdown => "倒计时",
        TodoCreationKind.Alarm => "闹钟",
        _ => "待办"
    };

    public static bool TryAdd(Window owner, NoteSnapshot snapshot, Guid groupId, TodoCreationKind kind,
        Action onPresetsChanged, string? initialTitle = null)
    {
        var item = new TodoItem
        {
            GroupId = groupId,
            Kind = kind
        };
        if (kind == TodoCreationKind.Todo)
        {
            var title = initialTitle ?? TodoDialogs.PromptForTitle(owner, "新建待办");
            if (string.IsNullOrWhiteSpace(title)) return false;
            item.Title = title.Trim();
        }
        else
        {
            if (TodoDialogs.PromptForNewReminder(owner, kind, snapshot.Settings, initialTitle ?? string.Empty,
                    onPresetsChanged) is not { } selection)
            {
                return false;
            }

            item.Title = selection.Title;
            TodoPlanner.Schedule(item, selection.Due, selection.Level, selection.CountdownDurationSeconds);
        }

        item.SortOrder = snapshot.TodoItems.Count(existing => existing.GroupId == groupId && existing.ParentId is null);
        snapshot.TodoItems.Add(item);
        return true;
    }

    public static bool EditReminder(Window owner, AppSettings settings, TodoItem item, Action onPresetsChanged)
    {
        var title = $"设置{Label(item.Kind)}提醒";
        var originalDue = item.ReminderAt;
        var paused = originalDue is null && item.CountdownPauseRemaining is { Ticks: > 0 };
        var initial = originalDue;
        if (paused)
        {
            var now = DateTimeOffset.UtcNow;
            var remaining = item.CountdownPauseRemaining.GetValueOrDefault();
            initial = now.AddTicks(Math.Min(remaining.Ticks, DateTimeOffset.MaxValue.Ticks - now.Ticks));
        }

        var selection = TodoDialogs.PromptForReminder(owner, title, initial, item.ReminderLevel, true,
            item.Kind, settings, onPresetsChanged);
        if (selection is not { } reminder) return false;
        if (item.Kind is TodoCreationKind.Countdown or TodoCreationKind.Alarm &&
            reminder.Due == initial && reminder.CountdownDurationSeconds is null)
        {
            if (item.ReminderLevel == reminder.Level) return false;
            // A strength-only change keeps the current reminder, including a paused countdown.
            item.ReminderLevel = reminder.Level;
            return true;
        }
        if (reminder.Due is { } due) TodoPlanner.Schedule(item, due, reminder.Level, reminder.CountdownDurationSeconds);
        else TodoPlanner.ClearReminder(item);
        return true;
    }
}
