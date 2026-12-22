using System.Numerics;

namespace Deckshift.Core;

/// <summary>How often and how long one control was used. Order and time of day are never kept.</summary>
public readonly record struct ButtonUse(int Presses, int AverageMs, int Short, int Repeats);

/// <summary>How far a stick sits from its center at rest, and how far it was pushed. In percent.</summary>
public readonly record struct StickUse(int Rest, int RestMost, int Reach);

public sealed record ControlUse
{
    public Dictionary<string, ButtonUse> Buttons { get; init; } = [];
    public StickUse LeftStick { get; init; }
    public StickUse RightStick { get; init; }
    public int LeftTrigger { get; init; }
    public int RightTrigger { get; init; }
    public double Minutes { get; init; }
    [System.Text.Json.Serialization.JsonIgnore] public bool Any => Buttons.Count > 0;
}

/// <summary>Totals for each control on the Deck. The input thread writes, then hands the whole meter over.</summary>
public sealed class PressMeter
{
    // Shorter presses are hard to do on purpose, and a second press this soon is often a double.
    public const int ShortMs = 35, RepeatMs = 90;
    private const float Resting = .22f;
    private static readonly DeckButton[] Tracked = [.. Enum.GetValues<DeckButton>().Where(b => b != DeckButton.None)];
    private readonly int[] _presses = new int[Tracked.Length], _short = new int[Tracked.Length], _repeats = new int[Tracked.Length];
    private readonly long[] _held = new long[Tracked.Length], _down = new long[Tracked.Length], _up = new long[Tracked.Length];
    private DeckButton _previous;
    private double _seconds, _leftSum, _rightSum;
    private long _leftCount, _rightCount;
    private float _leftMost, _rightMost, _leftReach, _rightReach, _leftTrigger, _rightTrigger;
    private bool _started;

    public void Sample(in DeckState state, long now, float seconds)
    {
        var buttons = state.Buttons;
        // Whatever was already down when counting began has no known start.
        if (!_started) { _started = true; _previous = buttons; }
        var changed = buttons ^ _previous;
        if (changed != 0)
            for (int i = 0; i < Tracked.Length; i++)
            {
                if ((changed & Tracked[i]) == 0) continue;
                if ((buttons & Tracked[i]) != 0)
                {
                    _presses[i]++;
                    if (_up[i] != 0 && now - _up[i] < RepeatMs) _repeats[i]++;
                    _down[i] = now;
                }
                else if (_down[i] != 0)
                {
                    long held = now - _down[i];
                    _held[i] += held;
                    if (held < ShortMs) _short[i]++;
                    _up[i] = now;
                    _down[i] = 0;
                }
            }
        _previous = buttons;
        _seconds += Math.Clamp(seconds, 0, 1);
        Stick(state.LeftStick, (buttons & DeckButton.LeftStickTouch) != 0, ref _leftSum, ref _leftCount, ref _leftMost, ref _leftReach);
        Stick(state.RightStick, (buttons & DeckButton.RightStickTouch) != 0, ref _rightSum, ref _rightCount, ref _rightMost, ref _rightReach);
        _leftTrigger = Math.Max(_leftTrigger, state.LeftTrigger);
        _rightTrigger = Math.Max(_rightTrigger, state.RightTrigger);
    }

    private static void Stick(Vector2 at, bool touched, ref double sum, ref long count, ref float most, ref float reach)
    {
        float length = at.Length();
        reach = Math.Max(reach, length);
        if (touched || length > Resting) return;
        sum += length;
        count++;
        most = Math.Max(most, length);
    }

    public ControlUse Read()
    {
        static int Percent(double value) => (int)Math.Round(Math.Clamp(value, 0, 1.5) * 100);
        var used = new Dictionary<string, ButtonUse>();
        for (int i = 0; i < Tracked.Length; i++)
            if (_presses[i] > 0)
            {
                int finished = Math.Max(1, _presses[i] - (_down[i] != 0 ? 1 : 0));
                used[Tracked[i].ToString()] = new(_presses[i], (int)Math.Min(_held[i] / finished, 60000), _short[i], _repeats[i]);
            }
        return new()
        {
            Buttons = used, Minutes = Math.Round(_seconds / 60, 2),
            LeftStick = new(Percent(_leftCount == 0 ? 0 : _leftSum / _leftCount), Percent(_leftMost), Percent(_leftReach)),
            RightStick = new(Percent(_rightCount == 0 ? 0 : _rightSum / _rightCount), Percent(_rightMost), Percent(_rightReach)),
            LeftTrigger = Percent(_leftTrigger), RightTrigger = Percent(_rightTrigger)
        };
    }
}

