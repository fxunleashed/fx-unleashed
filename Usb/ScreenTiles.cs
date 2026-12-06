using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Security.Cryptography;

namespace User.FXProRpmSync
{
    /// <summary>
    /// A piece of a dash's static layer as a picture on the screen's RAM drive (FXProDashes docs/screen-images.md):
    /// drawn with one `sets "ramv: X, Y, ram/NAME"` instead of many `fill`s. A tile of one colour has no file and is
    /// drawn with one `fill`.
    /// </summary>
    internal sealed class ScreenTile
    {
        /// <summary>File name on the RAM drive (from the JPEG's hash, so equal tiles are shared); null = one colour.</summary>
        public string Name;
        /// <summary>Where it goes, in dash coordinates.</summary>
        public Rectangle R;
        /// <summary>RGB565, for a tile without a file.</summary>
        public int Colour;
        public byte[] Jpeg;
    }

    /// <summary>
    /// A dash's static layer cut into pictures for the screen's RAM drive: a grid (drawing the dash, and putting areas
    /// back) and, for values over a background that isn't one colour, a band tile each (the background under the value's
    /// text, so a new value is the band and the text: two commands that touch nothing else).
    /// </summary>
    internal sealed class ScreenTiles
    {
        /// <summary>Grid cell: 160 x 160 = 5 x 3 tiles. Bigger tiles cost less RAM (each JPEG carries its own tables,
        /// ~600 bytes) but put back more around a change; measured on a busy background: 160 px ~ one full picture.</summary>
        public const int Grid = 160;
        public const long Quality = 88;

        public readonly List<ScreenTile> GridTiles = new List<ScreenTile>();
        /// <summary>By element index.</summary>
        public readonly Dictionary<int, ScreenTile> Bands = new Dictionary<int, ScreenTile>();
        /// <summary>Pictures that come and go (an image element with a condition: tyre compound, pit or headlight icons),
        /// by element index: the picture over the static layer under it, drawn with one command when it shows (with fills
        /// a 59 px icon took ~840 fills, ~19 KB, ~0.8 s, every time the Ferrari 488 dash showed).</summary>
        public readonly Dictionary<int, ScreenTile> Pictures = new Dictionary<int, ScreenTile>();
        /// <summary>A picture bigger than this stays drawn with fills (a full-screen splash would take a big part of the drive).</summary>
        public const int MaxPicture = 24 * 1024;

        /// <summary>The files this dash needs on the screen (each once).</summary>
        public IEnumerable<ScreenTile> Files =>
            GridTiles.Concat(AreaTiles).Concat(Bands.Values).Concat(Pictures.Values).Concat(Variants).Concat(FrameTiles).Where(t => t.Name != null).GroupBy(t => t.Name).Select(g => g.First());

        /// <summary>The pictures of an animated screensaver (GifSaver): its first frame, then the part that changes in each
        /// of the others, drawn in turn. Their R is relative to the picture's own corner.</summary>
        public readonly List<ScreenTile> FrameTiles = new List<ScreenTile>();

        /// <summary>What's under a box that comes and goes (a setting pop-up, a lap summary), exactly its area: put back when
        /// it goes instead of the whole grid tiles it touches, and every element in them (DashRenderer.EnableTiles).</summary>
        public readonly List<ScreenTile> AreaTiles = new List<ScreenTile>();

        /// <summary>More pictures of those shapes: with an overlay inside theirs under them (a flag inside the race start
        /// screen), or in another of their colours (a speed-coloured oval), so they're drawn from a file in that state too
        /// (DashRenderer picks the one that matches).</summary>
        public readonly List<ScreenTile> Variants = new List<ScreenTile>();

        /// <summary>RAM-drive bytes the files take (their sizes; the drive adds a small entry per file).</summary>
        public int Bytes => Files.Sum(t => t.Jpeg.Length);
        public int FileCount => Files.Count();

