using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;

namespace User.FXProRpmSync
{
    /// <summary>
    /// One dash update shown as one frame.
    ///
    /// The screen draws into a frame of its own and copies it to the panel (screen firmware, FXProDashes
    /// docs/screen-frames.md): its main loop takes one command at a time, and whenever no whole command waits, at most
    /// every 16 ms, it shows what's drawn so far. Commands reach it at USB speed (a 61-byte report every ~2.4 ms), so its
    /// queue is empty all the time and the panel shows the drawing every ~16 ms, wherever an update happens to be:
    /// something wiped and drawn again is seen wiped for a frame or more. That is what a flash on the wheel is.
    ///
    /// `ref_stop` holds the panel (a flag the screen's show step checks, context 0x7A104C + 0xF2) and `ref_star` shows the
    /// frame drawn since, at once. Around an update they make it appear whole, whatever order it's drawn in. An update
    /// longer than <see cref="SliceBytes"/> is shown in steps of that size (else the screen would stand still for as
    /// long as the update takes to send).
    ///
    /// The hold stays until `ref_star`, a screen reset or a power cycle (a page change doesn't end it), so whoever sends
    /// commands outside an update sends `ref_star` first when it takes the screen (FxHostScreen.Take) and when it gives
    /// it back.
    /// </summary>
    internal sealed class FrameHold : IScreenSink
    {
        /// <summary>Updates are sent as whole frames (the default). Off: as before, each command shown as it comes.</summary>
        public static bool Enabled = true;

        /// <summary>The most bytes held back as one frame: ~25 bytes are 1 ms of sending, so 8000 is a third of a second.</summary>
        public static int SliceBytes = 8000;

        /// <summary>
        /// The least time between two shown frames, in ms. Showing a frame stops the screen for up to a refresh of the
        /// panel plus a 768 KB copy; on the wheel (2026-12-05, FXProDashes docs/screen-60fps.md) 45 held frames a second
        /// ran clean and 60 a second fell behind until the screen's 4 KB queue dropped commands. An update that comes
        /// sooner than this after the last held one goes out without a hold. At the dash's 10 updates a second this never
        /// applies.
        /// </summary>
        public static int MinIntervalMs = 30;
        private static readonly System.Diagnostics.Stopwatch clock = System.Diagnostics.Stopwatch.StartNew();
        private static long lastShown = long.MinValue / 2;

        private readonly IScreenSink inner;
        private bool active, open, allowed;
        private int held;

        public FrameHold(IScreenSink inner) { this.inner = inner; }

        /// <summary>
        /// An update no bigger than this whose commands don't draw over each other goes out as it is: each of its
        /// commands leaves the screen looking right (a number with its background, a bar's step), so whatever the screen
        /// shows in between is fine, and showing a frame on purpose costs the screen a refresh of the panel (15 ms,
        /// measured: 60 a second is too many). Anything that draws over itself (an area put back and then its texts) or
        /// is bigger is held. 400 bytes are one refresh of sending at 25 KB/s: on a faster link it grows with it
        /// (<see cref="SetRate"/>).
        /// </summary>
        public static int BareBytes = 400;
        public const int PlainBareBytes = 400;

        /// <summary>The link's speed in screen text a second (25,000 plain): what one refresh of sending is.</summary>
        public static void SetRate(double bytesPerSecond) => BareBytes = (int)(PlainBareBytes * Math.Max(1, bytesPerSecond / 25000));

        /// <summary>
        /// Before deciding, what an update draws only to draw over is taken out (the default): a fill wholly under what
        /// comes later in the same update is dropped, and one partly under it is cut to the part that stays seen. The
        /// screen ends up the same, with fewer bytes, and an update that only drew over itself that way needs no hold.
        /// </summary>
        public static bool WriteOnce = true;

        /// <summary>From now until <see cref="End"/>, what's sent is one frame.</summary>
        public void Begin()
        {
            active = Enabled && Outer == 0;
            allowed = IgnoreClock || clock.ElapsedMilliseconds - lastShown >= MinIntervalMs;
            waiting.Clear(); waitingBytes = 0;
        }

        /// <summary>Simulated time (verify): updates come faster than the PC's clock, the shortest interval doesn't apply.</summary>
        public bool IgnoreClock;

        /// <summary>Above 0 while someone else holds the panel around a longer piece of work (a file upload with the dash
        /// drawn again after it, UsbController.Held): frames inside it aren't shown one by one.</summary>
        public static int Outer;

