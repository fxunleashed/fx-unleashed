using System;
using User.FXProRpmSync;
using static FeatureTests;

/// <summary>
/// The gaps in long screen bursts for the wheel's button reports (FxHostScreen.ReportGapMs): when the next packet waits
/// for a report. The wait itself needs the wheel.
/// </summary>
static class ScreenPacingTests
{
    public static void Run()
    {
        long ms = TimeSpan.TicksPerMillisecond, now = DateTime.UtcNow.Ticks;
        Check("screen pacing: a recent report, the packet goes", !FxHostScreen.ShouldWaitForReport(now, now - 5 * ms));
        Check("screen pacing: no report for 20 ms, the packet waits for one", FxHostScreen.ShouldWaitForReport(now, now - 20 * ms));
        Check("screen pacing: reports gone for good (stuck, unplugged), no waiting", !FxHostScreen.ShouldWaitForReport(now, now - 150 * ms));
        Check("screen pacing: no reader (0), no waiting", !FxHostScreen.ShouldWaitForReport(now, 0));
        int keep = FxHostScreen.ReportGapMs;
        FxHostScreen.ReportGapMs = 0;
        Check("screen pacing: off at 0", !FxHostScreen.ShouldWaitForReport(now, now - 30 * ms));
        FxHostScreen.ReportGapMs = keep;
    }
}
