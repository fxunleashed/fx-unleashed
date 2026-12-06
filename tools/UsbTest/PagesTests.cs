using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using User.FXProRpmSync;
using static FeatureTests;

/// <summary>
/// Dash pages (DashDefinition.Pages, "page:N" conditions; PageSets, "page2:N"...), the dim element, the importer's pages / overlay screens /
/// blinking / layer opacity, the overlay sweep of verify, the shape pictures of the RAM drive, and the built-in Mustang
/// (tools/dashes/make_mustang.py) passing every gate.
/// </summary>
static class PagesTests
{
    public static void Run()
    {
        Pages();
        PageSets();
        Format();
        Dim();
        Import();
        Mustang();
    }

    static DashDefinition TwoPages() => new DashDefinition
    {
        Id = "pages-test", Name = "Pages", Pages = new List<string> { "One", "Two" },
        Elements =
        {
            new DashElement { Type = "rect", Name = "always", X = 0, Y = 0, W = 100, H = 20, Color = "#428AED" },
            new DashElement { Type = "value", Name = "on one", Bind = "speed", X = 100, Y = 100, W = 200, H = 50, Font = 100, Samples = new[] { "388" }, Visible = new List<string> { "page:0" } },
            new DashElement { Type = "value", Name = "on two", Bind = "rpm", X = 100, Y = 100, W = 200, H = 50, Font = 100, Samples = new[] { "8888" }, Visible = new List<string> { "page:1" } },
            new DashElement { Type = "rect", Name = "two's line", X = 100, Y = 160, W = 200, H = 2, Color = "#FFFFFF", Visible = new List<string> { "page:1" } },
        },
    };

    static void Pages()
    {
        var v = new DashValues { Page = 1 };
        Check("pages: page:1 is true on page 1 only", v.Truthy("page:1") == true && v.Truthy("page:0") == false && v.Number("page") == 1);
        Check("pages: page:N is a known key (no unknown-key warning)", DashValues.KnownKey("page:3") && DashValues.KnownKey("page") && !DashValues.KnownKey("page:x"));
        Check("pages: steps wrap round", DashPages.Step(1, 1, 2) == 0 && DashPages.Step(0, -1, 3) == 2 && DashPages.Step(0, 5, 1) == 0);

        var d = TwoPages();
        Check("pages: count from Pages, or the highest page:N used", d.PageCount == 2 && new DashDefinition { Elements = { new DashElement { Type = "rect", Visible = new List<string> { "page:4" } } } }.PageCount == 5);
        Check("pages: names (and a default for a page without one)", d.PageName(1) == "Two" && d.PageName(3) == "Page 4");
        Check("pages: elements on different pages never overlap in check", DashTools.Check(d).Issues.All(i => !i.Message.Contains("overlaps")), string.Join("; ", DashTools.Check(d).Issues.Select(i => i.ToString())));
        Check("pages: two elements on the same page in one spot still overlap",
              DashTools.Check(new DashDefinition { Elements = { d.Elements[1], JsonConvert.DeserializeObject<DashElement>(JsonConvert.SerializeObject(d.Elements[1])) } }).Issues.Any(i => i.Message.Contains("overlaps")));

        // a flip on the screen draws only the page's area, and ends where a full redraw of that page does
        using (var screen = new PreviewScreen())
        {
            var r = new DashRenderer(screen, d, 0, 0);
            r.DrawAll();
            var demo = new UsbDemo(d) { BudgetMs = null };
            var v0 = demo.Step(0.1); v0.Page = 0; r.Update(v0, 0.1);
            var v1 = demo.Step(0.1); v1.Page = 1; r.Update(v1, 0.2);
            using (var full = new PreviewScreen())
            {
                var fr = new DashRenderer(full, d, 0, 0); fr.DrawAll(); fr.Update(v1, 0.2);
                Check("pages: after a flip the screen is what a full redraw of the page draws", Same(screen, full));
            }
        }
        var vr = DashVerify.Run(d, 0, 0, 30);
        Check("pages: verify flips the pages and measures the flips", vr.PageFlips > 0 && vr.WorstPageFlipBytes > 0 && vr.Ok, $"{vr.PageFlips} flips, worst {vr.WorstPageFlipBytes} B, {string.Join("; ", vr.Problems)}");
        // the plugin's state: the page a dash was left on
        var s = new UsbSettings();
        s.DashPages["pages-test"] = 1;
        Check("pages: a dash comes back on the page it was left on", UsbController.SavedPage(s, d) == 1);
        s.DashPages["pages-test"] = 7;
        Check("pages: a saved page past the dash's pages starts it on the first", UsbController.SavedPage(s, d) == 0);
        Check("pages: wheel buttons can flip pages", WheelButtons.Actions.Any(a => a.Id == "pagenext") && WheelButtons.Actions.Any(a => a.Id == "pageprev"));
    }

