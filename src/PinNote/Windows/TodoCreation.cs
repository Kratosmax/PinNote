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
            TodoPlanner.Schedule(item, selection.Due, selection.Level);
        }

        item.SortOrder = snapshot.TodoItems.Count(existing => existing.GroupId == groupId && existing.ParentId is null);
        snapshot.TodoItems.Add(item);
        return true;
    }

    public static bool EditReminder(Window owner, AppSettings settings, TodoItem item, Action onPresetsChanged)
    {
        var title = $"设置{Label(item.Kind)}提醒";
        var selection = TodoDialogs.PromptForReminder(owner, title, item.ReminderAt, item.ReminderLevel, true,
            item.Kind, settings, onPresetsChanged);
        if (selection is not { } reminder) return false;
        if (reminder.Due is { } due) TodoPlanner.Schedule(item, due, reminder.Level);
        else TodoPlanner.ClearReminder(item);
        return true;
    }
}
