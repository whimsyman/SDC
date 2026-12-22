using System.Windows.Threading;

namespace Deckshift;

internal sealed partial class ControllerWindow
{
    private void MeasureJitter()
    {
        if (_config.Source.External || !_state.Connected || !_state.Active)
        {
            Toast("Connect the built-in Deck controls and resume SDC to measure jitter.", true);
            return;
        }
        var text = Note("Rest your thumb lightly on the right trackpad. Keep it still and leave the right stick centered.", 15);
        var bar = new ProgressBar { Height = 7, Maximum = 100 };
        var action = Btn("Start measurement", () => { }, "target", true);
        PointerMeasurement? result = null;
        action.Click += (_, _) =>
        {
            if (result is PointerMeasurement m)
            {
                var mouse = Profile.PointerOverride ?? _config.Pointer;
                mouse.Stability = m.Stability;
                mouse.StickCenter = m.StickCenter;
                Changed(true);
                Toast("Pointer settings saved. Game stick deadzones are unchanged.");
                return;
            }
            var sampler = new PointerCalibration();
            long started = Environment.TickCount64, first = 0, last = 0;
            action.IsEnabled = false;
            bar.Value = 0;
            text.Text = "Rest your thumb on the right pad without pressing. Release the right stick.";
            _calibrationTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(25) };
            _calibrationTimer.Tick += (_, _) =>
            {
                long now = Environment.TickCount64;
                if (!_state.Active || now - _state.Updated > 300)
                {
                    Dismiss(); Toast("Measurement stopped. The Deck disconnected.", true); return;
                }
                bool down = _state.Raw.Has(DeckButton.RightPadTouch) && !_state.Raw.Has(DeckButton.RightPadClick);
                if (down && first == 0) first = now;
                if (down && now - first >= 450 && last != _state.Updated)
                {
                    last = _state.Updated;
                    sampler.Add(_config.ActiveZero.Apply(_state.Raw));
                    text.Text = $"Keep still for two seconds.   {sampler.Count} samples";
                    bar.Value = sampler.Count * 100d / 68;
                }
                if (now - started < 12000 && sampler.Count < 68 && (first == 0 || down)) return;
                _calibrationTimer?.Stop();
                _calibrationTimer = null;
                result = down && sampler.Count >= 68 ? sampler.Measure() : null;
                action.IsEnabled = true;
                action.Content = result == null ? "Try again" : "Apply settings";
                action.Named((string)action.Content);
                text.Text = result is PointerMeasurement measured
                    ? $"Suggested noise rejection {measured.Stability}% and mouse stick deadzone {measured.StickCenter}%. Measured {measured.Samples} samples. Only pointer settings will change."
                    : "Too much movement or too few samples. Hold a light, steady touch until the bar fills.";
            };
            _calibrationTimer.Start();
        };
        Sheet("Measure pointer jitter", Stack(text, bar.MarginOf(0, 18, 0, 20),
            Row(action, Btn("Cancel", Dismiss, ghost: true).MarginOf(10))), 500);
    }
}
