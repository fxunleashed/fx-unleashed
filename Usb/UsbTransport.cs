using Microsoft.Win32.SafeHandles;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace User.FXProRpmSync
{
    /// <summary>
    /// The FX Pro's own USB HID interface (VID 0483, PID 0529), used by USB mode. Ported from FXProDashes
    /// (tools/usb/FxHid.cs); protocol and safety notes in FXProDashes docs/firmware-notes.md and docs/custom-dash.md.
    ///  - `F2 09 len data`: bytes straight to the screen's UART (TJC commands, each ending FF FF FF).
    ///  - `F2 0A len addr data`: the updater's flash-program command; its address check is compiled out, so a RAM
    ///    address is a plain store. Only RAM is ever written here: an address in flash would really program flash.
    ///  - `F1` feature report: status (0x483, 3, app version, run mode).
    /// The patched wheel app (FXProDashes build 4) reads a control block at 0x20007000 that the stock app never uses:
    /// LED colours per LED (mode "FXL1"+4) and a "host owns the screen" flag ("FXS1") gated by a USB screen packet in
    /// the last second. On the stock app the same writes land in unused RAM and do nothing.
    /// </summary>
    internal static class FxUsb
    {
        public const string DeviceFilter = "vid_0483&pid_0529";

        [DllImport("hid.dll")] private static extern void HidD_GetHidGuid(out Guid g);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto)] private static extern IntPtr SetupDiGetClassDevs(ref Guid g, IntPtr e, IntPtr p, int f);
        [DllImport("setupapi.dll")] private static extern bool SetupDiDestroyDeviceInfoList(IntPtr s);
        [StructLayout(LayoutKind.Sequential)] private struct DID { public int cb; public Guid g; public int f; public IntPtr r; }
        [DllImport("setupapi.dll")] private static extern bool SetupDiEnumDeviceInterfaces(IntPtr s, IntPtr d, ref Guid g, int i, ref DID di);
        [DllImport("setupapi.dll", CharSet = CharSet.Auto)] private static extern bool SetupDiGetDeviceInterfaceDetail(IntPtr s, ref DID di, IntPtr b, int sz, out int req, IntPtr d);
        [DllImport("kernel32.dll", CharSet = CharSet.Auto, SetLastError = true)] internal static extern SafeFileHandle CreateFile(string n, uint a, uint s, IntPtr sa, uint c, uint f, IntPtr t);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool WriteFile(SafeFileHandle h, byte[] b, int n, out int w, IntPtr o);
        [DllImport("kernel32.dll", SetLastError = true)] internal static extern bool ReadFile(SafeFileHandle h, byte[] b, int n, out int r, IntPtr o);
        [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_GetFeature(SafeFileHandle h, byte[] b, int n);
        internal static bool GetFeature(SafeFileHandle h, byte[] b) => HidD_GetFeature(h, b, b.Length);
        [DllImport("hid.dll", SetLastError = true)] private static extern bool HidD_SetFeature(SafeFileHandle h, byte[] b, int n);
        [DllImport("hid.dll")] private static extern bool HidD_GetProductString(SafeFileHandle h, byte[] b, int n);

        /// <summary>The FX Pro's HID path, or null when it isn't plugged in (never an FX, which shares its USB id).</summary>
        public static string FindPath() => WheelModel.FxPro.FindUsb();

        /// <summary>The FX's HID product string (the FX Pro's is "FX Pro Wheel").</summary>
        public static bool IsFxProduct(string product) => string.Equals(product?.Trim(), "FX Wheel", StringComparison.OrdinalIgnoreCase);

        private static readonly Dictionary<string, string> products = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>A HID device's product string (read once per path: a path names one plugged-in device), or null.</summary>
        public static string ProductString(string path)
        {
            lock (products) if (products.TryGetValue(path, out var known)) return known;
            string s = null;
            try
            {
                using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    var b = new byte[256];
                    if (!h.IsInvalid && HidD_GetProductString(h, b, b.Length)) s = Encoding.Unicode.GetString(b).TrimEnd('\0');
                }
            }
            catch { }
            if (s != null) lock (products) products[path] = s; // unread: asked again next time
            return s;
        }

        /// <summary>Device path of the first HID interface whose path contains `filter` ("vid_xxxx&amp;pid_yyyy") and whose
        /// product string passes `product` (null = any), or null.</summary>
        public static string FindPath(string filter, Func<string, bool> product = null)
        {
            HidD_GetHidGuid(out var g);
            IntPtr set = SetupDiGetClassDevs(ref g, IntPtr.Zero, IntPtr.Zero, 0x12);
            try
            {
                for (int i = 0; ; i++)
                {
                    var di = new DID(); di.cb = Marshal.SizeOf(di);
                    if (!SetupDiEnumDeviceInterfaces(set, IntPtr.Zero, ref g, i, ref di)) return null;
                    SetupDiGetDeviceInterfaceDetail(set, ref di, IntPtr.Zero, 0, out int req, IntPtr.Zero);
                    IntPtr b = Marshal.AllocHGlobal(req);
                    try
                    {
                        Marshal.WriteInt32(b, IntPtr.Size == 8 ? 8 : 6);
                        if (!SetupDiGetDeviceInterfaceDetail(set, ref di, b, req, out req, IntPtr.Zero)) continue;
                        string p = Marshal.PtrToStringAuto(b + 4);
                        if (p != null && p.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0 && (product == null || product(ProductString(p)))) return p;
                    }
                    finally { Marshal.FreeHGlobal(b); }
                }
            }
            finally { SetupDiDestroyDeviceInfoList(set); }
        }

        public sealed class Status
        {
            public uint Product;   // 3 = FX Pro, 2 = FX
            public uint Version;   // 0x1030B = 1.3.11
            public uint RunMode;   // 0 = app, otherwise bootloader
            /// <summary>Report byte 0x20 (low byte of 0x20000850): the patch build after a marker query (build 7+), else 0.</summary>
            public byte Marker;
            /// <summary>The report as read (33 bytes; status byte k = Raw[k]).</summary>
            public byte[] Raw;
            public string VersionText => $"{(Version >> 16) & 0xFF}.{(Version >> 8) & 0xFF}.{Version & 0xFF}";
            /// <summary>The wheel app the patch was built for, running normally.</summary>
            public bool IsSupportedApp => Product == 3 && Version == 0x1030B && RunMode == 0;
            /// <summary>An FX (not Pro) running stock app 1.3.5, the only FX app there is (Usb/FxTransport.cs).</summary>
            public bool IsFxApp => Product == 2 && Version == 0x10305 && RunMode == 0;
            /// <summary>The wheel's bootloader (update mode): it reports version bytes 0F 01 01 01 where the app reports
            /// 0B 03 01 00; the run mode stays 0 (FXProDashes, build 9 flashed through the escape hatch).</summary>
            public bool IsBootloader => Version == 0x0101010F || RunMode != 0;
        }

        /// <summary>
        /// The escape hatch into update mode (FXProDashes tools/usb/boot-mode.ps1, proven 2026-09-30): F1 03 erases the
        /// boot flag page, F1 01 restarts the wheel, which then stays in its bootloader (across power cycles too) until
        /// SimPro finishes an install. The app stays in flash. These are the same two commands SimPro sends first, so
        /// SimPro can then reinstall a wheel whose app misbehaves, as long as its USB answers. Returns null when sent.
        /// </summary>
        public static string EnterBootloader(string path)
        {
            foreach (byte cmd in new byte[] { 3, 1 })
            {
                using (var h = CreateFile(path, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
                {
                    if (h.IsInvalid) return "can't open the wheel (error " + Marshal.GetLastWin32Error() + ")";
                    var r = new byte[33]; r[0] = 0xF1; r[1] = cmd;
                    if (!HidD_SetFeature(h, r, r.Length)) return $"F1 0{cmd} failed (error {Marshal.GetLastWin32Error()})";
                }
                Thread.Sleep(300);
            }
            return null;
        }

        /// <summary>F1 status (read-only). Null if it can't be read.</summary>
        public static Status ReadStatus(string path)
        {
            using (var h = CreateFile(path, 0, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid) return null;
                var b = new byte[33]; b[0] = 0xF1;
                if (!HidD_GetFeature(h, b, b.Length)) return null;
                // The report comes back without its id byte: 0x483, 3, version, run mode as u32 LE from byte 0.
                // The app fills 0x24 bytes but the descriptor declares 32 + id, so only bytes 0x00-0x20 arrive.
                return new Status { Product = BitConverter.ToUInt32(b, 4), Version = BitConverter.ToUInt32(b, 8), RunMode = BitConverter.ToUInt32(b, 12), Marker = b[32], Raw = b };
            }
        }

        /// <summary>
        /// App 1.3.11's "last input report collected" flag (byte 0x200002B8, bit 0; FXProDashes docs/firmware-notes.md
        /// "Buttons stop after a USB reconnect"). The main loop sends a report only while it is 1 and clears it on
        /// sending; only the EP2 IN "collected" callback sets it again, and nothing resets it on a USB bus reset. So when
        /// the link drops while the wheel stays powered (by the base) with a report pending, the wheel never sends
        /// buttons again. Its word: the flag, an unused byte, and a button scratch halfword the scan clears and rebuilds
        /// every pass, so writing 1 is safe. On a healthy link the flag is 1 already.
        /// </summary>
        public const uint InputReadyWord = 0x200002B8;

        /// <summary>Lets a wheel whose button reports are stuck send again (see InputReadyWord). App 1.3.11 only.</summary>
        public static void ReleaseInputReports(FxConnection c)
        {
            try { c.WriteRam(InputReadyWord, BitConverter.GetBytes(1u)); } catch { }
        }

        public static void ReleaseInputReports(string path)
        {
            try { using (var c = new FxConnection(path)) ReleaseInputReports(c); } catch { }
        }

        public const uint MarkerWord = 0x20000850;     // echoed by the status report at bytes 0x20-0x23
        public const uint MarkerQuery = 0x46585131;    // 'FXQ1' at Ctrl+0x178

        /// <summary>
        /// The patch build the wheel runs: build 7+ answers 'FXQ1' at Ctrl+0x178 by writing its build number (then 'FXU')
        /// to 0x20000850, which the stock status report shows at byte 0x20 (FXProDashes tools/fw/build_marker.py).
        /// 0 = no answer: stock, or builds 4-6, which can't be told apart. Null = couldn't ask.
        /// On older builds and stock both words are RAM nothing else reads (the status report aside, and 0x850 is
        /// cleared first and after). Only for a wheel past its boot grace, in the app (not the bootloader).
        /// </summary>
        public static int? QueryBuild(string path)
        {
            try
            {
                using (var c = new FxConnection(path))
                {
                    try
                    {
                        c.WriteRam(MarkerWord, BitConverter.GetBytes(0u));
                        c.WriteRam(FxConnection.Ctrl + 0x178, BitConverter.GetBytes(MarkerQuery));
                        // the main loop answers on its next pass (a few ms); allow for a slow pass
                        for (int i = 0; i < 3; i++)
                        {
                            Thread.Sleep(100);
                            var st = ReadStatus(path);
                            if (st == null) return null;
                            if (st.Marker != 0) return st.Marker;
                        }
                        return 0;
                    }
                    finally
                    {
                        try
                        {
                            c.WriteRam(FxConnection.Ctrl + 0x178, BitConverter.GetBytes(0u));
                            c.WriteRam(MarkerWord, BitConverter.GetBytes(0u));
                        }
                        catch { }
                    }
                }
            }
            catch { return null; }
        }
    }

    /// <summary>One open handle to the wheel, shared by the screen and the LEDs (writes are serialised).</summary>
    internal sealed class FxConnection : IDisposable
    {
        public const uint Ctrl = 0x20007000;
        private readonly SafeFileHandle h;
        private readonly object lk = new object();
        public long Reports;

        public FxConnection(string path)
        {
            h = FxUsb.CreateFile(path, 0x40000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero);
            if (h.IsInvalid) throw new Exception("can't open the wheel's USB interface (error " + Marshal.GetLastWin32Error() + ")");
        }

        private void Send(byte[] report)
        {
            lock (lk)
            {
                if (!FxUsb.WriteFile(h, report, report.Length, out _, IntPtr.Zero))
                    throw new Exception("USB write failed (error " + Marshal.GetLastWin32Error() + ")");
                Reports++;
            }
        }

        /// <summary>The last byte of the F1 status report (the wheel's status word's low byte), or -1.</summary>
        public int StatusByte()
        {
            lock (lk)
            {
                var b = new byte[33]; b[0] = 0xF1;
                return FxUsb.GetFeature(h, b) ? b[32] : -1;
            }
        }

        /// <summary>F2 09: up to 61 bytes to the screen, as they are (whole commands with terminators).</summary>
        public void ScreenBytes(byte[] data, int count)
        {
            if (count > 61) throw new ArgumentException("max 61 bytes");
            var r = new byte[65]; r[0] = 0xF2; r[1] = 0x09; r[2] = (byte)count;
            Array.Copy(data, 0, r, 3, count);
            Send(r);
        }

        /// <summary>F2 0A as a RAM store: RAM only (0x20000000-0x2000FFFF), word aligned, up to 56 bytes.</summary>
        public void WriteRam(uint address, byte[] data, int offset = 0, int count = -1)
        {
            if (count < 0) count = data.Length - offset;
            if (address < 0x20000000 || address + (uint)count > 0x20010000 || (address & 3) != 0)
                throw new ArgumentException("RAM, word aligned only");
            int len = (count + 3) & ~3;
            if (len > 56) throw new ArgumentException("max 56 bytes");
            uint rel = unchecked(address - 0x08020000u);
            var r = new byte[65]; r[0] = 0xF2; r[1] = 0x0A; r[2] = (byte)len;
            r[3] = (byte)rel; r[4] = (byte)(rel >> 8); r[5] = (byte)(rel >> 16); r[6] = (byte)(rel >> 24);
            Array.Copy(data, offset, r, 7, count);
            Send(r);
        }

        // Wheel MCU: APB2 72 MHz; USART1 BRR (0x40013808) for the screen's UART: 512000 -> 0x08C, 115200 -> 0x271, 9600 -> 0x1D4C.
        private const uint Usart1Brr = 0x40013808;

        /// <summary>
        /// Sets the speed of the wheel's UART to the screen (512000, 115200 or 9600) with one F2 0A store to USART1's BRR,
        /// the only non-RAM address this class writes: PG only affects stores into flash, so this is a plain register write.
        /// For reaching a screen left at another speed (screen recovery); a wheel power cycle sets 512000 again.
        /// </summary>
        public void SetScreenUart(int baud)
        {
            // (921600: 72 MHz / 78 = 923,077, 0.16 % off; the screen's own table goes up to it)
            uint brr = baud == 921600 ? 0x04Eu : baud == 512000 ? 0x08Cu : baud == 115200 ? 0x271u : baud == 9600 ? 0x1D4Cu : 0;
            if (brr == 0) throw new ArgumentException("921600, 512000, 115200 or 9600");
            uint rel = unchecked(Usart1Brr - 0x08020000u);
            var r = new byte[65]; r[0] = 0xF2; r[1] = 0x0A; r[2] = 4;
            r[3] = (byte)rel; r[4] = (byte)(rel >> 8); r[5] = (byte)(rel >> 16); r[6] = (byte)(rel >> 24);
            r[7] = (byte)brr; r[8] = (byte)(brr >> 8);
            Send(r);
        }

        /// <summary>Longer RAM blocks in 56-byte stores.</summary>
        public void WriteRamBlock(uint address, byte[] data)
        {
            for (int o = 0; o < data.Length; o += 56)
                WriteRam(address + (uint)o, data, o, Math.Min(56, data.Length - o));
        }

        public void Dispose() => h.Dispose();
    }

    /// <summary>Where screen commands go: the wheel, or the settings page's preview.</summary>
    internal interface IScreenSink
    {
        void Cmd(string cmd);
        void Flush();
    }

    /// <summary>A sink that knows how much the screen may still have waiting in its buffer (FrameHold's atoms ask).</summary>
    internal interface IAtomGate
    {
        /// <summary>An update of this many bytes can be sent between `com_stop` and `com_star`: with what the screen
        /// may not have carried out yet it stays far inside its 4 KB buffer.</summary>
        bool AtomRoom(int bytes);
    }

    /// <summary>
    /// "Host owns the screen" (build 3+): while active, the wheel's own screen output is dropped and only our commands
    /// reach the screen. Active = mode word set AND a USB screen packet in the last 1000 ms, so a keepalive runs every
    /// 250 ms; if SimHub dies, the wheel's dash comes back by itself within a second.
    /// Paced at 25 KB/s (what FXProDashes tools/dash used on the wheel): USB alone can push ~30 KB/s, faster than the screen
    /// draws small fills, and what overflows the screen's input is lost. After a `page` command the screen loads the page,
    /// so nothing is sent for 150 ms.
    /// </summary>
    internal sealed class FxHostScreen : IScreenSink, IAtomGate, IDisposable
    {
        private const uint ModeAddress = FxConnection.Ctrl + 4;
        private const uint Magic = 0x46585331; // 'FXS1'
        private readonly FxConnection c;
        private readonly object lk = new object();
        private readonly byte[] pending = new byte[61];
        private int count;
        private Timer keepalive;
        private DateTime lastSend;
        /// <summary>The keepalive says compact mode again each time (see Tick). Off: for measurements.</summary>
        public static bool Reassert = true;
        /// <summary>Diagnostics: the longest pause between two screen packets since it was last read, and how many were over 900 ms.</summary>
        public double MaxGapMs; public int LongGaps;
        public long Bytes;
        private bool onPage0, skipVis;

        private const double Rate = 25000, Burst = 1200;   // bytes/s, bytes
        private readonly System.Diagnostics.Stopwatch pace = System.Diagnostics.Stopwatch.StartNew();
        private double credit = Burst, creditAt;

        /// <summary>
        /// Called (on the sending thread) while a command waits for the pacing: a busy dash must not hold up the lights,
        /// so the controller sends LED frames from here. Must not send screen commands.
        /// </summary>
        public Action Waiting;

        public FxHostScreen(FxConnection c) { this.c = c; }

        /// <summary>
        /// Reports sent full (61 bytes), commands running on from one into the next. USB takes ~496 reports a second however
        /// full they are; with whole commands only, a report carried ~45 bytes (two fills, or one text) and the screen got
        /// ~21 KB/s of the 25 the pacing allows. Off: whole commands per report, as before.
        /// </summary>
        public static bool FillReports = true;

        /// <summary>
        /// Compact mode (wheel patch build 10, FxLink / CompactCodec): reports carry binary commands and the wheel writes
        /// the screen's text for them, so the screen gets about twice what USB carries. Paced by the text the wheel
        /// writes, at this many bytes a second: its UART to the screen takes ~51,000 and its ring 5000.
        /// </summary>
        public static double CompactRate = 44000;
        /// <summary>The pace that ran clean on the wheel (2026-12-05) at each link speed: at 512000 nothing was skipped at
        /// 44,000 and 3 % at 48,000; at 921600 nothing at 70,000 and 1 % at 76,000.</summary>
        public const double CompactRate512 = 44000, CompactRate921 = 68000;
        private readonly CompactCodec codec = new CompactCodec();
        private bool compact, countersCleared;
        private double pendingText;     // the text the commands waiting in `pending` become on the wheel
        /// <summary>Compact mode is on; and the bytes of screen text sent so far (in compact mode more than Bytes).</summary>
        public bool Compact => compact;
        public long TextBytes;

        /// <summary>Switches compact mode on. Only for a wheel whose expander was read back intact (FxLink.ExpanderIntact).</summary>
        public void EnableCompact()
        {
            lock (lk)
            {
                if (compact) return;
                if (count > 0) SendNow(count);
                codec.Reset();
                c.ScreenBytes(pending, 0);   // (a fresh packet: the wheel takes the mode only from a PC that is sending)
                if (!countersCleared) { c.WriteRam(FxLink.DroppedAt, new byte[8]); countersCleared = true; } // (RAM is random at power-on)
                c.WriteRam(FxLink.CompactAt, BitConverter.GetBytes(FxLink.CompactMagic));
                lastSend = DateTime.UtcNow;
                compact = true;
            }
        }

        /// <summary>The speed of the wheel's UART to the screen now (512000 unless SetLinkSpeed changed it).</summary>
        public int LinkSpeed { get; private set; } = 512000;

        /// <summary>
        /// Changes the speed between the wheel and the screen (512000 or 921600): the screen is told at the old speed
        /// (`baud=`, not saved: a power cycle is 512000 again), the wheel's ring is given time to send it, then the
        /// wheel's own UART is set. Both ends stay at the new speed until this is called again or the wheel is powered off.
        /// </summary>
        public void SetLinkSpeed(int baud)
        {
            if (baud != 512000 && baud != 921600) throw new ArgumentException("512000 or 921600");
            lock (lk)
            {
                if (baud == LinkSpeed) return;
                if (count > 0) SendNow(count);
                Thread.Sleep(150);                       // everything sent so far out of the wheel's ring
                Cmd("baud=" + baud.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (count > 0) SendNow(count);
                Thread.Sleep(60);                        // the command itself out, and the screen switched
                c.SetScreenUart(baud);
                LinkSpeed = baud;
                Thread.Sleep(30);
                lastSend = DateTime.UtcNow.AddSeconds(-2); // (the pauses: compact mode is set again before the next report)
            }
        }

        /// <summary>The wheel's UART set to `baud` without telling the screen (it didn't follow the last change).</summary>
        public void AssumeLinkSpeed(int baud) { lock (lk) { c.SetScreenUart(baud); LinkSpeed = baud; Thread.Sleep(30); } }

        /// <summary>Back to plain text (the reports already sent are expanded first: the wheel takes them in order).</summary>
        public void DisableCompact()
        {
            lock (lk)
            {
                if (!compact) return;
                if (count > 0) SendNow(count);
                compact = false;
                c.WriteRam(FxLink.CompactAt, BitConverter.GetBytes(0u));
            }
        }

        /// <summary>
        /// When the wheel last sent a button report (UTC ticks; 0 = not known, no reader), for the gaps that let its reports
        /// through (GiveReportsRoom). Null = no gaps.
        /// </summary>
        public Func<long> LastReport;

        /// <summary>
        /// The wheel sends no button reports while screen packets come back to back: a 1 KB burst stopped them for ~60 ms,
        /// 4 KB for ~190 ms, the time the burst takes at the pace above, whatever it draws (file data that draws nothing
        /// too), and a paddle tap inside such a stop is lost (2026-11-24, 522 stops logged with the Peugeot 9X8 dash, its
        /// hybrid light switching as the driver lifts and brakes). So before a packet, when the last report is older than
        /// this, the next packet waits for one (up to ReportWaitMs): a report at least about this often while the screen is
        /// busy. 0 = off.
        /// </summary>
        public static int ReportGapMs = 20;

        /// <summary>The longest a packet waits for a report (the wheel sends one about every millisecond when it can).</summary>
        public static int ReportWaitMs = 5;

        /// <summary>Reports older than this: they stopped for another reason (stuck, unplugged; the re-arm's business), and
        /// packets don't wait for them (else every packet would wait its full ReportWaitMs).</summary>
        private const int ReportsGoneMs = 100;

        /// <summary>Diagnostics: packets that waited for a report, the time they waited (ticks), and waits no report ended.</summary>
        public long ReportWaits, ReportWaitTicks, ReportWaitMisses;

        /// <summary>The gap rule (GiveReportsRoom): wait for a report before the next packet when the last one is this old.</summary>
        internal static bool ShouldWaitForReport(long nowTicks, long lastReportTicks)
        {
            if (ReportGapMs <= 0 || lastReportTicks <= 0) return false;
            long age = nowTicks - lastReportTicks;
            return age >= ReportGapMs * TimeSpan.TicksPerMillisecond && age < ReportsGoneMs * TimeSpan.TicksPerMillisecond;
        }

        /// <summary>Before a screen packet: when the wheel hasn't sent a button report for ReportGapMs, nothing is sent
        /// until one comes (or ReportWaitMs passes), so its reports get through a long burst (see ReportGapMs).</summary>
        private void GiveReportsRoom()
        {
            var f = LastReport;
            if (f == null) return;
            long last = f(), start = DateTime.UtcNow.Ticks;
            if (!ShouldWaitForReport(start, last)) return;
            ReportWaits++;
            long until = start + ReportWaitMs * TimeSpan.TicksPerMillisecond, now = start;
            // a spin, not a sleep: Thread.Sleep(1) can take a whole timer tick (15.6 ms) on Windows
            while (f() == last && (now = DateTime.UtcNow.Ticks) < until) Thread.Yield();
            if (f() == last) ReportWaitMisses++;
            ReportWaitTicks += DateTime.UtcNow.Ticks - start;
        }

        /// <summary>
        /// Stops the wheel's own screen output. The wheel sends each command as two writes (text, then FF FF FF), so
        /// taking over can leave half a command in the screen's parser; a lone terminator 30 ms later clears it.
        /// </summary>
        public void Take(bool endHold = false)
        {
            lock (lk) SendNow(0);
            // (compact mode left on by a session that didn't end cleanly: off, before anything is sent as text)
            compact = false;
            c.WriteRam(FxLink.CompactAt, BitConverter.GetBytes(0u));
            c.WriteRam(ModeAddress, BitConverter.GetBytes(Magic));
            ScreenMirror.Held(true);
            if (keepalive == null) keepalive = new Timer(_ => Tick(), null, 250, 250);
            Thread.Sleep(30);
            lock (lk)
            {
                pending[0] = pending[1] = pending[2] = 0xFF;
                SendNow(3);
            }
            // a frame left held (SimHub closed or the cable pulled in the middle of an update): the panel would stay as it
            // was whatever is drawn, until the wheel is switched off. Harmless when nothing is held.
            if (endHold) { Cmd("com_star"); Cmd("ref_star"); Flush(); }
        }

        /// <summary>Gives the screen back; `page` = what to show first (the wheel only re-sends its page on a change).</summary>
        public void Release(string page = "page dp")
        {
            try { if (page != null) { Cmd("com_star"); Cmd("ref_star"); Cmd(page); Flush(); } } catch { } // (null: nothing at all is sent, the screen flasher's case)
            try { DisableCompact(); } catch { }
            // (the status word back to what it holds between sessions: the RAM drive's power token)
            try { if (Mirror) { DisableMirror(); c.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes(FxLink.StatusWord())); } } catch { }
            try { if (LinkSpeed != 512000) SetLinkSpeed(512000); } catch { }
            keepalive?.Dispose();
            keepalive = null;
            ScreenMirror.Held(false);
            c.WriteRam(ModeAddress, BitConverter.GetBytes(0u));
        }

        private void Tick()
        {
            try
            {
                lock (lk)
                {
                    if ((DateTime.UtcNow - lastSend).TotalMilliseconds > 200 && count == 0) SendNow(0);
                    // Compact mode said again, four times a second: the wheel ends it by itself when it takes the PC for
                    // gone, and on the wheel (2026-12-05, build 11) it did so while packets were going every 250 ms. The
                    // plugin can't see that, and what it sends from then on reaches the screen as raw binary: nothing
                    // drawn, the screen answering 1A and 24 until SimHub was restarted. One small report keeps it to a
                    // quarter of a second.
                    if (compact && count == 0 && Reassert) c.WriteRam(FxLink.CompactAt, BitConverter.GetBytes(FxLink.CompactMagic));
                }
            }
            catch { }
        }

        public void Cmd(string cmd)
        {
            // Everything the plugin draws goes on page 0 with its widgets hidden. Once there, don't send it again:
            // "page 0" reloads the page (the wheel's Check1 dash) for a moment before the next drawing clears it,
            // which showed as a flash between two of the plugin's dashes.
            if (cmd == "page 0")
            {
                if (onPage0) { skipVis = true; return; }
                onPage0 = true;
            }
            else if (cmd == "vis 255,0" && skipVis) { skipVis = false; return; }
            else if (cmd.StartsWith("page ", StringComparison.Ordinal)) onPage0 = false;
            skipVis = false;
            ScreenMirror.Cmd(cmd);
            var b = Encoding.ASCII.GetBytes(cmd);
            int len = b.Length + 3;
            if (len > 61) throw new ArgumentException("screen command too long (max 58 characters): " + cmd);
            lock (lk)
            {
                TextBytes += len;
                if (compact)
                {
                    // whole binary commands only: the wheel expands a report by itself, without the one before
                    foreach (var op in codec.Encode(cmd))
                    {
                        if (count + op.Length > 61) SendNow(count);
                        Array.Copy(op, 0, pending, count, op.Length);
                        count += op.Length;
                    }
                    pendingText += len;
                }
                else if (!FillReports)
                {
                    if (count + len > 61) SendNow(count);
                    Array.Copy(b, 0, pending, count, b.Length);
                    pending[count + b.Length] = pending[count + b.Length + 1] = pending[count + b.Length + 2] = 0xFF;
                    count += len;
                }
                else
                    // every report full: a command that doesn't fit the rest of one goes on in the next (the wheel passes
                    // the bytes to the screen as a stream, as it does a file's)
                    for (int o = 0; o < len; )
                    {
                        if (count == 61) SendNow(61);
                        int n = Math.Min(61 - count, len - o);
                        for (int k = 0; k < n; k++, o++) pending[count + k] = o < b.Length ? b[o] : (byte)0xFF;
                        count += n;
                    }
                // smoothed shapes (draw_h, cirs) keep the screen busy for ~2 us a pixel: that time is paid as bytes, so
                // what follows waits (unpaced, a burst of ovals overflowed the screen's input: FXProDashes screen-commands.md)
                double smooth = ScreenShapes.SmoothPixels(cmd);
                if (smooth > 0) credit -= smooth * ScreenShapes.SecondsPerSmoothPixel * Rate;
                // So does everything else, a little: a picture (a JPEG ~8 ms, measured), a frame shown on demand (15 ms),
                // big text (3 ms for a lap time in a 58 px font). The screen's time for each command is kept as a ledger
                // (ScreenModel): when what's been sent is more than MaxLeadMs ahead of what the screen can have done, the
                // next command waits. Sent faster than that it piles up in the screen's 4 KB buffer, which drops what
                // doesn't fit (garbled drawing; on the wheel 2026-12-05 a busy dash forced to 60 updates a second).
                else if (PacePictures)
                {
                    double t = pace.Elapsed.TotalSeconds;
                    if (screenBusyUntil < t) screenBusyUntil = t;
                    double model = ScreenModel.Seconds(cmd, ScreenTiles.SizeOf);
                    ModelSeconds += model; Commands++;
                    if (model > 0) drewSinceFlush = true;
                    screenBusyUntil += model * ScreenTimeMargin;
                    double lead = screenBusyUntil - t - MaxLeadMs / 1000.0;
                    if (lead > 0)
                    {
                        if (count > 0) SendNow(count);
                        ScreenWaits++; ScreenWaitMs += lead * 1000;
                        Pause(Math.Min(250, (int)Math.Ceiling(lead * 1000)));
                    }
                }
                if (cmd.StartsWith("page ", StringComparison.Ordinal))
                {
                    SendNow(count);
                    Thread.Sleep(150); // the screen is loading the page; commands now could be dropped
                    credit = Burst; creditAt = pace.Elapsed.TotalSeconds;
                }
            }
        }

        public void Flush()
        {
            lock (lk)
            {
                // The marker behind a dash update rides in the update's last report (WantMarker): sent in a report of
                // its own a moment later, the screen has already run out of commands and started showing the frame
                // (up to a refresh of the panel), and answers the marker only after that: too late for the next update's
                // look, one frame in six on the wheel.
                if (markerWanted && Mirror && !markerOut && !querying && count > 0)
                {
                    markerWanted = false;
                    Cmd("printh 5A");
                    markerOut = true; textAtMarker = TextBytes;
                }
                // what was drawn the screen then shows, at its own time: it waits for the panel and copies the frame,
                // and takes nothing meanwhile (~6 ms an update on average, measured through build 11's gate). In the ledger,
                // so a link that can't see the screen's answers doesn't send it more than it can do.
                if (drewSinceFlush && PacePictures)
                {
                    drewSinceFlush = false;
                    double t = pace.Elapsed.TotalSeconds;
                    if (screenBusyUntil < t) screenBusyUntil = t;
                    screenBusyUntil += ShowSeconds;
                }
                FlushCore();
            }
        }

        private void FlushCore() { lock (lk) if (count > 0) SendNow(count); }

        /// <summary>The next Flush that has something to send ends with the marker (the controller, before a dash update).</summary>
        public void WantMarker() { lock (lk) markerWanted = Mirror && !markerOut; }
        private bool markerWanted;

        // ---------- what the screen has really done (wheel patch build 11: FxLink.ServiceBuild) ----------
        //
        // The wheel counts the bytes the screen answers and shows the count in its status report. Behind every dash
        // update goes `printh 5A`, which the screen answers with one byte when it gets to it: the count going up by one
        // says the screen has carried out everything sent before that marker. So before the next update one status read
        // tells whether the screen is done with the last (if not, the update is left out: the screen is never sent more
        // than a frame ahead, whatever a command really costs it), and what may still wait in its buffer is at most what
        // was sent after the marker. Only with that known is an update sent as an atom (FrameHold.Atoms): a `com_star`
        // that didn't fit the screen's buffer would leave it waiting until the wheel is power cycled (seen 2026-12-05,
        // before this existed).

        /// <summary>The wheel shows the screen's answer count (build 11's `service` is on).</summary>
        public bool Mirror { get; private set; }
        private int echoBase = -1;
        private bool markerOut, confirmed;
        private long textAtMarker, pendingFrom;
        /// <summary>Updates left out because the screen wasn't done with the one before, resyncs after answers that
        /// weren't the marker's, markers answered (diagnostics).</summary>
        public long FramesWaited, Resyncs, MarkersAnswered, GateReads, GateReadTicks;
        public double GateReadMs => GateReads == 0 ? 0 : GateReadTicks * 1000.0 / System.Diagnostics.Stopwatch.Frequency / GateReads;
        /// <summary>The most bytes the screen may have waiting, atom included (its buffer is 4096).</summary>
        public static int AtomLimit = 3000;
        /// <summary>No atoms for the rest of this session: the screen's count went wrong once (an answer that didn't come,
        /// or one that wasn't the marker's), so it isn't trusted with `com_stop` again.</summary>
        public bool AtomsBarred { get; private set; }
        public void BarAtoms() { lock (lk) AtomsBarred = true; }

        public void EnableMirror()
        {
            lock (lk)
            {
                Flush();
                c.WriteRam(FxLink.MirrorAt, BitConverter.GetBytes(FxLink.MirrorMagic));
                Thread.Sleep(8);
                echoBase = c.StatusByte();
                markerOut = confirmed = false;
                Mirror = echoBase >= 0;
            }
        }

        public void DisableMirror()
        {
            lock (lk)
            {
                if (!Mirror) return;
                Mirror = false; markerOut = confirmed = false;
                try { c.WriteRam(FxLink.MirrorAt, new byte[4]); } catch { }
            }
        }

        /// <summary>After a query (the wheel switched `service` off to leave its answer in the status word): on again,
        /// counting from where it is now.</summary>
        public void RearmMirror()
        {
            lock (lk) { if (Mirror) EnableMirror(); querying = false; }
        }

        /// <summary>A query is about to borrow the status word: its byte isn't the screen's count until RearmMirror.</summary>
        public void SuspendMirror() { lock (lk) { querying = true; confirmed = false; } }   // (under the lock: no read of the count is under way)
        private volatile bool querying;

        /// <summary>The marker behind an update (when the last one has been answered).</summary>
        public void SendMarker()
        {
            lock (lk)
            {
                markerWanted = false;
                if (!Mirror || markerOut) return;
                // (nothing sent since the last marker was answered: the screen has nothing to catch up with)
                if (confirmed && TextBytes == textAtMarker) return;
                Cmd("printh 5A");
                Flush();
                markerOut = true; textAtMarker = TextBytes;
            }
        }

        /// <summary>
        /// True when the screen has carried out everything up to the last marker (or no marker is out, or the wheel
        /// can't tell: then as it always was). False: it's still busy with what it has; don't send the next update yet.
        /// </summary>
        public bool ScreenCaughtUp()
        {
            lock (lk)
            {
                if (!Mirror || !markerOut) return true;
                // (the PC is asking the wheel something: no count to read; go on as a link that can't tell, without atoms)
                if (querying) { confirmed = false; return true; }
                long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
                int now = c.StatusByte();
                GateReads++; GateReadTicks += System.Diagnostics.Stopwatch.GetTimestamp() - t0;
                if (now < 0) return true;
                int d = (now - echoBase) & 0xFF;
                if (d == 0) { FramesWaited++; return false; }
                if (d == 1)
                {
                    echoBase = now; markerOut = false; confirmed = true; pendingFrom = textAtMarker; MarkersAnswered++;
                    return true;
                }
                // More than the marker's one byte: the screen said something else too (an error code, a file's
                // acknowledgements, or the PC asked the wheel something meanwhile). Whether the marker is among it can't
                // be told: wait until it has been quiet for a moment, count from there, and prove it with a new marker.
                Resyncs++;
                confirmed = false; AtomsBarred = true;
                var t = System.Diagnostics.Stopwatch.StartNew();
                long quietSince = t.ElapsedMilliseconds;
                while (t.ElapsedMilliseconds < 400 && t.ElapsedMilliseconds - quietSince < 40)
                {
                    Thread.Sleep(5);
                    int again = c.StatusByte();
                    if (again != now) { now = again; quietSince = t.ElapsedMilliseconds; }
                }
                echoBase = now; markerOut = false;
                return true;
            }
        }

        /// <summary>The wheel's count of bytes the screen has answered (its low byte), or -1 (measurements).</summary>
        public int AnswerCount() { lock (lk) return Mirror ? c.StatusByte() : -1; }

        public bool AtomRoom(int bytes)
        {
            // the wheel's count says the screen caught up, AND the ledger of the screen's time says it has nothing left to
            // do, AND nothing has gone wrong with the count this session: an atom sent to a screen that is behind can leave
            // it stopped for good
            lock (lk) return Mirror && confirmed && !markerOut && !querying && !AtomsBarred && TextBytes - pendingFrom + bytes + 64 <= AtomLimit
                             && screenBusyUntil - pace.Elapsed.TotalSeconds <= 0.010;
        }

        /// <summary>Commands are paced by the time the screen takes for them (the default): see Cmd.</summary>
        public static bool PacePictures = true;
        /// <summary>How far ahead of the screen (by the ledger) sending may run, in ms: 25 ms is under 2 KB at the fastest link.</summary>
        public static int MaxLeadMs = 25;
        /// <summary>The ledger counts the modelled times with this factor (they're measured, with some spread).</summary>
        public static double ScreenTimeMargin = 1.2;
        private double screenBusyUntil;
        private bool drewSinceFlush;
        /// <summary>The ledger's allowance for the screen showing an update's frame.</summary>
        public static double ShowSeconds = 0.006;
        /// <summary>The model's time for everything sent so far, and the commands (diagnostics: against what the screen really took).</summary>
        public double ModelSeconds; public long Commands;
        /// <summary>Times sending waited for the screen, and for how long in all (diagnostics).</summary>
        public static long ScreenWaits; public static double ScreenWaitMs;

        /// <summary>
        /// Bytes to the screen as they are (no terminators): a file's data while the screen is in its upload mode
        /// (twfile). Not paced: the data goes into the screen's 4 KB packet buffer, not its command buffer (the caller
        /// waits after each packet), and USB (~30 KB/s) can't outrun the wheel's UART (~51 KB/s). Not mirrored.
        /// Pending commands go first (paced).
        /// </summary>
        public void Raw(byte[] data)
        {
            lock (lk)
            {
                if (count > 0) SendNow(count);
                // (a file's bytes go to the screen as they are: compact mode off around them)
                bool wasCompact = compact;
                if (wasCompact) DisableCompact();
                try { RawBytes(data); }
                finally { if (wasCompact) EnableCompact(); }
            }
        }

        private void RawBytes(byte[] data)
        {
            {
                for (int o = 0; o < data.Length; o += 61)
                {
                    int n = Math.Min(61, data.Length - o);
                    Array.Copy(data, o, pending, 0, n);
                    GiveReportsRoom();
                    c.ScreenBytes(pending, n);
                    Bytes += n;
                }
                count = 0;
                lastSend = DateTime.UtcNow;
                credit = 0; creditAt = pace.Elapsed.TotalSeconds; // the next commands wait for the screen as after a burst
            }
        }

        /// <summary>Waits `ms` with nothing sent to the screen (it is busy, e.g. writing a file), the lights kept going.</summary>
        public void Pause(int ms)
        {
            FlushCore();
            var until = pace.Elapsed.TotalMilliseconds + ms;
            while (pace.Elapsed.TotalMilliseconds < until)
            {
                try { Waiting?.Invoke(); } catch { }
                Thread.Sleep(Math.Max(1, Math.Min(10, (int)(until - pace.Elapsed.TotalMilliseconds))));
            }
        }

        private void SendNow(int n)
        {
            // The wheel ends compact mode when no screen packet came for a second (its first packet after that goes to the
            // screen as it is). After a pause that long, or close to it: an empty packet first, then the mode again.
            if (compact && n > 0 && (DateTime.UtcNow - lastSend).TotalMilliseconds > 600)
            {
                c.ScreenBytes(pending, 0);
                c.WriteRam(FxLink.CompactAt, BitConverter.GetBytes(FxLink.CompactMagic));
            }
            if (n > 0)
            {
                double t = pace.Elapsed.TotalSeconds;
                credit = Math.Min(Burst, credit + (t - creditAt) * Rate);
                creditAt = t;
                double need = compact && pendingText > 0 ? Math.Min(Burst, Math.Max(n, pendingText * Rate / CompactRate)) : n;
                while (credit < need)
                {
                    try { Waiting?.Invoke(); } catch { }
                    t = pace.Elapsed.TotalSeconds;
                    credit = Math.Min(Burst, credit + (t - creditAt) * Rate);
                    creditAt = t;
                    if (credit < need) Thread.Sleep(Math.Min(10, (int)Math.Ceiling((need - credit) * 1000 / Rate)));
                }
                // (compact: what the wheel writes for this report, at the UART's pace)
                credit -= compact && pendingText > 0 ? Math.Max(n, pendingText * Rate / CompactRate) : n;
                pendingText = 0;
                GiveReportsRoom();
            }
            // (diagnostics: the longest pause between two screen packets; a second of none and the wheel takes the screen back)
            { double gap = (DateTime.UtcNow - lastSend).TotalMilliseconds; if (lastSend != default(DateTime) && gap < 60000) { if (gap > MaxGapMs) MaxGapMs = gap; if (gap > 900) LongGaps++; } }
            c.ScreenBytes(pending, n);
            Bytes += n;
            count = 0;
            lastSend = DateTime.UtcNow;
        }

        public void Dispose() { keepalive?.Dispose(); keepalive = null; }
    }

    /// <summary>Every LED's colour from the PC (build 4, mode "FXL1"+4). Black = off. A power cycle clears the mode.</summary>
    internal sealed class FxLedWriter
    {
        public const int LedCount = 48;       // table size; the wheel has 38 (0-11 buttons, 12-16 encoders, 17-22 side, 23-37 rev)
        private const uint Magic = 0x46584C31; // 'FXL1'
        private const uint ModeAll = Magic + 4;
        // Flash 0x08037274-0x080372F3 of stock 1.3.11 (palettes + LED chain map): the patch redirects reads of that
        // range to Ctrl+0x10, so the mirror must hold these bytes before any LED mode is switched on.
        private static readonly byte[] StockMirror = Hex(
            "000000000082000000dc320000d26e00001eaa00a0030000dc1d8b00ff4a0000949ba00000000000" +
            "000000000082000000a93c0000e6a000001eaa00a0030000dc1d8b00ff7200009494a00000000000" +
            "020205020401000207021e011d011c0119011a011b010a010b010c010d010e010f011001110112011301140115011601");

        private readonly FxConnection c;
        private readonly byte[] leds = new byte[LedCount * 4];

        public FxLedWriter(FxConnection c) { this.c = c; }

        private static byte[] Hex(string h)
        {
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++) b[i] = Convert.ToByte(h.Substring(i * 2, 2), 16);
            return b;
        }

        /// <summary>brightness: 1-90 (the patch caps it at 90, the most stock firmware drives an LED); 0 = the wheel's own.</summary>
        public void Set(int led, byte r, byte g, byte b, byte brightness)
        {
            leds[led * 4] = b; leds[led * 4 + 1] = r; leds[led * 4 + 2] = g; leds[led * 4 + 3] = brightness;
        }

        /// <summary>LEDs 0-37 (three stores).</summary>
        public void Send()
        {
            var part = new byte[38 * 4];
            Array.Copy(leds, part, part.Length);
            c.WriteRamBlock(FxConnection.Ctrl + 0x90, part);
        }

        /// <summary>Stock mirror and the current table first, then the mode, so no frame shows unseeded RAM.</summary>
        public void Enable()
        {
            c.WriteRam(FxConnection.Ctrl, BitConverter.GetBytes(0u));
            c.WriteRamBlock(FxConnection.Ctrl + 0x10, StockMirror);
            c.WriteRamBlock(FxConnection.Ctrl + 0x90, leds);
            c.WriteRam(FxConnection.Ctrl, BitConverter.GetBytes(ModeAll));
        }

        /// <summary>Back to the wheel's own colours (SimPro's settings).</summary>
        public void Disable() => c.WriteRam(FxConnection.Ctrl, BitConverter.GetBytes(0u));
    }
}