        /// <summary>The tiles of a grid cell that a dash-coordinate rectangle touches.</summary>
        public IEnumerable<ScreenTile> GridTilesIn(Rectangle area) => GridTiles.Where(t => t.R.IntersectsWith(area));

        /// <summary>A rectangle grown to whole grid cells.</summary>
        public static Rectangle Snap(Rectangle r)
        {
            if (r.Width <= 0 || r.Height <= 0) return r;
            int x0 = r.Left / Grid * Grid, y0 = r.Top / Grid * Grid;
            int x1 = (r.Right + Grid - 1) / Grid * Grid, y1 = (r.Bottom + Grid - 1) / Grid * Grid;
            return Rectangle.Intersect(Rectangle.FromLTRB(x0, y0, x1, y1), new Rectangle(0, 0, DashRenderer.Width, DashRenderer.Height));
        }

        /// <summary>A tile of `bmp` (full-colour static layer, 32 bpp) over `r`, `px` being its RGB565 pixels.</summary>
        public static ScreenTile Make(Bitmap bmp, int[] px, Rectangle r, long quality = 0)
        {
            var t = new ScreenTile { R = r };
            int c0 = px[r.Y * DashRenderer.Width + r.X];
            bool one = true;
            for (int y = r.Top; y < r.Bottom && one; y++)
                for (int x = r.Left; x < r.Right; x++)
                    if (px[y * DashRenderer.Width + x] != c0) { one = false; break; }
            if (one) { t.Colour = c0; return t; }
            using (var part = bmp.Clone(r, PixelFormat.Format24bppRgb))
                t.Jpeg = Jpeg(part, quality > 0 ? quality : Quality);
            t.Name = NameFor(t.Jpeg);
            Registry[t.Name] = t.Jpeg;
            return t;
        }

        /// <summary>A tile of a picture already cut to `r` (32 bpp, r's size).</summary>
        /// <summary>JPEG quality of the pictures of shapes that come and go (MakeFrom; overlays' ovals, frames, logos): 75 looks
        /// the same as 88 on them on the wheel's screen and takes a third less of the RAM drive. The dash itself uses Quality.</summary>
        public static long PictureQuality = 75;

        public static ScreenTile MakeFrom(Bitmap part, Rectangle r, long quality = 0)
        {
            var t = new ScreenTile { R = r };
            using (var rgb = part.Clone(new Rectangle(0, 0, part.Width, part.Height), PixelFormat.Format24bppRgb))
                t.Jpeg = Jpeg(rgb, quality > 0 ? quality : PictureQuality);
            t.Name = NameFor(t.Jpeg);
            Registry[t.Name] = t.Jpeg;
            return t;
        }

        public static string NameFor(byte[] jpeg)
        {
            using (var sha = SHA1.Create())
                return "t" + BitConverter.ToString(sha.ComputeHash(jpeg), 0, 5).Replace("-", "").ToLowerInvariant() + ".jpg";
        }

        public static byte[] Jpeg(Bitmap bmp, long quality)
        {
            var enc = ImageCodecInfo.GetImageEncoders().First(e => e.MimeType == "image/jpeg");
            using (var ps = new EncoderParameters(1))
            using (var ms = new MemoryStream())
            {
                ps.Param[0] = new EncoderParameter(Encoder.Quality, quality);
                bmp.Save(ms, enc, ps);
                return ms.ToArray();
            }
        }

        /// <summary>Every tile built in this process, by name: what previews and the screen mirror draw for `ramv`.</summary>
        public static readonly ConcurrentDictionary<string, byte[]> Registry = new ConcurrentDictionary<string, byte[]>();

        private static readonly ConcurrentDictionary<string, System.Drawing.Size> sizes = new ConcurrentDictionary<string, System.Drawing.Size>();

