using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading;

namespace User.FXProRpmSync
{
    /// <summary>
    /// Wheel patch build 10 (FXProDashes tools/fw/build_compact.py): reading the wheel's memory back, and the compact
    /// screen commands the wheel expands.
    ///
    /// Read-back: a query word at Ctrl+0x178 with an address at Ctrl+0x17C; the wheel's main loop answers on its next
    /// pass in the status word (0x20000850), whose low byte is the last byte of the F1 status report the PC gets. One
    /// byte a query, so it is for small things: the screen's replies (the ring the stock app fills and never reads),
    /// counters, and a sum of the expander's flash page before compact mode is ever switched on.
    /// </summary>
    internal static class FxLink
    {
        public const int Build = 10;
        public const uint QueryPeek = 0x46585132;   // 'FXQ2'
        public const uint QuerySum = 0x46585133;    // 'FXQ3'
        private const uint QueryAt = FxConnection.Ctrl + 0x178, SumAt = FxConnection.Ctrl + 0x184;
        private const byte SumDone = 0x5A;

        public const uint CompactAt = FxConnection.Ctrl + 0x1A0;
        public const uint CompactMagic = 0x46584331; // 'FXC1'
        public const uint DroppedAt = FxConnection.Ctrl + 0x1A8, ExpandedAt = FxConnection.Ctrl + 0x1AC;

        /// <summary>The expander as build 10 puts it in flash: where, how long, and its sum (build_compact.py prints it).
        /// Compact mode is only ever switched on for a wheel that reads back exactly this.</summary>
        public const uint ExpandAt = 0x08037800;
        public const int ExpandLength = 824;
        public const uint ExpandSum = 0xC4A36775;

        /// <summary>
        /// Build 11 (FXProDashes tools/fw/build_service.py, fx11/expand.c): the same page with `service` added, which
        /// the wheel's main loop runs while 'FXM1' is at <see cref="MirrorAt"/>: the count of bytes the screen has
        /// answered is kept in the status word (one status read, no query), and when the PC's screen packets stop for a
        /// second the wheel sends the screen `com_star` and `ref_star` itself. A query answered switches it off (the
        /// answer is in the same word): <see cref="AfterQuery"/> switches it on again.
        /// </summary>
        public const int ServiceBuild = 11;
        public const int ServiceLength = 952;
        public const uint ServiceSum = 0xEF9F5094;
        public const uint MirrorAt = FxConnection.Ctrl + 0x1B0;
        public const uint MirrorMagic = 0x46584D31; // 'FXM1'
        /// <summary>A second place for the RAM drive's power token (the status word shows the screen's answers while
        /// `service` runs): 'TK', 0, the token.</summary>
        public const uint TokenAt = FxConnection.Ctrl + 0x1B8;
        public static uint TokenWord(int token) => 0x544B0000u | (uint)(token & 0xFF);

        /// <summary>The page's length and sum as the build puts it in flash (0 = a build this plugin doesn't know).</summary>
        public static (int Length, uint Sum) Page(int build) =>
            build == Build ? (ExpandLength, ExpandSum) : build == ServiceBuild ? (ServiceLength, ServiceSum) : (0, 0u);

        /// <summary>Called before a query borrows the status word, and after every query (the word is free again).</summary>
        public static Action BeforeQuery;
        public static Action<FxConnection> AfterQuery;

        // Several queries as one (reading the screen's answer is a query a byte): the two calls above once around all of them.
        private static int depth;
        private static readonly object depthLock = new object();
        private sealed class Scope : IDisposable
        {
            private FxConnection c;
            public Scope(FxConnection c) { this.c = c; }
            public void Dispose()
            {
                if (c == null) return;
                bool last;
                lock (depthLock) last = --depth == 0;
                if (last) try { AfterQuery?.Invoke(c); } catch { }
                c = null;
            }
        }

        /// <summary>From now until it's disposed, queries count as one (BeforeQuery now, AfterQuery at the end).</summary>
        public static IDisposable Batch(FxConnection c) => Enter(c);

        private static Scope Enter(FxConnection c)
        {
            bool first;
            lock (depthLock) first = depth++ == 0;
            if (first) try { BeforeQuery?.Invoke(); } catch { }
            return new Scope(c);
        }

