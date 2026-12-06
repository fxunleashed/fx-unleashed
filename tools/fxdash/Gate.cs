using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using User.FXProRpmSync;

/// <summary>
/// `fxdash gate`: every check a dash must pass, in one command. The long ones (the demo lap, the wheel's demo with the
/// RAM drive, the overlay sweeps) run side by side as processes of their own; what comes back is one short report: each
/// gate's verdict and numbers, the problems, and what to look at first (who makes whom draw again, the slowest frames).
/// The full results and a contact sheet of the dash (its pages, every overlay) go to a folder.
/// </summary>
internal static class Gate
{
    public static int Run(string dashPath, string outDir, bool ram, bool noRam, bool quick, int left, int top, string extra = "")
    {
        var dash = DashTools.Parse(File.ReadAllText(dashPath));
        outDir = outDir ?? Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dashPath)), Path.GetFileNameWithoutExtension(dashPath) + ".gate");
        Directory.CreateDirectory(outDir);
        var clock = Stopwatch.StartNew();
        bool overlays = new OverlayShowcase(dash).Groups.Count > 0;
        string pad = $"--pad {left},{top} {extra}";
        // which wheels: both kinds unless told (a dash made for the RAM drive alone: --ram; for a wheel without: --no-ram)
        var runs = new List<(string Name, string Args)>();
        if (!ram) runs.Add(("lap", $"verify \"{dashPath}\" {pad} --seconds {(quick ? 60 : 120)}"));
        if (!noRam) runs.Add(("demo-ram", $"verify \"{dashPath}\" {pad} --tiles --demo --seconds {(quick ? 90 : 300)}"));
        if (overlays && !quick && !ram) runs.Add(("overlays", $"verify \"{dashPath}\" {pad} --overlays --seconds 20"));
        if (overlays && !quick && !noRam) runs.Add(("overlays-ram", $"verify \"{dashPath}\" {pad} --overlays --tiles --seconds 20"));

        string exe = Assembly.GetExecutingAssembly().Location;
        var procs = runs.Select(r =>
        {
            var psi = new ProcessStartInfo(exe, r.Args + " --simhub \"" + DashLibrary.Root + "\"") { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            var p = Process.Start(psi);
            var sw = Stopwatch.StartNew();
            var outTask = p.StandardOutput.ReadToEndAsync();
            var errTask = p.StandardError.ReadToEndAsync();
            return (r.Name, P: p, Out: outTask, Err: errTask, Sw: sw);
        }).ToList();

        // meanwhile, here: the layout checks and the pictures
        var check = DashTools.Check(dash, left, top);
        var bands = DashTools.FitTextBands(DashTools.Parse(File.ReadAllText(dashPath)));
        string sheet = null, sheetError = null;
        try { sheet = Sheet(dash, Path.Combine(outDir, "sheet.png"), left, top, !noRam); } catch (Exception ex) { sheetError = ex.Message; }

        var gates = new List<object>();
        var problems = new List<string>();
        bool ok = check.Errors == 0 && check.Warnings == 0 && bands.Count == 0;
        gates.Add(new { gate = "check", ok = check.Errors == 0 && check.Warnings == 0, errors = check.Errors, warnings = check.Warnings, staticSeconds = check.Cost?.StaticSeconds, ramBytes = check.Cost?.RamBytes });
        foreach (var i in check.Issues.Take(12)) problems.Add($"check {i.Level}: {i}");
        if (check.Issues.Count > 12) problems.Add($"check: ... {check.Issues.Count - 12} more (fxdash check)");
        gates.Add(new { gate = "fit-bands", ok = bands.Count == 0, changes = bands.Count });
        if (bands.Count > 0) problems.Add($"fit-bands would change {bands.Count} element(s): run `fxdash fit-bands` (e.g. {bands[0]})");

        var forced = new List<JToken>(); var slow = new List<JToken>(); var budgeted = new List<JToken>();
        foreach (var r in procs)
        {
            bool done = r.P.WaitForExit(20 * 60 * 1000);
            if (!done) { try { r.P.Kill(); } catch { } }
            string text = done ? r.Out.Result : "";
            File.WriteAllText(Path.Combine(outDir, r.Name + ".json"), text);
            JObject j = null;
            try { j = JObject.Parse(text); } catch { }
            if (j == null)
            {
                ok = false;
                gates.Add(new { gate = r.Name, ok = false, seconds = Math.Round(r.Sw.Elapsed.TotalSeconds), failed = done ? "no result: " + Trim(r.Err.Result, 300) : "took over 20 minutes" });
                problems.Add($"{r.Name}: {(done ? "failed to run" : "timed out")}");
                continue;
            }
            bool gok = (bool)j["Ok"];
            ok &= gok;
            gates.Add(new
            {
                gate = r.Name, ok = gok, seconds = Math.Round(r.Sw.Elapsed.TotalSeconds),
                avgBytesPerSecond = (int)j["AvgBytesPerSecond"], worstSecondBytes = (int)j["WorstSecondBytes"], fps = (double)j["Fps"], worstSecondFps = (double)j["WorstSecondFps"],
                worstFrameMs = (int)j["WorstFrameMs"], worstDrivingFrameMs = (int)j["WorstDrivingFrameMs"], lateDrivingFrames = (int)j["LateDrivingFrames"],
                frameRate = (int)j["FrameRate"], heldUpdates = (long)j["HeldUpdates"], updates = (int)j["Updates"], flashingUpdates = (int)j["FlashingUpdates"], worstPageFlipBytes = (int)j["WorstPageFlipBytes"], screenBusyPercent = (double)j["ScreenBusyPercent"],
                overlaysChecked = (j["Overlays"] as JArray)?.Count,
            });
            foreach (var p in j["Problems"]) problems.Add($"{r.Name}: {p}");
            if (r.Name == "lap" || (ram && r.Name == "demo-ram"))
            {
                forced.AddRange(j["Forced"].Take(6)); slow.AddRange(j["SlowFrames"].Take(5)); budgeted.AddRange(j["Budgeted"].Where(b => (double)b["DrawnPerSecond"] < 0.7 * (double)b["ChangesPerSecond"]).Take(6));
            }
        }
        var report = new
        {
            ok, seconds = Math.Round(clock.Elapsed.TotalSeconds), dash = dash.Name, elements = dash.Elements.Count, gates, problems,
            // where to look first
            drawnAgainBecauseOf = forced, slowestFrames = slow, shownLessOftenThanTheyChange = budgeted,
            sheet, sheetError, results = Path.GetFullPath(outDir),
        };
        string json = JsonConvert.SerializeObject(report, DashTools.Json);
        File.WriteAllText(Path.Combine(outDir, "gate.json"), json);
        Console.WriteLine(json);
        return ok ? 0 : 1;
    }

    private static string Trim(string s, int n) => string.IsNullOrEmpty(s) ? "" : s.Length <= n ? s.Trim() : s.Substring(0, n).Trim() + "...";

    /// <summary>
    /// One picture of everything a dash can show: the designer's preview, each page after a demo lap, and every overlay
    /// brought up over the lap, each as the wheel draws it. Half size, captioned; `fxdash sheet`.
    /// </summary>
    public static string Sheet(DashDefinition d, string path, int left, int top, bool tiles, int max = 60)
    {
        var shots = new List<(string Caption, byte[] Png)>();
        shots.Add(("preview", DashTools.Render(d, "preview", 20, left, top, null, tiles)));
        for (int p = 0; p < Math.Max(1, d.FlipCount); p++)
            shots.Add(($"demo 97 s, page {p + 1}", DashTools.Render(d, "demo", 97, left, top, null, tiles, p)));
        var show = new OverlayShowcase(d);
        var described = JArray.FromObject(show.Describe(d));
        for (int k = 0; k < show.Groups.Count && shots.Count < max; k++)
        {
            string name = (string)described[k]["name"] ?? (string)described[k]["Name"] ?? ("overlay " + k);
            shots.Add(($"overlay {k}: {name}", DashTools.Render(d, "demo", 30, left, top, null, tiles, 0, k)));
        }
        const int W = 400, H = 240, Cap = 18, Cols = 3;
        int rows = (shots.Count + Cols - 1) / Cols;
        using (var bmp = new Bitmap(Cols * (W + 6) + 6, rows * (H + Cap + 6) + 6, PixelFormat.Format24bppRgb))
        using (var g = Graphics.FromImage(bmp))
        using (var font = new Font("Segoe UI", 9f))
        {
            g.Clear(Color.FromArgb(32, 32, 36));
            g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
            for (int i = 0; i < shots.Count; i++)
            {
                int x = 6 + (i % Cols) * (W + 6), y = 6 + (i / Cols) * (H + Cap + 6);
                using (var ms = new MemoryStream(shots[i].Png)) using (var img = Image.FromStream(ms)) g.DrawImage(img, x, y + Cap, W, H);
                g.DrawString(Trim(shots[i].Caption, 62), font, Brushes.Gainsboro, x, y);
            }
            bmp.Save(path, ImageFormat.Png);
        }
        return Path.GetFullPath(path);
    }
}