        /// <summary>A RAM-drive picture's size by its file name (empty: not one of ours).</summary>
        public static System.Drawing.Size SizeOf(string name)
        {
            if (sizes.TryGetValue(name, out var s)) return s;
            if (!Registry.TryGetValue(name, out var jpeg)) return System.Drawing.Size.Empty;
            if (IsRaw(jpeg)) return sizes[name] = new System.Drawing.Size(jpeg[20] | jpeg[21] << 8, jpeg[22] | jpeg[23] << 8);
            try { using (var ms = new System.IO.MemoryStream(jpeg)) using (var img = System.Drawing.Image.FromStream(ms, false, false)) s = img.Size; }
            catch (ArgumentException) { s = System.Drawing.Size.Empty; }
            return sizes[name] = s;
        }

        /// <summary>
        /// A tile as raw pixels in the screen's own picture container (FXProDashes docs/screen-images.md, `hmipicxi`): the
        /// 8-byte magic, a 24-byte picture record with type 0, then W x H RGB565 pixels, row by row. The screen's picture
        /// routine (FUN_0002EA48) copies a type-0 picture whose size is exactly W * H * 2 straight into a bitmap and draws
        /// it: no JPEG decode, which is most of what a small picture costs it (~7.5 ms each, measured). 2 bytes a pixel on
        /// the RAM drive, so for small pictures only.
        /// </summary>
        /// <summary>
        /// Values over artwork get their piece of it as raw pixels where that fits (the default): putting it back before
        /// a new number is then ~1 ms for the screen instead of a JPEG's ~8. The smallest first, each at most
        /// <see cref="RawTileMax"/> bytes, a dash at most <see cref="RawDashBudget"/> more than its JPEGs took.
        /// </summary>
        public static bool RawBands = false;
        public static int RawTileMax = 16000, RawDashBudget = 90000;

        public static bool IsRaw(byte[] d) =>
            d != null && d.Length > 32 && d[0] == 'h' && d[1] == 'm' && d[2] == 'i' && d[3] == 'p' && d[4] == 'i' && d[5] == 'c' && d[6] == 'x' && d[7] == 'i';

        /// <summary>A raw picture's file name (RawPicture names them r...).</summary>
        public static bool IsRawName(string name) => name != null && name.Length > 0 && name[0] == 'r';

        /// <summary>A RAM-drive file as a picture: a JPEG, or raw pixels in the screen's container.</summary>
        public static Bitmap Decode(byte[] data)
        {
            if (!IsRaw(data)) { using (var ms = new System.IO.MemoryStream(data)) return new Bitmap(Image.FromStream(ms)); }
            int w = data[20] | data[21] << 8, h = data[22] | data[23] << 8;
            var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            var px = new int[w * h];
            for (int i = 0, o = 32; i < px.Length && o + 1 < data.Length; i++, o += 2)
            {
                int p = data[o] | data[o + 1] << 8;
                int r = (p >> 11) & 31, g = (p >> 5) & 63, b = p & 31;
                px[i] = unchecked((int)0xFF000000) | ((r << 3 | r >> 2) << 16) | ((g << 2 | g >> 4) << 8) | (b << 3 | b >> 2);
            }
            var bd = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
            System.Runtime.InteropServices.Marshal.Copy(px, 0, bd.Scan0, px.Length);
            bmp.UnlockBits(bd);
            return bmp;
        }

        public static ScreenTile RawPicture(ScreenTile t)
        {
            if (t?.Jpeg == null) return null;
            int w = t.R.Width, h = t.R.Height;
            var data = new byte[32 + w * h * 2];
            System.Text.Encoding.ASCII.GetBytes("hmipicxi").CopyTo(data, 0);
            data[8] = 10; data[9] = 100;                               // qumo, quality (as built-in pictures have them)
            // alphaen 0, type 0 (raw), id, encodeen, dataaddr: the screen fills in id, encodeen, dataaddr and the size
            data[20] = (byte)w; data[21] = (byte)(w >> 8); data[22] = (byte)h; data[23] = (byte)(h >> 8);
            BitConverter.GetBytes(w * h * 2).CopyTo(data, 24);
            try
            {
                using (var ms = new System.IO.MemoryStream(t.Jpeg))
                using (var img = new System.Drawing.Bitmap(ms))
                {
                    if (img.Width < w || img.Height < h) return null;
                    for (int y = 0, o = 32; y < h; y++)
                        for (int x = 0; x < w; x++, o += 2)
                        {
                            var c = img.GetPixel(x, y);
                            int p = ((c.R >> 3) << 11) | ((c.G >> 2) << 5) | (c.B >> 3);
                            data[o] = (byte)p; data[o + 1] = (byte)(p >> 8);
                        }
                }
            }
            catch (ArgumentException) { return null; }
            var raw = new ScreenTile { R = t.R, Jpeg = data };
            raw.Name = "r" + NameFor(data).Substring(1);
            Registry[raw.Name] = data;
            return raw;
        }

