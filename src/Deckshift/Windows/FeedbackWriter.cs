namespace Deckshift.Windows;

// A slow feature write must not stall input or make the pointer jump. One worker serializes
// firmware refreshes with motor commands. Bound the queue to the latest state, plus one click.
internal sealed class FeedbackWriter : IDisposable
{
    private readonly IDeckConnection _device;
    private readonly Thread _worker;
    private readonly object _lock = new();
    private HapticCommand _motor, _pulse;
    private bool _watchdog, _stop;
    private volatile string? _error;
    private volatile string? _lostOwnership;
    private volatile bool _motorFallback;
    private volatile bool _pulseFallback;
    public bool MotorFallback => _motorFallback;
    public bool PulseFallback => _pulseFallback;
    public string? Error => _error;

    public FeedbackWriter(IDeckConnection device)
    {
        _device = device;
        if (_device.IsDeck) Claim();
        _worker = new Thread(Work) { Name = "SDC feedback", IsBackground = true };
        _worker.Start();
    }

    private void Claim()
    {
        _device.Write(DeckProtocol.ClearDesktopButtons());
        _device.Write(DeckProtocol.DisableDesktopMouse());
    }

    public void Post(HapticCommand command, bool refresh)
    {
        if (_lostOwnership != null) throw new IOException("Deck control lost. " + _lostOwnership);
        if (command.Write == FeedbackWrite.None && !refresh) return;
        lock (_lock)
        {
            _watchdog |= refresh;
            if (command.Write == FeedbackWrite.Rumble)
            {
                _motor = command;
                _pulse = default;
            }
            else if (command.Write == FeedbackWrite.Pulse)
            {
                if (_pulse.Write == FeedbackWrite.None || _pulse.Tick || !command.Tick) _pulse = command;
            }
            Monitor.Pulse(_lock);
        }
    }

    private void Work()
    {
        bool enabled = false;
        long nextAttempt = 0;
        while (true)
        {
            HapticCommand command;
            bool refresh;
            lock (_lock)
            {
                while (!_stop && !_watchdog && _motor.Write == FeedbackWrite.None && _pulse.Write == FeedbackWrite.None)
                    Monitor.Wait(_lock);
                if (_stop) return;
                refresh = _watchdog;
                _watchdog = false;
                if (_motor.Write != FeedbackWrite.None)
                {
                    command = _motor;
                    _motor = default;
                }
                else
                {
                    command = _pulse;
                    _pulse = default;
                }
            }
            if (refresh && _device.IsDeck)
            {
                try { Claim(); }
                catch (Exception e) { _lostOwnership = e.Message; return; }
            }
            if (command.Write == FeedbackWrite.None || command.Levels.Active && Environment.TickCount64 < nextAttempt)
                continue;
            if (_device.IsDeck && !enabled && command.Levels.Active)
            {
                enabled = true;
                try { _device.Write(DeckProtocol.EnableHaptics()); }
                catch (Exception e) { Suite.Log("Deck declined haptics setting. Trying standard output. " + e.Message); }
            }
            try
            {
                var (left, right) = command.Levels;
                if (command.Write == FeedbackWrite.Pulse && left > 0 && right > 0 && left != right)
                {
                    // The "both" pulse has one gain. Preserve independent per-side strength.
                    _device.SendFeedback(command with { Levels = new(left, 0) });
                    _device.SendFeedback(command with { Levels = new(0, right) });
                }
                else _device.SendFeedback(command);
                if (command.Levels.Active) _error = null;
            }
            catch (Exception ex)
            {
                // A controller that rejects pulses may still accept motor reports.
                bool retryPulse = _device.IsDeck && command.Write == FeedbackWrite.Rumble && command.Levels.Active && !_motorFallback;
                if (command.Write == FeedbackWrite.Pulse) _motorFallback = true;
                else if (retryPulse) _pulseFallback = true;
                else if (!_pulseFallback || _motorFallback) nextAttempt = Environment.TickCount64 + 1200;
                if (_error == null) Suite.Log("Haptic output. " + ex.Message);
                _error = command.Write == FeedbackWrite.Pulse
                    ? "Pulse rejected. Using motor taps on the next press."
                    : retryPulse ? "Rumble rejected. Trying trackpad pulses." : "Feedback failed. Reconnect the controller or retry.";
            }
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _stop = true;
            Monitor.Pulse(_lock);
        }
        _worker.Join();
    }
}
