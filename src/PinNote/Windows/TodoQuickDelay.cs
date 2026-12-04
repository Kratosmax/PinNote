using System.Windows;
using PinNote.Core.Models;
using PinNote.Core.Reminders;

namespace PinNote.Windows;

internal static class TodoQuickDelay
{
    public static void Apply(Window owner, NoteSnapshot snapshot, TodoItem item, TodoQuickDelayEventArgs request, Action changed)
    {
        var kind = item.Kind;
        if (kind is not (TodoCreationKind.Countdown or TodoCreationKind.Alarm)) return;

        request.Handled = true;
        if (item.DeletedAt is not null || !snapshot.TodoItems.Contains(item)) return;

        switch (request.Action)
        {
            case TodoQuickDelayAction.EditReminder:
                if (TodoCreation.EditReminder(owner, snapshot.Settings, item, changed)) changed();
                return;
            case TodoQuickDelayAction.OpenMenu:
                var presets = snapshot.Settings.GetQuickDelaySeconds(kind);
                request.MenuPresets = presets;
                // Capture the original item. A delay can reorder the view and recycle the button.
                request.ApplyPreset = index =>
                {
                    if ((uint)index >= presets.Count || item.Kind != kind ||
                        item.DeletedAt is not null || !snapshot.TodoItems.Contains(item)) return;
                    if (!ApplyDelay(owner, item, presets[index])) return;
                    changed();
                    request.RefreshAfterApply?.Invoke();
                };
                request.EditPresets = () => EditPresets(owner, snapshot.Settings, kind, changed);
                return;
        }
    }

    private static bool ApplyDelay(Window owner, TodoItem item, int seconds)
    {
        if (item.IsCompleted)
        {
            TodoDialogs.ShowNotice(owner, "无法延期", "这项待办已完成，重新打开后可延期。");
            return false;
        }

        if (TodoPlanner.TryDelay(item, DateTimeOffset.Now, seconds)) return true;
        TodoDialogs.ShowNotice(owner, "无法延期", "延期后的时间超出可用范围。");
        return false;
    }

    private static void EditPresets(Window owner, AppSettings settings, TodoCreationKind kind, Action changed)
    {
        var countdown = kind == TodoCreationKind.Countdown;
        var current = settings.GetQuickDelaySeconds(kind);
        var edited = TodoDialogs.PromptForDurationPresets(owner, countdown, current, AppSettings.GetDefaultQuickDelaySeconds(kind));
        if (edited is null || edited.SequenceEqual(current)) return;
        if (countdown)
            settings.CountdownQuickDelaySeconds = edited;
        else
            settings.AlarmQuickDelaySeconds = edited;
        changed();
    }
}