        // the update so far, kept back until it ends (or grows past a slice: then it's held and sent as it comes)
        private readonly List<string> waiting = new List<string>();
        private int waitingBytes;

        /// <summary>Bytes of drawing commands passed on so far (diagnostics).</summary>
        public long Total;
        /// <summary>Updates sent held, and updates of more than one command sent as they are (diagnostics).</summary>
        public long HeldFrames, BareFrames;
        /// <summary>Commands dropped or cut because the same update drew over them, and the bytes that saved (diagnostics).</summary>
        public static long Dropped, Cut, SavedBytes, AtomFrames;

        /// <summary>Every command the renderer has given this sink (DashRenderer: has anything else been drawn since?).</summary>
        public long Count;
        /// <summary>Told every command as it is given (DashRenderer: where has something been drawn?).</summary>
        public Action<string> OnCmd;
        public void Cmd(string cmd)
        {
            Count++; OnCmd?.Invoke(cmd);
            Total += cmd.Length + 3;
            if (!active) { inner.Cmd(cmd); return; }
            if (!open)
            {
                waiting.Add(cmd); waitingBytes += cmd.Length + 3;
                // a long update (a dash drawn whole, a page flip): held, and sent as it comes, a slice at a time
                if (waitingBytes < SliceBytes / 2) return;
                Because("long");
                if (!allowed) { foreach (var w in waiting) inner.Cmd(w); waiting.Clear(); active = false; return; }
                inner.Cmd("ref_stop"); open = true; held = 0;
                foreach (var w in waiting) { inner.Cmd(w); held += w.Length + 3; }
                waiting.Clear();
                return;
            }
            inner.Cmd(cmd);
            held += cmd.Length + 3;
            if (held >= SliceBytes) { inner.Cmd("ref_star"); inner.Cmd("ref_stop"); held = 0; }
        }

        private struct Op
        {
            public string Cmd; public Rectangle Area;
            /// <summary>Every pixel of Area is set, whatever was there (a fill, text with its background, a picture).</summary>
            public bool Opaque;
            public bool Fill, Alpha;
            /// <summary>A picture from the RAM drive whose size is known.</summary>
            public bool Picture;
        }

        private static readonly Rectangle Whole = new Rectangle(0, 0, DashRenderer.Width, DashRenderer.Height);

        private static Op Parse(string cmd)
        {
            var op = new Op { Cmd = cmd };
            if (cmd.StartsWith("aph=", StringComparison.Ordinal)) { op.Alpha = true; return op; }
            if (cmd.StartsWith("sets \"ramv", StringComparison.Ordinal))
            {
                op.Area = ScreenModel.Area(cmd, ScreenTiles.SizeOf);
                // (a picture whose size isn't known: anywhere, and nothing is known to be under it)
                if (op.Area.Width <= 0 || op.Area.Height <= 0) op.Area = Whole; else op.Opaque = op.Picture = true;
                return op;
            }
            op.Area = ScreenModel.Area(cmd, null);
            if (op.Area.Width <= 0 || op.Area.Height <= 0) { op.Area = Rectangle.Empty; return op; }
            if (cmd.StartsWith("fill ", StringComparison.Ordinal)) op.Fill = op.Opaque = true;
            else if (cmd.StartsWith("cls", StringComparison.Ordinal)) op.Opaque = true;
            else if (cmd.StartsWith("xstr ", StringComparison.Ordinal)) op.Opaque = Sta(cmd) == 1;
            return op;
        }

        /// <summary>An `xstr`'s background mode: 1 = its box filled with its background colour, 3 = none.</summary>
        private static int Sta(string cmd)
        {
            int q = cmd.IndexOf('"');
            var a = (q < 0 ? cmd : cmd.Substring(0, q)).Split(',');
            return a.Length > 9 && int.TryParse(a[9].Trim(), out int sta) ? sta : -1;
        }