        /// <summary>The screen's replies as the wheel keeps them: 512 bytes, head (next to write) and tail; the stock app
        /// stops storing when the ring is full and never empties it, so the PC moves the tail up itself.</summary>
        public const uint RxRing = 0x200005CC, RxHead = 0x200007CC, RxTail = 0x200007D0;
        /// <summary>The bytes waiting for the screen's UART: 5000, head and tail.</summary>
        public const uint TxHead = 0x20001BDC, TxTail = 0x20001BE0;
        public const int TxSize = 5000;

        /// <summary>Memory the PC may ask for: the app's RAM and its flash (anything else could stop the wheel).</summary>
        private static bool Readable(uint a, int n) =>
            (a >= 0x20000000 && a + (uint)n <= 0x20008000) || (a >= 0x08020000 && a + (uint)n <= 0x08040000);

        /// <summary>One byte of the wheel's memory, or null (no answer, or not build 10). Asked twice with the status word
        /// preset to 0x00 and 0xFF: a main loop that hadn't answered yet would show the presets, which differ.</summary>
        public static byte? Peek(FxConnection c, string path, uint address)
        {
            if (!Readable(address, 1)) throw new ArgumentException("not the wheel app's RAM or flash");
            var q = new byte[8];
            BitConverter.GetBytes(QueryPeek).CopyTo(q, 0);
            BitConverter.GetBytes(address).CopyTo(q, 4);
            using (Enter(c))
            try
            {
                for (int attempt = 0; attempt < 6; attempt++)
                {
                    int a = Ask(c, path, q, 0x00), b = a < 0 ? -1 : Ask(c, path, q, 0xFF);
                    if (a >= 0 && a == b) return (byte)a;
                    Thread.Sleep(2 + attempt * 3);
                }
                return null;
            }
            finally { PutBack(c); }
        }

        /// <summary>
        /// What the status word holds when nothing is being asked: the plugin keeps a token there to tell whether the wheel
        /// (and with it the screen's RAM) lost power (ScreenRam.Token). Every read-back borrows the word, so it is put back.
        /// </summary>
        public static Func<uint> StatusWord = () => 0;

        private static void PutBack(FxConnection c)
        {
            try { c.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes(StatusWord())); } catch { }
        }

        private static int Ask(FxConnection c, string path, byte[] query, byte preset)
        {
            c.WriteRam(FxUsb.MarkerWord, new byte[] { preset, 0, 0, 0 });
            c.WriteRam(QueryAt, query);
            var st = FxUsb.ReadStatus(path);
            return st == null ? -1 : st.Marker;
        }

        /// <summary>A 16-bit value that changes while it's read (a ring's head): its high byte before and after its low one
        /// must agree.</summary>
        public static int? Peek16(FxConnection c, string path, uint address)
        {
            for (int attempt = 0; attempt < 4; attempt++)
            {
                var hi = Peek(c, path, address + 1); var lo = Peek(c, path, address); var hi2 = Peek(c, path, address + 1);
                if (hi == null || lo == null || hi2 == null) return null;
                if (hi == hi2) return hi.Value << 8 | lo.Value;
            }
            return null;
        }

        public static uint? Peek32(FxConnection c, string path, uint address)
        {
            uint v = 0;
            for (int k = 0; k < 4; k++)
            {
                var b = Peek(c, path, address + (uint)k);
                if (b == null) return null;
                v |= (uint)b.Value << (8 * k);
            }
            return v;
        }

        /// <summary>The wheel's own sum of a stretch of its memory (rotate left 5, xor each byte), or null.</summary>
        public static uint? Sum(FxConnection c, string path, uint address, int length)
        {
            if (length < 0 || length > 4095 || !Readable(address, length)) throw new ArgumentException("not the wheel app's RAM or flash");
            var q = new byte[12];
            BitConverter.GetBytes(QuerySum).CopyTo(q, 0);
            BitConverter.GetBytes(address).CopyTo(q, 4);
            BitConverter.GetBytes((uint)length).CopyTo(q, 8);
            using (Enter(c))
            try
            {
                c.WriteRam(FxUsb.MarkerWord, new byte[4]);
                c.WriteRam(QueryAt, q);
                for (int i = 0; i < 20; i++)
                {
                    var st = FxUsb.ReadStatus(path);
                    if (st == null) return null;
                    if (st.Marker == SumDone) return Peek32(c, path, SumAt);
                    Thread.Sleep(5);
                }
                return null;
            }
            finally { PutBack(c); }
        }