        /// <summary>The `ramv` command that draws a tile at its place shifted by the dash's padding.</summary>
        public static string Ramv(ScreenTile t, int dx, int dy) =>
            string.Format(System.Globalization.CultureInfo.InvariantCulture, "sets \"ramv: {0}, {1}, ram/{2}\"", t.R.X + dx, t.R.Y + dy, t.Name);

        /// <summary>Parses a `ramv` command: (x, y, file name), or null.</summary>
        public static Tuple<int, int, string> ParseRamv(string cmd)
        {
            const string head = "sets \"ramv: ";
            if (!cmd.StartsWith(head, StringComparison.Ordinal) || !cmd.EndsWith("\"", StringComparison.Ordinal)) return null;
            var parts = cmd.Substring(head.Length, cmd.Length - head.Length - 1).Split(new[] { ", " }, StringSplitOptions.None);
            if (parts.Length != 3 || !int.TryParse(parts[0], out int x) || !int.TryParse(parts[1], out int y)) return null;
            string path = parts[2];
            return path.StartsWith("ram/", StringComparison.Ordinal) ? Tuple.Create(x, y, path.Substring(4)) : null;
        }
    }
}

namespace User.FXProRpmSync
{
    /// <summary>
    /// What dashes take on the screen's RAM drive (their tiles), for the dashes page and the designer. Cached per dash
    /// version; building a dash's tiles takes ~0.1 s, so call it off the UI thread.
    /// </summary>
    internal static class DashRam
    {
        private static readonly ConcurrentDictionary<string, ScreenTiles> cache = new ConcurrentDictionary<string, ScreenTiles>();

        private static string Key(DashDefinition d) =>
            (d.Id ?? "") + "|" + Newtonsoft.Json.JsonConvert.SerializeObject(d.Elements).GetHashCode() + "|" + (d.Images?.Count ?? 0);

        /// <summary>The dash's tiles (as the wheel gets them), or null if it can't be drawn.</summary>
        public static ScreenTiles TilesOf(DashDefinition d)
        {
            if (d == null) return null;
            string key = Key(d);
            if (cache.TryGetValue(key, out var t)) return t;
            try
            {
                using (var p = new PreviewScreen()) t = new DashRenderer(p, d, 0, 0).EnableTiles();
            }
            catch { t = null; }
            if (t != null) cache[key] = t;
            return t;
        }

        /// <summary>Bytes on the drive for one dash.</summary>
        public static int Bytes(DashDefinition d) => TilesOf(d)?.Bytes ?? 0;

        /// <summary>What several dashes take on the drive together, in accounted bytes (files they share counted once).</summary>
        public static int Bytes(IEnumerable<DashDefinition> dashes) =>
            dashes.Where(d => d != null).Select(TilesOf).Where(t => t != null).SelectMany(t => t.Files)
                  .GroupBy(f => f.Name).Sum(g => ScreenRam.Accounted(g.First().Jpeg.Length));

        /// <summary>"36 KB".</summary>
        public static string Text(int bytes) => bytes <= 0 ? "0 KB" : $"{Math.Max(1, (bytes + 512) / 1024)} KB";
    }
}
