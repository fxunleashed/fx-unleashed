using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.Linq;

namespace User.FXProRpmSync
{
    /// <summary>
    /// How a dash behaves on the wheel over a demo lap, measured on a simulated screen: USB traffic against the screen's
    /// 25 KB/s, flashes (a pixel that shows something else for a moment within one update: text wiped and drawn again),
    /// and whether the incremental drawing ends where a full redraw of the same values does. `fxdash verify`,
    /// `POST /api/verify`.
    /// </summary>
    public sealed class VerifyResult
    {
        public bool Ok;
        public List<string> Problems = new List<string>();
        public double Seconds;
        public int Updates;
        public const int BudgetBytesPerSecond = 25000;
        public int AvgBytesPerSecond, WorstSecondBytes;
        /// <summary>Updates in which some pixel flashed (pop-ups appearing or going not counted).</summary>
        public int FlashingUpdates;
        /// <summary>Updates in which a pop-up appeared or went (their box and text are drawn one after the other).</summary>
        public int PopupUpdates;
        public List<VerifyFlash> Flashes = new List<VerifyFlash>();
        /// <summary>The elements that send the most, with what they send per second (including what they make redraw).</summary>
        public List<VerifyTraffic> Traffic = new List<VerifyTraffic>();
        /// <summary>Every second of the run: the bytes sent and what sent the most in it.</summary>
        public List<VerifySecond> Timeline = new List<VerifySecond>();
        /// <summary>The busiest second: when, and what sent the most in it (bytes).</summary>
        public double WorstSecondAt;
        public Dictionary<string, long> WorstSecondBy = new Dictionary<string, long>();
        /// <summary>null when every checked update matched a full redraw; else when and where it first didn't.</summary>
        public string RedrawMismatch;
        /// <summary>Dashes with pages: how many flips the run made (every PageEvery seconds) and the biggest one's bytes.</summary>
        public int PageFlips, WorstPageFlipBytes;
        public double PageEvery;
        /// <summary>Elements with a condition that came up or went (overlays, warnings, pages), and what that update sent
        /// (the first 300): where a busy second comes from.</summary>
        public List<VerifyEvent> Events = new List<VerifyEvent>();
        /// <summary>With the overlay sweep (Run's `overlays`): each overlay (a set of conditions some elements share) shown
        /// in turn over the running demo, on every page: what showing and hiding it sends, and flashes while it shows.</summary>
        public List<VerifyOverlay> Overlays;
        /// <summary>With `demo` (as the wheel's demo: the lap with the overlays taking turns): updates where something came or
        /// went and pixels outside what changed flashed (drawn over, then put back), and the slowest such updates.</summary>
        public List<VerifyChange> ChangeFlashes, SlowChanges;
        /// <summary>What drawing the dash from scratch sends (static layer and first values): what loading it takes.</summary>
        public int FullDrawBytes;
        /// <summary>Updates were sent as whole frames (FrameHold: what the plugin does), so only what a frame ends on is
        /// ever shown. False: each command shown as it comes (before frames were held; `--no-hold`).</summary>
        public bool HeldFrames;
        /// <summary>The rate the dash was run at (its FrameRate: 10, 15, 30 or 60 updates a second), and how many of its
        /// updates went out as held frames (the screen shows 45 a second clean, not 60: FrameHold).</summary>
        public int FrameRate; public long HeldUpdates;
        /// <summary>How long the slowest update took to reach the panel (sending it at 25 KB/s, or the screen drawing it,
        /// whichever is longer), when, and what sent the most in it. The dash updates every 100 ms: a frame over that
        /// holds up the next one.</summary>
        public int WorstFrameMs; public double WorstFrameAt; public Dictionary<string, long> WorstFrameBy = new Dictionary<string, long>();
        /// <summary>The same for updates in which nothing came or went (plain driving: values, bars, colours).</summary>
        public int WorstDrivingFrameMs; public double WorstDrivingFrameAt;
        /// <summary>Updates that took over 100 ms (the next one is late), and how many of those while nothing came or went.</summary>
        public int LateFrames, LateDrivingFrames;
        /// <summary>Frames a second over the run (10 when every update is on time) and in its worst second.</summary>
        public double Fps, WorstSecondFps;
        /// <summary>From an update's start to the screen being done with it, averaged over the updates that drew
        /// something (what build 11's screen gate measures on the wheel: `/api/wheel/frames?probe=1`).</summary>
        public double AvgDrawnFrameMs;
        /// <summary>The share of the run the screen itself was busy drawing (pictures from its RAM drive and smoothed
        /// shapes cost time, not bytes).</summary>
        public double ScreenBusyPercent;
        /// <summary>The slowest updates: when, how long, what came or went in them and what sent the most.</summary>
        public List<VerifyFrame> SlowFrames = new List<VerifyFrame>();
        /// <summary>Elements drawn again though they hadn't changed, because of another one: `By` was drawn under them or
        /// went from under or over them. The usual reason for traffic nobody expects (a gear redrawn at every step of the
        /// rev bar behind it). Most bytes first.</summary>
        public List<VerifyForced> Forced = new List<VerifyForced>();
        /// <summary>The frame budget at work (DashRenderer.FrameBudgetBytes): values whose changes had to wait for their
        /// turn, with how often they changed and how often they were drawn. Not a fault: it keeps a busy dash at 10 frames
        /// a second. A value shown much less often than it changes is where traffic can be saved (fewer decimals, a
        /// plainer background, what Forced names).</summary>
        public List<VerifyGoverned> Budgeted = new List<VerifyGoverned>();
        public int FrameBudgetBytes;
        /// <summary>The run's bytes by kind of command (fill, xstr, ramv, draw_h, cirs, ref_...), and how many of each.</summary>
        public Dictionary<string, long> BytesByCommand = new Dictionary<string, long>(), CountByCommand = new Dictionary<string, long>();
        /// <summary>Overlays that take over a second of the screen to come or go, but no more than drawing the dash from
        /// scratch (an overlay over most of the screen can't cost less): worth knowing, not a fault.</summary>
        public List<string> Notes = new List<string>();
    }

    public sealed class VerifyOverlay
    {
        public string Overlay, Conditions; public int Page, Elements, ShowBytes, HideBytes, ShowMs, HideMs, FlashingUpdates;
        /// <summary>What sent the most when it showed / went (bytes by element).</summary>
        public Dictionary<string, long> ShowBy, HideBy;
        public VerifyFlash Flash;
    }

