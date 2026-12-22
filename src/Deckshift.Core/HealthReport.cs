namespace Deckshift.Core;

public static class HealthReport
{
    public static string Describe(InputFinding finding) => finding switch
    {
        InputFinding.Connection => "Repeated input interruptions",
        InputFinding.Feedback => "Haptic output errors",
        InputFinding.WindowsOutput => "Windows input delivery errors",
        InputFinding.ContactBounce => "Brief button dropouts",
        InputFinding.PointerJumps => "Trackpad jumps filtered",
        InputFinding.SampleGaps => "Input sampling gaps",
        InputFinding.MixedOutput => "Simultaneous keyboard and gamepad output",
        _ => "Input diagnostics"
    };
}
