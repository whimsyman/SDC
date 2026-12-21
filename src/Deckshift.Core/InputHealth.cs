using System.Numerics;

namespace Deckshift.Core;

public enum InputFinding { None, ContactBounce, PointerJumps, SampleGaps, Connection, Feedback, WindowsOutput, MixedOutput }

// Only counters and a fixed set of categories can leave the input thread.
// No names, executable paths, key codes, event history or device identifiers.
public readonly record struct InputHealth
{
    public long Samples { get; init; }
    public int RawFace { get; init; }
    public int SentFace { get; init; }
    public int RawDpad { get; init; }
    public int SentDpad { get; init; }
    public int MergedButtons { get; init; }
    public int MergedDpad { get; init; }
    public int Jumps { get; init; }
    public int Gaps { get; init; }
    public int Interruptions { get; init; }
    public int FeedbackErrors { get; init; }
    public int WindowsErrors { get; init; }
    public int Mixed { get; init; }
    public int GameRumbles { get; init; }
    public int Handoffs { get; init; }
    public int HandedPresses { get; init; }
    public int GuardedTouches { get; init; }
    public InputRoute? LastRoute { get; init; }
    public OutputKind? LastOutput { get; init; }
    public bool SteamContext { get; init; }
    public bool External { get; init; }

    public InputFinding Finding =>
        Interruptions >= 3 ? InputFinding.Connection :
        FeedbackErrors >= 2 ? InputFinding.Feedback :
        WindowsErrors >= 3 ? InputFinding.WindowsOutput :
        MergedButtons + MergedDpad >= 3 ? InputFinding.ContactBounce :
        Jumps >= 6 ? InputFinding.PointerJumps :
        Gaps >= 8 ? InputFinding.SampleGaps :
        Mixed >= 3 ? InputFinding.MixedOutput : InputFinding.None;
}

public sealed class InputMeter
{
    private const PadButtons Direction = PadButtons.Left | PadButtons.Right | PadButtons.Up | PadButtons.Down;
    private const PadButtons Face = PadButtons.A | PadButtons.B | PadButtons.X | PadButtons.Y;
    private DeckButton _previous;
    private PadButtons _sent;
    private bool _handoff, _rumbling, _feedbackFailed, _blocked, _mixed;
    public InputHealth Totals { get; private set; }

    public void Interrupted() => Totals = Totals with { Interruptions = Totals.Interruptions + 1 };

    public void BeginSession()
    {
        _previous = 0;
        _sent = 0;
        _handoff = _rumbling = _feedbackFailed = _blocked = _mixed = false;
    }

    public void Sample(in DeckState raw, in MappedFrame output, Profile profile, InputRoute route,
        bool game, bool steamContext, bool external, bool gap, int rejoined, bool dpadJoined,
        bool rumbling, bool feedbackFailed, bool blocked)
    {
        var h = Totals;
        var rising = raw.Buttons & ~_previous;
        _previous = raw.Buttons;
        var downs = game ? output.Buttons & ~_sent : 0;
        _sent = game ? output.Buttons : 0;
        bool steam = route.Steam();
        bool mixed = game && output.Buttons != 0 && output.Keys != default;
        bool guarded = game && profile.GuardPadTouches && !profile.Touchpad &&
            ((rising & DeckButton.LeftPadTouch) != 0 && profile.LeftPad.Mode == PadMode.Automatic ||
             (rising & DeckButton.RightPadTouch) != 0 && profile.RightPad.Mode == PadMode.Automatic);
        int face = BitOperations.PopCount((ulong)(rising & ButtonFilter.Face));
        int dpad = BitOperations.PopCount((ulong)(rising & DirectionFilter.Mask));
        if ((game || steam) && (face + dpad != 0 || downs != 0 || h.LastRoute == null || steam && !_handoff))
            h = h with { LastRoute = route, LastOutput = steam ? OutputKind.SteamInput : profile.Output,
                SteamContext = steamContext, External = external };
        Totals = h with
        {
            Samples = h.Samples + 1,
            RawFace = h.RawFace + (game ? face : 0), RawDpad = h.RawDpad + (game ? dpad : 0),
            SentFace = h.SentFace + BitOperations.PopCount((uint)(downs & Face)),
            SentDpad = h.SentDpad + BitOperations.PopCount((uint)(downs & Direction)),
            MergedButtons = h.MergedButtons + rejoined, MergedDpad = h.MergedDpad + (dpadJoined ? 1 : 0),
            Jumps = h.Jumps + (output.RejectedJump ? 1 : 0), Gaps = h.Gaps + (gap ? 1 : 0),
            Mixed = h.Mixed + (mixed && !_mixed ? 1 : 0),
            FeedbackErrors = h.FeedbackErrors + (feedbackFailed && !_feedbackFailed ? 1 : 0),
            WindowsErrors = h.WindowsErrors + (blocked && !_blocked ? 1 : 0),
            GameRumbles = h.GameRumbles + (rumbling && !_rumbling ? 1 : 0),
            Handoffs = h.Handoffs + (steam && !_handoff ? 1 : 0),
            HandedPresses = h.HandedPresses + (steam ? face + dpad : 0),
            GuardedTouches = h.GuardedTouches + (guarded ? 1 : 0)
        };
        _handoff = steam;
        _rumbling = rumbling;
        _feedbackFailed = feedbackFailed;
        _blocked = blocked;
        _mixed = mixed;
    }
}