        /// <summary>r without the holes, as rectangles (rows first: the fewest pieces for a hole in a corner or the middle).</summary>
        private static List<Rectangle> Subtract(Rectangle r, List<Rectangle> holes)
        {
            var parts = new List<Rectangle> { r };
            foreach (var h in holes)
            {
                if (parts.Count == 0) break;
                var next = new List<Rectangle>();
                foreach (var p in parts)
                {
                    var x = Rectangle.Intersect(p, h);
                    if (x.Width <= 0 || x.Height <= 0) { next.Add(p); continue; }
                    if (x.Top > p.Top) next.Add(Rectangle.FromLTRB(p.Left, p.Top, p.Right, x.Top));
                    if (x.Bottom < p.Bottom) next.Add(Rectangle.FromLTRB(p.Left, x.Bottom, p.Right, p.Bottom));
                    if (x.Left > p.Left) next.Add(Rectangle.FromLTRB(p.Left, x.Top, x.Left, x.Bottom));
                    if (x.Right < p.Right) next.Add(Rectangle.FromLTRB(x.Right, x.Top, p.Right, x.Bottom));
                }
                parts = next;
            }
            return parts;
        }

        /// <summary>The most pieces a fill is cut into (each is a command of its own).</summary>
        private const int MaxPieces = 4;

        /// <summary>
        /// The update without what it draws only to draw over. `cut`: fills partly under later commands are cut to what
        /// stays seen (more commands, none drawing over another); without it only what's wholly covered goes.
        /// </summary>
        private static List<Op> Once(List<Op> ops, bool cut)
        {
            var result = new List<Op>(ops.Count);
            var later = new List<Rectangle>();
            for (int i = ops.Count - 1; i >= 0; i--)
            {
                var op = ops[i];
                if (op.Area.Width > 0 && later.Count > 0 && op.Area != Whole)
                {
                    var left = Subtract(op.Area, later);
                    if (left.Count == 0) { Dropped++; SavedBytes += op.Cmd.Length + 3; continue; }
                    if (cut && op.Fill && left.Count <= MaxPieces && !(left.Count == 1 && left[0] == op.Area))
                    {
                        string colour = op.Cmd.Substring(op.Cmd.LastIndexOf(',') + 1);
                        Cut++;
                        // (kept in the fill's place, in any order: they don't touch each other)
                        foreach (var r in left)
                            result.Add(new Op { Cmd = string.Format(CultureInfo.InvariantCulture, "fill {0},{1},{2},{3},{4}", r.X, r.Y, r.Width, r.Height, colour), Area = r, Opaque = true, Fill = true });
                        later.Add(op.Area);
                        continue;
                    }
                }
                result.Add(op);
                if (op.Opaque) later.Add(op.Area);
            }
            result.Reverse();
            return result;
        }

        /// <summary>
        /// An update that has to appear whole, and is small, is sent between `com_stop` and `com_star` instead of being
        /// held with `ref_stop` / `ref_star` (the default). The screen acts on those two the moment they arrive (its
        /// receive hook, firmware FUN_000076AC, not its command queue): after com_stop it keeps what comes in its buffer
        /// without carrying it out, at com_star it goes on, and then every command of the update is already there, so it
        /// carries them out one behind the other. It shows a frame only when no whole command waits, so nothing of the
        /// update is seen before all of it is drawn. What that spares is `ref_star`'s frame on demand, which stops the
        /// screen until the panel's next refresh (15 ms, measured: the reason 60 held frames a second can't work); here
        /// the screen shows the frame at its own next turn, as it does for anything drawn. Seen working on the wheel
        /// 2026-12-05 (`/api/wheel/stress?kind=atom`).
        ///
        /// Only where the link can vouch for the screen's buffer (<see cref="IAtomGate"/>: wheel patch build 11, which
        /// shows the PC what the screen has answered). Sent blind on 2026-12-05, a busy dash at 60 updates a second ran
        /// the screen's buffer full while it was stopped; the `com_star` didn't fit, and the screen stayed stopped until
        /// the wheel was power cycled.
        ///
        /// **Off by default.** With the gate it froze the screen once more the same day: while the plugin's own
        /// diagnostics were asking the wheel hundreds of things, the status byte (which those answers share with the
        /// screen's answer count) was read as "the screen has caught up" when it hadn't. The gate now can't read during a
        /// query and an atom also needs the screen-time ledger to agree, but until that has run for hours without a
        /// freeze, atoms are something to switch on for a test (`/api/wheel/frames?atoms=1`), not the default.
        /// </summary>
        public static bool Atoms = false;

        /// <summary>
        /// The most bytes sent as one atom. The screen's command buffer is 4 KB and bytes that don't fit are dropped: a
        /// dropped `com_star` would leave the screen waiting for good (until the wheel is power cycled), so an atom stays
        /// far below it, and the link paces what keeps the screen busy (pictures) so nothing much waits there when an
        /// atom arrives. Bigger updates are held with `ref_stop` as before.
        /// </summary>
        public static int AtomBytes = 1500;