/// <summary>Where the controls went while they were counted.</summary>
public readonly record struct UsagePlace(string Game, OutputKind Output, InputRoute Route, bool Automatic);

public sealed record GameUse
{
    public required string Game { get; init; }
    public required string Output { get; init; }
    public required string Route { get; init; }
    public bool Automatic { get; init; }
    public required ControlUse Controls { get; init; }
    public Dictionary<string, int> Counters { get; init; } = [];
}

/// <summary>Adds up the pieces for one game until the next report.</summary>
public sealed class UsageLog
{
    private readonly Dictionary<UsagePlace, GameUse> _games = [];
    public bool Empty => _games.Count == 0;

    public void Add(UsagePlace place, ControlUse use, in InputHealth before, in InputHealth after)
    {
        if (!use.Any && use.Minutes < .5) return;
        var counters = Difference(before, after);
        if (!_games.TryGetValue(place, out var old))
        {
            if (_games.Count < 40)
                _games[place] = new() { Game = place.Game, Output = place.Output.ToString(), Route = place.Route.ToString(), Automatic = place.Automatic, Controls = use, Counters = counters };
            return;
        }
        foreach (var (name, value) in old.Counters) counters[name] = counters.GetValueOrDefault(name) + value;
        _games[place] = old with { Controls = Join(old.Controls, use), Counters = counters };
    }

    public List<GameUse> Take()
    {
        var all = _games.Values.OrderByDescending(g => g.Controls.Minutes).ToList();
        _games.Clear();
        return all;
    }

    private static ControlUse Join(ControlUse a, ControlUse b)
    {
        var buttons = new Dictionary<string, ButtonUse>(a.Buttons);
        foreach (var (name, use) in b.Buttons)
        {
            var old = buttons.GetValueOrDefault(name);
            int presses = old.Presses + use.Presses;
            buttons[name] = new(presses, (int)(((long)old.AverageMs * old.Presses + (long)use.AverageMs * use.Presses) / presses),
                old.Short + use.Short, old.Repeats + use.Repeats);
        }
        double minutes = a.Minutes + b.Minutes;
        StickUse Stick(StickUse x, StickUse y) => new(minutes <= 0 ? x.Rest : (int)Math.Round((x.Rest * a.Minutes + y.Rest * b.Minutes) / minutes),
            Math.Max(x.RestMost, y.RestMost), Math.Max(x.Reach, y.Reach));
        return new()
        {
            Buttons = buttons, Minutes = Math.Round(minutes, 2),
            LeftStick = Stick(a.LeftStick, b.LeftStick), RightStick = Stick(a.RightStick, b.RightStick),
            LeftTrigger = Math.Max(a.LeftTrigger, b.LeftTrigger), RightTrigger = Math.Max(a.RightTrigger, b.RightTrigger)
        };
    }

    private static Dictionary<string, int> Difference(in InputHealth a, in InputHealth b)
    {
        var counters = new Dictionary<string, int>();
        // The player can reset the counts, which makes them smaller than before.
        void Put(string name, int before, int after)
        {
            int value = after >= before ? after - before : after;
            if (value > 0) counters[name] = value;
        }
        Put("physicalFace", a.RawFace, b.RawFace); Put("sentFace", a.SentFace, b.SentFace);
        Put("physicalDpad", a.RawDpad, b.RawDpad); Put("sentDpad", a.SentDpad, b.SentDpad);
        Put("dropouts", a.MergedButtons + a.MergedDpad, b.MergedButtons + b.MergedDpad);
        Put("padJumps", a.Jumps, b.Jumps); Put("gaps", a.Gaps, b.Gaps);
        Put("interruptions", a.Interruptions, b.Interruptions); Put("hapticErrors", a.FeedbackErrors, b.FeedbackErrors);
        Put("windowsErrors", a.WindowsErrors, b.WindowsErrors); Put("mixed", a.Mixed, b.Mixed);
        Put("rumbles", a.GameRumbles, b.GameRumbles); Put("steamHandoffs", a.Handoffs, b.Handoffs);
        Put("ignoredTouches", a.GuardedTouches, b.GuardedTouches);
        return counters;
    }
}
