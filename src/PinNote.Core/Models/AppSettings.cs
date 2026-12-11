namespace PinNote.Core.Models;

public enum AppColorTheme
{
    Plum,
    Blue,
    Pine,
    Clay,
    MistBlue,
    Mint,
    // Retain these names so settings saved by the earlier preview can still be read.
    Sand,
    Rose,
    SilverMist,
    Glacier,
    Olive,
    PurpleInk,
    Rainbow
}

public sealed class AppSettings
{
    public const string DefaultNewNoteHotkey = "Ctrl+Alt+N";
    public const string DefaultNewTodoHotkey = "Ctrl+Alt+T";
    public const string DefaultManagerHotkey = "Ctrl+Alt+G";
    public const int MaxReminderDurationPresets = 5;

    private static readonly int[] DefaultCountdownQuickDelays = [60, 180, 300];
    private static readonly int[] DefaultAlarmQuickDelays = [180, 600, 1800];

    public bool StartWithWindows { get; set; }

    public bool EnableMaterial { get; set; } = true;

    public bool ReduceMotion { get; set; }

    public AppColorTheme ColorTheme { get; set; }

    public AppColorTheme? CardColorTheme { get; set; }

    public bool AutoUpdateEnabled { get; set; } = true;

    public string SkippedUpdateVersion { get; set; } = string.Empty;

    public bool NewNoteHotkeyEnabled { get; set; } = true;

    public string NewNoteHotkey { get; set; } = DefaultNewNoteHotkey;

    public bool NewTodoHotkeyEnabled { get; set; } = true;

    public string NewTodoHotkey { get; set; } = DefaultNewTodoHotkey;

    public bool ManagerHotkeyEnabled { get; set; } = true;

    public string ManagerHotkey { get; set; } = DefaultManagerHotkey;

    public UpdateNetworkSettings UpdateNetwork { get; set; } = UpdateNetworkSettings.Default;

    public List<string> FavoriteTextColors { get; set; } = [];

    public bool AutoCompleteParentTodo { get; set; }

    public List<int> CountdownDurationPresetsSeconds { get; set; } = [];

    public List<int> AlarmDurationPresetsSeconds { get; set; } = [];

    public List<int> CountdownQuickDelaySeconds { get; set; } = [.. DefaultCountdownQuickDelays];

    public List<int> AlarmQuickDelaySeconds { get; set; } = [.. DefaultAlarmQuickDelays];

    public int RecycleBinRetentionDays { get; set; } = 30;

    public AppSettings Clone() => new()
    {
        StartWithWindows = StartWithWindows,
        EnableMaterial = EnableMaterial,
        ReduceMotion = ReduceMotion,
        ColorTheme = ColorTheme,
        CardColorTheme = CardColorTheme,
        AutoUpdateEnabled = AutoUpdateEnabled,
        SkippedUpdateVersion = SkippedUpdateVersion,
        NewNoteHotkeyEnabled = NewNoteHotkeyEnabled,
        NewNoteHotkey = NewNoteHotkey,
        NewTodoHotkeyEnabled = NewTodoHotkeyEnabled,
        NewTodoHotkey = NewTodoHotkey,
        ManagerHotkeyEnabled = ManagerHotkeyEnabled,
        ManagerHotkey = ManagerHotkey,
        UpdateNetwork = new UpdateNetworkSettings(UpdateNetwork.GithubProxies?.ToList(), UpdateNetwork.HttpProxy).Normalize(),
        FavoriteTextColors = FavoriteTextColors?.ToList() ?? [],
        AutoCompleteParentTodo = AutoCompleteParentTodo,
        CountdownDurationPresetsSeconds = CountdownDurationPresetsSeconds?.ToList() ?? [],
        AlarmDurationPresetsSeconds = AlarmDurationPresetsSeconds?.ToList() ?? [],
        CountdownQuickDelaySeconds = GetQuickDelaySeconds(TodoCreationKind.Countdown),
        AlarmQuickDelaySeconds = GetQuickDelaySeconds(TodoCreationKind.Alarm),
        RecycleBinRetentionDays = RecycleBinRetentionDays
    };