        /// <summary>Why this update has to be shown as one frame, or null: it can go out as it is.</summary>
        private static string HoldReason(List<Op> ops)
        {
            int bytes = 0;
            for (int i = 0; i < ops.Count; i++)
            {
                bytes += ops[i].Cmd.Length + 3;
                if (ops[i].Area.Width <= 0) continue;
                for (int k = 0; k < i; k++)
                    if (ops[k].Area.Width > 0 && ops[k].Area.IntersectsWith(ops[i].Area))
                        return Verb(ops[i]) + " over " + Verb(ops[k]);
            }
            return bytes > BareBytes && ops.Count > 1 ? "bytes" : null;
        }

        /// <summary>Why updates were held, counted (diagnostics: `FXDASH_WHY=1 fxdash verify`).</summary>
        internal static Dictionary<string, int> Why;
        private static void Because(string why) { if (Why != null) { Why.TryGetValue(why, out int n); Why[why] = n + 1; } }
        private static string Verb(Op op)
        {
            string cmd = op.Cmd;
            if (cmd.StartsWith("xstr ", StringComparison.Ordinal)) return "xstr" + Sta(cmd);
            if (cmd.StartsWith("sets \"ramv", StringComparison.Ordinal)) return op.Opaque ? "picture" : "picture?";
            int sp = cmd.IndexOf(' '); return sp < 0 ? cmd : cmd.Substring(0, sp);
        }

        /// <summary>Shows the frame. Always called, also when the drawing failed (the screen must not stay held).</summary>
        public void End()
        {
            bool was = active;
            active = false;
            if (waiting.Count > 0)
            {
                string why = null;
                List<string> send = waiting;
                if (was && waiting.Count > 1)
                {
                    var ops = new List<Op>(waiting.Count);
                    bool alpha = false;
                    foreach (var w in waiting) { var op = Parse(w); alpha |= op.Alpha; ops.Add(op); }
                    if (alpha) why = "aph";
                    else
                    {
                        if (WriteOnce)
                        {
                            // cut fills only when that spares the hold: more commands otherwise, for nothing
                            var cut = Once(ops, true);
                            ops = HoldReason(cut) == null ? cut : Once(ops, false);
                        }
                        why = HoldReason(ops);
                        send = new List<string>(ops.Count);
                        foreach (var op in ops) send.Add(op.Cmd);
                    }
                }
                int bytes = 0;
                foreach (var w in send) bytes += w.Length + 3;
                if (why != null && Atoms && bytes <= AtomBytes && inner is IAtomGate gate && gate.AtomRoom(bytes + 22))
                {
                    Because("atom: " + why);
                    inner.Cmd("com_stop");
                    foreach (var w in send) inner.Cmd(w);
                    inner.Cmd("com_star");
                    AtomFrames++;
                }
                else if (why != null && allowed)
                {
                    Because(why);
                    inner.Cmd("ref_stop");
                    foreach (var w in send) inner.Cmd(w);
                    open = true;
                }
                else
                {
                    if (send.Count > 1) BareFrames++;
                    foreach (var w in send) inner.Cmd(w);
                }
                waiting.Clear();
            }
            if (!open) return;
            open = false;
            inner.Cmd("ref_star");
            HeldFrames++;
            lastShown = clock.ElapsedMilliseconds;
        }

        /// <summary>For tools that run faster than the clock: no shortest interval.</summary>
        internal static void NoClock() { MinIntervalMs = 0; }

        public void Flush() => inner.Flush();
    }