    public sealed class VerifyFrame { public double Time; public int Ms, Bytes, SendMs, ScreenMs; public List<string> Changed = new List<string>(); public Dictionary<string, long> By = new Dictionary<string, long>(); }

    public sealed class VerifyGoverned { public string Element; public double ChangesPerSecond, DrawnPerSecond; }

    public sealed class VerifyForced { public string Redrawn, By; public double TimesPerSecond; public int BytesPerSecond; public string Overlap; }

    public sealed class VerifyEvent { public double Time; public int Bytes; public List<string> Shown = new List<string>(), Hidden = new List<string>(); }

    public sealed class VerifySecond { public double Second; public int Bytes; public Dictionary<string, long> By = new Dictionary<string, long>(); }

    public sealed class VerifyChange { public double Time; public int Bytes, Pixels; public string Box; public List<string> Changed = new List<string>(), At = new List<string>(); }

    public sealed class VerifyFlash { public double Time; public int Pixels; public string Box; public List<string> Elements = new List<string>(); }

    public sealed class VerifyTraffic { public string Element; public int BytesPerSecond; public double DrawsPerSecond; /// <summary>The screen's own drawing time for it, ms in each second.</summary>
        public double ScreenMsPerSecond; }

    public static class DashVerify
    {
        /// <summary>Runs the demo lap for `seconds` (the dash updated 10 times a second, as on the wheel).</summary>
        public static VerifyResult Run(DashDefinition d, int left = 10, int top = 20, double seconds = 120, int compareEvery = 10, bool tiles = false, bool overlays = false, bool demoShowcase = false)
        {
            var res = new VerifyResult { Seconds = seconds, HeldFrames = FrameHold.Enabled };
            var showcase = demoShowcase ? new OverlayShowcase(d) : null;
            if (demoShowcase) { res.ChangeFlashes = new List<VerifyChange>(); res.SlowChanges = new List<VerifyChange>(); }
            using (var screen = new WatchScreen())
            {
                var r = new DashRenderer(screen, d, left, top) { SimulatedTime = true };
                string current = "(start)";
                r.Trace = t => { if (t.StartsWith("#")) current = Trim(t, d); };
                screen.Owner = () => current;
                if (tiles) { r.EnableTiles(); r.UseTiles(true); } // as on a wheel with the RAM drive
                r.DrawAll();
                var demo = new UsbDemo(d) { BudgetMs = null };
                using (var counter = new WatchScreen())
                {
                    // the dash from scratch with its first values, on a screen of its own
                    var pr = new DashRenderer(counter, d, left, top) { SimulatedTime = true };
                    if (tiles) { pr.EnableTiles(); pr.UseTiles(true); }
                    pr.DrawAll(); pr.Update(new UsbDemo(d) { BudgetMs = null }.Step(0.1), 0.1);
                    res.FullDrawBytes = (int)counter.Bytes;
                }
                var bytesBy = new Dictionary<string, long>();
                var drawsBy = new Dictionary<string, int>();
                double screenFree = 0, showDue = -1, frameMsSum = 0; int frameCount = 0;
                double runClock = 0, secClock = 0; int secFrames = 0; // the wheel's clock: an update over 100 ms makes the next one late
                double busy0 = screen.DrawSeconds;
                screen.SecondsBy = new Dictionary<string, double>();
                r.DrawCounts = new Dictionary<DashElement, int>();
                r.Forced = new Dictionary<(int, int), (int, long)>();
                bool[] wasVis = null;
                int lastCompare = 0;
                r.Governed = new Dictionary<DashElement, (int, int)>();
                long start = screen.Bytes, secStart = screen.Bytes;
                var secBy = new Dictionary<string, long>();
                // the dash's own rate (DashDefinition.FrameRate): the simulated car in steps of 1/30 s (1/60 for a 60 fps dash)
                int rate = d.Rate, sps = rate > 30 ? 60 : 30, every = sps / rate;
                double period = 1.0 / rate;
                res.FrameRate = rate; res.WorstSecondFps = rate;
                int steps = (int)Math.Round(seconds * sps);
                // a dash with pages flips through them during the run (each page shown a few times), as a driver would
                int pages = d.FlipCount, page = 0;
                if (pages > 1) res.PageEvery = Math.Max(2, Math.Min(15, Math.Floor(seconds / (pages * 3))));
                double nextFlip = res.PageEvery;
                for (int k = 1; k <= steps; k++)
                {
                    var v = demo.Step(1.0 / sps);
                    if (k % every != 0) continue;
                    double now = k / (double)sps;
                    showcase?.Apply(v, now); // the wheel's demo: the overlays in turn
                    bool flip = pages > 1 && now >= nextFlip;
                    if (flip) { page = (page + 1) % pages; nextFlip += res.PageEvery; res.PageFlips++; }
                    DashPages.ShowFlip(v, d, page);
                    var vis = d.Elements.Select(e => e.Visible == null || e.Visible.All(c => v.Truthy(c) ?? (e.PreviewVisible ?? true))).ToArray();
                    bool popup = wasVis == null || vis.Where((x, i) => x != wasVis[i]).Any();
                    VerifyEvent ev = null;
                    if (wasVis != null && popup && res.Events.Count < 300)
                    {
                        ev = new VerifyEvent { Time = Math.Round(now, 2) };
                        for (int i = 0; i < vis.Length; i++)
                            if (vis[i] != wasVis[i]) (vis[i] ? ev.Shown : ev.Hidden).Add(Label(d, d.Elements[i]));
                        // a group (an overlay's box and its texts) is named by its first element and a count
                        ev.Shown = Group(ev.Shown); ev.Hidden = Group(ev.Hidden);
                        res.Events.Add(ev);
                    }
                    var wasPrev = wasVis;
                    wasVis = vis;
                    screen.Begin(bytesBy);
                    current = "(areas of elements that hid)";
                    int events = r.PopupEvents, overText = r.PictureOverTextEvents;
                    long before = screen.Bytes;
                    double send0 = screen.SendSeconds, draw0 = screen.DrawSeconds;
                    long presents0 = screen.Presents, atoms0 = screen.Atoms, reports0 = screen.ReportsSoFar();
                    var frameBy = new Dictionary<string, long>(bytesBy);
                    // diagnostics: FXDASH_TRACE_AT=<seconds> prints what the update at that time draws, and why
                    var traceAt = Environment.GetEnvironmentVariable("FXDASH_TRACE_AT");
                    // (or FROM-TO: every update between)
                    var span = traceAt?.Split('-');
                    bool tracing = traceAt != null && (span.Length == 2
                        ? now >= double.Parse(span[0], CultureInfo.InvariantCulture) && now <= double.Parse(span[1], CultureInfo.InvariantCulture)
                        : Math.Abs(now - double.Parse(traceAt, CultureInfo.InvariantCulture)) < 0.05);
                    if (tracing) Console.Error.WriteLine($"== {now:0.0}s");
                    var keepTrace = r.Trace;
                    if (tracing) { r.Trace = t => { keepTrace(t); Console.Error.WriteLine(t); }; screen.Echo = true; }
                    // the check against a full redraw needs everything up to date: taken at an update that held nothing
                    // back, or (a dash that always does) with the budget off for one update in 50
                    if (res.Updates - lastCompare >= 5 * rate || k + every > steps) r.Unbudgeted = true;
                    r.Update(v, now);
                    if (tracing) { r.Trace = keepTrace; screen.Echo = false; }
                    popup |= r.PopupEvents != events; // a pop-up element came up or went: drawn on purpose
                    popup |= r.PictureOverTextEvents != overText; // a big shape's picture over text, the text drawn again after it
                    // what the flip sends: not counted when an overlay came or went in the same update (a pop-up's end at the
                    // moment of a flip is that pop-up's cost, in the busiest second, not the page's)
                    bool alsoOverlay = wasPrev != null && Enumerable.Range(0, vis.Length).Any(i => vis[i] != wasPrev[i] && OverlayShowcase.Own(d.Elements[i]).Count > 0
                                                                                              && !(d.Elements[i].Visible ?? new List<string>()).Any(DashPages.IsPage));
                    if (flip && !alsoOverlay) res.WorstPageFlipBytes = Math.Max(res.WorstPageFlipBytes, (int)(screen.Bytes - before));
                    if (ev != null) ev.Bytes = (int)(screen.Bytes - before);
                    var flash = screen.End();
                    // how long the update takes to show: sent at the USB pace while the screen draws, whichever ends later
                    if (k > every)
                    {
                        double sendS = screen.SendSeconds - send0, drawS = screen.DrawSeconds - draw0, frameS = Math.Max(sendS, drawS);
                        // The screen's side as a timeline (runClock is this update's moment on the wheel's clock), as measured
                        // on the wheel with build 11 (ScreenModel.TimerSeconds): the update's bytes arrive a USB report at a
                        // time; an atom is carried out only once all of it is there. Every 16 ms the screen, when it has no
                        // command waiting and something was drawn, shows the frame: it waits for the panel's refresh and
                        // copies the frame, and takes nothing meanwhile. An update that arrives during that waits for it.
                        // The update is done when its last command is (that's when the next may go).
                        if (drawS > 0)
                        {
                            double usb = (screen.ReportsSoFar() - reports0) * ScreenModel.ReportSeconds;
                            bool atom = screen.Atoms > atoms0, shownOnDemand = screen.Presents > presents0;
                            double arrives = runClock + (atom ? usb : ScreenModel.ReportSeconds);
                            // the frame of what was drawn before: shown at the screen's 16 ms turn, if that came before this arrived
                            if (showDue >= 0 && showDue <= arrives)
                            {
                                screenFree = Math.Max(screenFree, Math.Ceiling(Math.Max(showDue, screenFree) / ScreenModel.PanelSeconds - 1e-9) * ScreenModel.PanelSeconds + ScreenModel.CopySeconds);
                                showDue = -1;
                            }
                            double begins = Math.Max(arrives, screenFree);
                            double end = Math.Max(begins + drawS, atom ? 0 : runClock + usb);
                            frameS = end - runClock + ScreenModel.TurnaroundSeconds;
                            screenFree = end;
                            // (what this one drew is shown at the next 16 ms turn after it's done; a frame shown on demand already is)
                            showDue = shownOnDemand ? -1 : Math.Ceiling(end / ScreenModel.TimerSeconds - 1e-9) * ScreenModel.TimerSeconds;
                            frameMsSum += frameS * 1000; frameCount++;
                        }
                        int ms = (int)Math.Round(frameS * 1000);
                        bool cameOrWent = wasPrev != null && Enumerable.Range(0, vis.Length).Any(i => vis[i] != wasPrev[i]);
                        cameOrWent |= r.PopupEvents != events || flip;
                        double step = Math.Max(period, frameS);
                        runClock += step; secClock += step; secFrames++;
                        if (secClock >= 1) { res.WorstSecondFps = Math.Min(res.WorstSecondFps, Math.Round(secFrames / secClock, 1)); secClock = 0; secFrames = 0; }
                        bool late = frameS > period * 1.05;
                        if (late) { res.LateFrames++; if (!cameOrWent) res.LateDrivingFrames++; }
                        Dictionary<string, long> By() => bytesBy.Select(kv => (kv.Key, V: kv.Value - (frameBy.TryGetValue(kv.Key, out var b2) ? b2 : 0))).Where(x => x.V > 0)
                            .OrderByDescending(x => x.V).Take(4).ToDictionary(x => x.Key, x => x.V);
                        if (ms > res.WorstFrameMs) { res.WorstFrameMs = ms; res.WorstFrameAt = Math.Round(now, 2); res.WorstFrameBy = By(); }
                        if (!cameOrWent && ms > res.WorstDrivingFrameMs) { res.WorstDrivingFrameMs = ms; res.WorstDrivingFrameAt = Math.Round(now, 2); }
                        if (late && (res.SlowFrames.Count < 12 || ms > res.SlowFrames.Min(f => f.Ms)))
                        {
                            if (res.SlowFrames.Count >= 12) res.SlowFrames.Remove(res.SlowFrames.OrderBy(f => f.Ms).First());
                            res.SlowFrames.Add(new VerifyFrame
                            {
                                Time = Math.Round(now, 2), Ms = ms, Bytes = (int)(screen.Bytes - before), SendMs = (int)Math.Round(sendS * 1000), ScreenMs = (int)Math.Round(drawS * 1000), By = By(),
                                Changed = wasPrev == null ? new List<string>() : Group(Enumerable.Range(0, vis.Length).Where(i => vis[i] != wasPrev[i]).Select(i => (vis[i] ? "+" : "-") + Label(d, d.Elements[i])).ToList()),
                            });
                        }
                    }
                    if (showcase != null && popup && wasPrev != null)
                    {
                        // what changed: the boxes of the elements that came or went; a pixel outside them that flashed is a redraw
                        var changed = Enumerable.Range(0, vis.Length).Where(i => vis[i] != wasPrev[i]).ToList();
                        var boxes = changed.Select(i => new Rectangle(d.Elements[i].X + left, d.Elements[i].Y + top, d.Elements[i].W, d.Elements[i].H)).ToList();
                        var outside = flash.Points.Where(pt => !boxes.Any(b => b.Contains(pt))).ToList();
                        var names = Group(changed.Select(i => (vis[i] ? "+" : "-") + Label(d, d.Elements[i])).ToList());
                        int bytes = (int)(screen.Bytes - before);
                        if (outside.Count > 0 && res.ChangeFlashes.Count < 40)
                        {
                            var box = outside.Aggregate(Rectangle.Empty, (a, pt) => a.IsEmpty ? new Rectangle(pt, new Size(1, 1)) : Rectangle.Union(a, new Rectangle(pt, new Size(1, 1))));
                            res.ChangeFlashes.Add(new VerifyChange { Time = Math.Round(now, 2), Bytes = bytes, Pixels = outside.Count, Box = Rect(box, left, top), Changed = names,
                                At = outside.Select(pt => ElementAt(d, vis, pt.X - left, pt.Y - top)).Where(n => n != null).GroupBy(n => n).OrderByDescending(g => g.Count()).Select(g => g.Key).Take(4).ToList() });
                        }
                        if (bytes > 2500) res.SlowChanges.Add(new VerifyChange { Time = Math.Round(now, 2), Bytes = bytes, Changed = names });
                    }
                    res.Updates++;
                    if (popup) res.PopupUpdates++;
                    else if (flash.Pixels > 0)
                    {
                        res.FlashingUpdates++;
                        if (res.Flashes.Count < 10)
                        {
                            var names = flash.Points.Select(p => ElementAt(d, vis, p.X - left, p.Y - top)).Where(n => n != null).GroupBy(n => n)
                                .OrderByDescending(g => g.Count()).Select(g => g.Key).Take(4).ToList();
                            res.Flashes.Add(new VerifyFlash { Time = Math.Round(now, 2), Pixels = flash.Pixels, Box = Rect(flash.Box, left, top), Elements = names });
                        }
                    }
                    // the first update draws every value for the first time: loading the dash (FullDrawBytes), not driving
                    if (k == every) { secStart = screen.Bytes; secBy = new Dictionary<string, long>(bytesBy); }
                    if (k % sps == 0)
                    {
                        int sec = (int)(screen.Bytes - secStart);
                        res.Timeline.Add(new VerifySecond
                        {
                            Second = Math.Round(now, 1), Bytes = sec,
                            By = bytesBy.Select(kv => (kv.Key, V: kv.Value - (secBy.TryGetValue(kv.Key, out var b1) ? b1 : 0))).Where(x => x.V > 0)
                                .OrderByDescending(x => x.V).Take(4).ToDictionary(x => x.Key, x => x.V)
                        });
                        if (sec > res.WorstSecondBytes)
                        {
                            res.WorstSecondBytes = sec; res.WorstSecondAt = Math.Round(now, 1);
                            res.WorstSecondBy = bytesBy.Select(kv => (kv.Key, V: kv.Value - (secBy.TryGetValue(kv.Key, out var b0) ? b0 : 0)))
                                .Where(x => x.V > 0).OrderByDescending(x => x.V).Take(5).ToDictionary(x => x.Key, x => x.V);
                        }
                        secStart = screen.Bytes; secBy = new Dictionary<string, long>(bytesBy);
                    }
                    if (res.RedrawMismatch == null && !r.PopupShowing && r.HeldBack == 0 && (res.Updates - lastCompare >= compareEvery * rate / 10 || k + every > steps))
                    {
                        lastCompare = res.Updates;
                        using (var full = new PreviewScreen())
                        {
                            var fr = new DashRenderer(full, d, left, top) { TileQuality = tiles ? 100 : 0 };
                            // diagnostics: FXDASH_TRACE_FULL=1 prints what the reference redraws do (at a drawing error: why)
                            if (Environment.GetEnvironmentVariable("FXDASH_TRACE_FULL") == "1") fr.Trace = s => Console.Error.WriteLine("[full " + now.ToString("0.0", CultureInfo.InvariantCulture) + "] " + s);
                            if (tiles) { fr.EnableTiles(); fr.UseTiles(true); }
                            fr.DrawAll(); fr.Update(v, now);
                            var diff = Diff(screen.P.Bitmap, full.Bitmap, tiles);
                            if (diff.Width > 0) res.RedrawMismatch = $"at {now:0.0}s, in {Rect(diff, left, top)} (dash coordinates): the screen no longer shows what a full redraw would";
                            var dumpTo = Environment.GetEnvironmentVariable("FXDASH_DUMP");
                            if (!string.IsNullOrEmpty(dumpTo)) System.IO.Directory.CreateDirectory(dumpTo);
                            if (diff.Width > 0 && !string.IsNullOrEmpty(dumpTo))
                            {
                                screen.P.Bitmap.Save(System.IO.Path.Combine(dumpTo, "incremental.png"), ImageFormat.Png);
                                full.Bitmap.Save(System.IO.Path.Combine(dumpTo, "full.png"), ImageFormat.Png);
                                // what was shown then (to rebuild the moment: every element's conditions as they were)
                                System.IO.File.WriteAllLines(System.IO.Path.Combine(dumpTo, "shown.txt"),
                                    d.Elements.Select((e, i) => (e, i)).Where(x => x.e.Visible == null || x.e.Visible.All(c => v.Truthy(c) ?? (x.e.PreviewVisible ?? true)))
                                     .Select(x => $"#{x.i} {x.e.Type} {x.e.Name}"));
                            }
                        }
                    }
                }
                res.AvgBytesPerSecond = (int)((screen.Bytes - start) / Math.Max(0.1, seconds));
                res.Fps = runClock > 0 ? Math.Round((res.Updates - 1) / runClock, 2) : rate;
                res.AvgDrawnFrameMs = frameCount > 0 ? Math.Round(frameMsSum / frameCount, 2) : 0;
                res.ScreenBusyPercent = Math.Round(100 * (screen.DrawSeconds - busy0) / Math.Max(0.1, seconds), 1);
                res.SlowFrames = res.SlowFrames.OrderByDescending(f => f.Ms).ToList();
                var secondsBy = screen.SecondsBy; screen.SecondsBy = null;
                res.Forced = r.Forced.Where(kv => kv.Value.Item2 / Math.Max(0.1, seconds) >= 20).OrderByDescending(kv => kv.Value.Item2).Take(12).Select(kv =>
                {
                    DashElement a = d.Elements[kv.Key.Item1], b = d.Elements[kv.Key.Item2];
                    var o = Rectangle.Intersect(new Rectangle(a.X, a.Y, a.W, a.H), new Rectangle(b.X, b.Y, b.W, b.H));
                    return new VerifyForced
                    {
                        Redrawn = Label(d, b), By = Label(d, a), TimesPerSecond = Math.Round(kv.Value.Item1 / Math.Max(0.1, seconds), 1),
                        BytesPerSecond = (int)(kv.Value.Item2 / Math.Max(0.1, seconds)), Overlap = o.Width > 0 && o.Height > 0 ? $"{o.X},{o.Y} {o.Width}x{o.Height}" : "none (through a repaint)",
                    };
                }).ToList();
                r.Forced = null;
                res.FrameBudgetBytes = r.BudgetBytes;
                res.HeldUpdates = screen.ByVerb.Count > 0 && screen.CountByVerb.TryGetValue("ref_star", out var stars) ? stars : 0;
                res.BytesByCommand = screen.ByVerb.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
                res.CountByCommand = screen.CountByVerb.OrderByDescending(kv => kv.Value).ToDictionary(kv => kv.Key, kv => kv.Value);
                res.Budgeted = r.Governed.Where(kv => kv.Value.Item2 > 0).OrderByDescending(kv => kv.Value.Item2).Take(12).Select(kv => new VerifyGoverned
                {
                    Element = Label(d, kv.Key), ChangesPerSecond = Math.Round((kv.Value.Item1 + kv.Value.Item2) / Math.Max(0.1, seconds), 1),
                    DrawnPerSecond = Math.Round(kv.Value.Item1 / Math.Max(0.1, seconds), 1),
                }).ToList();
                r.Governed = null;
                if (overlays) Sweep(d, r, screen, demo, res, left, top, seconds, tiles);
                foreach (var kv in r.DrawCounts) drawsBy[Label(d, kv.Key)] = kv.Value;
                res.Traffic = bytesBy.Where(kv => kv.Key != "(start)").OrderByDescending(kv => kv.Value).Take(10)
                    .Select(kv => new VerifyTraffic
                    {
                        Element = kv.Key, BytesPerSecond = (int)(kv.Value / Math.Max(0.1, seconds)),
                        DrawsPerSecond = Math.Round((drawsBy.TryGetValue(kv.Key, out var c) ? c : 0) / Math.Max(0.1, seconds), 1),
                        ScreenMsPerSecond = Math.Round(1000 * (secondsBy.TryGetValue(kv.Key, out var sb) ? sb : 0) / Math.Max(0.1, seconds), 1),
                    }).ToList();
            }
            if (res.AvgBytesPerSecond > 12000) res.Problems.Add($"average traffic {res.AvgBytesPerSecond} B/s: aim under 12000 (the screen takes 25000; the lights share the time)");
            if (res.WorstSecondBytes > VerifyResult.BudgetBytesPerSecond) res.Problems.Add($"busiest second {res.WorstSecondBytes} B: over the screen's 25000 B/s, updates fall behind then");
            if (res.FlashingUpdates > 0) res.Problems.Add($"{res.FlashingUpdates} of {res.Updates} updates flash (see Flashes)");
            if (res.RedrawMismatch != null) res.Problems.Add("drawing error: " + res.RedrawMismatch);
            if (res.WorstDrivingFrameMs > 250)
                res.Problems.Add($"with nothing coming or going, an update takes {res.WorstDrivingFrameMs} ms at {res.WorstDrivingFrameAt:0.0}s ({1000.0 / res.WorstDrivingFrameMs:0.#} frames a second then; see SlowFrames)");
            if (res.LateDrivingFrames > res.Updates / 20)
                res.Problems.Add($"{res.LateDrivingFrames} of {res.Updates} updates are late with nothing coming or going (over {1000 / res.FrameRate} ms each: the dash runs under its {res.FrameRate} frames a second; see SlowFrames and Traffic)");
            if (res.WorstPageFlipBytes > VerifyResult.BudgetBytesPerSecond / 2)
                res.Problems.Add($"a page flip sends {res.WorstPageFlipBytes} B (~{res.WorstPageFlipBytes / (double)VerifyResult.BudgetBytesPerSecond:0.0} s on the screen): keep pages small or plain");
            if (res.SlowChanges != null) res.SlowChanges = res.SlowChanges.OrderByDescending(c => c.Bytes).Take(25).ToList();
            res.Ok = res.Problems.Count == 0;
            return res;
        }