    /// <summary>Three sets of pages in three spots: set 1 (2 pages), set 2 (4), set 3 (2).</summary>
    static DashDefinition ThreeSets() => new DashDefinition
    {
        Id = "sets-test", Name = "Sets", Pages = new List<string> { "Energy", "Fuel" },
        PageSets = new List<DashPageSet>
        {
            new DashPageSet { Name = "Laptimes", Pages = new List<string> { "Last", "Current", "Predicted", "Best" } },
            new DashPageSet { Name = "Tyres", Pages = new List<string> { "Pressures", "Temps" } },
        },
        Elements =
        {
            new DashElement { Type = "value", Name = "energy", Bind = "speed", X = 10, Y = 10, W = 200, H = 50, Font = 100, Samples = new[] { "388" }, Visible = new List<string> { "page:0" } },
            new DashElement { Type = "value", Name = "fuel", Bind = "rpm", X = 10, Y = 10, W = 200, H = 50, Font = 100, Samples = new[] { "8888" }, Visible = new List<string> { "page:1" } },
            new DashElement { Type = "value", Name = "last", Bind = "lastLapTime", Format = "laptime", X = 10, Y = 100, W = 300, H = 50, Font = 100, Samples = new[] { "8:88.888" }, Visible = new List<string> { "page2:0" } },
            new DashElement { Type = "value", Name = "current", Bind = "currentLapTime", Format = "laptime", X = 10, Y = 100, W = 300, H = 50, Font = 100, Samples = new[] { "8:88.888" }, Visible = new List<string> { "page2:1" } },
            new DashElement { Type = "value", Name = "predicted", Bind = "predictedLap", Format = "laptime", X = 10, Y = 100, W = 300, H = 50, Font = 100, Samples = new[] { "8:88.888" }, Visible = new List<string> { "page2:2" } },
            new DashElement { Type = "value", Name = "best", Bind = "bestLapTime", Format = "laptime", X = 10, Y = 100, W = 300, H = 50, Font = 100, Samples = new[] { "8:88.888" }, Visible = new List<string> { "page2:3" } },
            new DashElement { Type = "value", Name = "pressure", Bind = "speed", X = 10, Y = 200, W = 200, H = 50, Font = 100, Samples = new[] { "388" }, Visible = new List<string> { "page3:0" } },
            new DashElement { Type = "value", Name = "temp", Bind = "gear", Format = "gear", X = 10, Y = 200, W = 200, H = 50, Font = 100, Samples = new[] { "8" }, Visible = new List<string> { "page3:1" } },
        },
    };

