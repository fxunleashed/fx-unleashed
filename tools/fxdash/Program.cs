using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using User.FXProRpmSync;

/// <summary>
/// fxdash: design FX Pro dashes from the command line (for people and AI agents). Output is JSON on stdout (except
/// files written); exit code 0 = ok, 1 = the dash has errors, 2 = usage or failure. See docs/dash-designer.md.
/// </summary>
internal static class FxDash
{
    private const string Usage = @"fxdash - FX Pro dash designer, command line

  fxdash schema                              the dash format: element types, fields, formats, limits (JSON)
  fxdash bindings                            data keys a dash can bind to
  fxdash fonts [--sample TEXT]               screen fonts: id, height, characters, width of TEXT
  fxdash suggest-font W H TEXT [--height PX] best font for a W x H box showing TEXT
  fxdash gate DASH.json [--out DIR] [--quick] [--ram | --no-ram] [--no-hold]
                                             EVERY check in one go, the long ones side by side: check, fit-bands, the demo
                                             lap, the wheel's demo with the RAM drive, the overlay sweeps; one short report
                                             (verdicts, problems, who makes whom draw again, the slowest frames) and a
                                             contact sheet of every page and overlay (exit 1 if anything fails)
  fxdash sheet DASH.json OUT.png [--no-ram]  one picture of everything the dash can show: preview, pages, every overlay
  fxdash check DASH.json [--pad L,T]         layout problems and draw cost (exit 1 if errors)
  fxdash render DASH.json OUT.png [--mode preview|demo] [--seconds N] [--pad L,T] [--page N] [--overlay K] [--tiles]
                                             picture of the dash as the wheel shows it
  fxdash frames DASH.json DIR [--seconds 20] [--start S] [--fps 10] [--pad L,T] [--tiles]
                                             the wheel's demo (overlays in turn, pages flipping) as numbered PNGs, for a video
  fxdash verify DASH.json [--seconds N] [--pad L,T] [--overlays] [--tiles] [--demo] [--no-hold] [--rate BYTES]
                                             the demo lap on a simulated wheel: USB traffic, flashes, drawing
                                             errors, top senders (exit 1 if not ok; default pad 10,20, 120 s)
  fxdash tune DASH.json [OUT.json]           automatic fixes for an import: samples from a demo lap, fonts, labels,
                                             gear font, value boxes overlapping text
  fxdash fit-bands DASH.json [OUT.json]      values whose text crosses a border line: nudged or a smaller font
  fxdash untangle DASH.json [OUT.json] [--tiles]
                                             elements that make each other draw again (verify's Forced): text boxes cut
                                             down to their text; kept only when the measured traffic falls
  fxdash builtin [ID] [OUT.json]             list built-in dashes, or write one out as a starting point
  fxdash simhub                              installed SimHub dashes
  fxdash simhub-screens NAME|PATH            screens of a SimHub dash
  fxdash import NAME|PATH OUT.json [--screen NAME|INDEX] [--no-images] [--colors N] [--max-seconds S] [--fit W,H] [--png OUT.png]
                                             (--fit: scale into W x H, e.g. 790,460 to leave the wheel's padding)
                                             convert a SimHub dash (report on stdout)
  fxdash serve [--port 8899]                 run the designer in the browser (no wheel; SimHub formulas not evaluated)
  fxdash package DASH.json LIBRARY_DIR --id ID --author NAME --license SPDX [--kind dash|saver] [--name N]
                 [--description D] [--games a,b] [--cars a,b] [--tags a,b] [--version 1.0.0] [--min-plugin V] [--source S (--permission URL | --maintained)]
                                             a library item: <dir>/dashes/<id>/{dash.json, meta.json, preview.png}
                                             (as the plugin's Package for the library; refuses js:/scripts) and <dir>/<id>.fxdash.zip, the
                                             file the library's Submit a dash form takes

  Options: --simhub DIR (SimHub's folder, default: SIMHUB_INSTALL_PATH or C:\Program Files (x86)\SimHub)";

    private static int Main(string[] args)
    {
        Console.OutputEncoding = new System.Text.UTF8Encoding(false); // JSON out is UTF-8 whatever the console's code page
        // FXDASH_NATIVE=0: ovals and rounded boxes with fills and pictures, as before ScreenShapes (for comparisons)
        if (Environment.GetEnvironmentVariable("FXDASH_NATIVE") == "0") DashRenderer.NativeShapes = false;
        try
        {
            var opts = Options(args, out var pos);
            FrameHold.NoClock(); // (simulated time: held frames aren't spaced by the PC's clock)
            DashLibrary.Root = opts.TryGetValue("simhub", out var sh) ? sh
                : Environment.GetEnvironmentVariable("SIMHUB_INSTALL_PATH") ?? @"C:\Program Files (x86)\SimHub";
            string cmd = pos.Count > 0 ? pos[0] : "help";
            (int L, int T) pad = opts.TryGetValue("pad", out var p) ? ParsePad(p) : (0, 0);
            switch (cmd)
            {
                case "schema": return Out(DashTools.Schema());
                case "bindings": return Out(DashTools.Bindings());
                case "fonts": return Out(DashTools.Fonts(opts.TryGetValue("sample", out var smp) ? smp : null));
                case "suggest-font":
                    Need(pos, 4);
                    return Out(DashTools.SuggestFont(int.Parse(pos[1]), int.Parse(pos[2]), pos[3], opts.TryGetValue("height", out var hh) ? double.Parse(hh) : 0));
                case "check":
                {
                    Need(pos, 2);
                    var result = DashTools.Check(Load(pos[1]), pad.L, pad.T);
                    Out(result);
                    return result.Ok ? 0 : 1;
                }
                case "render":
                {
                    Need(pos, 3);
                    var mode = opts.TryGetValue("mode", out var m) ? m : "preview";
                    double seconds = opts.TryGetValue("seconds", out var sec) ? double.Parse(sec) : 20;
                    int page = opts.TryGetValue("page", out var pg) ? int.Parse(pg) : 0;
                    // --overlay K: with that overlay brought up (its number from `fxdash sheet` or /api/overlays), as the wheel draws it
                    int overlay = opts.TryGetValue("overlay", out var ov) ? int.Parse(ov) : -1;
                    File.WriteAllBytes(pos[2], DashTools.Render(Load(pos[1]), mode, seconds, pad.L, pad.T, null, opts.ContainsKey("tiles"), page, overlay));
                    return Out(new { written = Path.GetFullPath(pos[2]), mode, page });
                }
                case "frames":
                {
                    // the wheel's demo as numbered PNGs (a video of the dash: ffmpeg -framerate FPS -i frame%05d.png out.mp4)
                    Need(pos, 3);
                    double seconds = opts.TryGetValue("seconds", out var sec) ? double.Parse(sec, System.Globalization.CultureInfo.InvariantCulture) : 20;
                    double start = opts.TryGetValue("start", out var st) ? double.Parse(st, System.Globalization.CultureInfo.InvariantCulture) : 0;
                    int fps = opts.TryGetValue("fps", out var f) ? int.Parse(f) : 10;
                    int n = DashTools.Frames(Load(pos[1]), pos[2], seconds, fps, pad.L, pad.T, opts.ContainsKey("tiles"), start);
                    return Out(new { folder = Path.GetFullPath(pos[2]), frames = n, fps });
                }
                case "pictures":
                {
                    // the pictures a dash keeps on the screen's RAM drive for shapes that come and go
                    Need(pos, 2);
                    using (var ps = new PreviewScreen())
                    {
                        var pr = new DashRenderer(ps, Load(pos[1]), 0, 0);
                        var list = pr.PictureList().ToList();
                        // --files DIR: every file the dash puts on the drive, as it goes there
                        if (opts.TryGetValue("files", out var dir))
                        {
                            Directory.CreateDirectory(dir);
                            foreach (var f in pr.Tiles.Files) File.WriteAllBytes(Path.Combine(dir, f.Name), f.Jpeg);
                        }
                        return Out(list);
                    }
                }
                case "verify":
                {
                    // the demo lap on a simulated wheel: traffic, flashes, drawing errors; exit 1 when not ok
                    Need(pos, 2);
                    double vsec = opts.TryGetValue("seconds", out var vs) ? double.Parse(vs, System.Globalization.CultureInfo.InvariantCulture) : 120;
                    var vpad = opts.ContainsKey("pad") ? pad : (10, 20);
                    // --no-hold: as before updates were sent as whole frames (every command shown as it comes)
                    if (opts.ContainsKey("no-hold")) FrameHold.Enabled = false;
                    // --no-atoms / --no-raw / --no-once: without what spares an update its held frame or its JPEG (to compare)
                    if (opts.ContainsKey("no-atoms")) FrameHold.Atoms = false;
                    if (opts.ContainsKey("no-raw")) ScreenTiles.RawBands = false;
                    // --atoms: as on wheel patch build 11 (updates that draw over themselves go as atoms, FrameHold.Atoms);
                    // --raw: values over artwork get its piece as raw pixels (ScreenTiles.RawBands)
                    if (opts.ContainsKey("no-cells")) DashRenderer.CellText = false;
                    if (opts.ContainsKey("atoms")) { ScreenModel.AtomGate = true; FrameHold.Atoms = true; }   // (off by default on the wheel: see FrameHold.Atoms)
                    // --copy-ms N: the model's time for the frame's copy at a refresh (for fitting it to the wheel)
                    if (opts.TryGetValue("copy-ms", out var cms)) ScreenModel.CopySeconds = double.Parse(cms, System.Globalization.CultureInfo.InvariantCulture) / 1000;
                    if (opts.ContainsKey("raw")) ScreenTiles.RawBands = true;
                    if (opts.ContainsKey("no-once")) FrameHold.WriteOnce = false;
                    // --budget BYTES: the frame budget (0 = off: every change drawn at once, as before it existed)
                    if (opts.TryGetValue("budget", out var bud)) DashRenderer.FrameBudgetBytes = int.Parse(bud);
                    // --rate BYTES: screen text a second (25000 plain; 44000 / 68000 with wheel patch build 10)
                    if (opts.TryGetValue("rate", out var rate))
                    {
                        ScreenModel.BytesPerSecond = double.Parse(rate, System.Globalization.CultureInfo.InvariantCulture);
                        FrameHold.SetRate(ScreenModel.BytesPerSecond);
                        ScreenModel.Compact = ScreenModel.BytesPerSecond >= 40000;
                        ScreenModel.WireBytesPerSecond = ScreenModel.BytesPerSecond >= 60000 ? 92160 : 51200;
                        // (as the plugin does on that link: the frame budget grows with it)
                        if (!opts.ContainsKey("budget")) DashRenderer.FrameBudgetBytes = (int)(DashRenderer.PlainFrameBudgetBytes * ScreenModel.BytesPerSecond / 25000);
                    }
                    // --fps N: every dash at this rate (10/15/30/60), whatever its own FrameRate says
                    if (opts.TryGetValue("fps", out var vfps)) DashDefinition.RateOverride = int.Parse(vfps);
                    if (Environment.GetEnvironmentVariable("FXDASH_WHY") != null) FrameHold.Why = new Dictionary<string, int>();
                    var vr = DashVerify.Run(Load(pos[1]), vpad.Item1, vpad.Item2, vsec, tiles: opts.ContainsKey("tiles"), overlays: opts.ContainsKey("overlays"), demoShowcase: opts.ContainsKey("demo"));
                    Out(vr);
                    if (FrameHold.Why != null) foreach (var w in FrameHold.Why.OrderByDescending(k => k.Value)) Console.Error.WriteLine(w.Value + "	" + w.Key);
                    return vr.Ok ? 0 : 1;
                }
                case "tune":
                {
                    // automatic fixes for an import: samples from a demo lap, fonts, labels, gear, overlapping boxes
                    Need(pos, 2);
                    var dash = Load(pos[1]);
                    var changes = DashTune.Run(dash);
                    string outPath = pos.Count > 2 ? pos[2] : pos[1];
                    File.WriteAllText(outPath, DashTools.Serialize(dash));
                    return Out(new { changes, written = Path.GetFullPath(outPath) });
                }
                case "gate":
                {
                    // everything a dash must pass, in one go (Gate.cs)
                    Need(pos, 2);
                    var gpad = opts.ContainsKey("pad") ? pad : (10, 20);
                    return Gate.Run(pos[1], opts.TryGetValue("out", out var gout) ? gout : null, opts.ContainsKey("ram"), opts.ContainsKey("no-ram"), opts.ContainsKey("quick"), gpad.Item1, gpad.Item2,
                        (opts.ContainsKey("no-hold") ? "--no-hold " : "") + (opts.TryGetValue("budget", out var gb) ? "--budget " + gb : ""));
                }
                case "sheet":
                {
                    Need(pos, 3);
                    var spad = opts.ContainsKey("pad") ? pad : (10, 20);
                    return Out(new { written = Gate.Sheet(Load(pos[1]), pos[2], spad.Item1, spad.Item2, !opts.ContainsKey("no-ram")) });
                }
                case "untangle":
                {
                    // elements that make each other draw again: their text boxes cut to their text, kept when traffic falls
                    Need(pos, 2);
                    var dash = Load(pos[1]);
                    var changes = DashTune.Untangle(dash, opts.ContainsKey("tiles"));
                    string outPath = pos.Count > 2 ? pos[2] : pos[1];
                    if (changes.Count > 0) File.WriteAllText(outPath, DashTools.Serialize(dash));
                    return Out(new { changes, written = changes.Count > 0 ? Path.GetFullPath(outPath) : null });
                }
                case "fit-bands":
                {
                    // values whose text crosses a border line get a font that fits between the lines (no flashing)
                    Need(pos, 2);
                    var dash = Load(pos[1]);
                    var changes = DashTools.FitTextBands(dash);
                    string outPath = pos.Count > 2 ? pos[2] : pos[1];
                    if (changes.Count > 0) File.WriteAllText(outPath, DashTools.Serialize(dash));
                    return Out(new { changes, written = changes.Count > 0 ? Path.GetFullPath(outPath) : null });
                }
                case "builtin":
                    if (pos.Count < 2) return Out(BuiltInDashes.All().Select(d => new { id = d.Id, name = d.Name }));
                    var b = BuiltInDashes.All().FirstOrDefault(d => d.Id == pos[1]) ?? throw new Exception("no built-in dash " + pos[1]);
                    var bjson = DashTools.Serialize(b);
                    if (pos.Count > 2) { File.WriteAllText(pos[2], bjson); return Out(new { written = Path.GetFullPath(pos[2]) }); }
                    Console.WriteLine(bjson);
                    return 0;
                case "simhub": return Out(DashTools.SimHubDashes());
                case "simhub-screens": Need(pos, 2); return Out(SimHubImport.ScreenNames(DashTools.ResolveSimHub(pos[1])));
                case "import":
                {
                    Need(pos, 3);
                    var io = new ImportOptions
                    {
                        Screen = opts.TryGetValue("screen", out var scr) ? scr : null,
                        Images = !opts.ContainsKey("no-images"),
                        ImageColors = opts.TryGetValue("colors", out var col) ? int.Parse(col) : 6,
                        MaxDrawSeconds = opts.TryGetValue("max-seconds", out var ms) ? double.Parse(ms) : 8,
                    };
                    if (opts.TryGetValue("fit", out var fit)) { var (fw, fh) = ParsePad(fit); io.FitWidth = fw; io.FitHeight = fh; }
                    var (dash, report) = DashTools.Import(pos[1], io);
                    File.WriteAllText(pos[2], DashTools.Serialize(dash));
                    if (opts.TryGetValue("png", out var png)) File.WriteAllBytes(png, DashTools.Render(dash));
                    return Out(new { written = Path.GetFullPath(pos[2]), report, check = DashTools.Check(dash) });
                }
                case "serve":
                {
                    int port = opts.TryGetValue("port", out var po) ? int.Parse(po) : DesignerServer.DefaultPort;
                    using (var server = new DesignerServer(port, null))
                    {
                        server.Start();
                        Console.Error.WriteLine($"designer on http://127.0.0.1:{port}/  (Ctrl+C to stop)");
                        System.Threading.Thread.Sleep(System.Threading.Timeout.Infinite);
                    }
                    return 0;
                }
                case "package":
                {
                    Need(pos, 3);
                    string O(string k) => opts.TryGetValue(k, out var v) ? v : null;
                    List<string> L(string k) => (O(k) ?? "").Split(',').Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    var dash = Load(pos[1]);
                    var meta = new LibraryItem
                    {
                        Id = O("id") ?? throw new Exception("--id needed"), Kind = O("kind") ?? "dash",
                        Name = O("name") ?? dash.Name, Author = O("author") ?? dash.Author ?? throw new Exception("--author needed"),
                        Description = O("description") ?? dash.Description, License = O("license") ?? throw new Exception("--license needed"),
                        Games = L("games"), Cars = L("cars"), Tags = L("tags"), Version = O("version") ?? "1.0.0", Source = O("source"), Permission = O("permission"), MinPlugin = O("min-plugin"),
                    };
                    // --maintained: converted work the maintainers add themselves (listed in the library's maintained.json instead of carrying a Permission link)
                    if (meta.Source != null && meta.Permission == null && !opts.ContainsKey("maintained")) throw new Exception("--source needs --permission: where the original's author agreed (the library refuses converted work without it)");
                    var dir = LibraryInstaller.Package(dash, meta, pos[2]);
                    var zip = LibraryInstaller.ZipPackage(dir);
                    return Out(new { written = Path.GetFullPath(dir), zip = Path.GetFullPath(zip), meta = JsonConvert.DeserializeObject(File.ReadAllText(Path.Combine(dir, "meta.json"))) });
                }
                default:
                    Console.WriteLine(Usage);
                    return cmd == "help" ? 0 : 2;
            }
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine("fxdash: " + ex.Message);
            return 2;
        }
    }

    private static DashDefinition Load(string path) => DashTools.Parse(File.ReadAllText(path));

    private static int Out(object o)
    {
        Console.WriteLine(JsonConvert.SerializeObject(o, DashTools.Json));
        return 0;
    }

    private static void Need(List<string> pos, int n) { if (pos.Count < n) throw new Exception("missing arguments; see fxdash help"); }

    private static (int, int) ParsePad(string s)
    {
        var parts = s.Split(',');
        return (int.Parse(parts[0]), parts.Length > 1 ? int.Parse(parts[1]) : 0);
    }

    private static Dictionary<string, string> Options(string[] args, out List<string> positional)
    {
        var opts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        positional = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i].StartsWith("--"))
            {
                var key = args[i].Substring(2);
                bool flag = key == "no-images" || key == "tiles" || key == "maintained" || key == "overlays" || key == "demo" || key == "no-hold" || key == "ram" || key == "no-ram" || key == "quick";
                // (an option is never another option's value)
                opts[key] = flag || i + 1 >= args.Length || args[i + 1].StartsWith("--") ? "" : args[++i];
            }
            else positional.Add(args[i]);
        }
        return opts;
    }
}