        /// <summary>
        /// The overlay sweep: every set of conditions that elements share (an overlay: a flag oval, a pit screen, a warning)
        /// is made true for 1.5 s and false again, on each page, while the demo keeps the values underneath moving. The
        /// "take turns" conditions (ncalc:!(...), written by tune and dash scripts for values half under an overlay) follow.
        /// What the demo lap never shows (pit limiter, ignition off, flags) gets measured too.
        /// </summary>
        private static void Sweep(DashDefinition d, DashRenderer r, WatchScreen screen, UsbDemo demo, VerifyResult res, int left, int top, double t0, bool tiles)
        {
            res.Overlays = new List<VerifyOverlay>();
            var show = new OverlayShowcase(d);
            var groups = show.Groups;
            List<string> Own(DashElement e) => OverlayShowcase.Own(e);
            double now = t0;
            int pages = d.FlipCount;
            foreach (var g in groups.Take(120))
                for (int page = 0; page < pages; page++)
                {
                    var o = new VerifyOverlay
                    {
                        Page = page, Conditions = string.Join(" & ", g.Select(c => c.Length > 70 ? c.Substring(0, 67) + "..." : c)),
                        Elements = d.Elements.Count(e => Own(e).SequenceEqual(g)),
                    };
                    var first = d.Elements.First(e => Own(e).SequenceEqual(g));
                    o.Overlay = Label(d, first) + (o.Elements > 1 ? $" (+{o.Elements - 1})" : "");
                    // its conditions true, their "take turns" negations false, what waits after an event it starts not yet
                    var force = show.Force(g);
                    // inside another overlay (a pit stop state in the pit limiter screen, a staged item of a start-up sweep):
                    // that one comes first, as it would, and what this one adds is measured
                    var parent = show.Parent(g);
                    var parentForce = parent == null ? null : show.Force(parent);
                    bool[] wasVis = null;
                    // (an update on the page first: the page's flip from the last one isn't the overlay's cost; a page that
                    // fills the screen made every overlay look like a whole redraw)
                    int lead = parentForce == null ? 2 : 6;
                    for (int k = -lead; k < 23; k++)   // (the parent alone,) 15 updates on, 8 off (10 a second)
                    {
                        bool on = k < 15;
                        DashValues v = null;
                        for (int j = 0; j < 3; j++) v = demo.Step(1 / 30.0);
                        now += 0.1;
                        DashPages.ShowFlip(v, d, page);
                        if (k < 0) { if (parentForce != null) foreach (var kv in parentForce) v.Set(kv.Key, kv.Value); r.Update(v, now); wasVis = null; continue; }
                        if (on) foreach (var kv in force) v.Set(kv.Key, kv.Value);
                        var vis = d.Elements.Select(e => e.Visible == null || e.Visible.All(c => v.Truthy(c) ?? (e.PreviewVisible ?? true))).ToArray();
                        bool changed = wasVis == null || vis.Where((x, i) => x != wasVis[i]).Any();
                        wasVis = vis;
                        var by = k == 0 || k == 15 ? new Dictionary<string, long>() : null;
                        // diagnostics: FXDASH_TRACE=<text in an overlay's name> prints what its first update draws, and why
                        var traceFor = Environment.GetEnvironmentVariable("FXDASH_TRACE");
                        var keepTrace = r.Trace;
                        if (!string.IsNullOrEmpty(traceFor) && o.Overlay.Contains(traceFor) && (k == 0 || k == 15 || Environment.GetEnvironmentVariable("FXDASH_TRACE_ALL") == "1"))
                        {
                            int kk = k, pp = page;
                            Console.Error.WriteLine($"--- page {pp + 1} update {kk} ({(on ? "on" : "off")})");
                            r.Trace = t => { keepTrace?.Invoke(t); Console.Error.WriteLine(t); };
                            foreach (var kv in force) Console.Error.WriteLine($"forced {kv.Key} = {kv.Value}");
                            screen.Echo = Environment.GetEnvironmentVariable("FXDASH_TRACE_CMDS") == "1";
                        }
                        screen.Begin(by);
                        int events = r.PopupEvents, overText = r.PictureOverTextEvents;
                        long before = screen.Bytes;
                        double send0 = screen.SendSeconds, draw0 = screen.DrawSeconds;
                        if (k == 14 || k == 22) r.Unbudgeted = true; // (checked against a full redraw below)
                        r.Update(v, now);
                        int frameMs = (int)Math.Round(1000 * Math.Max(screen.SendSeconds - send0, screen.DrawSeconds - draw0));
                        changed |= r.PopupEvents != events || r.PictureOverTextEvents != overText;
                        r.Trace = keepTrace;
                        screen.Echo = false;
                        int bytes = (int)(screen.Bytes - before);
                        var flash = screen.End();
                        Dictionary<string, long> Top(Dictionary<string, long> x) => x.OrderByDescending(kv => kv.Value).Take(4).ToDictionary(kv => kv.Key, kv => kv.Value);
                        if (k == 0) { o.ShowBytes = bytes; o.ShowMs = frameMs; o.ShowBy = Top(by); }
                        if (k == 15) { o.HideBytes = bytes; o.HideMs = frameMs; o.HideBy = Top(by); }
                        if (!changed && flash.Pixels > 0)
                        {
                            o.FlashingUpdates++;
                            if (o.Flash == null)
                                o.Flash = new VerifyFlash
                                {
                                    Time = Math.Round(now, 2), Pixels = flash.Pixels, Box = Rect(flash.Box, left, top),
                                    Elements = flash.Points.Select(p => ElementAt(d, vis, p.X - left, p.Y - top)).Where(n => n != null).GroupBy(n => n)
                                                   .OrderByDescending(x => x.Count()).Select(x => x.Key).Take(4).ToList(),
                                };
                        }
                        // the screen ends each phase as a full redraw of the same moment would draw it
                        if ((k == 14 || k == 22) && res.RedrawMismatch == null && !r.PopupShowing)
                            using (var full = new PreviewScreen())
                            {
                                var fr = new DashRenderer(full, d, left, top) { TileQuality = tiles ? 100 : 0 };
                                if (tiles) { fr.EnableTiles(); fr.UseTiles(true); }
                                fr.DrawAll(); fr.Update(v, now);
                                var diff = Diff(screen.P.Bitmap, full.Bitmap, tiles);
                                var dumpTo = Environment.GetEnvironmentVariable("FXDASH_DUMP");
                                if (!string.IsNullOrEmpty(dumpTo)) System.IO.Directory.CreateDirectory(dumpTo);
                                if (diff.Width > 0 && !string.IsNullOrEmpty(dumpTo))
                                {
                                    screen.P.Bitmap.Save(System.IO.Path.Combine(dumpTo, "incremental.png"), ImageFormat.Png);
                                    full.Bitmap.Save(System.IO.Path.Combine(dumpTo, "full.png"), ImageFormat.Png);
                                }
                                if (diff.Width > 0) res.RedrawMismatch = $"overlay sweep, {o.Overlay} {(on ? "shown" : "gone")} on page {page + 1}: in {Rect(diff, left, top)} the screen no longer shows what a full redraw would";
                            }
                    }
                    res.Overlays.Add(o);
                }
            foreach (var o in res.Overlays)
            {
                int most = Math.Max(o.ShowBytes, o.HideBytes);
                if (most > VerifyResult.BudgetBytesPerSecond && most <= Math.Max(VerifyResult.BudgetBytesPerSecond, res.FullDrawBytes * 2))
                    res.Notes.Add($"overlay {o.Overlay} (page {o.Page + 1}) sends {most} B when it {(o.ShowBytes >= o.HideBytes ? "shows" : "goes")} (~{most / (double)VerifyResult.BudgetBytesPerSecond:0.0} s; drawing the whole dash takes {res.FullDrawBytes} B)");
                else if (most > VerifyResult.BudgetBytesPerSecond)
                    res.Problems.Add($"overlay {o.Overlay} (page {o.Page + 1}) sends {Math.Max(o.ShowBytes, o.HideBytes)} B when it {(o.ShowBytes >= o.HideBytes ? "shows" : "goes")}: over a second of the screen");
                if (o.FlashingUpdates > 0)
                    res.Problems.Add($"overlay {o.Overlay} (page {o.Page + 1}): {o.FlashingUpdates} updates flash while it shows (at {o.Flash?.Box}: {string.Join(", ", o.Flash?.Elements ?? new List<string>())})");
            }
        }

