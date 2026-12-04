using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using PinNote.Core.Updates;
using PinNote.Infrastructure;

namespace PinNote.Windows;

public sealed partial class UpdateWindow : Window
{
    private readonly UpdateInfo _update;
    private readonly Func<IProgress<int>, Task> _install;
    private readonly Action _skip;
    private readonly bool _canInstall;

    public UpdateWindow(
        UpdateInfo update,
        bool materialEnabled,
        bool canInstall,
        Func<IProgress<int>, Task> install,
        Action skip)
    {
        InitializeComponent();
        _update = update;
        _install = install;
        _skip = skip;
        _canInstall = canInstall;
        ContentRendered += (_, _) =>
        {
            if (RootSurface.Child is FrameworkElement content) UiMotion.SlideIn(content, 7, 245);
        };
        Tag = materialEnabled;
        VersionText.Text = $"PinNote {update.Version.ToString(3)} · {FormatSize(update.Size)}";
        ReleaseNotesText.Text = string.IsNullOrWhiteSpace(update.ReleaseNotes)
            ? "此版本没有附加更新说明。"
            : update.ReleaseNotes;
        if (!canInstall)
        {
            InstallButton.Content = "打开下载页";
            ShowStatus("当前目录仅支持手动下载更新。");
        }
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        if (!NativeMethods.ApplyBackdrop(this, RootSurface, Tag is true && !SystemParameters.HighContrast).Applied)
        {
            SetResourceReference(BackgroundProperty, "CanvasBrush");
            RootSurface.SetResourceReference(Border.BackgroundProperty, "CanvasBrush");
        }
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (!_canInstall)
        {
            try
            {
                Process.Start(new ProcessStartInfo(_update.DownloadUri.ToString()) { UseShellExecute = true });
            }
            catch (System.ComponentModel.Win32Exception exception)
            {
                ShowStatus($"无法打开下载页：{exception.Message}", isError: true);
            }
            return;
        }

        SetBusy(true);
        DownloadProgress.Value = 0;
        DownloadProgress.Visibility = Visibility.Visible;
        ShowStatus("正在下载更新…");
        try
        {
            var progress = new Progress<int>(value =>
            {
                DownloadProgress.Value = value;
                StatusText.Text = value < 100 ? $"正在下载和验证… {value}%" : "验证完成，正在重启…";
            });
            await _install(progress);
        }
        catch (Exception exception)
        {
            DownloadProgress.Visibility = Visibility.Collapsed;
            ShowStatus($"更新失败：{exception.Message}", isError: true);
            SetBusy(false);
        }
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        _skip();
        Close();
    }

    private void Later_Click(object sender, RoutedEventArgs e) => Close();

    private void ShowStatus(string text, bool isError = false)
    {
        StatusText.Text = text;
        StatusText.SetResourceReference(TextBlock.ForegroundProperty, isError ? "DangerBrush" : "TextSecondaryBrush");
        StatusSurface.SetResourceReference(Border.BackgroundProperty, isError ? "DangerSurfaceBrush" : "MutedSurfaceBrush");
        StatusSurface.Visibility = Visibility.Visible;
    }

    private void SetBusy(bool busy)
    {
        InstallButton.IsEnabled = !busy;
        LaterButton.IsEnabled = !busy;
        SkipButton.IsEnabled = !busy;
    }

    private static string FormatSize(long bytes) => $"{bytes / 1024d / 1024d:0.0} MB";
}
