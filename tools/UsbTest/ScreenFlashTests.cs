using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using User.FXProRpmSync;
using static FeatureTests;

/// <summary>
/// Header-only screen uploads (Usb/ScreenImages.cs, Usb/ScreenFlasher.cs; FXProDashes docs/screen-header-flash.md):
/// the blocks built here must be byte for byte the ones checked offline by FXProDashes tools/tft/screen_header.py.
/// With FXPRO_STOCK_TFT set to the decrypted stock image, the blocks are also spliced into it and the screen's own
/// end check (the seal) is run.
/// </summary>
static class ScreenFlashTests
{
    public static void Run()
    {
        var all = ScreenImage.All;
        Check("screen: the image records load", all.Count >= 1 && all.All(i => i.Header?.Length == ScreenImage.HeaderBytes * 2 && i.Blocks.ContainsKey("stock") && i.Blocks.ContainsKey("ramfs")),
              $"{all.Count} records");
        var img = ScreenImage.Find("fxpro-screen-1.3.11");
        Check("screen: 1.3.11 is recorded and pairs with wheel app 1.3.11", img?.WheelApp == "1.3.11");
        if (img == null) return;

        // what the screen says it is, and whether a header may go to it
        var own = ScreenIdentity.Parse("comok 0,1089-0,TJC8048X543_011N,264,10501,63035011BE1F435,128974848-0");
        Check("screen: its answer to `connect` is read (model, firmware, flash size)",
            own != null && own.Model == "TJC8048X543_011N" && own.Firmware == "264" && own.Flash == "128974848" && !own.ToString().Contains("63035011BE1F435"), own?.ToString());
        Check("screen: a screen that says what the recorded image's does gets its header", img.Mismatch(own) == null, img.Mismatch(own) ?? "");
        var otherScreen = ScreenIdentity.Parse("comok 0,1089-0,TJC8048X543_011N,258,10501,AAAA,128974848-0");
        Check("screen: another firmware version is a mismatch, in words", img.Mismatch(otherScreen) != null && img.Mismatch(otherScreen).Contains("258") && img.Mismatch(otherScreen).Contains("264"), img.Mismatch(otherScreen) ?? "");
        Check("screen: another model is a mismatch", img.Mismatch(ScreenIdentity.Parse("comok 1,30601-0,NX3224T024_011R,163,61488,DE6064B7E70C6521,4194304")) != null);
        Check("screen: an answer that can't be read isn't a mismatch (the upload goes on as before)", ScreenIdentity.Parse("1A FF") == null && ScreenIdentity.Parse(null) == null && img.Mismatch(null) == null);
        {
            var st = new UsbSettings();
            ScreenFlasher.Record(st, img, "ramfs", "refused", otherScreen);
            Check("screen: a refused header isn't in the ledger (nothing was sent)", (st.ScreenFlashes?.Count ?? 0) == 0);
            ScreenFlasher.Record(st, img, "ramfs", "sent", own);
            Check("screen: an upload's record says what the screen said it was", st.ScreenFlashes.Count == 1 && st.ScreenFlashes[0].Screen == own.ToString());
        }

        var stock = img.Build("stock");
        var ramfs = img.Build("ramfs");
        // the whole image fetched by the plugin: only what is the recorded image byte for byte is kept
        Check("screen: the recorded image says where the whole image is fetched from (https, a release asset)",
            img.FullUrl != null && img.FullUrl.StartsWith("https://github.com/fxunleashed/") && img.FullUrl.Contains("/releases/download/"), img.FullUrl ?? "none");
        {
            var keep = ScreenImage.FullUrlOverride;
            var junk = Path.Combine(Path.GetTempPath(), "fx-not-an-image-" + Guid.NewGuid().ToString("N") + ".tft");
            try
            {
                File.WriteAllBytes(junk, new byte[70000]);
                ScreenImage.FullUrlOverride = junk;
                var why = img.DownloadFull(null);
                Check("screen: a download that isn't the recorded image is refused and nothing is kept", why != null && !File.Exists(Path.Combine(ScreenImage.FullImageFolder, "download.tft")), why ?? "accepted");
                ScreenImage.FullUrlOverride = Path.Combine(Path.GetTempPath(), "fx-missing-" + Guid.NewGuid().ToString("N") + ".zip");
                Check("screen: a download that fails says so (no exception)", img.DownloadFull(null) != null);
                var real = Environment.GetEnvironmentVariable("FXPRO_STOCK_TFT");
                if (!string.IsNullOrEmpty(real) && File.Exists(real))
                {
                    bool had = img.HasFullImage;
                    ScreenImage.FullUrlOverride = real;
                    double last = -1; var ok = img.DownloadFull(f => last = f);
                    Check("screen: the real image, fetched, is checked and kept", ok == null && img.HasFullImage, ok ?? "");
                    if (!had) try { File.Delete(img.FullImagePath); } catch { }
                }
                // the published file itself, over the network (only when asked: FXPRO_TEST_DOWNLOAD=1)
                if (Environment.GetEnvironmentVariable("FXPRO_TEST_DOWNLOAD") == "1")
                {
                    bool hadIt = img.HasFullImage; string keepFile = img.FullImagePath + ".keep";
                    if (hadIt) File.Move(img.FullImagePath, keepFile);
                    try { ScreenImage.FullUrlOverride = null; var net = img.DownloadFull(null); Check("screen: the published image downloads, is the recorded one and is kept", net == null && img.HasFullImage, net ?? ""); }
                    finally { try { if (hadIt) { if (File.Exists(img.FullImagePath)) File.Delete(img.FullImagePath); File.Move(keepFile, img.FullImagePath); } else File.Delete(img.FullImagePath); } catch { } }
                }
            }
            finally { ScreenImage.FullUrlOverride = keep; try { File.Delete(junk); } catch { } }
        }
        Check("firmware notice: a release tag is read as its build", FirmwareUpdates.BuildOf("build10") == 10 && FirmwareUpdates.BuildOf("build9") == 9 && FirmwareUpdates.BuildOf("screen-1.3.11") == null && FirmwareUpdates.BuildOf(null) == null);
        Check("firmware notice: nothing is said until the newest build is known, or about a wheel whose build isn't", FirmwareUpdates.Notice(9) == null || FirmwareUpdates.LatestBuild != null);
        Check("firmware notice: no notice for an unknown or stock wheel", FirmwareUpdates.Notice(null) == null && FirmwareUpdates.Notice(0) == null);
        Check("screen: stock block 0 matches its pinned sha256", ScreenImage.Sha256(stock) == img.Blocks["stock"]);
        Check("screen: ramfs block 0 matches its pinned sha256 (same as screen_header.py)", ScreenImage.Sha256(ramfs) == img.Blocks["ramfs"]);
        var diff = Enumerable.Range(0, ScreenImage.Block0).Where(i => stock[i] != ramfs[i]).ToList();
        bool allowed = diff.All(i => (i >= 0x48 && i < 0x4C) || (i >= 0xC4 && i < 0xC8) || i >= ScreenImage.Block0 - 4);
        Check("screen: ramfs differs from stock only at the RAM drive size, header CRC and fix-up word", allowed && diff.Count > 0, string.Join(",", diff.Take(12).Select(i => i.ToString("X"))));
        Check("screen: ramfs keeps the CRC register after block 0 (so Simagic's seal still matches)",
              ScreenImage.CrcWords(ramfs, 0, ramfs.Length) == ScreenImage.CrcWords(stock, 0, stock.Length));
        Check("screen: header record CRCs are right in both blocks",
              new[] { stock, ramfs }.All(b => BitConverter.ToUInt32(b, 0xC4) == ScreenImage.CrcBytes(b, 0, 0xC4) && BitConverter.ToUInt32(b, 0x18C) == ScreenImage.CrcBytes(b, 200, 0xC4)));
        Check("screen: the 'failtest' block is never built by the plugin", Throws(() => img.Build("failtest")));
        // the safe screen check (ScreenFlasher.ProbeRam): its picture must never contain a command terminator
        var probe = ScreenFlasher.ProbePicture();
        Check("screen: the check's picture fits one packet and has no FF FF (never a terminator)", ScreenFlasher.SafeForParser(probe), probe.Length + " bytes");
        Check("screen: a picture with FF FF is refused by the check", !ScreenFlasher.SafeForParser(new byte[] { 1, 0xFF, 0xFF, 2 }));
        var tampered = new ScreenImage { Id = img.Id, WheelApp = img.WheelApp, Header = "01" + img.Header.Substring(2), Blocks = img.Blocks };
        Check("screen: a header that differs from the record by one byte is refused", Throws(() => tampered.Build("stock")) && Throws(() => tampered.Build("ramfs")));

        var s = new UsbSettings();
        Check("screen: no uploads yet = picture memory off", ScreenFlasher.RamDriveOn(s) == false);
        s.ScreenRamDrive = true;
        Check("screen: no uploads yet, but the screen-has-RAM-drive tick set (flashed outside the plugin) = on", ScreenFlasher.RamDriveOn(s) == true);
        s.ScreenRamDrive = false;
        ScreenFlasher.Record(s, img, "ramfs", "sent");
        Check("screen: an unanswered upload = unknown", ScreenFlasher.RamDriveOn(s) == null);
        ScreenFlasher.Answer(s, "ok");
        Check("screen: a confirmed ramfs upload = on", ScreenFlasher.RamDriveOn(s) == true);
        Check("screen: a confirmed ramfs upload leaves the tick to the user (power cycle and Test first)", !s.ScreenRamDrive);
        s.ScreenRamDrive = true;
        ScreenFlasher.Record(s, img, "stock", "failed");
        Check("screen: a failed upload = unknown (recovery)", ScreenFlasher.RamDriveOn(s) == null);
        ScreenFlasher.Answer(s, "ok");
        Check("screen: Answer only touches an unanswered upload", s.ScreenFlashes.Last().Result == "failed" && s.ScreenRamDrive);
        ScreenFlasher.Record(s, img, "stock", "sent");
        ScreenFlasher.Answer(s, "failed");
        Check("screen: a failed answer clears the tick", s.ScreenFlashes.Last().Result == "failed" && !s.ScreenRamDrive);
        s.ScreenRamDrive = true;
        ScreenFlasher.Record(s, img, "stock", "sent");
        ScreenFlasher.Answer(s, "ok");
        Check("screen: a confirmed stock upload clears the tick", !s.ScreenRamDrive);
        Check("screen: a confirmed stock upload = off", ScreenFlasher.RamDriveOn(s) == false);
        s.ScreenRamDrive = true;
        Check("screen: ticked after a stock upload (flashed again elsewhere) = on", ScreenFlasher.RamDriveOn(s) == true);
        s.ScreenRamDrive = false;
        var json = Newtonsoft.Json.JsonConvert.SerializeObject(s);
        var back = Newtonsoft.Json.JsonConvert.DeserializeObject<UsbSettings>(json);
        Check("screen: the upload records survive the settings file", back.ScreenFlashes.Count == 4 && back.ScreenFlashes[0].ImageId == img.Id && back.ScreenFlashes[3].Result == "ok");

        // the whole image (support only): nothing but the record's .tft, byte for byte, ever goes out
        Check("screen: a whole image of the wrong size is refused", img.CheckFull(new byte[1000]) != null && img.CheckFull(null) != null);
        Check("screen: a block 0 is not a whole image", img.CheckFull(stock) != null);
        var noop = new System.Threading.ManualResetEvent(true);
        Check("screen: Upload refuses a whole image that isn't the record's, before touching the wheel",
              Throws(() => ScreenFlasher.Upload("no-wheel", new byte[img.TftSize], 512000, (t, f) => { }, noop, img)) && ScreenFlasher.InProgress == null);
        Check("screen: Upload refuses anything but block 0 for a header upload", Throws(() => ScreenFlasher.Upload("no-wheel", new byte[ScreenImage.Block0 + 4], 512000, (t, f) => { }, noop)));
        var rec = new UsbSettings();
        ScreenFlasher.Record(rec, img, "full", "sent");
        ScreenFlasher.Answer(rec, "ok");
        Check("screen: a confirmed whole-image upload = picture memory off (Simagic's header)", ScreenFlasher.RamDriveOn(rec) == false && !rec.ScreenRamDrive);
        var full = Environment.GetEnvironmentVariable("FXPRO_STOCK_TFT");
        if (full != null && File.Exists(full))
        {
            var tft = File.ReadAllBytes(full);
            if (tft.Length > img.TftSize) Array.Resize(ref tft, (int)img.TftSize);
            Check("screen: FXPRO_STOCK_TFT is the recorded image", ScreenImage.Sha256(tft) == img.TftSha256);
            Check("screen: stock block 0 is the image's first 128 KB", tft.Take(ScreenImage.Block0).SequenceEqual(stock));
            foreach (var (mode, b) in new[] { ("stock", stock), ("ramfs", ramfs) })
            {
                var spliced = (byte[])tft.Clone();
                Array.Copy(b, spliced, b.Length);
                Check($"screen: {mode} spliced into the stock image passes the screen's seal check", SealOk(spliced));
            }
            var other = (byte[])tft.Clone();
            other[0x500000] ^= 1;
            Array.Copy(ramfs, other, ramfs.Length);
            Check("screen: ramfs on an image that differs by one bit fails the seal check (never 'Update Successed')", !SealOk(other));

            Check("screen: the recorded whole image passes every check", img.CheckFull(tft) == null, img.CheckFull(tft) ?? "");
            var flipped = (byte[])tft.Clone();
            flipped[0x500000] ^= 1;
            Check("screen: a whole image with one bit flipped is refused", img.CheckFull(flipped) != null);
            Check("screen: a whole image with 16 bytes of padding is refused (exactly the record's bytes)", img.CheckFull(tft.Concat(new byte[16]).ToArray()) != null);
            var tmp = Path.Combine(Path.GetTempPath(), "fxtest-screen.tft");
            File.WriteAllBytes(tmp, tft);
            var imported = ScreenImage.ImportFull(tmp, out var importError);
            Check("screen: the whole image is added to the plugin's folder and loads back checked",
                  imported == img && img.HasFullImage && img.LoadFull().SequenceEqual(tft), importError ?? "");
            File.Delete(img.FullImagePath);
            var zipPath = Path.Combine(Path.GetTempPath(), "fxtest-screen.zip");
            if (File.Exists(zipPath)) File.Delete(zipPath);
            using (var z = System.IO.Compression.ZipFile.Open(zipPath, System.IO.Compression.ZipArchiveMode.Create))
            {
                using (var w = new StreamWriter(z.CreateEntry("READ ME FIRST.txt").Open())) w.Write("read me");
                using (var es = z.CreateEntry("FXPproXScreen_1.3.11.tft").Open()) es.Write(tft, 0, tft.Length);
            }
            Check("screen: the support zip is read (its image found next to the read-me) and checked",
                  ScreenImage.ImportFull(zipPath, out var zipError) == img && img.LoadFull().SequenceEqual(tft), zipError ?? "");
            File.Delete(zipPath);
            File.WriteAllBytes(tmp, flipped);
            Check("screen: a wrong file is refused and the good copy is kept", ScreenImage.ImportFull(tmp, out _) == null && img.LoadFull().SequenceEqual(tft));
            File.Delete(tmp);
            File.Delete(img.FullImagePath);
        }
    }

    /// <summary>The screen's end check (FUN_0003F368): CRC of the image up to the seal, mixed with size, model and version bytes.</summary>
    static bool SealOk(byte[] img) => ScreenImage.SealOk(img);

    static bool Throws(Action a)
    {
        try { a(); return false; } catch { return true; }
    }
}