        private static string Label(DashDefinition d, DashElement e) => $"#{d.Elements.IndexOf(e)} {e.Type} {e.Name}";

        private static List<string> Group(List<string> names) =>
            names.Count <= 3 ? names : new List<string> { names[0], names[1], $"... {names.Count - 2} more" };

        // the trace names elements "#i kind name"; the draw counts are by element
        private static string Trim(string traced, DashDefinition d)
        {
            var parts = traced.Split(' ');
            if (parts.Length < 2 || !parts[0].StartsWith("#") || !int.TryParse(parts[0].Substring(1), out int i) || i < 0 || i >= d.Elements.Count) return traced;
            return Label(d, d.Elements[i]);
        }

        /// <summary>The smallest shown text element at a point, else the smallest shown element.</summary>
        private static string ElementAt(DashDefinition d, bool[] vis, int x, int y)
        {
            var hit = d.Elements.Where((e, i) => vis[i] && x >= e.X && x < e.X + e.W && y >= e.Y && y < e.Y + e.H)
                .OrderBy(e => e.Type == "value" || e.Type == "label" ? 0 : 1).ThenBy(e => e.W * e.H).FirstOrDefault();
            return hit == null ? null : Label(d, hit);
        }

        private static string Rect(Rectangle r, int left, int top) => $"{r.X - left},{r.Y - top} {r.Width}x{r.Height}";

