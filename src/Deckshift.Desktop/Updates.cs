using System.Net.Http;
using System.Windows.Threading;
using static Deckshift.Desktop.Ui;

namespace Deckshift.Desktop;

public abstract partial class Shell
{
    private readonly bool _portable = File.Exists(Path.Combine(AppContext.BaseDirectory, "Portable.txt"));
    private readonly HttpClient _updateClient = ReleaseFeed.NewClient();
    private readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromSeconds(15) };
    private readonly CancellationTokenSource _stopUpdates = new();
    private CancellationTokenSource? _checking;
    private UpdateStore? _store;
    private Tray? _updateTray;
    private FileStream? _pendingSetup;
    private Signal _quitOther;
    private DateTimeOffset _retry;
    private string? _updateMessage;
    private Action? _refreshUpdates;
    private bool _manual, _checkingPreviews, _installing;
    private UpdateStore Store => _store ??= new UpdateStore(Path.Combine(Suite.DataDir, "Updates"),
        _portable, ReleaseVersion.Current, new ReleaseFeed(_updateClient));

    public void StartUpdates(Tray tray, Signal quitOther)
    {
        _updateTray = tray;
        _quitOther = quitOther;
        _updateTimer.Tick += (_, _) => PollUpdates();
        Activated += (_, _) => _refreshUpdates?.Invoke();
        _updateTimer.Start();
    }

    // Called after both the controller and the local setup guard have been released.
    public void StopUpdates()
    {
        _updateTimer.Stop();
        _stopUpdates.Cancel();
        _updateClient.Dispose();
        _stopUpdates.Dispose();
        if (_pendingSetup == null) return;
        using (_pendingSetup)
        {
            try { Suite.Open(_pendingSetup.Name); }
            catch (Exception e)
            {
                Suite.Log(e.ToString());
                MessageBox.Show("Setup could not start. Your download is in " + Path.GetDirectoryName(_pendingSetup.Name) +
                    Environment.NewLine + e.Message, "SDC and Deck Manager", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }
    }

    public void OpenUpdates()
    {
        Reveal();
        if (CanDismiss) Navigate("settings");
        else Toast("Finish driver setup before opening updates.", true);
    }

    private void PollUpdates()
    {
        if (_checking != null)
        {
            if (!_installing && ((!_manual && !Store.Automatic) || _checkingPreviews != Store.Previews)) _checking.Cancel();
            return;
        }
        _refreshUpdates?.Invoke();
        if (Store.Automatic && DateTimeOffset.UtcNow >= _retry && !UpdateStore.Fresh(Store.Last()))
            _ = CheckUpdates(false);
    }

    private void UpdateMessage(string? text)
    {
        _updateMessage = text;
        _refreshUpdates?.Invoke();
    }

    private async Task CheckUpdates(bool manual)
    {
        if (_checking != null || _stopUpdates.IsCancellationRequested) return;
        _manual = manual;
        _checkingPreviews = Store.Previews;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(_stopUpdates.Token);
        _checking = job;
        var last = Store.Last();
        UpdateMessage("Checking GitHub for a newer release…");
        var progress = new Progress<int>(percent =>
        {
            if (_checking == job) UpdateMessage(percent >= 100 ? "Verifying the download…" : $"Downloading both apps  ·  {percent}%");
        });
        try
        {
            var check = await Task.Run(() => Store.CheckAsync(manual, progress, job.Token), job.Token);
            if (job.IsCancellationRequested) return;
            _retry = default;
            if (check == null)
            {
                UpdateMessage(null);
                if (manual) Toast("The other app may already be downloading. Both apps share the same file.");
                return;
            }
            UpdateMessage(null);
            if (check.Asset is { } update && last?.Asset != update)
            {
                string message = _portable ? "Open Settings for the verified portable ZIP." : "Open Settings when you’re ready to install both apps.";
                _updateTray?.Notify("SDC " + update.Tag + " downloaded", message);
            }
            if (manual) Toast(check.Asset != null ? "Update downloaded and verified." : "You’re up to date.");
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { UpdateMessage(null); }
        catch (Exception e)
        {
            _retry = DateTimeOffset.UtcNow.AddMinutes(10);
            ReportUpdateError(e);
        }
        finally { _checking = null; _refreshUpdates?.Invoke(); }
    }

    private void ReportUpdateError(Exception error)
    {
        Suite.Log("Update check: " + error.GetType().Name + " " + (error is HttpRequestException http ? http.StatusCode : error.Message));
        string message = error switch
        {
            InvalidDataException => error.Message,
            HttpRequestException or OperationCanceledException => "Couldn’t reach GitHub. Check your connection and try again.",
            _ => "Couldn’t save or open the update. Check free space and folder access."
        };
        UpdateMessage(message);
        if (_manual) Toast(message, true);
    }

    private void RequestInstall()
    {
        if (Store.Last()?.Asset is not { } update || _checking != null) return;
        Confirm("Install " + update.Tag + "?", "Save your game first. SDC and Deck Manager will close, then Windows will open the unsigned setup for both apps. Your profiles stay in place.", "Close apps & install", () => _ = Install(update));
    }

    private async Task Install(ReleaseAsset update)
    {
        if (_checking != null || !CanDismiss || _stopUpdates.IsCancellationRequested) return;
        _manual = _installing = true;
        using var job = CancellationTokenSource.CreateLinkedTokenSource(_stopUpdates.Token);
        _checking = job;
        UpdateMessage("Verifying the installer with GitHub…");
        FileStream? verified = null;
        try
        {
            verified = await Store.OpenInstallerAsync(update, job.Token);
            job.Token.ThrowIfCancellationRequested();
            if (!CanDismiss) { UpdateMessage("Finish driver setup before installing."); return; }
            UpdateMessage("Closing the other app…");
            if (Suite.Send(_quitOther))
            {
                for (int i = 0; i < 60 && CompanionOpen(); i++) await Task.Delay(100, job.Token);
                if (CompanionOpen()) { UpdateMessage("Finish driver setup and exit the other app before installing."); return; }
            }
            job.Token.ThrowIfCancellationRequested();
            if (!CanDismiss) { UpdateMessage("Finish driver setup before installing."); return; }
            _pendingSetup = verified;
            verified = null;
            _exit();
        }
        catch (OperationCanceledException) when (job.IsCancellationRequested) { }
        catch (Exception e) { ReportUpdateError(e); }
        finally
        {
            verified?.Dispose();
            _checking = null;
            _installing = false;
            _refreshUpdates?.Invoke();
        }
    }

    private bool CompanionOpen()
    {
        if (!EventWaitHandle.TryOpenExisting(Suite.EventName(_quitOther), out var other)) return false;
        other.Dispose();
        return true;
    }

    protected FrameworkElement UpdateCard()
    {
        var status = Note("");
        var check = Btn("Check now", () => _ = CheckUpdates(true), "refresh");
        var install = Btn("Install update", RequestInstall, "download", true);
        var folder = Btn(_portable ? "Show ZIP" : "Show file", () => Try(() =>
        {
            if (Store.Last()?.Asset is { } asset) Suite.Open(Path.GetDirectoryName(Store.FileFor(asset))!);
        }), "folder");
        var releases = Btn("GitHub", () => Try(() => Suite.Open(ReleaseAsset.Releases)), "out", ghost: true);
        void Change(Action change)
        {
            Try(change);
            _retry = default;
            if (_checking == null) UpdateMessage(null);
            PollUpdates();
        }
        var auto = Switch("Download updates automatically", Store.Automatic, on => Change(() => Store.Automatic = on));
        var previews = Switch("Include prereleases", Store.Previews, on => Change(() => Store.Previews = on));
        var actions = Row(install.MarginOf(0, 0, 9), folder.MarginOf(0, 0, 9), releases);
        var card = Card(Stack(
            Sides(Stack(Head("App updates"), status.MarginOf(0, 4, 15)), check, Tile("download", 40).MarginOf(0, 0, 14)),
            actions.MarginOf(0, 10), Divider(13),
            Setting("Download updates automatically", "Check at startup and every 30 minutes while either app runs. You choose when to install.", auto),
            Divider(), Setting("Include prereleases", "Get preview builds as well as stable versions.", previews)));
        void Refresh()
        {
            if (_stopUpdates.IsCancellationRequested) return;
            var last = Store.Last();
            var ready = last?.Asset;
            bool idle = _checking == null;
            auto.IsChecked = Store.Automatic;
            previews.IsChecked = Store.Previews;
            auto.IsEnabled = previews.IsEnabled = !_installing;
            check.IsEnabled = idle;
            install.IsEnabled = idle;
            install.Visibility = ready != null && !_portable ? Visibility.Visible : Visibility.Collapsed;
            folder.Visibility = ready != null ? Visibility.Visible : Visibility.Collapsed;
            actions.Visibility = ready != null || _updateMessage != null ? Visibility.Visible : Visibility.Collapsed;
            string detail = ready != null ?
                $"{ready.Tag} ready  ·  SHA-256 verified" + (_portable ? ". Exit both apps and extract the ZIP to a new folder." : "") :
                last != null ? $"Up to date  ·  Checked {last.Checked.LocalDateTime:g}" :
                Store.Automatic ? "Automatic downloads on" : "Manual downloads";
            status.Text = $"v{ReleaseVersion.Current}  ·  {(_portable ? "Portable" : "Windows")}  ·  " + (_updateMessage ?? detail);
        }
        card.Loaded += (_, _) => { _refreshUpdates = Refresh; Refresh(); };
        card.Unloaded += (_, _) => { if (_refreshUpdates == Refresh) _refreshUpdates = null; };
        Refresh();
        return card;
    }
}
