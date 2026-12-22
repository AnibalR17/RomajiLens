using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Forms;
using System.Windows.Interop;
using System.Windows.Threading;
using Velopack;
using Velopack.Sources;

namespace RomajiLens;

public partial class MainWindow : Window
{
    private const int SelectId = 1, ReadId = 2;
    private readonly JapaneseReader reader = new();
    private readonly ReadingOverlay overlay;
    private HwndSource? source;
    private Rectangle? region;
    private bool busy, closed;
    private readonly CancellationTokenSource updateLifetime = new();
    private readonly UpdateManager updates = new(new GithubSource("https://github.com/AnibalR17/RomajiLens", null, false));
    private VelopackAsset? readyUpdate;
    private bool updateAvailable;

    public MainWindow()
    {
        InitializeComponent();
        overlay = new ReadingOverlay();
        ContentRendered += CheckOnStartup;
    }

    private async void CheckOnStartup(object? sender, EventArgs e)
    {
        ContentRendered -= CheckOnStartup;
        await CheckForUpdatesAsync();
    }

    private async void UpdateClicked(object sender, RoutedEventArgs e)
    {
        if (readyUpdate is not null)
        {
            try
            {
                updates.ApplyUpdatesAndRestart(readyUpdate);
            }
            catch (Exception)
            {
                UpdateStatus.Text = "Couldn’t restart. Close and reopen to update.";
            }
            return;
        }
        if (!updateAvailable)
        {
            await CheckForUpdatesAsync();
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo(ReleaseChecker.ReleasePage) { UseShellExecute = true });
        }
        catch (Win32Exception)
        {
            UpdateStatus.Text = "Couldn’t open the release page in your browser.";
        }
    }

    private async Task CheckForUpdatesAsync()
    {
        if (!UpdateButton.IsEnabled || closed) return;
        UpdateButton.IsEnabled = false;
        UpdateStatus.Text = $"v{ReleaseChecker.Installed} · Checking for updates…";
        try
        {
            if (updates.IsInstalled)
            {
                await DownloadUpdateAsync(updateLifetime.Token);
                return;
            }

            // Unpackaged development builds can link to the latest installer.
            var latest = await ReleaseChecker.GetLatestAsync(updateLifetime.Token);
            if (closed) return;
            if (latest is null)
                UpdateStatus.Text = $"v{ReleaseChecker.Installed} · No published release yet";
            else if (latest > ReleaseChecker.Installed)
            {
                updateAvailable = true;
                UpdateStatus.Text = $"v{latest} is available";
                UpdateButton.Content = "View release";
            }
            else
                UpdateStatus.Text = $"v{ReleaseChecker.Installed} · Up to date";
        }
        catch (Exception)
        {
            if (!closed) UpdateStatus.Text = $"v{ReleaseChecker.Installed} · Update check or download failed. Try again.";
        }
        finally
        {
            if (!closed) UpdateButton.IsEnabled = true;
        }
    }

    private async Task DownloadUpdateAsync(CancellationToken cancellation)
    {
        var available = await updates.CheckForUpdatesAsync();
        cancellation.ThrowIfCancellationRequested();
        if (available is null)
        {
            UpdateStatus.Text = $"v{updates.CurrentVersion} · Up to date";
            return;
        }

        var release = available.TargetFullRelease;
        UpdateStatus.Text = $"Downloading v{release.Version}…";
        IProgress<int> progress = new Progress<int>(percent =>
        {
            if (!closed && readyUpdate is null && !UpdateButton.IsEnabled)
                UpdateStatus.Text = $"Downloading v{release.Version} · {percent}%";
        });
        await updates.DownloadUpdatesAsync(available, progress.Report, cancellation);
        cancellation.ThrowIfCancellationRequested();
        readyUpdate = release;
        UpdateStatus.Text = $"v{release.Version} ready to install";
        UpdateButton.Content = "Restart to update";
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        source = (HwndSource)PresentationSource.FromVisual(this);
        source.AddHook(HandleMessage);
        if (!Desktop.RegisterHotKey(source.Handle, SelectId, Desktop.CtrlAltNoRepeat, 'S'))
            SelectShortcut.Text = "Select shortcut in use";
        if (!Desktop.RegisterHotKey(source.Handle, ReadId, Desktop.CtrlAltNoRepeat, 'R'))
            ReadShortcut.Text = "Read shortcut in use";
    }

    private IntPtr HandleMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == Desktop.HotkeyMessage && wParam.ToInt32() is SelectId or ReadId)
        {
            bool select = wParam.ToInt32() == SelectId;
            Dispatcher.BeginInvoke(() => _ = RunAsync(select));
            handled = true;
        }
        return IntPtr.Zero;
    }

    private async void SelectClicked(object sender, RoutedEventArgs e) => await RunAsync(true);
    private async void ReadClicked(object sender, RoutedEventArgs e) => await RunAsync(false);

    private async Task RunAsync(bool select)
    {
        if (busy || closed) return;
        busy = true;
        SelectButton.IsEnabled = ReadButton.IsEnabled = false;
        bool overlayWasVisible = overlay.IsVisible;
        bool controlsWereVisible = WindowState != WindowState.Minimized;
        try
        {
            overlay.Hide();
            if (controlsWereVisible) WindowState = WindowState.Minimized;
            await Dispatcher.Yield(DispatcherPriority.Render);
            if (controlsWereVisible) await Task.Delay(220); // Let the shell finish minimizing.
            if (closed) return;
            Desktop.DwmFlush();
            if (select || region is null)
            {
                using var picker = new RegionPicker();
                if (picker.ShowDialog() != System.Windows.Forms.DialogResult.OK)
                {
                    if (controlsWereVisible) WindowState = WindowState.Normal;
                    if (overlayWasVisible) overlay.Show();
                    return;
                }
                region = picker.RegionInPixels;
                Desktop.DwmFlush();
            }

            var area = region.Value;
            if (!Screen.AllScreens.Any(screen => screen.Bounds.IntersectsWith(area)) ||
                !SystemInformation.VirtualScreen.Contains(area))
            {
                region = null;
                throw new InvalidOperationException("The selected area is off screen. Select a new region.");
            }
            Status.Text = $"Reading {area.Width} × {area.Height} pixels…";
            var reading = await Task.Run(() =>
            {
                using var image = JapaneseReader.Capture(area);
                return reader.Recognize(image);
            });
            if (closed) return;
            const string empty = "No Japanese found. Select a tighter region around a horizontal line of text.";
            overlay.Present(area, reading, empty);
            Status.Text = reading is null ? empty : $"Selected {area.Width} × {area.Height} pixels. Read again when the text changes.";
        }
        catch (Exception ex)
        {
            if (closed) return;
            string detail = ex.GetBaseException().Message;
            Status.Text = $"Couldn’t read the region. {detail}";
            WindowState = WindowState.Normal;
            Activate();
        }
        finally
        {
            busy = false;
            if (closed) reader.Dispose();
            else
            {
                SelectButton.IsEnabled = true;
                ReadButton.IsEnabled = region.HasValue;
            }
        }
    }

    protected override void OnClosed(EventArgs e)
    {
        closed = true;
        updateLifetime.Cancel();
        updateLifetime.Dispose();
        if (source is not null)
        {
            Desktop.UnregisterHotKey(source.Handle, SelectId);
            Desktop.UnregisterHotKey(source.Handle, ReadId);
            source.RemoveHook(HandleMessage);
        }
        overlay.Close();
        if (!busy) reader.Dispose();
        base.OnClosed(e);
    }
}