    public void CopyFrom(AppSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);
        StartWithWindows = source.StartWithWindows;
        EnableMaterial = source.EnableMaterial;
        ReduceMotion = source.ReduceMotion;
        ColorTheme = source.ColorTheme;
        CardColorTheme = source.CardColorTheme;
        AutoUpdateEnabled = source.AutoUpdateEnabled;
        SkippedUpdateVersion = source.SkippedUpdateVersion;
        NewNoteHotkeyEnabled = source.NewNoteHotkeyEnabled;
        NewNoteHotkey = source.NewNoteHotkey;
        NewTodoHotkeyEnabled = source.NewTodoHotkeyEnabled;
        NewTodoHotkey = source.NewTodoHotkey;
        ManagerHotkeyEnabled = source.ManagerHotkeyEnabled;
        ManagerHotkey = source.ManagerHotkey;
        UpdateNetwork = new UpdateNetworkSettings(source.UpdateNetwork.GithubProxies?.ToList(), source.UpdateNetwork.HttpProxy).Normalize();
        FavoriteTextColors = source.FavoriteTextColors?.ToList() ?? [];
        AutoCompleteParentTodo = source.AutoCompleteParentTodo;
        CountdownDurationPresetsSeconds = source.CountdownDurationPresetsSeconds?.ToList() ?? [];
        AlarmDurationPresetsSeconds = source.AlarmDurationPresetsSeconds?.ToList() ?? [];
        CountdownQuickDelaySeconds = source.GetQuickDelaySeconds(TodoCreationKind.Countdown);
        AlarmQuickDelaySeconds = source.GetQuickDelaySeconds(TodoCreationKind.Alarm);
        RecycleBinRetentionDays = source.RecycleBinRetentionDays;
    }

    public void Normalize()
    {
        if (ColorTheme is AppColorTheme.Sand or AppColorTheme.Rose || !Enum.IsDefined(ColorTheme))
            ColorTheme = AppColorTheme.Plum;
        if (CardColorTheme is { } cardTheme &&
            (cardTheme is AppColorTheme.Sand or AppColorTheme.Rose || !Enum.IsDefined(cardTheme)))
            CardColorTheme = null;
        NewNoteHotkey = string.IsNullOrWhiteSpace(NewNoteHotkey) ? DefaultNewNoteHotkey : NewNoteHotkey.Trim();
        NewTodoHotkey = string.IsNullOrWhiteSpace(NewTodoHotkey) ? DefaultNewTodoHotkey : NewTodoHotkey.Trim();
        ManagerHotkey = string.IsNullOrWhiteSpace(ManagerHotkey) ? DefaultManagerHotkey : ManagerHotkey.Trim();
        SkippedUpdateVersion = SkippedUpdateVersion?.Trim() ?? string.Empty;
        UpdateNetwork = (UpdateNetwork ?? UpdateNetworkSettings.Default).Normalize();
        FavoriteTextColors = NormalizeFavoriteTextColors(FavoriteTextColors);
        CountdownDurationPresetsSeconds = NormalizeDurationPresets(CountdownDurationPresetsSeconds);
        AlarmDurationPresetsSeconds = NormalizeDurationPresets(AlarmDurationPresetsSeconds);
        CountdownQuickDelaySeconds = GetQuickDelaySeconds(TodoCreationKind.Countdown);
        AlarmQuickDelaySeconds = GetQuickDelaySeconds(TodoCreationKind.Alarm);
        RecycleBinRetentionDays = Math.Clamp(RecycleBinRetentionDays, 1, 3650);
    }

    private static List<int> NormalizeDurationPresets(IEnumerable<int>? seconds) =>
        (seconds ?? []).Where(value => value > 0).Take(MaxReminderDurationPresets).ToList();

    public List<int> GetQuickDelaySeconds(TodoCreationKind kind)
    {
        var countdown = kind == TodoCreationKind.Countdown;
        var defaults = countdown ? DefaultCountdownQuickDelays : DefaultAlarmQuickDelays;
        var slots = countdown ? CountdownQuickDelaySeconds : AlarmQuickDelaySeconds;
        return slots is null ? [.. defaults] : slots.Where(value => value > 0).ToList();
    }

    public static IReadOnlyList<int> GetDefaultQuickDelaySeconds(TodoCreationKind kind) =>
        kind == TodoCreationKind.Countdown ? Array.AsReadOnly(DefaultCountdownQuickDelays) : Array.AsReadOnly(DefaultAlarmQuickDelays);

    public void MigrateLegacyDefaultHotkeys()
    {
        if (string.Equals(NewNoteHotkey, "Ctrl+Shift+N", StringComparison.OrdinalIgnoreCase))
            NewNoteHotkey = DefaultNewNoteHotkey;
        if (string.Equals(ManagerHotkey, "Ctrl+Shift+B", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(ManagerHotkey, "Ctrl+Alt+M", StringComparison.OrdinalIgnoreCase))
            ManagerHotkey = DefaultManagerHotkey;
    }

    public bool RememberFavoriteTextColor(string value)
    {
        var normalized = NormalizeTextColor(value);
        if (normalized is null || PermanentTextColors.Contains(normalized, StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        var next = new[] { normalized }
            .Concat(FavoriteTextColors ?? [])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();
        if (next.SequenceEqual(FavoriteTextColors ?? [], StringComparer.OrdinalIgnoreCase))
        {
            return false;
        }

        FavoriteTextColors = next;
        return true;
    }

    private static readonly string[] PermanentTextColors = ["#202428", "#147D76", "#C95B52"];

    private static List<string> NormalizeFavoriteTextColors(IEnumerable<string>? values) =>
        (values ?? [])
            .Select(NormalizeTextColor)
            .Where(value => value is not null && !PermanentTextColors.Contains(value, StringComparer.OrdinalIgnoreCase))
            .Select(value => value!)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(3)
            .ToList();

    private static string? NormalizeTextColor(string? value)
    {
        var text = value?.Trim();
        if (text is null || text.Length != 7 || text[0] != '#' ||
            !uint.TryParse(text.AsSpan(1), System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out _))
        {
            return null;
        }

        return text.ToUpperInvariant();
    }
}