        public static uint RolSum(byte[] data)
        {
            uint h = 0;
            foreach (byte b in data) h = ((h << 5) | (h >> 27)) ^ b;
            return h;
        }

        /// <summary>The expander is in the wheel's flash exactly as built: the one condition for compact mode.</summary>
        public static bool ExpanderIntact(FxConnection c, string path, int build = Build) => Page(build).Length > 0 && Sum(c, path, ExpandAt, Page(build).Length) == Page(build).Sum;
    }

    /// <summary>
    /// Screen commands in the wheel's compact form (build 10, fx10/expand.c) and back. A fill is 8 bytes instead of ~24, a
    /// text 13 + its letters instead of ~42 + its letters, a text into a box the wheel remembers 3 + its letters.
    /// </summary>
    internal sealed class CompactCodec
    {
        public const int Slots = 64, SlotBytes = 11, MaxReport = 61;
        private const byte OpFill = 1, OpRaw = 2, OpXstr = 3, OpDefSlot = 4, OpSlot = 5, OpSlotColour = 6;

        // boxes seen (their 9 bytes of place, font, background, alignment): how often, and the slot once they have one
        private readonly Dictionary<string, int> seen = new Dictionary<string, int>();
        private readonly Dictionary<string, int> slotOf = new Dictionary<string, int>();
        private readonly string[] slotKey = new string[Slots];
        private readonly int[] slotColour = new int[Slots];
        private readonly long[] slotUsed = new long[Slots];
        private long clock;

        /// <summary>Nothing is remembered any more (the wheel was restarted, or another PC session used the slots).</summary>
        public void Reset() { seen.Clear(); slotOf.Clear(); Array.Clear(slotKey, 0, Slots); clock = 0; }

        /// <summary>A text command as one or two compact commands (each goes into a report whole).</summary>
        public List<byte[]> Encode(string cmd)
        {
            var list = new List<byte[]>(2);
            if (cmd.StartsWith("fill ", StringComparison.Ordinal) && Ints(cmd, 5, cmd.Length, 5, out var f) && Box(f) && f[4] <= 0xFFFF)
            {
                var b = new byte[8];
                b[0] = OpFill; PackBox(f, b, 1); b[6] = (byte)f[4]; b[7] = (byte)(f[4] >> 8);
                list.Add(b);
                return list;
            }
            int q = cmd.StartsWith("xstr ", StringComparison.Ordinal) ? cmd.IndexOf('"') : -1;
            if (q > 0 && cmd.Length >= q + 2 && cmd[cmd.Length - 1] == '"' && cmd[q - 1] == ',' && Ints(cmd, 5, q - 1, 10, out var a) && Box(a)
                && a[4] <= 255 && a[5] <= 0xFFFF && a[6] <= 0xFFFF && a[7] <= 3 && a[8] <= 3 && a[9] <= 3)
            {
                string text = cmd.Substring(q + 1, cmd.Length - q - 2);
                int n = text.Length;
                if (n <= MaxReport - 13 && text.IndexOf('"') < 0)
                {
                    var par = new byte[SlotBytes];
                    PackBox(a, par, 0);
                    par[5] = (byte)a[4]; par[6] = (byte)a[5]; par[7] = (byte)(a[5] >> 8); par[8] = (byte)a[6]; par[9] = (byte)(a[6] >> 8);
                    par[10] = (byte)(a[7] | a[8] << 2 | a[9] << 4);
                    // the box without the text's colour: values change colour far more often than place
                    string key = Convert.ToBase64String(par, 0, 6) + Convert.ToBase64String(par, 8, 3);
                    clock++;
                    if (!slotOf.TryGetValue(key, out int slot))
                    {
                        seen.TryGetValue(key, out int times);
                        seen[key] = times + 1;
                        if (times == 0)
                        {
                            // the first time: the whole command (most labels are drawn once)
                            var x = new byte[13 + n];
                            x[0] = OpXstr; Array.Copy(par, 0, x, 1, SlotBytes); x[12] = (byte)n;
                            Ascii(text, x, 13);
                            list.Add(x);
                            if (seen.Count > 4096) seen.Clear();
                            return list;
                        }
                        // drawn again: the wheel remembers the box (the slot unused the longest gives way)
                        slot = Array.IndexOf(slotKey, null);
                        if (slot < 0) { slot = 0; for (int k = 1; k < Slots; k++) if (slotUsed[k] < slotUsed[slot]) slot = k; }
                        if (slotKey[slot] != null) slotOf.Remove(slotKey[slot]);
                        slotKey[slot] = key; slotOf[key] = slot; slotColour[slot] = a[5];
                        var d = new byte[2 + SlotBytes];
                        d[0] = OpDefSlot; d[1] = (byte)slot; Array.Copy(par, 0, d, 2, SlotBytes);
                        list.Add(d);
                    }
                    slotUsed[slot] = clock;
                    bool same = slotColour[slot] == a[5];
                    var s = new byte[(same ? 3 : 5) + n];
                    s[0] = same ? OpSlot : OpSlotColour; s[1] = (byte)slot;
                    if (!same) { s[2] = (byte)a[5]; s[3] = (byte)(a[5] >> 8); }
                    s[same ? 2 : 4] = (byte)n;
                    Ascii(text, s, same ? 3 : 5);
                    list.Add(s);
                    return list;
                }
            }
            var raw = new byte[2 + cmd.Length];
            if (raw.Length > MaxReport) throw new ArgumentException("screen command too long (max 58 characters): " + cmd);
            raw[0] = OpRaw; raw[1] = (byte)cmd.Length;
            Ascii(cmd, raw, 2);
            list.Add(raw);
            return list;
        }

        /// <summary>
        /// The bytes <see cref="Encode"/> would make of this command now, without remembering anything: for telling
        /// whether commands fit one report together before they're sent.
        /// </summary>
        public int SizeOf(string cmd)
        {
            if (cmd.StartsWith("fill ", StringComparison.Ordinal) && Ints(cmd, 5, cmd.Length, 5, out var f) && Box(f) && f[4] <= 0xFFFF) return 8;
            int q = cmd.StartsWith("xstr ", StringComparison.Ordinal) ? cmd.IndexOf('"') : -1;
            if (q > 0 && cmd.Length >= q + 2 && cmd[cmd.Length - 1] == '"' && cmd[q - 1] == ',' && Ints(cmd, 5, q - 1, 10, out var a) && Box(a)
                && a[4] <= 255 && a[5] <= 0xFFFF && a[6] <= 0xFFFF && a[7] <= 3 && a[8] <= 3 && a[9] <= 3)
            {
                int n = cmd.Length - q - 2;
                if (n <= MaxReport - 13 && cmd.IndexOf('"', q + 1) == cmd.Length - 1)
                {
                    var par = new byte[SlotBytes];
                    PackBox(a, par, 0);
                    par[5] = (byte)a[4]; par[6] = (byte)a[5]; par[7] = (byte)(a[5] >> 8); par[8] = (byte)a[6]; par[9] = (byte)(a[6] >> 8);
                    par[10] = (byte)(a[7] | a[8] << 2 | a[9] << 4);
                    string key = Convert.ToBase64String(par, 0, 6) + Convert.ToBase64String(par, 8, 3);
                    if (slotOf.TryGetValue(key, out int slot)) return (slotColour[slot] == a[5] ? 3 : 5) + n;
                    return seen.ContainsKey(key) ? 2 + SlotBytes + 3 + n : 13 + n;
                }
            }
            return 2 + cmd.Length;
        }

        private static void Ascii(string s, byte[] to, int at) { for (int i = 0; i < s.Length; i++) to[at + i] = (byte)s[i]; }

        private static bool Box(int[] v) => v[0] < 1024 && v[1] < 512 && v[2] < 1024 && v[3] < 2048;

        private static void PackBox(int[] v, byte[] to, int at)
        {
            ulong p = (ulong)v[0] | (ulong)v[1] << 10 | (ulong)v[2] << 19 | (ulong)v[3] << 29;
            for (int k = 0; k < 5; k++) to[at + k] = (byte)(p >> (8 * k));
        }

        /// <summary>Exactly `count` plain decimal numbers (no sign, no spaces, no leading zeros), comma separated, in [from, to).</summary>
        private static bool Ints(string s, int from, int to, int count, out int[] v)
        {
            v = new int[count];
            int k = 0, i = from;
            while (k < count)
            {
                int start = i, x = 0;
                while (i < to && s[i] >= '0' && s[i] <= '9' && i - start < 6) x = x * 10 + (s[i++] - '0');
                if (i == start || (s[start] == '0' && i - start > 1)) return false;
                v[k++] = x;
                if (k < count) { if (i >= to || s[i] != ',') return false; i++; }
            }
            return i == to;
        }

        /// <summary>
        /// What the wheel writes to the screen for a report's bytes (the expander, line for line: FXProDashes
        /// tools/fw/emu_compact.py `reference` is the same in Python and is what the firmware is checked against).
        /// `slots`: the wheel's 64 remembered boxes. For tests and for the mirror.
        /// </summary>
        public static byte[] Expand(byte[] data, int length, byte[] slots)
        {
            var o = new List<byte>();
            void T(string s) { foreach (char ch in s) o.Add((byte)ch); }
            void End() { o.Add(0xFF); o.Add(0xFF); o.Add(0xFF); }
            string B(byte[] b, int at) => string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},",
                b[at] | (b[at + 1] & 3) << 8, (b[at + 1] >> 2) | (b[at + 2] & 7) << 6, (b[at + 2] >> 3) | (b[at + 3] & 0x1F) << 5, (b[at + 3] >> 5) | b[at + 4] << 3);
            void X(byte[] par, int at, int pco, int textAt, int n)
            {
                T("xstr " + B(par, at) + string.Format(CultureInfo.InvariantCulture, "{0},{1},{2},{3},{4},{5},\"", par[at + 5], pco, par[at + 8] | par[at + 9] << 8,
                    par[at + 10] & 3, (par[at + 10] >> 2) & 3, (par[at + 10] >> 4) & 3));
                for (int i = 0; i < n; i++) o.Add(data[textAt + i]);
                o.Add((byte)'"'); End();
            }
            int p = 0, e = Math.Min(length, MaxReport);
            while (p < e)
            {
                int op = data[p++], left = e - p;
                if (op == 0) break;
                if (op == OpFill)
                {
                    if (left < 7) break;
                    T("fill " + B(data, p) + (data[p + 5] | data[p + 6] << 8).ToString(CultureInfo.InvariantCulture)); End();
                    p += 7;
                }
                else if (op == OpRaw)
                {
                    if (left < 1) break;
                    int n = data[p++];
                    if (n > left - 1) break;
                    for (int i = 0; i < n; i++) o.Add(data[p + i]);
                    End(); p += n;
                }
                else if (op == OpXstr)
                {
                    if (left < 12) break;
                    int n = data[p + 11];
                    if (n > left - 12) break;
                    X(data, p, data[p + 6] | data[p + 7] << 8, p + 12, n);
                    p += 12 + n;
                }
                else if (op == OpDefSlot)
                {
                    if (left < 12 || data[p] >= Slots) break;
                    Array.Copy(data, p + 1, slots, data[p] * SlotBytes, SlotBytes);
                    p += 12;
                }
                else if (op == OpSlot || op == OpSlotColour)
                {
                    int head = op == OpSlot ? 2 : 4;
                    if (left < head || data[p] >= Slots) break;
                    int at = data[p] * SlotBytes, n = data[p + head - 1];
                    if (n > left - head) break;
                    X(slots, at, op == OpSlot ? slots[at + 6] | slots[at + 7] << 8 : data[p + 1] | data[p + 2] << 8, p + head, n);
                    p += head + n;
                }
                else break;
            }
            return o.ToArray();
        }
    }
}