    /// <summary>
    /// What the screen takes to carry out a command, and where it draws: the numbers the tools use to tell how long an
    /// update takes on the wheel. Measured where it says so (FXProDashes docs/screen-speed.md, screen-commands.md), an
    /// estimate otherwise.
    /// </summary>
    internal static class ScreenModel
    {
        /// <summary>USB to the screen, as FxHostScreen paces it.</summary>
        /// <summary>Screen text a second: 25,000 as plain text over USB; with wheel patch build 10's compact commands 44,000
        /// (the wheel's wire at 512000) or 68,000 (at 921600), measured on the wheel 2026-12-05. `fxdash verify --rate N`.</summary>
        public static double BytesPerSecond = 25000;
        /// <summary>The link is wheel patch build 10's compact mode (commands of one USB report reach the screen back to
        /// back), and the wheel's wire to the screen in bytes a second (51,200 at 512000 baud, 92,160 at 921600).</summary>
        public static bool Compact;
        public static double WireBytesPerSecond = 51200;
        /// <summary>
        /// The panel refreshes ~66 times a second, and the screen shows what it has drawn at a refresh, after copying the
        /// frame (768 KB); it carries out nothing meanwhile. So an update whose drawing and copy fit one refresh can be
        /// followed by the next 1/60 s later, and one that doesn't takes two. Fitted to the update rates measured on the
        /// wheel with build 11's screen gate, 2026-12-05 (FX 24 ~50 a second, APEX 60, the Vanwall 43, the Porsche 963
        /// 38 and 46 with raw pictures, the Lexus 15 and 26): FXProDashes docs/screen-frames.md.
        /// </summary>
        public static double PanelSeconds = 1 / 66.0, CopySeconds = 0.012;
        /// <summary>The PC's own part of an update (working it out, reading the wheel's answer count): ~2 ms.</summary>
        public const double TurnaroundSeconds = 0.002;
        /// <summary>The screen looks whether to show a frame every 16 ms (its timer, firmware 0x35714).</summary>
        public const double TimerSeconds = 0.016;
        /// <summary>USB: a report every ~2 ms (496 a second, measured), each carrying about this much screen text in
        /// compact mode at the paced rate.</summary>
        public const double ReportSeconds = 1 / 496.0;

        /// <summary>The simulated link vouches for the screen's buffer, as wheel patch build 11 does (`fxdash verify --atoms`).</summary>
        public static bool AtomGate;
        /// <summary>
        /// Every figure below was measured on the wheel 2026-12-05 with wheel patch build 11 (`/api/wheel/stress?kind=exec`:
        /// a batch sent after `com_stop` waits in the screen's buffer, `com_star` lets it go, the `printh` behind it is
        /// answered when it's done, and the wheel's count of answers is read every 0.3 ms; two batch sizes, the slope).
        /// They replace earlier ones that were bounded by how fast commands could be sent, and were several times too low.
        ///
        /// A fill: 0.13 ms for 8 x 8 and 2 x 85, 0.65 ms for 229 x 58, 2.24 ms for 400 x 240: 0.12 ms + 0.022 us a pixel.
        /// </summary>
        public const double FillFixedSeconds = 0.00012, FillSecondsPerPixel = 0.022e-6;
        /// <summary>Smoothed shapes (draw_h, cirs): ~2 us a pixel (measured).</summary>
        public const double SmoothSecondsPerPixel = ScreenShapes.SecondsPerSmoothPixel;
        /// <summary>A JPEG from the RAM drive: 4.9 ms at 24 x 32, 11.0 ms at 160 x 160, 14.1 ms at 176 x 182: 4.7 ms each,
        /// whatever the size, + 0.27 us a pixel.</summary>
        public const double PictureSecondsPerPixel = 0.27e-6, PictureFixedSeconds = 0.0047;
        /// <summary>The same as raw pixels (ScreenTiles.RawPicture): 6.4 ms at 82 x 48. No faster than a JPEG (an earlier
        /// reading of ~2 ms was the sending, not the screen), so they aren't used.</summary>
        public const double RawPictureSecondsPerPixel = 0.48e-6, RawPictureFixedSeconds = 0.0045;
        /// <summary>
        /// Text: 0.56 ms for one 32 px letter, 1.17 ms for five at 16 px, 1.70 ms for five at 32 px (1.25 without a
        /// background), 1.72 ms for eight at 24 px, 2.17 ms for three at 56 px, 3.67 ms for eight at 58 px (3.05 without),
        /// 2.54 ms for one 128 px gear. As 0.3 ms + for each letter 0.13 ms and 0.22 us for each pixel of its cell (height x
        /// height / 2); 0.8 of the letters' part without a background. Within a fifth of every one of those.
        /// </summary>
        public const double TextFixedSeconds = 0.0003, TextLetterSeconds = 0.00013, TextSecondsPerCellPixel = 0.22e-6;
        public static double TextSeconds(string xstr)
        {
            int q = xstr.IndexOf('"');
            if (q < 0) return TextFixedSeconds;
            var a = xstr.Substring(5, q - 5).Split(',');
            int font = a.Length > 4 && int.TryParse(a[4], out int f) ? f : 0;
            int h = Math.Max(8, DashRenderer.FontHeight(font));
            int letters = Math.Max(0, xstr.Length - q - 2);
            bool solid = a.Length > 9 && a[9].Trim() == "1";
            return TextFixedSeconds + letters * (TextLetterSeconds + (h * h / 2.0) * TextSecondsPerCellPixel) * (solid ? 1 : 0.8);
        }
        /// <summary>Showing a held frame (`ref_star`): 15.0-15.1 ms each on the wheel (2026-12-05, `kind=present`, 40 in a row):
        /// the wait for the panel's next refresh and the copy of the frame. So ~66 a second would leave the screen no time
        /// for anything else, which is why 60 held frames a second fell behind and 45 didn't.</summary>
        public const double PresentSeconds = 0.015;