        /// <summary>Per colour channel: what JPEG at the tiles' quality can move a pixel by (edges included).</summary>
        public const int JpegTolerance = 56;
        /// <summary>The most one colour channel may be off with tiles while the brightness is right (JPEG's colour at half
        /// resolution, at sharp colour edges).</summary>
        public const int JpegChromaTolerance = 96;

        /// <summary>Per colour channel, without tiles: one RGB565 step. A smoothed shape's edge (drawn by the screen itself,
        /// ScreenShapes) wiped and drawn again rounds a level differently from one drawn once.</summary>
        public const int SmoothTolerance = 8;

        private static int[] Pixels(Bitmap bmp)
        {
            var bd = bmp.LockBits(new Rectangle(0, 0, bmp.Width, bmp.Height), ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
            var px = new int[bmp.Width * bmp.Height];
            System.Runtime.InteropServices.Marshal.Copy(bd.Scan0, px, 0, px.Length);
            bmp.UnlockBits(bd);
            return px;
        }

        /// <summary>
        /// Where two screens differ. With tiles the same thing can be drawn two right ways, from a JPEG on the screen or
        /// with exact fills, a few levels apart: differences within JPEG's error (ScreenTiles.Quality) don't count, as
        /// drawing errors (a stale or missing element) are whole colours apart. The reference redraw's tiles are near exact
        /// (TileQuality 100): two q88 JPEGs of a thin sharp line cut at other block boundaries were up to 74 apart, each
        /// within JPEG's error of the truth. Without tiles, one RGB565 step doesn't count either.
        /// </summary>
        private static Rectangle Diff(Bitmap a, Bitmap b, bool tiles = false)
        {
            int[] pa = Pixels(a), pb = Pixels(b);
            int x0 = int.MaxValue, y0 = int.MaxValue, x1 = -1, y1 = -1;
            bool Apart(int p, int q)
            {
                if (p == q) return false;
                int dr = Math.Abs(((p >> 16) & 255) - ((q >> 16) & 255)), dg = Math.Abs(((p >> 8) & 255) - ((q >> 8) & 255)), db = Math.Abs((p & 255) - (q & 255));
                if (!tiles) return Math.Max(dr, Math.Max(dg, db)) > SmoothTolerance;
                // JPEG keeps colour at half resolution: at a sharp edge between two colours (a thin green line on dark) one
                // channel can be 66 off while the brightness is right. A drawing error (a stale or missing element) is far
                // off in brightness, or in colour altogether.
                int dy = Math.Abs((299 * (((p >> 16) & 255) - ((q >> 16) & 255)) + 587 * (((p >> 8) & 255) - ((q >> 8) & 255)) + 114 * ((p & 255) - (q & 255))) / 1000);
                return dy > JpegTolerance || Math.Max(dr, Math.Max(dg, db)) > JpegChromaTolerance;
            }
            for (int i = 0; i < pa.Length; i++)
                if (Apart(pa[i], pb[i])) { int x = i % DashRenderer.Width, y = i / DashRenderer.Width; x0 = Math.Min(x0, x); y0 = Math.Min(y0, y); x1 = Math.Max(x1, x); y1 = Math.Max(y1, y); }
            return x1 < 0 ? Rectangle.Empty : Rectangle.FromLTRB(x0, y0, x1 + 1, y1 + 1);
        }

        /// <summary>
        /// A simulated screen that counts bytes and time, and watches what the panel shows during an update: every frame
        /// the screen would show (FrameHold: the end of each held stretch; without a hold, after any command, as the real
        /// screen shows its drawing whenever its queue is empty, which at USB speed is all the time).
        /// </summary>
        private sealed class WatchScreen : IScreenSink, IAtomGate, IDisposable
        {
            public readonly PreviewScreen P = new PreviewScreen();
            public long Bytes;
            /// <summary>What sending took so far at the USB pace, and what the screen took to draw it (ScreenModel).</summary>
            public double SendSeconds, DrawSeconds;
            public Dictionary<string, double> SecondsBy;
            public readonly Dictionary<string, long> ByVerb = new Dictionary<string, long>(), CountByVerb = new Dictionary<string, long>();
            public Func<string> Owner;
            private Dictionary<string, long> bytesBy;
            private int[] before;
            // (pixel, colour) for every colour a pixel was shown in that isn't what it had before the update
            private readonly List<long> shown = new List<long>();
            private bool held, stopped;
            /// <summary>Frames shown on demand (ref_star) so far.</summary>
            public long Presents, Atoms;
            // USB reports, as FxHostScreen packs them: compact commands whole (wheel patch build 10+), plain text as a stream
            private readonly CompactCodec codec = new CompactCodec();
            private long reports; private int inReport;
            /// <summary>Reports sent, the one being filled included (an update ends with a flush).</summary>
            public long ReportsSoFar() { if (inReport > 0) { reports++; inReport = 0; } return reports; }
            private void Pack(string c)
            {
                if (ScreenModel.Compact && c.Length <= 58)
                    foreach (var op in codec.Encode(c))
                    {
                        if (inReport + op.Length > 61) { reports++; inReport = 0; }
                        inReport += op.Length;
                    }
                else
                {
                    int n = inReport + c.Length + 3;
                    reports += n / 61; inReport = n % 61;
                }
            }
            public bool AtomRoom(int bytes) => ScreenModel.AtomGate;
            private readonly List<Rectangle> drawn = new List<Rectangle>();
            private static readonly Dictionary<string, Size> sizes = new Dictionary<string, Size>();

            public sealed class Flash { public int Pixels; public Rectangle Box; public List<Point> Points = new List<Point>(); }

            public void Begin(Dictionary<string, long> by) { bytesBy = by; before = Pixels(P.Bitmap); shown.Clear(); drawn.Clear(); }

            public Flash End()
            {
                if (drawn.Count > 0) Show(); // (a hold left open: what it drew counts as shown)
                var after = Pixels(P.Bitmap);
                var f = new Flash();
                var counted = new HashSet<int>();
                foreach (long s in shown)
                {
                    int p = (int)(s >> 32), c = (int)s;
                    if (c == after[p] || !counted.Add(p)) continue;
                    f.Pixels++;
                    var pt = new Point(p % DashRenderer.Width, p / DashRenderer.Width);
                    if (f.Points.Count < 4000) f.Points.Add(pt);
                    f.Box = f.Box.IsEmpty ? new Rectangle(pt, new Size(1, 1)) : Rectangle.Union(f.Box, new Rectangle(pt, new Size(1, 1)));
                }
                before = null;
                return f;
            }

            public bool Echo;

            private static Size PictureSize(string name)
            {
                lock (sizes)
                {
                    if (sizes.TryGetValue(name, out var s)) return s;
                    s = Size.Empty;
                    if (ScreenTiles.Registry.TryGetValue(name, out var jpeg))
                        try { using (var ms = new System.IO.MemoryStream(jpeg)) using (var img = Image.FromStream(ms, false, false)) s = img.Size; } catch (ArgumentException) { }
                    return sizes[name] = s;
                }
            }

            public void Cmd(string c)
            {
                if (Echo) Console.Error.WriteLine("    > " + c);
                P.Cmd(c);
                Pack(c);
                int n = c.Length + 3;
                Bytes += n;
                SendSeconds += n / ScreenModel.BytesPerSecond;
                int sp = c.IndexOf(' ');
                string verb = c.StartsWith("sets \"ramv", StringComparison.Ordinal) ? "ramv" : sp > 0 ? c.Substring(0, sp) : c;
                ByVerb[verb] = (ByVerb.TryGetValue(verb, out var vb) ? vb : 0) + n;
                CountByVerb[verb] = (CountByVerb.TryGetValue(verb, out var vc) ? vc : 0) + 1;
                double t = ScreenModel.Seconds(c, PictureSize);
                DrawSeconds += t;
                if (Owner != null)
                {
                    var o = Owner();
                    if (bytesBy != null) bytesBy[o] = (bytesBy.TryGetValue(o, out var b) ? b : 0) + n;
                    if (SecondsBy != null) SecondsBy[o] = (SecondsBy.TryGetValue(o, out var sb) ? sb : 0) + t;
                }
                if (c == "ref_stop") { held = true; return; }
                if (c == "ref_star") { held = false; Presents++; Show(); return; }
                // (an atom, FrameHold: nothing between the two is carried out before com_star has come, and then all of it
                // one behind the other, so the screen shows none of it before the last)
                if (c == "com_stop") { stopped = true; return; }
                if (c == "com_star") { stopped = false; Atoms++; if (!held) Show(); return; }
                if (before == null) return;
                var area = ScreenModel.Area(c, PictureSize);
                area.Intersect(new Rectangle(0, 0, DashRenderer.Width, DashRenderer.Height));
                if (area.Width <= 0 || area.Height <= 0) return;
                drawn.Add(area);
                if (!held && !stopped) Show();
            }

            /// <summary>The panel shows the frame as it is now: what was drawn since the last time is looked at.</summary>
            private void Show()
            {
                if (before != null)
                    foreach (var area in drawn)
                    {
                        var bd = P.Bitmap.LockBits(area, ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
                        var row = new int[area.Width];
                        for (int y = 0; y < area.Height; y++)
                        {
                            System.Runtime.InteropServices.Marshal.Copy(bd.Scan0 + y * bd.Stride, row, 0, area.Width);
                            int p = (area.Y + y) * DashRenderer.Width + area.X;
                            for (int x = 0; x < area.Width; x++, p++)
                                if (row[x] != before[p]) shown.Add(((long)p << 32) | (uint)row[x]);
                        }
                        P.Bitmap.UnlockBits(bd);
                    }
                drawn.Clear();
            }

            public void Flush() { }
            public void Dispose() => P.Dispose();
        }
    }
}
