using System.Windows.Threading;

namespace DeckManager;

// StayInGame and FocusPanel come from older versions. Automatic now covers both.
internal enum OverlayMode { Automatic, StayInGame, FocusPanel, XboxGameBar }

internal sealed class ManagerSettings
{
    public bool CloseToTray { get; set; } = true;
    public int Shortcut { get; set; }
    public bool OnLeft { get; set; }
    public int Opacity { get; set; } = 98;
    public int Step { get; set; } = 5;
    public int HudCorner { get; set; }
    public OverlayMode OverlayMode { get; set; }
    public bool FollowDisplay { get; set; } = true;
    public DeckModel PreferredModel { get; set; } = DeckModel.Lcd;
    public void Validate()
    {
        Shortcut = Math.Clamp(Shortcut, 0, 3);
        Opacity = Math.Clamp(Opacity, 70, 100);
        Step = Math.Clamp(Step, 1, 10);
        HudCorner = Math.Clamp(HudCorner, 0, 3);
        if (OverlayMode != OverlayMode.XboxGameBar) OverlayMode = OverlayMode.Automatic;
        if (PreferredModel is not (DeckModel.Lcd or DeckModel.Oled)) PreferredModel = DeckModel.Lcd;
    }
}

internal sealed class ManagerState : IDisposable
{
    private readonly Hardware _hardware = new();
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(950) };
    private readonly DispatcherTimer _display = new() { Interval = TimeSpan.FromMilliseconds(120) };
    private readonly DispatcherTimer _save = new() { Interval = TimeSpan.FromMilliseconds(350) };
    private static string SettingsPath => Path.Combine(Suite.DataDir, "manager.json");
    private int _level;
    private bool _reading, _writing, _displayPending, _fanPending, _dirty, _disposed;
    private int _revision;
    public readonly bool Preview;
    public readonly DeckModel Model = MachineInfo.LocalModel;
    public DeckModel Target => Model == DeckModel.Unknown ? Settings.PreferredModel : Model;
    public bool IsDeck => Model != DeckModel.Unknown;
    public ManagerSettings Settings { get; }
    public SystemReadings Current { get; private set; } = new();
    public SdcStatus? Sdc { get; private set; }
    // True when something changed.
    public bool ReadSdc()
    {
        if (Preview) return false;
        var before = Sdc;
        Sdc = ProfileStatus.Current();
        return before != Sdc;
    }
    public event Action? Updated;
    public event Action<string>? Error;
    public event Action<string>? Notice;
    public Func<bool> Visible { get; set; } = () => true;
    public Queue<int> CpuHistory { get; } = [];
    public Queue<int> RamHistory { get; } = [];
    public bool FanPending => _fanPending;
    public ManagerState(bool preview = false)
    {
        Preview = preview;
        Settings = preview ? new() : SettingsFile.Load<ManagerSettings>(SettingsPath, s => s.Validate(), Suite.Log);
        if (preview) return;
        _timer.Tick += (_, _) => { if (Visible()) Poll(); };
        _save.Tick += (_, _) => Save();
        _display.Tick += (_, _) => ApplyDisplay();
        _timer.Start();
    }

    internal ManagerState(DeckModel model, SystemReadings sample, string? activeProfile) : this(true)
    {
        Model = model;
        Current = sample;
        Sdc = activeProfile == null ? null : new() { Profile = activeProfile, Controller = "PS5 DualSense", Output = OutputKind.DualSense,
            Automatic = true, Connected = true, SdcMouse = true, Haptics = 80, Game = "ULTRAKILL" };
    }

    public void Changed()
    {
        if (Preview) return;
        _dirty = true; _save.Stop(); _save.Start();
    }

    private void Save()
    {
        _save.Stop();
        if (!_dirty || Preview) return;
        try { SettingsFile.Save(SettingsPath, Settings); _dirty = false; }
        catch (Exception ex) { Error?.Invoke(ex.Message); }
    }

    public async void Poll()
    {
        if (_reading || _disposed) return;
        _reading = true;
        try
        {
            int revision = _revision;
            var result = await Task.Run(_hardware.Read);
            if (_disposed || revision != _revision) return;
            if (_writing || _displayPending) result = result with { Brightness = Current.Brightness };
            Current = result;
            ReadSdc();
            Record(CpuHistory, Current.Cpu); Record(RamHistory, Current.Memory);
            Updated?.Invoke();
        }
        catch (Exception ex) { Suite.Log("Readings. " + ex.Message); }
        finally { _reading = false; }
    }

    private static void Record(Queue<int> samples, int? value)
    {
        if (!value.HasValue) return;
        if (samples.Count >= 48) samples.Dequeue();
        samples.Enqueue(value.Value);
    }

    public void ChangeVolume(int? level, bool? mute = null)
    {
        if (Preview || Current.Volume == null) return;
        try
        {
            _hardware.SetVolume(level, mute);
            _revision++;
            Current = Current with { Volume = level ?? Current.Volume, Muted = mute ?? Current.Muted };
            Updated?.Invoke();
        }
        catch (Exception ex) { Error?.Invoke("Audio unavailable. " + ex.Message); }
    }

    public void ChangeBrightness(int level)
    {
        if (Preview || Current.Brightness == null) return;
        _revision++;
        _level = level; _displayPending = true;
        Current = Current with { Brightness = level };
        _display.Stop(); _display.Start(); Updated?.Invoke();
    }

    private async void ApplyDisplay()
    {
        _display.Stop();
        if (_writing || !_displayPending) return;
        _writing = true;
        try
        {
            do
            {
                int value = _level;
                _displayPending = false;
                await Task.Run(() => _hardware.SetBrightness(value));
            } while (_displayPending && !_disposed);
        }
        catch (Exception ex) { Error?.Invoke("Brightness unavailable. " + ex.Message); }
        finally { _writing = false; }
    }

    public void ChangePower(PowerMode mode)
    {
        if (Preview || Current.Power == null) return;
        try
        {
            Hardware.SetPower(mode);
            _revision++;
            Current = Current with { Power = mode }; Updated?.Invoke();
        }
        catch (Exception ex) { Error?.Invoke(ex.Message); }
    }

    public async void ChangeFan(FanMode mode)
    {
        if (Preview || !IsDeck || _fanPending || Current.Fan == null) return;
        _fanPending = true;
        try
        {
            Updated?.Invoke();
            await Cooling.SetAsync(mode);
            _revision++;
            Current = Current with { Fan = Cooling.Read() };
            Notice?.Invoke("Fan Control confirmed " + FanName(mode) + ".");
        }
        catch (UnauthorizedAccessException) { Error?.Invoke("Fan Control blocked the request. Choose the mode directly from its tray menu."); }
        catch (Exception ex) { Error?.Invoke(ex.Message); }
        finally { _fanPending = false; Updated?.Invoke(); }
    }

    public static string FanName(FanMode? mode) => mode switch
    {
        FanMode.Firmware => "Firmware", FanMode.SteamOS => "SteamOS", FanMode.Maximum => "Maximum",
        FanMode.Silent => "Silent", _ => "Provider offline"
    };

    public void Dispose()
    {
        _disposed = true;
        _timer.Stop(); _display.Stop(); Save();
    }
}