        /// <summary>The screen's own time for a command, in seconds (drawing only; sending it is bytes / BytesPerSecond).</summary>
        public static double Seconds(string cmd, Func<string, Size> pictureSize = null)
        {
            if (cmd.StartsWith("fill ", StringComparison.Ordinal))
            {
                var r = Area(cmd, null);
                return FillFixedSeconds + r.Width * (double)r.Height * FillSecondsPerPixel;
            }
            if (cmd.StartsWith("xstr ", StringComparison.Ordinal)) return TextSeconds(cmd);
            if (cmd.StartsWith("cls", StringComparison.Ordinal)) return DashRenderer.Width * DashRenderer.Height * FillSecondsPerPixel;
            if (cmd.StartsWith("sets \"ramv: ", StringComparison.Ordinal))
            {
                var r = Area(cmd, pictureSize);
                var rv = ScreenTiles.ParseRamv(cmd);
                return rv != null && ScreenTiles.IsRawName(rv.Item3)
                    ? RawPictureFixedSeconds + r.Width * (double)r.Height * RawPictureSecondsPerPixel
                    : PictureFixedSeconds + r.Width * (double)r.Height * PictureSecondsPerPixel;
            }
            // showing a held frame stops the screen until the panel's next refresh and the copy are done
            if (cmd == "ref_star") return PresentSeconds;
            double smooth = ScreenShapes.SmoothPixels(cmd);
            return smooth > 0 ? smooth * SmoothSecondsPerPixel : 0;
        }

        /// <summary>The part of the screen a command draws in (empty: none, or not known).</summary>
        public static Rectangle Area(string cmd, Func<string, Size> pictureSize)
        {
            try
            {
                if (cmd.StartsWith("fill ", StringComparison.Ordinal) || cmd.StartsWith("xstr ", StringComparison.Ordinal))
                {
                    int q = cmd.IndexOf('"');
                    var a = (q < 0 ? cmd.Substring(5) : cmd.Substring(5, q - 5)).Split(',');
                    return new Rectangle(I(a[0]), I(a[1]), I(a[2]), I(a[3]));
                }
                if (cmd.StartsWith("cls", StringComparison.Ordinal)) return new Rectangle(0, 0, DashRenderer.Width, DashRenderer.Height);
                if (cmd.StartsWith("cirs ", StringComparison.Ordinal))
                {
                    var a = cmd.Substring(5).Split(',');
                    int r = I(a[2]);
                    return new Rectangle(I(a[0]) - r - 1, I(a[1]) - r - 1, 2 * r + 3, 2 * r + 3);
                }
                if (cmd.StartsWith("draw_h ", StringComparison.Ordinal))
                {
                    var p = ScreenShapes.Polygon(cmd);
                    if (p == null || p.Length == 0) return Rectangle.Empty;
                    float x0 = float.MaxValue, y0 = float.MaxValue, x1 = float.MinValue, y1 = float.MinValue;
                    foreach (var pt in p) { x0 = Math.Min(x0, pt.X); y0 = Math.Min(y0, pt.Y); x1 = Math.Max(x1, pt.X); y1 = Math.Max(y1, pt.Y); }
                    return Rectangle.FromLTRB((int)Math.Floor(x0) - 1, (int)Math.Floor(y0) - 1, (int)Math.Ceiling(x1) + 1, (int)Math.Ceiling(y1) + 1);
                }
                var ramv = ScreenTiles.ParseRamv(cmd);
                if (ramv != null && pictureSize != null)
                {
                    var s = pictureSize(ramv.Item3);
                    return new Rectangle(ramv.Item1, ramv.Item2, s.Width, s.Height);
                }
            }
            catch (FormatException) { }
            catch (IndexOutOfRangeException) { }
            return Rectangle.Empty;
        }

        private static int I(string s) => int.Parse(s, CultureInfo.InvariantCulture);
    }
}