    static void PageSets()
    {
        Check("sets: page conditions name their set (page:N = set 1, page2:N = set 2...)",
              DashPages.TryParse("page2:3", out var s1, out var p1) && s1 == 1 && p1 == 3 && DashPages.TryParse("page:1", out var s0, out var p0) && s0 == 0 && p0 == 1
              && !DashPages.IsPage("page5:0") && !DashPages.IsPage("page:x") && !DashPages.IsPage("pages") && DashPages.Parse("page2:1") == null && DashPages.Condition(2, 1) == "page3:1");
        var v = new DashValues { Page = 1 };
        v.SetPage(1, 2);
        Check("sets: each set's page is a condition and a value of its own", v.Truthy("page2:2") == true && v.Truthy("page2:1") == false && v.Truthy("page:1") == true && v.Truthy("page3:0") == true && v.Number("page2") == 2);
        Check("sets: their keys are known (no unknown-key warning)", DashValues.KnownKey("page2:0") && DashValues.KnownKey("page4:9") && DashValues.KnownKey("page2") && DashValues.KnownKey("page4") && !DashValues.KnownKey("page5"));

        var d = ThreeSets();
        Check("sets: counted per set, and the flips that show every page", d.SetCount == 3 && d.PageCountOf(0) == 2 && d.PageCountOf(1) == 4 && d.PageCountOf(2) == 2 && d.FlipCount == 4 && d.PageCount == 2);
        Check("sets: names of sets and their pages", d.SetName(1) == "Laptimes" && d.PageName(1, 2) == "Predicted" && d.SetName(3) == "Pages 4" && d.PageName(2, 5) == "Page 6");
        Check("sets: apart only on different pages of the same set", DashPages.Apart(d.Elements[2], d.Elements[3]) && !DashPages.Apart(d.Elements[0], d.Elements[2]) && !DashPages.Apart(d.Elements[2], d.Elements[6]));
        Check("sets: a dash with more sets needs format 4 (one set stays 3)", d.RequiredFormat == 4 && TwoPages().RequiredFormat == 3 && DashDefinition.CurrentFormat == 4);
        var c = DashTools.Check(d);
        Check("sets: check has no errors or warnings (elements on other pages never overlap)", c.Issues.Count == 0, string.Join("; ", c.Issues.Select(i => i.ToString())));
        var fv = new DashValues();
        DashPages.ShowFlip(fv, d, 3);
        Check("sets: flip k shows page k of every set, each wrapping on its own", fv.PageIn(0) == 1 && fv.PageIn(1) == 3 && fv.PageIn(2) == 1 && fv.PageIn(3) == 0);

        // one set flipped on the screen: only its area changes, and the screen ends as a full redraw of that state
        using (var screen = new PreviewScreen())
        {
            var r = new DashRenderer(screen, d, 0, 0);
            r.DrawAll();
            var demo = new UsbDemo(d) { BudgetMs = null };
            var a = demo.Step(0.1); r.Update(a, 0.1);
            var b = demo.Step(0.1); b.SetPage(1, 2); r.Update(b, 0.2);
            using (var full = new PreviewScreen())
            {
                var fr = new DashRenderer(full, d, 0, 0); fr.DrawAll(); fr.Update(b, 0.2);
                Check("sets: after one set flips the screen is what a full redraw draws", Same(screen, full));
            }
        }
        var vr = DashVerify.Run(d, 0, 0, 30, overlays: true);
        Check("sets: verify flips every set and passes", vr.PageFlips > 0 && vr.Ok && vr.FlashingUpdates == 0 && vr.RedrawMismatch == null, $"{vr.PageFlips} flips; {string.Join("; ", vr.Problems)}");

        var st = new UsbSettings();
        st.DashPages["sets-test"] = 1; st.DashPages["sets-test#2"] = 3; st.DashPages["sets-test#3"] = 5;
        Check("sets: each set comes back on the page it was left on (a page past its pages: the first)",
              UsbController.SavedPage(st, d, 0) == 1 && UsbController.SavedPage(st, d, 1) == 3 && UsbController.SavedPage(st, d, 2) == 0);
        Check("sets: wheel buttons flip one set each (and Next page all of them)",
              Enumerable.Range(2, 3).All(k => WheelButtons.Actions.Any(x => x.Id == "pagenext" + k) && WheelButtons.Actions.Any(x => x.Id == "pageprev" + k)));

        var dir = Path.Combine(Path.GetTempPath(), "fxdash-sets-" + Guid.NewGuid().ToString("N"));
        var keep = DashLibrary.Root;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "PluginsData", "Common", "FXProRpmSync", "Dashes"));
            DashLibrary.Root = dir;
            var saved = ThreeSets(); saved.FormatVersion = 1;
            var file = DashTools.Save(saved);
            var back = JsonConvert.DeserializeObject<DashDefinition>(File.ReadAllText(file));
            Check("sets: saved as format 4 with its sets", back.FormatVersion == 4 && back.PageSets?.Count == 2 && back.PageSets[0].Pages.Count == 4);
            var errors = new List<string>();
            Check("sets: a format 4 dash loads", DashLibrary.Load(errors).Any(x => x.Id == "sets-test" && x.SetCount == 3), string.Join("; ", errors));
        }
        finally { DashLibrary.Root = keep; try { Directory.Delete(dir, true); } catch { } }
    }

    internal static bool Same(PreviewScreen a, PreviewScreen b)
    {
        using (var ma = new MemoryStream(a.Png())) using (var mb = new MemoryStream(b.Png())) return ma.ToArray().SequenceEqual(mb.ToArray());
    }

    /// <summary>The largest difference of a colour channel between two screens (0-255).</summary>
    static string WorstAt = "";

    static int MaxDiff(PreviewScreen a, PreviewScreen b)
    {
        var r = new System.Drawing.Rectangle(0, 0, DashRenderer.Width, DashRenderer.Height);
        int[] pa = a.Get(r), pb = b.Get(r);
        int worst = 0;
        for (int i = 0; i < pa.Length; i++)
        {
            if (pa[i] == pb[i]) continue;
            System.Drawing.Color ca = DashRenderer.ToColor(pa[i]), cb = DashRenderer.ToColor(pb[i]);
            int dd = Math.Max(Math.Abs(ca.R - cb.R), Math.Max(Math.Abs(ca.G - cb.G), Math.Abs(ca.B - cb.B)));
            if (dd > worst) { worst = dd; WorstAt = $"{i % DashRenderer.Width},{i / DashRenderer.Width} {DashColors.Hex(ca)} vs {DashColors.Hex(cb)}"; }
        }
        return worst;
    }

    static void Format()
    {
        var plain = new DashDefinition { Elements = { new DashElement { Type = "rect", Visible = new List<string> { "pitLimiter" } } } };
        Check("format: a dash without pages needs format 2 (older plugins still load it)", plain.RequiredFormat == 2);
        Check("format: a dash with pages needs format 3", TwoPages().RequiredFormat == 3 && DashDefinition.CurrentFormat >= 3);
        var dir = Path.Combine(Path.GetTempPath(), "fxdash-format-" + Guid.NewGuid().ToString("N"));
        var keep = DashLibrary.Root;
        try
        {
            Directory.CreateDirectory(Path.Combine(dir, "PluginsData", "Common", "FXProRpmSync", "Dashes"));
            DashLibrary.Root = dir;
            var d = TwoPages(); d.FormatVersion = 1;
            var file = DashTools.Save(d);
            Check("format: saved with the format it needs", JsonConvert.DeserializeObject<DashDefinition>(File.ReadAllText(file)).FormatVersion == 3);
            var p = plain.Clone(); p.Id = "plain-test"; DashTools.Save(p);
            Check("format: a dash without pages is saved as format 2", JsonConvert.DeserializeObject<DashDefinition>(File.ReadAllText(Path.Combine(DashLibrary.Folder, "plain-test.json"))).FormatVersion == 2);
            var errors = new List<string>();
            Check("format: a format 3 dash loads", DashLibrary.Load(errors).Any(x => x.Id == "pages-test" && x.Pages?.Count == 2), string.Join("; ", errors));
        }
        finally { DashLibrary.Root = keep; try { Directory.Delete(dir, true); } catch { } }
    }

    static void Dim()
    {
        var d = new DashDefinition
        {
            Elements =
            {
                new DashElement { Type = "value", Bind = "speed", X = 10, Y = 10, W = 200, H = 50, Font = 100, Samples = new[] { "388" } },
                new DashElement { Type = "dim", Name = "headlights", Opacity = 50, Visible = new List<string> { "pitLimiter" } },
            },
        };
        using (var screen = new PreviewScreen())
        {
            var r = new DashRenderer(screen, d, 0, 0);
            r.DrawAll();
            var v = new DashValues(); v.Set("speed", 100.0); v.Set("pitLimiter", true);
            r.Update(v, 0.1);
            Check("dim: shown, the screen is darker by its Opacity", r.DimPercent == 50);
            var v2 = new DashValues(); v2.Set("speed", 100.0); v2.Set("pitLimiter", false);
            r.Update(v2, 0.2);
            Check("dim: hidden, full brightness again", r.DimPercent == 0);
        }
        Check("dim: a known type, no box needed (no check issues)", DashTools.Check(d).Issues.Count == 0, string.Join("; ", DashTools.Check(d).Issues.Select(i => i.ToString())));
    }

    static void Import()
    {
        var simhub = Environment.GetEnvironmentVariable("SIMHUB_INSTALL_PATH") ?? @"C:\Program Files (x86)\SimHub";
        var path = SimHubImport.Installed(Path.Combine(simhub, "DashTemplates")).FirstOrDefault(x => x.Name == "LMGT3 Ford Mustang GT3").Path;
        if (path == null) { Console.WriteLine("skip  import: SimHub dash \"LMGT3 Ford Mustang GT3\" isn't installed"); return; }
        var keep = DashLibrary.Root;
        DashLibrary.Root = simhub; // SimHub's ImageLibrary (library: pictures)
        DashDefinition d; ImportReport report;
        try { d = SimHubImport.Import(path, new ImportOptions { FitWidth = 790, FitHeight = 460 }, out report); }
        finally { DashLibrary.Root = keep; }
        Check("import: the widget's two flipped screens become two pages", d.Pages?.Count == 2 && d.Elements.Any(e => DashPages.PageOf(e) == 0) && d.Elements.Any(e => DashPages.PageOf(e) == 1));
        Check("import: a widget on its own screen commands (a dismissable warning) becomes a second set of pages",
              d.PageSets?.Count == 1 && d.PageSets[0].Name == "Low NRG" && d.Elements.Any(e => DashPages.PageOf(e, 1) == 0), string.Join(" | ", report.Notes));
        Check("import: overlay screens come in, shown while their trigger holds", d.Elements.Any(e => e.Visible != null && e.Visible.Contains("ncalc:![EngineIgnitionOn]")) && d.Elements.Any(e => e.Visible != null && e.Visible.Contains("ncalc:changed(1800, [EngineIgnitionOn])")));
        Check("import: blinking items blink (a blink() condition)", d.Elements.Any(e => e.Name == "ENG off" && e.Visible.Any(c => c.Contains("blink("))));
        Check("import: a layer's opacity reaches its children (dim indicator arrows)", d.Elements.Any(e => e.Name == "Links" && e.Type == "image" && e.Opacity == 20 && (e.Visible == null || e.Visible.Count == 0)));
        Check("import: the headlights' see-through black layer becomes a dim", d.Elements.Any(e => e.Type == "dim" && e.Name == "HEADLIGHT" && e.Opacity == 50));
        Check("import: the result needs format 4 (a second set of pages)", d.RequiredFormat == 4);

        // the AMR: three widgets flipped on their own commands, numbered by them (1/2, 4, 5)
        var amr = SimHubImport.Installed(Path.Combine(simhub, "DashTemplates")).FirstOrDefault(x => x.Name == "LMGT3 Aston Martin").Path;
        if (amr == null) { Console.WriteLine("skip  import: SimHub dash \"LMGT3 Aston Martin\" isn't installed"); return; }
        DashLibrary.Root = simhub;
        try { d = SimHubImport.Import(amr, new ImportOptions { FitWidth = 790, FitHeight = 460 }, out report); }
        finally { DashLibrary.Root = keep; }
        Check("import: widgets on their own screen commands become sets of pages, numbered by the commands",
              d.SetCount == 3 && d.PageCountOf(0) == 2 && d.PageCountOf(1) == 4 && d.PageCountOf(2) == 2 && d.SetName(1) == "Laptimes" && d.SetName(2) == "Tyre Widget",
              $"{d.SetCount} sets: {string.Join(", ", Enumerable.Range(0, d.SetCount).Select(k => d.SetName(k) + " " + d.PageCountOf(k)))}");
    }

    /// <summary>Formulas broken in the SimHub dash a dash was converted from, kept as they are (SimHub fails on them the
    /// same way, so the dash behaves as the original): Redadeg's Mustang has one more ")" in its pit stop "Tyres" colour.</summary>
    static readonly HashSet<string> Inherited = new HashSet<string>
    {
        "ncalc:if([TyresWearAvg]<95,'-1', if([TyresWearAvg])>96,'1', 0))",
    };

    static void Mustang()
    {
        var m = BuiltInDashes.MustangGt3();
        Check("mustang: built in from the generated file, with its two pages", m.Elements.Count > 200 && m.PageCount == 2 && m.BuiltIn && m.Id == BuiltInDashes.MustangId && m.FormatVersion == 3, $"{m.Elements.Count} elements");
        Check("mustang: a fresh copy each time (callers may change it)", !ReferenceEquals(m, BuiltInDashes.MustangGt3()) && !ReferenceEquals(m.Elements, BuiltInDashes.MustangGt3().Elements));
        var c = DashTools.Check(m, 10, 20);
        Check("mustang: check has no errors and no warnings", c.Issues.Count == 0, string.Join("; ", c.Issues.Take(4).Select(i => i.ToString())));
        var copy = m.Clone();
        Check("mustang: fit-bands changes nothing", DashTools.FitTextBands(copy).Count == 0);
        var plain = DashVerify.Run(m, 10, 20, 120);
        Check("mustang: verify ok (no flashes, under budget)", plain.Ok && plain.FlashingUpdates == 0 && plain.RedrawMismatch == null, $"{plain.AvgBytesPerSecond} B/s, worst {plain.WorstSecondBytes}; {string.Join("; ", plain.Problems)}");
        var sweep = DashVerify.Run(m, 10, 20, 60, tiles: true, overlays: true);
        Check("mustang: every overlay shown and gone on every page, with the RAM drive: ok", sweep.Ok && sweep.Overlays.Count > 50 && sweep.Overlays.All(o => o.FlashingUpdates == 0 && Math.Max(o.ShowBytes, o.HideBytes) <= VerifyResult.BudgetBytesPerSecond),
              $"{sweep.Overlays.Count} overlays, worst {sweep.Overlays.Max(o => Math.Max(o.ShowBytes, o.HideBytes))} B; {string.Join("; ", sweep.Problems.Take(3))}");
        // PagedBindings: only the pages shown are read; off (the default), saved dashes don't carry the field
        {
            var pd = new DashDefinition { Pages = new List<string> { "A", "B" }, PageSets = new List<DashPageSet> { new DashPageSet { Name = "S", Pages = new List<string> { "X", "Y" } } } };
            pd.Elements.Add(new DashElement { Type = "value", Bind = "ncalc:[Every]" });
            pd.Elements.Add(new DashElement { Type = "value", Bind = "ncalc:[A]", Visible = new List<string> { "page:0", "ncalc:[CondA]" } });
            pd.Elements.Add(new DashElement { Type = "value", Bind = "ncalc:[B]", Visible = new List<string> { "page:1" } });
            pd.Elements.Add(new DashElement { Type = "value", Bind = "ncalc:[Y]", ColorBind = "ncalc:[YC]", Visible = new List<string> { "page2:1" } });
            var on = pd.BindingsOn(set => set == 0 ? 0 : 1).ToList();
            Check("paged bindings: the pages shown and what's on every page", on.Contains("ncalc:[Every]") && on.Contains("ncalc:[A]") && on.Contains("ncalc:[CondA]") && on.Contains("ncalc:[Y]") && on.Contains("ncalc:[YC]") && !on.Contains("ncalc:[B]"), string.Join(", ", on));
            Check("paged bindings: every binding when all are asked for", pd.Bindings.Contains("ncalc:[B]"));
            Check("paged bindings: not written to a dash that doesn't use it", !Newtonsoft.Json.JsonConvert.SerializeObject(pd).Contains("PagedBindings"));
            pd.PagedBindings = true;
            Check("paged bindings: kept through a copy", pd.Clone().PagedBindings);
        }
        // every SimHub formula parses with SimHub's own NCalc (the demo shows a value whose formula fails as empty, so a
        // formula the importer wrote wrong would only show up live: a time format's backslashes did)
        foreach (var dash in new[] { m }.Concat(BundledDashes.All()))
        {
            var bad = dash.Bindings.Concat(dash.Elements.Where(e => e.Visible != null).SelectMany(e => e.Visible)).Distinct()
                .Where(b => b.StartsWith("ncalc:") && !Inherited.Contains(b)).Where(b => new NCalc.Expression(b.Substring(6)).HasErrors()).ToList();
            Check($"formulas: every NCalc formula of {dash.Name} parses", bad.Count == 0, string.Join(" | ", bad.Take(3)));
        }
        // the demo on the wheel takes the overlays in turn: the pit limiter screen and the flags come up, nothing flashes
        var show = new OverlayShowcase(m);
        int turns = show.TurnCount;
        bool pit = false, flag = false;
        for (double t = 0; t < (show.ShowSeconds + show.GapSeconds) * turns + 3; t += 0.5)
        {
            var v = new DashValues();
            show.Apply(v, t);
            pit |= v.Truthy("ncalc:[PitLimiterOn]") == true;
            flag |= v.Truthy("ncalc:[Flag_Blue]") == true;
        }
        Check("showcase: the demo brings up the pit limiter screen and the blue flag in its turns", turns > 15 && pit && flag, $"{turns} turns");
        // the pit limiter oval changes colour with the speed (blue / green / red): the screen draws the ovals itself
        // (ScreenShapes), so a change is a few KB of commands, not the oval drawn again with rectangles, and its smoothed
        // edges are wiped first so the result is a full redraw's (to one RGB565 step)
        {
            var sc = new UsbTestMain.Counter();
            var r = new DashRenderer(sc, m, 10, 20);
            r.EnableTiles(); r.UseTiles(true); r.DrawAll();
            var showPit = new OverlayShowcase(m);
            var pitGroup = showPit.Groups.First(g => g.Count == 1 && g[0] == "ncalc:[PitLimiterOn]");
            var colour = m.Elements.First(e => e.Name == "BLU+GRN+RED_Elipse").ColorBind;
            var demo = new UsbDemo(m) { BudgetMs = null };
            DashValues V(double speedState) { var v = demo.Step(0.1); foreach (var kv in showPit.Force(pitGroup)) v.Set(kv.Key, kv.Value); v.Set(colour, speedState); return v; }
            double t = 0.1;
            r.Update(V(-1), t += 0.1); r.Update(V(-1), t += 0.1);
            long worst = 0; int off = 0;
            foreach (var state in new[] { 0.0, 1.0, -1.0, 1.0 })
            {
                long b0 = sc.Bytes;
                var v = V(state);
                r.Update(v, t += 0.1);
                worst = Math.Max(worst, sc.Bytes - b0);
                var full = new UsbTestMain.Counter();
                var fr = new DashRenderer(full, m, 10, 20); fr.EnableTiles(); fr.UseTiles(true); fr.DrawAll(); fr.Update(v, t);
                off = Math.Max(off, MaxDiff(sc.P, full.P));
            }
            Check("mustang: the pit oval changes colour drawn by the screen itself (a few KB, as a full redraw shows it)", worst < 8000 && off <= DashVerify.SmoothTolerance, $"worst change {worst} B, {off} levels off a full redraw (at {WorstAt})");
        }
        using (var p = new PreviewScreen())
        {
            var r = new DashRenderer(p, m, 10, 20);
            var pics = r.PictureList().Select(o => Newtonsoft.Json.Linq.JObject.FromObject(o)).ToList();
            var shapes = pics.Where(o => ((string)o["element"]).Contains(" ellipse ") || ((string)o["element"]).Contains(" box ")).ToList();
            // ovals and rounded boxes are drawn by the screen itself; the Ford script and the icons stay pictures; the
            // overlays' area tiles (a setting pop-up's going puts back just its area) add ~20 KB
            Check("mustang: no pictures for ovals and boxes, the Ford script still one; the RAM drive under 96 KB",
                  shapes.Count == 0 && pics.Any(o => ((string)o["element"]).Contains("ImageItem2")) && r.Tiles.Bytes < 96 * 1024 && r.Tiles.AreaTiles.Count > 0,
                  $"{pics.Count} pictures, {r.Tiles.FileCount} files, {r.Tiles.Bytes / 1024} KB");
        }
    }
}
