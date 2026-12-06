using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;

namespace User.FXProRpmSync
{
    [Newtonsoft.Json.JsonConverter(typeof(Newtonsoft.Json.Converters.StringEnumConverter))]
    public enum LightsSource { BuiltIn, AtsrHub, SimHubDevice }

    /// <summary>USB mode settings (part of the plugin's settings).</summary>
    public class UsbSettings
    {
        public bool Enabled = false;
        /// <summary>
        /// The user flashed the FXProDashes wheel app (build 4-6). Those builds can't be detected over USB (same version and
        /// status as stock), so USB mode only runs once this is confirmed; build 7+ reports itself (`FxUsb.QueryBuild`) and
        /// needs no confirmation. On a stock wheel nothing breaks: LED writes land in unused RAM, but the dash would
        /// flicker against the wheel's own.
        /// </summary>
        public bool FirmwareConfirmed = false;
        /// <summary>Header-only screen uploads from this PC (ScreenFlasher), oldest first.</summary>
        public List<ScreenFlashRecord> ScreenFlashes = new List<ScreenFlashRecord>();
        /// <summary>The last "Check my screen" (ScreenCheckPanel): "on", "off" or "no-reply", and when.</summary>
        public string ScreenCheck;
        public DateTime? ScreenCheckWhen;
        /// <summary>Hash of the firmware warning the user accepted for screen uploads (asked again when the text changes).</summary>
        public string ScreenFirmwareAck;
        public bool DashEnabled = true;
        /// <summary>
        /// The screen runs the RAM-drive image (FXProDashes docs/screen-images.md): dashes are drawn from pictures kept in
        /// the screen's RAM (tiles) instead of thousands of rectangles. Can't be detected (the screen's replies don't reach
        /// the PC), so the user turns it on, after the Test showed the test card. Also how a screen flashed outside the plugin
        /// (the PC tool, an earlier version) is told to it: no upload records, but this tick. The firmware card clears it when
        /// it puts Simagic's header back or an upload fails, and leaves it to the user after turning picture memory on (the
        /// screen needs a power cycle first, then Test).
        /// </summary>
        public bool ScreenRamDrive = false;
        /// <summary>Wheel patch build 10+: screen commands sent compact and expanded by the wheel (about twice the
        /// drawing a second). Used only when the wheel's expander reads back intact; off = plain text, as before.</summary>
        public bool FastLink = true;
        /// <summary>With FastLink: the speed between the wheel and the screen while the plugin holds the screen, 921600
        /// (the default) or 512000 (the wheel's own). At 512000 the wire carries ~46 KB/s of screen text, at 921600 ~75;
        /// measured on the wheel 2026-12-05 (FXProDashes docs/screen-faster.md).</summary>
        public int FastLinkSpeed = 921600;
        /// <summary>Above 0: every dash is updated this many times a second (15, 30 or 60), whatever it was made for. 0: each
        /// dash's own rate (10 unless it says otherwise).</summary>
        public int ForceFrameRate = 0;
        /// <summary>
        /// The most times a second a dash is updated, for every dash: 0 = no limit (each dash at its own rate; one that
        /// doesn't name a rate at 60 where the wheel can tell the plugin what the screen has done, patch build 11, and at
        /// 10 elsewhere), or 60, 30, 15, 10.
        /// </summary>
        public int FrameRateLimit = 0;
        /// <summary>The same for one dash, by its id (overrides FrameRateLimit; absent or 0: follows it).</summary>
        public Dictionary<string, int> DashFrameRates = new Dictionary<string, int>();
        public int LimitFor(string dashId) =>
            dashId != null && DashFrameRates != null && DashFrameRates.TryGetValue(dashId, out int c) && c > 0 ? c : FrameRateLimit;
        /// <summary>A 60 fps dash that keeps leaving frames out is shown at a steady 30 instead (the default).</summary>
        public bool AutoFrameRate = true;
        /// <summary>Wheel patch build 11: an update is sent only when the screen has answered that it's done with the one
        /// before. Off by default: on the wheel (2026-12-05) the wheel stopped reporting the screen's answers after a
        /// while (cause not found; the trace is in the gate's timeout), and without it sending is paced by the ledger of
        /// the screen's time (FxHostScreen), which needs no answers and runs on every build.</summary>
        public bool ScreenGate = false;
        /// <summary>With the RAM drive: load the whole rotation (the car's dashes) with the first dash, so switching is
        /// instant afterwards (as many as fit, in rotation order).</summary>
        public bool PreloadRotation = true;
        /// <summary>
        /// Dashes (by id) that are drawn with rectangles even with the RAM drive on: nothing of them goes up to the screen, so
        /// they take no screen RAM and no loading time. For easy-to-draw dashes whose pictures aren't worth the memory.
        /// </summary>
        public List<string> NoRamDashes = new List<string>();
        /// <summary>Whether this dash is drawn from the screen's RAM when the drive is on (the default; the dash's own pictures may still not fit).</summary>
        public bool DashUsesRam(string id) => NoRamDashes == null || id == null || !NoRamDashes.Contains(id);
        public void SetDashUsesRam(string id, bool on)
        {
            if (id == null) return;
            if (NoRamDashes == null) NoRamDashes = new List<string>();
            if (on) NoRamDashes.RemoveAll(x => x == id);
            else if (!NoRamDashes.Contains(id)) NoRamDashes.Add(id);
        }
        /// <summary>This dash is drawn from the screen's RAM now: the drive is on and the dash hasn't been set to skip it.</summary>
        public bool RamFor(string id) => ScreenRamDrive && DashUsesRam(id);
        /// <summary>What the plugin put on the screen's RAM drive (ScreenRam).</summary>
        public ScreenRamState ScreenRam = new ScreenRamState();
        public string DashId = BuiltInDashes.MustangId;
        /// <summary>The page each dash with pages was left on (by dash id), so it comes back on that page.</summary>
        public Dictionary<string, int> DashPages = new Dictionary<string, int>();
        public int PadLeft = 10, PadTop = 20;
        public bool LightsEnabled = true;
        /// <summary>Keep the lights on with no game running (ambient effects; rev lights dark). Off = SimPro's lights until a game starts.</summary>
        public bool IdleLights = true;
        /// <summary>Between sessions, show the plugin's logo on the wheel's screen instead of the wheel's own dash.</summary>
        public bool ScreenSaver = true;
        public string LightPreset = "neon-tokyo";
        /// <summary>The user's own lights ("Customize"), used when LightPreset is "custom".</summary>
        public LightProfile CustomLights;
        /// <summary>Rev LED 23 is the rightmost (flip the rev bar).</summary>
        /// <summary>No longer used (the rev LED order is mapped); kept so old settings still load.</summary>
        public bool ReverseRev = false;

        /// <summary>Run the dash designer's local web server (and API for agents) while SimHub runs.</summary>
        public bool DesignerServer = true;
        /// <summary>The online library (LibraryClient): base URL (empty = the public one), what's installed from it, and
        /// the library terms' hash the user accepted (asked again when the text changes).</summary>
        public string LibraryUrl = "";
        public List<LibraryInstall> LibraryInstalled = new List<LibraryInstall>();
        public string LibraryTermsAccepted;
        public int DesignerPort = User.FXProRpmSync.DesignerServer.DefaultPort;
        /// <summary>How the stream page (OBS browser source) looks.</summary>
        public MirrorSettings Mirror = new MirrorSettings();

        /// <summary>Where the lights come from: the built-in effects, or ATSR-Hub (see AtsrBridge).</summary>
        public LightsSource LightsFrom = LightsSource.BuiltIn;
        /// <summary>The device name ATSR-Hub publishes (its wheel setup for the FX Pro).</summary>
        public string AtsrDevice;
        /// <summary>"" = ATSR-Hub LED N -> FX Pro LED N; else 38 ATSR-Hub indexes (see AtsrBridge.ParseMap).</summary>
        public string AtsrMap = "";
        /// <summary>Follow ATSR-Hub's brightness (night mode).</summary>
        public bool AtsrBrightness = true;
        /// <summary>
        /// A car alongside (spotter) shows over ATSR-Hub's or SimHub's lights too, as this preset's spotter alerts (side lights).
        /// Nothing else of the preset's alerts is drawn over them.
        /// </summary>
        public bool SpotterOverExternal = true;

        /// <summary>Per car (keyed by "Game | CarId"): the dashes it switches between. Cars not here use DefaultDashes.</summary>
        public Dictionary<string, UsbCarDash> CarDashes = new Dictionary<string, UsbCarDash>();
        /// <summary>The dashes of cars without their own list (DashRef refs), and the one shown now.</summary>
        public List<string> DefaultDashes = new List<string>();
        public int DefaultCurrent;
        /// <summary>The user's lights (duplicated from presets and edited); LightPreset can name one.</summary>
        public List<LightProfile> UserLights = new List<LightProfile>();

        /// <summary>The user's screensavers (pictures, dashes); the logo and the clock are built in.</summary>
        public List<SaverItem> Savers = new List<SaverItem>();
        /// <summary>The screensaver shown (ScreenSaver on); with a rotation, the first one.</summary>
        public string SaverId = SaverItem.LogoId;
        /// <summary>Screensavers to take turns with the default (ids), every SaverSwitchMinutes (0 = just the default).</summary>
        public List<string> SaverRotation = new List<string>();
        public int SaverSwitchMinutes = 0;

        /// <summary>The screensavers taking turns, the default first (just the default without a rotation).</summary>
        public List<string> SaverCycle()
        {
            var ids = new List<string> { SaverId ?? SaverItem.LogoId };
            if (SaverSwitchMinutes > 0 && SaverRotation != null)
                foreach (var id in SaverRotation) if (!ids.Contains(id) && IdleScreens.All(this).Any(x => x.Id == id)) ids.Add(id);
            return ids;
        }

        /// <summary>After SleepMinutes without a game: every light off and the screen's backlight off, until a game starts.</summary>
        /// <summary>The last session driven (pit board screensaver).</summary>
        public LastSession LastSession;

        /// <summary>Wheel buttons bound to actions: "next" / "prev" / "sleep" -> button number (1-40). See WheelButtons.</summary>
        public Dictionary<string, int> WheelButtons = new Dictionary<string, int>();

        /// <summary>Wheel app build 8+: the controller button the dash button reports as. Build 9 declares 48 buttons and
        /// 41-48 are free (default 41); on build 8 every one of the 40 is a stock control's (FxProControls), so it shares
        /// (default 36, with the right outer roller). Builds 5-7 always use 40. Kept valid by FxProControls.Normalize.</summary>
        public int DashSlot = 36;

        /// <summary>Wheel app build 8+: report the two upper paddles (analogue channels 4/5, which stock never sends over
        /// USB) as buttons UpperPaddleA / UpperPaddleB.</summary>
        public bool UpperPaddles = true;

        /// <summary>
        /// FX Pro: the clutch paddles' mode while the plugin drives the wheel: 0 = as set in SimPro (left alone), 1 = two
        /// axes, 2 = buttons (24 left / 27 right, as SimPro's button mode). The wheel keeps the mode in its config block
        /// (0x20001DA8, set by SimPro over the base's radio only, so never in USB mode); the plugin writes it in RAM: lost
        /// at power-off, written again on every connect. The same word holds the bite point (used only by SimPro's
        /// combined-axis mode, which this doesn't offer) and two unused bytes.
        /// </summary>
        public int ClutchMode = 0;

        /// <summary>Wheel app build 8+: the controller buttons for the two upper paddles (left, right). Build 9: 42/43 by
        /// default (41-48 are free). Build 8: 24/27, the clutch paddles' button-mode buttons, free while those are axes.</summary>
        public int UpperPaddleA = 24, UpperPaddleB = 27;

        /// <summary>The screen's backlight, 5-100 (the plugin sends it on connect, on change and after sleep).</summary>
        public int ScreenBrightness = 100;

        public bool SleepEnabled = false;
        public int SleepMinutes = 10;

        /// <summary>The screen dark (backlight off) while the lights keep running. Takes the screen even for wheel dashes:
        /// just sending dim=0 isn't enough, the wheel's page task can send its own dim=.</summary>
        public bool ScreenOff = false;
        /// <summary>No LED brighter than this, 1-90 (90 = the firmware's cap). A clamp on every frame the plugin sends,
        /// on top of each light profile's own brightness; SimPro's lights (plugin not driving the LEDs) aren't affected.</summary>
        public int LedCeiling = 90;

        /// <summary>Night mode switched on by hand (the schedule and ATSR-Hub can turn it on too; see FXProRpmSyncPlugin.NightActive).</summary>
        public bool NightMode = false;
        public int NightScreenBrightness = 25;
        public int NightLedCeiling = 20;
        /// <summary>Night mode between NightFrom and NightTo (local time, "HH:mm"; may run past midnight).</summary>
        public bool NightSchedule = false;
        public string NightFrom = "22:00", NightTo = "07:00";
        /// <summary>Night mode while ATSR-Hub's night mode is on (its NM_Brightness below 100).</summary>
        public bool NightFollowAtsr = false;

        /// <summary>The screen's backlight now (night or day), 5-100.</summary>
        public int ScreenBrightnessNow(bool night) => Math.Max(5, Math.Min(100, night ? NightScreenBrightness : ScreenBrightness));

        /// <summary>The LED ceiling now (night or day), 1-90. Night never makes it brighter than the day ceiling.</summary>
        public byte LedCeilingNow(bool night) => (byte)Math.Max(1, Math.Min(90, night ? Math.Min(LedCeiling, NightLedCeiling) : LedCeiling));

        /// <summary>`now` falls between from and to ("HH:mm"); a window like 22:00-07:00 runs past midnight. Unparsable = never.</summary>
        public static bool InWindow(string from, string to, TimeSpan now)
        {
            if (!TimeSpan.TryParse(from, System.Globalization.CultureInfo.InvariantCulture, out var a) ||
                !TimeSpan.TryParse(to, System.Globalization.CultureInfo.InvariantCulture, out var b) || a == b) return false;
            return a < b ? now >= a && now < b : now >= a || now < b;
        }

        /// <summary>Light presets per car ("Game | CarId" -> preset id) and per game (SimHub's GameName -> preset id).
        /// Resolution: car, then game, then LightPreset (FXProRpmSyncPlugin.ActiveLightsFor).</summary>
        public Dictionary<string, string> CarLights = new Dictionary<string, string>();
        public Dictionary<string, string> GameLights = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Light a button's LED while it's held (any lights source; needs ButtonLeds).</summary>
        public bool PressLights = false;
        public string PressColor = "#FFFFFF";
        /// <summary>Which LED (one of the wheel's button lights) sits under each wheel button (1-40), from the guided "press each button" step.</summary>
        public Dictionary<int, int> ButtonLeds = new Dictionary<int, int>();

        /// <summary>The global preset (what cars and games without their own use).</summary>
        /// <remarks>Never saved: on load, Newtonsoft filled the profile this returns (one of UserLights) a second time,
        /// appending every list again, so the user's lights doubled on each SimHub start (LightsRepair undoes it).</remarks>
        [Newtonsoft.Json.JsonIgnore]
        public LightProfile ActiveLights => FindLights(LightPreset) ?? LightPresets.For(Model)[0];

        /// <summary>A preset or the user's own lights by id; null if there's none.</summary>
        public LightProfile FindLights(string id) =>
            id == null ? null :
            UserLights?.FirstOrDefault(p => p.Id == id) ?? (id == LightPresets.CustomId ? CustomLights : null) ?? LightPresets.Find(id);

        /// <summary>Every preset the user can pick on this wheel, built-in first (ids).</summary>
        public List<string> AllLightIds() => LightPresets.For(Model).Select(p => p.Id).Concat((UserLights ?? new List<LightProfile>()).Select(p => p.Id)).ToList();

        // ---------- Per wheel ----------

        /// <summary>
        /// The wheel the settings pages (and USB mode) are for (WheelModel id). Set by FXProRpmSyncPlugin.SwitchWheel,
        /// which also swaps the settings tied to a wheel's LEDs and buttons (WheelSettings).
        /// </summary>
        public string ActiveWheel = WheelModel.FxPro.Id;

        [Newtonsoft.Json.JsonIgnore]
        public WheelModel Model => WheelModel.Find(ActiveWheel);

        /// <summary>
        /// The other wheels' settings that belong to a wheel's LEDs and buttons, by wheel id. The active wheel's are the
        /// fields above (so everything reading them works unchanged); SwapWheel trades them when the wheel changes.
        /// </summary>
        public Dictionary<string, WheelSettings> Wheels = new Dictionary<string, WheelSettings>();

        /// <summary>Saved preset ids that were replaced point at their successor (LightPresets.CurrentId), on every wheel.</summary>
        public void UpdateRenamedPresets()
        {
            void Fix(ref string id) => id = LightPresets.CurrentId(id);
            void FixMap(Dictionary<string, string> m) { if (m != null) foreach (var k in m.Keys.ToList()) m[k] = LightPresets.CurrentId(m[k]); }
            Fix(ref LightPreset); FixMap(CarLights); FixMap(GameLights);
            if (Wheels != null) foreach (var w in Wheels.Values) if (w != null) { w.LightPreset = LightPresets.CurrentId(w.LightPreset); FixMap(w.CarLights); FixMap(w.GameLights); }
        }

        /// <summary>Makes `to` the active wheel: the current wheel's LED/button settings go into Wheels, `to`'s come out.</summary>
        public void SwapWheel(WheelModel to)
        {
            if (to == null || to.Id == Model.Id) return;
            if (Wheels == null) Wheels = new Dictionary<string, WheelSettings>();
            Wheels[Model.Id] = Take();
            Put(Wheels.TryGetValue(to.Id, out var w) && w != null ? w : WheelSettings.Defaults(to));
            Wheels.Remove(to.Id);
            ActiveWheel = to.Id;
        }

        /// <summary>Adds a copy of a light profile to another wheel's own lights (the "Copy to" button); the copy's id.</summary>
        public string CopyLightsTo(WheelModel wheel, LightProfile p)
        {
            var copy = p.Clone();
            copy.Id = LightPresets.NewUserId();
            copy.Name = p.Name + (LightPresets.IsBuiltIn(p.Id) ? " (copy)" : "");
            if (wheel.Id == Model.Id) { (UserLights ?? (UserLights = new List<LightProfile>())).Add(copy); return copy.Id; }
            if (Wheels == null) Wheels = new Dictionary<string, WheelSettings>();
            if (!Wheels.TryGetValue(wheel.Id, out var w) || w == null) Wheels[wheel.Id] = w = WheelSettings.Defaults(wheel);
            (w.UserLights ?? (w.UserLights = new List<LightProfile>())).Add(copy);
            return copy.Id;
        }

        private WheelSettings Take() => new WheelSettings
        {
            LightPreset = LightPreset, CustomLights = CustomLights, UserLights = UserLights, CarLights = CarLights, GameLights = GameLights,
            ButtonLeds = ButtonLeds, WheelButtons = WheelButtons, PressLights = PressLights, PressColor = PressColor,
            LightsFrom = LightsFrom, AtsrDevice = AtsrDevice, AtsrMap = AtsrMap, AtsrBrightness = AtsrBrightness,
            TurnedOffSimHubDevice = TurnedOffSimHubDevice, RevLightsOnly = RevLightsOnly,
        };

        private void Put(WheelSettings w)
        {
            LightPreset = w.LightPreset; CustomLights = w.CustomLights; UserLights = w.UserLights ?? new List<LightProfile>();
            CarLights = w.CarLights ?? new Dictionary<string, string>();
            GameLights = new Dictionary<string, string>(w.GameLights ?? new Dictionary<string, string>(), StringComparer.OrdinalIgnoreCase);
            ButtonLeds = w.ButtonLeds ?? new Dictionary<int, int>(); WheelButtons = w.WheelButtons ?? new Dictionary<string, int>();
            PressLights = w.PressLights; PressColor = w.PressColor ?? "#FFFFFF";
            LightsFrom = w.LightsFrom; AtsrDevice = w.AtsrDevice; AtsrMap = w.AtsrMap ?? ""; AtsrBrightness = w.AtsrBrightness;
            TurnedOffSimHubDevice = w.TurnedOffSimHubDevice; RevLightsOnly = w.RevLightsOnly;
        }

        /// <summary>
        /// Pit limiter lights saved per car ("Game | CarId"): what that car's own dash does, set up once by someone who
        /// knows it (no sim publishes it). They come before the preset's own limiter lights, on any wheel.
        /// </summary>
        public Dictionary<string, LimiterLook> CarLimiters = new Dictionary<string, LimiterLook>();

        /// <summary>Launch aid targets per car ("Game | CarId"): what to hold at a standing start (RevExtrasOptions.Launch).</summary>
        public Dictionary<string, LaunchTarget> CarLaunch = new Dictionary<string, LaunchTarget>();

        /// <summary>One-time upgrades of saved alerts done (bit 1: a steady orange spotter on the buttons flashes red), so a player's later choice sticks.</summary>
        public int AlertUpgrades;

        /// <summary>Pit speed limits in km/h per "Game | Track", learned from the speed the pit limiter holds (RevExtrasState).</summary>
        public Dictionary<string, double> PitSpeeds = new Dictionary<string, double>();

        /// <summary>The plugin turned SimHub's own device for this wheel off (GT Neo), so it can offer to turn it back on.</summary>
        public bool TurnedOffSimHubDevice;

        /// <summary>
        /// The plugin only looks after the rev lights: it leaves every light to SimPro and the wheel (taking a wheel's LEDs over
        /// USB takes all of them: the GT Neo stops drawing its own lights in host mode) and sets each car's rev lights in
        /// SimPro's preset, as standard mode does (FXProRpmSyncPlugin.ApplyAsync).
        /// </summary>
        public bool RevLightsOnly;

        /// <summary>"Rev lights only" is in effect: the plugin's own lights are picked, and not on the FX (nothing is written
        /// into its preset's rev lights).</summary>
        [Newtonsoft.Json.JsonIgnore] public bool RevLightsViaSimPro => LightsEnabled && RevLightsOnly && LightsFrom == LightsSource.BuiltIn && Model != WheelModel.Fx;

        /// <summary>The plugin draws the wheel's lights itself, over USB.</summary>
        [Newtonsoft.Json.JsonIgnore] public bool DrawsLights => LightsEnabled && !RevLightsViaSimPro;
    }

    /// <summary>A wheel's own LED and button settings while another wheel is active (UsbSettings.Wheels).</summary>
    public class WheelSettings
    {
        public string LightPreset;
        public LightProfile CustomLights;
        public List<LightProfile> UserLights = new List<LightProfile>();
        public Dictionary<string, string> CarLights = new Dictionary<string, string>();
        public Dictionary<string, string> GameLights = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public Dictionary<int, int> ButtonLeds = new Dictionary<int, int>();
        public Dictionary<string, int> WheelButtons = new Dictionary<string, int>();
        public bool PressLights;
        public string PressColor = "#FFFFFF";
        public LightsSource LightsFrom = LightsSource.BuiltIn;
        public string AtsrDevice;
        public string AtsrMap = "";
        public bool AtsrBrightness = true;
        public bool TurnedOffSimHubDevice;
        public bool RevLightsOnly;

        /// <summary>A wheel's settings the first time it's used: its first preset, nothing bound or mapped yet.</summary>
        public static WheelSettings Defaults(WheelModel m) => new WheelSettings { LightPreset = LightPresets.For(m)[0].Id };
    }

    /// <summary>
    /// USB mode: drives the FX Pro's screen and every LED over the wheel's own USB while a game (or the demo) runs, and
    /// gives both back to the wheel/SimPro when it stops. Runs on its own thread: 30 LED frames/s, 10 dash updates/s
    /// (~1-2 KB/s, well under the wheel's 500 USB reports/s). Unplugging the wheel just drops back to "waiting".
    /// </summary>
    internal sealed class UsbController : IDisposable
    {
        private readonly FXProRpmSyncPlugin plugin;
        /// <summary>Why the wheel isn't on USB (base, restarting, unknown device).</summary>
        private readonly WheelSetup Setup = new WheelSetup();
        private readonly Thread thread;
        private volatile bool stop;
        private readonly AutoResetEvent wake = new AutoResetEvent(false);

        private DashValues latest;
        private long latestTicks;
        private volatile bool demoOn;
        private long testUntilTicks;
        private int settingsVersion, appliedVersion = -1;

        // Device
        private string path;
        private FxUsb.Status status;
        private DateTime nextProbe;

        // Lights from ATSR-Hub (read in DataUpdate, where SimHub's properties live)
        private LedColor[] external;
        private long externalTicks;

        // Active session
        private FxConnection conn;            // FX Pro session (screen, RAM, LEDs)
        private NeoLedLink neo;               // GT Neo session (LEDs only)
        private FxConnection fx;              // FX session (LEDs and the input-report re-arm; Usb/FxTransport.cs)
        private FxHostScreen screen;
        private ILedLink leds;
        private DashRenderer renderer;
        private DashDefinition dash;
        private ScreenRam ram;
        /// <summary>Tiles of the shown dash still to go onto the screen (one per frame), then it's drawn from them.</summary>
        private List<ScreenTile> pendingTiles;
        /// <summary>The rest of the rotation's tiles, loaded in the background while the dash shows (one file at a time).</summary>
        private List<ScreenTile> backgroundTiles;
        /// <summary>The files being loaded (the shown dash's and the preloaded ones): never evicted to make room for each other.</summary>
        private HashSet<string> loadingKeep;
        private double loadStart, nextBackground;
        private int backgroundTotal;
        private volatile bool ramClear;
        private IAnimatedSaver saver;
        /// <summary>The screensaver, when it's drawn from tiles on the screen's RAM drive (or loading them).</summary>
        private ITiledSaver tiledSaver;
        private LightEngine engine = new LightEngine();
        /// <summary>The wheel this thread is set up for (probing, session, engine); follows UsbSettings.Model.</summary>
        private WheelModel model = WheelModel.FxPro;
        private string neoSerial;
        private LightProfile lights;          // this thread's copy (the settings page edits the original)
        private readonly CarStateTracker carState = new CarStateTracker();

        /// <summary>What the car is doing, as the lights see it (docs/light-states-plan.md).</summary>
        public CarState CarState => carState.State;
        private bool reverseRev;
        private int dashReloads;
        private UsbDemo demo;
        private OverlayShowcase showcase;
        private DashDefinition showcaseFor;
        private double demoStart;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private double lastDash, lastDemo, lastLed, lastSlowLog = -10;
        private volatile string[] props = new string[0];
        private string[] dashProps = new string[0], lightProps = new string[0];

        /// <summary>What DataUpdate reads for us: the dash's bindings and the lights' (custom alerts, DIFF encoder).</summary>
        /// <summary>What the dash reads: all of it, or (DashDefinition.PagedBindings) what the pages shown read.</summary>
        private void UpdateDashProps()
        {
            var d = dash;
            var all = d == null ? Enumerable.Empty<string>() : d.PagedBindings ? d.BindingsOn(DashPageIn) : d.Bindings;
            dashProps = all.Where(b => b.StartsWith("prop:", StringComparison.OrdinalIgnoreCase) || SimHubFormulas.IsFormula(b)).ToArray();
            UpdateProps();
        }

        private void UpdateProps() => props = dashProps.Concat(lightProps).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();

        public string State { get; private set; } = "Off";
        public string Detail { get; private set; } = "";
        public bool WheelFound => path != null;
        public string WheelVersion => model == WheelModel.GtNeo ? NeoUsb.VersionText(neoSerial) : status?.VersionText;
        public bool SupportedApp => status?.IsSupportedApp == true || (model == WheelModel.Fx && status?.IsFxApp == true);
        /// <summary>The wheel is in its updater (update mode), waiting for SimPro to install an app.</summary>
        public bool InUpdateMode => status?.IsBootloader == true;
        public bool Active => conn != null || neo != null || fx != null;
        /// <summary>The wheel USB mode is set up for now.</summary>
        public WheelModel Model => model;
        /// <summary>The custom dash is on the wheel's screen now.</summary>
        public bool DashActive => screen != null && renderer != null;
        /// <summary>The logo is on the wheel's screen now.</summary>
        public bool SaverActive => screen != null && (saver != null || screenKey?.StartsWith("saver|") == true);
        /// <summary>The plugin holds the wheel's screen (a dash, a screensaver, or dark for sleep).</summary>
        public bool ScreenHeld => screen != null;
        /// <summary>Sleeping: every light off, the screen's backlight off.</summary>
        public bool Sleeping { get; private set; }
        /// <summary>Seconds until sleep (null = sleep off or a game running).</summary>
        public double? SleepIn { get; private set; }
        public bool DemoOn => demoOn;
        public bool Testing => DateTime.UtcNow.Ticks < Interlocked.Read(ref testUntilTicks);
        public string ActiveDashName => dash?.Name;
        public long ScreenBytes => screen?.Bytes ?? 0;
        /// <summary>The last values shown (for the settings page's preview).</summary>
        public DashValues Latest => Volatile.Read(ref latest);
        /// <summary>The last LED frame sent (for the settings page's preview).</summary>
        public LedColor[] LastFrame { get; private set; }
        public List<string> DashProblems { get; private set; } = new List<string>();
        /// <summary>SimHub properties / formulas the active dash and lights bind to, read in DataUpdate.</summary>
        public string[] Props => props;
        /// <summary>The active dash's JavascriptExtensions folder (imported SimHub dashes), for js: bindings.</summary>
        public string ScriptsFolder { get; private set; }
        /// <summary>Milliseconds of formula evaluation per data update for the active dash (0 = no limit): set for a dash
        /// with DashDefinition.PagedBindings.</summary>
        public int FormulaBudgetMs { get; private set; }
        /// <summary>Diagnostics: how long the last whole round of the dash's formulas took (ms), and how many formulas it has.</summary>
        public static double FormulaRoundMs; public static int FormulaCount;

        public UsbController(FXProRpmSyncPlugin plugin)
        {
            this.plugin = plugin;
            ram = new ScreenRam(() => S.ScreenRam ?? (S.ScreenRam = new ScreenRamState()));
            thread = new Thread(Loop) { IsBackground = true, Name = "FXProRpmSync USB" };
            thread.Start();
            rearmThread = new Thread(KeepInputReports) { IsBackground = true, Name = "FXProRpmSync input re-arm" };
            rearmThread.Start();
        }

        private UsbSettings S => plugin.Settings.Usb;

        /// <summary>Settings changed: re-read them (the dash is redrawn only if its own settings changed). Wakes the wheel:
        /// someone is at the PC.</summary>
        public void SettingsChanged() { Interlocked.Increment(ref settingsVersion); Wake(); }

        private volatile bool slotsChanged;

        /// <summary>The dash button / upper paddle buttons changed (the Wheel tab): sent to the wheel on the USB thread.</summary>
        public void ButtonSlotsChanged() { slotsChanged = true; SettingsChanged(); }

        /// <summary>
        /// Wheel app build 8+: where the dash button reports (CTRL+0x168), whether the upper paddles are sent (CTRL+0x169
        /// bit 0) and as which buttons (CTRL+0x16A/0x16B), as outputs 0-39 (build 9: 0-47, buttons 41-48 being its own).
        /// Unused RAM on older builds. Returns the dash button.
        /// </summary>
        private int WriteButtonSlots()
        {
            int max = FxProControls.MaxButton(build);
            int slot = Math.Max(1, Math.Min(max, S.DashSlot));
            byte Out(int button) => (byte)(Math.Max(1, Math.Min(max, button)) - 1);
            try { conn?.WriteRam(FxConnection.Ctrl + 0x168, new[] { Out(slot), (byte)(S.UpperPaddles ? 1 : 0), Out(S.UpperPaddleA), Out(S.UpperPaddleB) }); }
            catch { }
            WriteClutchMode();
            return slot;
        }

        /// <summary>The wheel's clutch mode byte (FX Pro app 1.3.11; see UsbSettings.ClutchMode).</summary>
        private const uint ClutchModeWord = 0x20001DA8;

        /// <summary>SimPro's button table (logical input i+1 -> output table[i]), the words holding logical 21-24 and 25-28.</summary>
        private const uint ButtonTable2124 = 0x20001C0C, ButtonTable2528 = 0x20001C10;

        /// <summary>
        /// Two axes or buttons, if the user picked one: [mode, bite point 50, 0, 0] (only the mode matters in these two). For
        /// buttons, the clutch paddles (logical inputs 24 and 27) also need their table entries: SimPro only sends them
        /// over the base when it is set to button mode itself, so on a wheel set up with axes they're 0 (button 1 for
        /// both). The table is written a word at a time, so logical 21-28 are written as SimPro's default (logical n ->
        /// button n), which the FX Pro uses (checked on the user's wheel: 22, 23, 25, 26, 28 unchanged, the clutch
        /// paddles 24 and 27). A custom SimPro mapping of those six comes back with a power-off.
        /// </summary>
        private void WriteClutchMode()
        {
            if (model != WheelModel.FxPro || (S.ClutchMode != 1 && S.ClutchMode != 2)) return;
            try
            {
                if (S.ClutchMode == 2)
                {
                    conn?.WriteRam(ButtonTable2124, new byte[] { 20, 21, 22, 23 });
                    conn?.WriteRam(ButtonTable2528, new byte[] { 24, 25, 26, 27 });
                }
                conn?.WriteRam(ClutchModeWord, new byte[] { (byte)S.ClutchMode, 50, 0, 0 });
            }
            catch { }
        }

        // Sleep: counted from the last time something drove the wheel (a game, the demo, the designer) or the user acted
        private double lastActive;
        private volatile bool sleepNow;

        // A test frame (API / LED layout check) shown over everything until testLedsUntil
        private LedColor[] testLeds;
        private long testLedsUntil;

        /// <summary>Shows this frame on the LEDs for `seconds` (the LED layout check, the designer API).</summary>
        public void TestLeds(LedColor[] frame, double seconds)
        {
            Volatile.Write(ref testLeds, frame);
            Interlocked.Exchange(ref testLedsUntil, DateTime.UtcNow.AddSeconds(Math.Max(0.1, seconds)).Ticks);
            Wake();
        }

        public bool TestingLeds => DateTime.UtcNow.Ticks < Interlocked.Read(ref testLedsUntil);

        /// <summary>Sleep now, until a game starts or Wake.</summary>
        public void SleepNow() { sleepNow = true; wake.Set(); }

        public void Wake() { sleepNow = false; lastActive = clock.Elapsed.TotalSeconds; wake.Set(); }

        /// <summary>Dash files changed on disk: redraw from them.</summary>
        public void ReloadDashes() { Interlocked.Increment(ref dashReloads); SettingsChanged(); }

        /// <summary>Live values from SimHub's DataUpdate.</summary>
        private RevExtrasState extras;
        private bool spotL, spotR;
        private int spotLogged = Environment.TickCount - 10000;

        /// <summary>One log line when a car appears or leaves alongside (at most twice a second): what the game's spotter said, for when the lights don't show it.</summary>
        private void NoteSpotter(DashValues v)
        {
            bool l = v != null && v.Running && v.SpotterLeft, r = v != null && v.Running && v.SpotterRight;
            if ((l == spotL && r == spotR) || Environment.TickCount - spotLogged < 500) return;
            spotL = l; spotR = r; spotLogged = Environment.TickCount;
            SimHub.Logging.Current.Info($"[FXProRpmSync] spotter: car on the left {(l ? "yes" : "no")}, on the right {(r ? "yes" : "no")}");
        }

        public void Publish(DashValues v)
        {
            NoteSpotter(v);
            if (demoOn || Testing) return;
            Volatile.Write(ref latest, v);
            Interlocked.Exchange(ref latestTicks, DateTime.UtcNow.Ticks);
        }

        /// <summary>A frame of lights from ATSR-Hub (DataUpdate, ~30/s).</summary>
        public void PublishExternal(LedColor[] frame)
        {
            Volatile.Write(ref external, frame);
            Interlocked.Exchange(ref externalTicks, DateTime.UtcNow.Ticks);
        }

        private LedColor[] device;
        private long deviceTicks;

        /// <summary>A frame from SimHub's LED pipeline (the FX Pro as a SimHub device, SimHubLedDevice).</summary>
        public void PublishDevice(LedColor[] frame)
        {
            Volatile.Write(ref device, frame);
            Interlocked.Exchange(ref deviceTicks, DateTime.UtcNow.Ticks);
        }

        /// <summary>SimHub's device sent a frame in the last second.</summary>
        public bool DeviceFresh => Volatile.Read(ref device) != null && DateTime.UtcNow.Ticks - Interlocked.Read(ref deviceTicks) < TimeSpan.FromSeconds(1).Ticks;

        /// <summary>ATSR-Hub sent a frame in the last second.</summary>
        public bool ExternalFresh => Volatile.Read(ref external) != null && DateTime.UtcNow.Ticks - Interlocked.Read(ref externalTicks) < TimeSpan.FromSeconds(1).Ticks;

        /// <summary>What the lights show now: "built-in", "ATSR-Hub", or why ATSR-Hub isn't used.</summary>
        public string LightsState { get; private set; } = "";

        // Designer preview: a dash being edited, shown until StopPreview or a minute without updates
        private volatile DashDefinition previewDash;
        private int previewLeft, previewTop;
        private string previewKey;
        private long previewUntilTicks;

        public bool PreviewActive => previewDash != null && DateTime.UtcNow.Ticks < Interlocked.Read(ref previewUntilTicks);

        /// <summary>Shows a dash from the designer on the wheel (live data while a game runs, else the demo lap).</summary>
        /// <param name="pages">The page shown in each set (the designer picks them one by one); null = flip `page` of every set.</param>
        public void SetPreviewDash(DashDefinition d, int left, int top, int page = -1, int overlay = -1, int[] pages = null)
        {
            previewForce = overlay >= 0 ? new OverlayShowcase(d).ForceFor(overlay) : null;
            previewLeft = left; previewTop = top;
            string key = Newtonsoft.Json.JsonConvert.SerializeObject(d).GetHashCode() + "|" + left + "|" + top;
            // a different page of the same dash: just flipped, not drawn again from scratch
            if (previewDash != null && key == previewKey)
            {
                if (pages != null)
                    for (int set = 0; set < DashPages.MaxSets; set++)
                    {
                        int want = set < pages.Length ? pages[set] : 0;
                        if (want >= 0 && want != DashPageIn(set)) Interlocked.Exchange(ref setSteps[set], want - DashPageIn(set));
                    }
                else if (page >= 0 && page != this.page) Interlocked.Exchange(ref pageSteps, page - this.page);
            }
            previewPage = page;
            previewPages = pages;
            previewKey = key;
            previewDash = d;
            Interlocked.Exchange(ref previewUntilTicks, DateTime.UtcNow.AddSeconds(60).Ticks);
            wake.Set();
        }

        public void StopPreview() { previewDash = null; wake.Set(); }

        // Pages of the shown dash (DashDefinition.Pages, and PageSets: sets 2-4). Flips come from SimHub actions and wheel
        // buttons on their own threads; the loop applies them before the next dash update, so only it touches the renderer.
        // pageSteps flips every set (Next / Previous page), setSteps[k] set k alone (Next / Previous page 2-4).
        private int pageSteps;
        private readonly int[] setSteps = new int[DashPages.MaxSets];
        private volatile int page;
        /// <summary>The page shown in sets 2-4 (index 0 = set 2); the loop alone writes it.</summary>
        private readonly int[] setPages = new int[DashPages.MaxSets - 1];
        private volatile int previewPage = -1;
        /// <summary>The designer's page per set, or null (previewPage flips every set).</summary>
        private volatile int[] previewPages;
        /// <summary>The designer's overlay picker: the values that bring that overlay up on the wheel, or null.</summary>
        private volatile Dictionary<string, bool> previewForce;

        /// <summary>Flip the shown dash's pages by `step` (wraps round), every set of them. Nothing happens on a dash without pages.</summary>
        public void StepPage(int step) { Interlocked.Add(ref pageSteps, step); wake.Set(); }

        /// <summary>Flip one set of the shown dash's pages (0 = the first, Pages; 1-3 = PageSets) by `step`.</summary>
        public void StepPage(int set, int step)
        {
            if (set < 0 || set >= DashPages.MaxSets) return;
            Interlocked.Add(ref setSteps[set], step); wake.Set();
        }

        /// <summary>The shown dash's page now (0 = the first) and how many it has (1 = no pages).</summary>
        public int DashPage => page;
        public int DashPageCount => dash?.PageCount ?? 1;
        /// <summary>The shown page's name, or null when the dash has no pages.</summary>
        public string DashPageName { get { var d = dash; return d != null && d.PageCount > 1 ? d.PageName(Math.Min(page, d.PageCount - 1)) : null; } }
        /// <summary>The shown dash's sets of pages (1 = one set or none).</summary>
        public int DashSetCount => dash?.SetCount ?? 1;
        /// <summary>The page shown now in a set of the shown dash.</summary>
        public int DashPageIn(int set) => set == 0 ? page : set - 1 < setPages.Length ? setPages[set - 1] : 0;

        /// <summary>The page a dash was left on (0 when it never was), within its pages.</summary>
        internal static int SavedPage(UsbSettings s, DashDefinition d) => SavedPage(s, d, 0);

        /// <summary>The page a set of a dash was left on: set 1 under the dash's id, sets 2-4 under "id#2"...</summary>
        internal static int SavedPage(UsbSettings s, DashDefinition d, int set)
        {
            if (d == null || d.PageCountOf(set) < 2 || s.DashPages == null || d.Id == null) return 0;
            lock (s.DashPages) return s.DashPages.TryGetValue(PageKey(d, set), out var p) && p >= 0 && p < d.PageCountOf(set) ? p : 0;
        }

        private static string PageKey(DashDefinition d, int set) => set == 0 ? d.Id : d.Id + "#" + (set + 1).ToString(System.Globalization.CultureInfo.InvariantCulture);

        private void ApplyPageSteps(UsbSettings s)
        {
            int all = Interlocked.Exchange(ref pageSteps, 0);
            var d = dash;
            bool flipped = false;
            for (int set = 0; set < DashPages.MaxSets; set++)
            {
                int steps = all + Interlocked.Exchange(ref setSteps[set], 0);
                int count = d?.PageCountOf(set) ?? 1;
                if (steps == 0 || d == null || count < 2) continue;
                int now = DashPages.Step(DashPageIn(set), steps, count);
                if (set == 0) page = now; else setPages[set - 1] = now;
                flipped = true;
                lastDash = -1; // drawn at once, not at the next 10 Hz tick
                if (previewDash != null || d.Id == null) continue; // a designer preview isn't remembered
                if (s.DashPages == null) s.DashPages = new Dictionary<string, int>();
                lock (s.DashPages) s.DashPages[PageKey(d, set)] = now;
            }
            if (flipped && d.PagedBindings) UpdateDashProps();
        }

        /// <summary>SimHub's current values while a game runs (else null), for the designer's live render.</summary>
        public DashValues LiveNow => LiveFresh ? latest : null;

        public void SetDemo(bool on) => SetDemo(on, null);

        private volatile ScenarioRun scenarioRun;

        /// <summary>The scenario playing now (Lights tab "Try the lights"), or null.</summary>
        public LightScenario ScenarioNow => scenarioRun?.Scenario;

        /// <summary>What's happening in the scenario now ("car on your LEFT"), or null.</summary>
        public string ScenarioNote => scenarioRun?.NoteAt(clock.Elapsed.TotalSeconds);

        /// <summary>Seconds into the scenario, or 0.</summary>
        public double ScenarioElapsed => scenarioRun?.Elapsed(clock.Elapsed.TotalSeconds) ?? 0;

        /// <summary>
        /// Plays a scripted situation on the wheel (LightScenarios): its values go through the same car state, rev bar extras and
        /// light engine as a real session, with the player's own preset (alerts and extras the scenario shows are switched on in a copy).
        /// Ends by itself, or with StopScenario.
        /// </summary>
        public bool PlayScenario(string id)
        {
            var sc = LightScenarios.Find(id);
            if (sc == null) return false;
            scenarioRun = new ScenarioRun(sc, S.ActiveLights, model);
            demoDashId = null;
            demoOn = true;
            demo = null;
            Wake();
            return true;
        }

        public void StopScenario()
        {
            if (scenarioRun == null) return;
            scenarioRun = null;
            demoOn = false;
            demo = null;
            Wake();
        }

        private sealed class LightsPreview { public DashValues Values; public LightMoment Moment; public long Ticks; }
        private volatile LightsPreview lightsPreview;
        private bool lightsPreviewWas; // for the log

        /// <summary>
        /// The Lights tab's "Preview as" state on the wheel too: the page hands over its simulated values and moment every
        /// frame (null = stop), and the wheel's lights are rendered from them instead of the idle look. Only the lights: the
        /// screen stays as it is. Ends by itself a second after the page stops calling (tab closed).
        /// </summary>
        public void PreviewLights(DashValues v, LightMoment m)
        {
            bool was = LightsPreviewNow != null;
            lightsPreview = v == null || m == null ? null : new LightsPreview { Values = v, Moment = m, Ticks = DateTime.UtcNow.Ticks };
            if (!was && v != null) Wake();
        }

        /// <summary>The Lights tab may show a state on the wheel: nothing else has the lights (test, demo, scenario, designer)
        /// and the car isn't being driven (no game, in a menu, or standing still).</summary>
        public bool LightsPreviewAllowed
        {
            get
            {
                if (Testing || demoOn || PreviewActive) return false;
                var v = LiveNow;
                return v == null || v.InMenu || v.SpeedKmh < 5;
            }
        }

        private LightsPreview LightsPreviewNow
        {
            get { var p = lightsPreview; return p != null && DateTime.UtcNow.Ticks - p.Ticks < TimeSpan.FromSeconds(1).Ticks ? p : null; }
        }

        /// <summary>The demo lap on the wheel: with `dashId`, that dash (from the dashes page), else the car's / default one.</summary>
        public void SetDemo(bool on, string dashId)
        {
            scenarioRun = null;
            demoDashId = on ? dashId : null;
            demoOn = on;
            demo = null;
            Wake();
        }

        private volatile string demoDashId;

        /// <summary>The dash the demo runs on the wheel (null = the car's or the default).</summary>
        public string DemoDashId => demoOn ? demoDashId : null;

        /// <summary>Takes the wheel for 8 s with the demo, to check the firmware before confirming it.</summary>
        public void RunTest()
        {
            demo = null;
            Interlocked.Exchange(ref testUntilTicks, DateTime.UtcNow.AddSeconds(8).Ticks);
            wake.Set();
        }

        private bool LiveFresh => latest?.Running == true && DateTime.UtcNow.Ticks - Interlocked.Read(ref latestTicks) < TimeSpan.FromSeconds(2).Ticks;

        private volatile string lentFor;
        private volatile bool lentIdle, reprobe;

        /// <summary>
        /// Hands the FX Pro to a firmware tool (screen flash, recovery, update mode): USB mode lets go of the wheel and
        /// leaves it alone until the returned handle is disposed, then looks at it afresh (it may be in another state).
        /// Returns null if USB mode didn't let go within 5 s.
        /// </summary>
        // ---------- After a screen upload (FirmwareCard) ----------

        private volatile bool forgetScreenFiles;
        private volatile int powerToken, powerResult;
        private volatile bool powerSawGone;

        /// <summary>The screen restarted (an upload): its RAM drive is empty whatever the wheel's marker says.</summary>
        public void ForgetScreenFiles() { forgetScreenFiles = true; Wake(); }

        /// <summary>
        /// Watch for a power cycle: `token` was just written to the wheel's marker word (FxUsb.MarkerWord), which only a
        /// power loss clears (the build query on connect also clears it, so it's compared at the first status read after the
        /// wheel reappears, before that query). The wheel must really leave USB first: a re-probe after a lend doesn't count.
        /// </summary>
        public void ExpectPowerCycle(int token) { powerResult = 0; powerSawGone = false; powerToken = token; }

        /// <summary>0 = waiting (or not asked), 1 = the wheel lost power and is back, 2 = it came back but kept power
        /// (USB unplugged while the base still powered it).</summary>
        public int PowerCycleResult => powerResult;

        public void CancelPowerCycle() { powerToken = 0; powerResult = 0; }

        public IDisposable Lend(string reason)
        {
            if (ScreenFlasher.InProgress != null)
                throw new InvalidOperationException("The screen is being updated (" + ScreenFlasher.InProgress + "). Wait until it's done.");
            if (lentFor != null) throw new InvalidOperationException("The wheel is busy (" + lentFor + "). Try again when that's done.");
            lentIdle = false;
            lentFor = reason;
            wake.Set();
            var until = DateTime.UtcNow.AddSeconds(5);
            while (!lentIdle && DateTime.UtcNow < until) Thread.Sleep(50);
            if (!lentIdle) { lentFor = null; return null; }
            return new Lent(this);
        }

        public bool IsLent => lentFor != null;

        private sealed class Lent : IDisposable
        {
            private UsbController c;
            public Lent(UsbController c) { this.c = c; }
            public void Dispose()
            {
                if (c == null) return;
                c.reprobe = true;
                c.lentFor = null;
                c.wake.Set();
                c = null;
            }
        }

        /// <summary>How many times a second the dash on the screen is updated (DashDefinition.Rate; 10 for anything else).</summary>
        public int DashRate { get; private set; } = 10;
        // (what RateFor last said for the dash showing: a change is taken up at once)
        private int rateWanted;

        /// <summary>SimHub's data comes this often (updates a second with a game running; 0 = not known yet). The free
        /// SimHub sends 10 a second, a licensed one 60: a dash can't show anything faster than its data comes.</summary>
        public static double DataHz;
        /// <summary>SimHub's data comes too slowly for more than 10 dash updates a second (the free version).</summary>
        public static bool SlowData => DataHz > 0 && DataHz < 20;

        /// <summary>
        /// How often this dash is updated: its own rate (one that names none: 60 where the wheel shows what the screen has
        /// answered, so an update never goes before the last is done; 10 elsewhere, as ever), at most the user's limit
        /// for it, and at most 10 while SimHub's data comes 10 times a second (not in the demo, which has its own).
        /// </summary>
        public int RateFor(DashDefinition d, bool ownData)
        {
            if (d == null) return 10;
            if (DashDefinition.RateOverride > 0) return d.Rate;
            int rate = d.FrameRate > 0 ? d.Rate : 60;   // (no rate of its own: 60, on every wheel build; a dash that can't keep it is stepped down to 30 in the loop)
            int limit = S.LimitFor(d.Id);
            if (limit > 0) rate = Math.Min(rate, limit);
            if (!ownData && SlowData) rate = Math.Min(rate, 10);
            return DashDefinition.Snap(rate);
        }
        // (the automatic step down from 60 to 30, see the loop)
        private int rateFrames, rateLate, rateStrikes;
        private double rateWindowAt;
        private bool rateLowered;
        private bool dashIsSaver;   // the dash showing is a screensaver (a clock, a picture): it draws from the PC's own data, so SimHub's data rate doesn't hold it back
        /// <summary>The dash showing was stepped down to 30 updates a second because it couldn't keep its own rate.</summary>
        public bool RateLowered => rateLowered;
        private bool fastClock;
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeBeginPeriod(uint ms);
        [System.Runtime.InteropServices.DllImport("winmm.dll")] private static extern uint timeEndPeriod(uint ms);

        private void Loop()
        {
            while (!stop)
            {
                try
                {
                    // ScreenFlasher.InProgress: a screen upload started by this plugin, or by the one SimHub replaced on a game
                    // change (plugins are recreated; the upload's thread keeps going), must never get our screen output mixed in
                    var lent = lentFor ?? ScreenFlasher.InProgress;
                    if (lent != null)
                    {
                        Deactivate();
                        State = "Busy";
                        Detail = lent;
                        lentIdle = true;
                        wake.WaitOne(500);
                        continue;
                    }
                    if (reprobe) { reprobe = false; path = null; status = null; build = -1; expanderIntact = null; nextProbe = DateTime.MinValue; }
                    if (forgetScreenFiles) { forgetScreenFiles = false; ram.Forget(); screenKey = null; plugin.SaveSettings(); }
                    var s = S;
                    if (DashDefinition.RateOverride != s.ForceFrameRate)
                    {
                        DashDefinition.RateOverride = s.ForceFrameRate;
                        if (dash != null && saver == null) { DashRate = rateWanted = RateFor(dash, demoOn || frameTesting || dashIsSaver); rateFrames = rateLate = rateStrikes = 0; rateWindowAt = 0; rateLowered = false; }   // (the dash showing follows at once)
                    }
                    // (the user's limit changed, SimHub's data rate became known, the demo started: the dash follows)
                    if (dash != null && saver == null && renderer != null)
                    {
                        int want = RateFor(dash, demoOn || frameTesting || dashIsSaver);
                        if (want != rateWanted) { DashRate = rateWanted = want; rateFrames = rateLate = rateStrikes = 0; rateWindowAt = 0; rateLowered = false; }
                    }
                    bool testing = Testing;
                    if (!s.Enabled && !testing)
                    {
                        Deactivate();
                        State = "Off";
                        Detail = "";
                        wake.WaitOne(500);
                        continue;
                    }
                    if (s.Model != model) SwitchModel(s.Model);
                    Probe(force: false);
                    bool allowed = Allowed(s, testing);
                    bool preview = PreviewActive;
                    if (!preview && previewDash != null) previewDash = null; // timed out
                    bool source = testing || demoOn || preview || LiveFresh;
                    double now = clock.Elapsed.TotalSeconds;
                    // the Lights tab previewing a state: the lights are wanted (also with "between sessions" off, or asleep)
                    bool lightsPreviewed = s.DrawsLights && LightsPreviewNow != null && LightsPreviewAllowed;
                    if (lightsPreviewed != lightsPreviewWas)
                    {
                        lightsPreviewWas = lightsPreviewed;
                        SimHub.Logging.Current.Info("[FXProRpmSync] USB mode: lights preview " + (lightsPreviewed ? "on (" + CarStateTracker.Name(LightsPreviewNow?.Moment.State ?? CarState.Driving).ToLowerInvariant() + ")" : "off"));
                    }
                    if (source || lightsPreviewed) { lastActive = now; sleepNow = false; }
                    bool sleeping = !source && (sleepNow || (s.SleepEnabled && now - lastActive >= Math.Max(1, s.SleepMinutes) * 60));
                    SleepIn = s.SleepEnabled && !source && !sleeping ? Math.Max(1, s.SleepMinutes) * 60 - (now - lastActive) : (double?)null;
                    Sleeping = sleeping && allowed;
                    bool idle = (s.DrawsLights && s.IdleLights) || (model.HasScreen && (s.ScreenSaver || s.ScreenOff)) || sleeping || lightsPreviewed;
                    if (!allowed || (!source && !idle))
                    {
                        Deactivate();
                        SetIdleState(s, allowed);
                        wake.WaitOne(250);
                        continue;
                    }
                    if (conn == null && neo == null && fx == null) Open();
                    RunFrame(s, source, testing, sleeping);
                    // (a dash faster than 10 a second: the loop on a 1 ms clock while it shows)
                    bool fast = renderer != null && DashRate > 10;
                    if (fast != fastClock) { fastClock = fast; try { if (fast) timeBeginPeriod(1); else timeEndPeriod(1); } catch { } }
                    // (waking just before the next update is due, not every millisecond)
                    int untilNext = fast ? (int)Math.Floor((lastDash + 1.0 / DashRate - clock.Elapsed.TotalSeconds) * 1000) - 1 : 15;
                    wake.WaitOne(Math.Max(1, Math.Min(15, untilNext))); // a settings change wakes it early, so the wheel shows it at once
                }
                catch (Exception ex)
                {
                    SimHub.Logging.Current.Warn("[FXProRpmSync] USB mode: " + ex.Message);
                    if (powerToken != 0) powerSawGone = true; // the wheel dropped off while a session was open (a power cycle shows up here)
                    State = "Error";
                    Detail = ex.Message;
                    Deactivate(quiet: true);
                    path = null; status = null; nextProbe = DateTime.UtcNow.AddSeconds(2);
                    wake.WaitOne(2000);
                }
            }
            if (fastClock) { fastClock = false; try { timeEndPeriod(1); } catch { } }
            Deactivate();
        }

        /// <summary>USB mode may take the wheel: FX Pro with the patched app (confirmed or reported); GT Neo when it's on USB
        /// and the plugin drives its lights (with "SimHub device" as the source, SimHub's own GT Neo device does).</summary>
        private bool Allowed(UsbSettings s, bool testing)
        {
            if (path == null) return false;
            if (model == WheelModel.GtNeo) return testing || s.LightsFrom != LightsSource.SimHubDevice;
            if (model == WheelModel.Fx) return status?.IsFxApp == true; // stock 1.3.5 takes its lights over USB as it is
            return status?.IsSupportedApp == true && (Patched(s) || testing);
        }

        /// <summary>The active wheel changed (the settings page's switch, or detection): let go of the old one and start
        /// over with the new one.</summary>
        private void SwitchModel(WheelModel to)
        {
            Deactivate();
            model = to;
            engine = new LightEngine(to);
            path = null; status = null; neoSerial = null; build = -1; expanderIntact = null;
            nextProbe = DateTime.MinValue;
            Setup.Reset();
            appliedVersion = -1;
            SimHub.Logging.Current.Info("[FXProRpmSync] USB mode: now for the " + to.Name);
        }

        private void SetIdleState(UsbSettings s, bool allowed)
        {
            if (path == null)
            {
                var (state, detail) = Setup.Describe(model);
                State = state; Detail = detail;
            }
            else if (model == WheelModel.GtNeo)
            {
                if (!allowed) { State = "SimHub drives the lights"; Detail = "Lights come from SimHub's own GT Neo device (Lights tab)."; }
                else { State = "Ready"; Detail = "Takes over the lights when a game runs."; }
            }
            else if (model == WheelModel.Fx)
            {
                if (status == null) { State = "Wheel found"; Detail = "Couldn't read its status."; }
                else if (!status.IsFxApp) { State = "Unsupported wheel firmware"; Detail = $"The FX runs app {status.VersionText}{(status.IsBootloader || status.RunMode != 0 ? " (in update mode: install 1.3.5 in SimPro)" : "")}; USB mode needs its app 1.3.5 (install it in SimPro)."; }
                else { State = "Ready"; Detail = "Takes over the lights when a game runs" + (build > 0 ? " (full colour: FX Unleashed patch)." : " (its 8 colours: stock firmware)."); }
            }
            else if (status == null && (DateTime.UtcNow - appearedAt < BootGrace || buildTries > 0)) { State = "Wheel found"; Detail = "Letting it finish starting up."; }
            else if (status == null) { State = "Wheel found"; Detail = "Couldn't read its status."; }
            else if (!status.IsSupportedApp) { State = "Unsupported wheel firmware"; Detail = $"The wheel runs app {status.VersionText}{(status.IsBootloader ? " (in update mode: reinstall it in SimPro, see Recovery below)" : "")}; USB mode needs the patched 1.3.11 app."; }
            else if (!allowed) { State = "Firmware not confirmed"; Detail = build == 0 ? "The wheel doesn't report a custom firmware build (stock, or builds 4-6). Confirm that it runs the custom firmware below." : "Confirm that the wheel runs the custom firmware below."; }
            else { State = "Ready"; Detail = "Takes over the dash and lights when a game runs."; }
        }

        private void Probe(bool force)
        {
            if (!force && DateTime.UtcNow < nextProbe && (conn != null || path != null)) return;
            if (conn != null || neo != null || fx != null) return; // an open session finds out by failing writes
            nextProbe = DateTime.UtcNow.AddSeconds(2);
            var p = plugin.Detector?.PathOf(model) ?? model.FindUsb();
            if (model == WheelModel.GtNeo)
            {
                // stock firmware: nothing to check but that it's there
                if (p == null) { path = null; neoSerial = null; Setup.Poll(); return; }
                Setup.Reset();
                if (p != path) { path = p; neoSerial = NeoUsb.Serial(p); SimHub.Logging.Current.Info("[FXProRpmSync] USB mode: GT Neo found (" + (neoSerial ?? "no serial") + ")"); }
                return;
            }
            if (model == WheelModel.Fx)
            {
                // read-only first: the status says which wheel and app; only an FX in app 1.3.5 is ever written to
                if (p == null) { path = null; status = null; Setup.Poll(); return; }
                Setup.Reset();
                if (p != path) { path = p; status = null; build = -1; expanderIntact = null; }
                if (status != null) return;
                status = FxUsb.ReadStatus(p);
                if (status?.IsFxApp != true) { build = -1; return; }
                build = FxWheel.QueryBuild(p) ?? 0;
                SimHub.Logging.Current.Info("[FXProRpmSync] USB mode: FX found, app 1.3.5, " + (build > 0 ? "FX Unleashed patch build " + build : "stock firmware"));
                return;
            }
            if (p == null) { path = null; status = null; if (powerToken != 0) powerSawGone = true; Setup.Poll(); return; }
            Setup.Reset();
            // A wheel that just appeared may still be booting: talking to it then (even reading its status) can
            // freeze its screen, so leave it alone for BootGrace first.
            if (p != path) { path = p; status = null; buildTries = 0; appearedAt = DateTime.UtcNow; nextProbe = appearedAt + BootGrace; return; }
            if (DateTime.UtcNow - appearedAt < BootGrace) return;
            if (status == null)
            {
                status = FxUsb.ReadStatus(p);
                // power-cycle check: the token gone = the wheel lost power (any status read: a re-probe reads the marker before
                // the build query clears it, and the token is put back after every query). The token still there only counts
                // as "kept power" once the wheel really left (USB unplugged with the base on); else keep waiting.
                if (powerToken != 0 && status != null && (status.Marker != powerToken || powerSawGone))
                {
                    powerResult = status.Marker == powerToken ? 2 : 1;
                    SimHub.Logging.Current.Info("[FXProRpmSync] USB mode: the wheel is back " + (powerResult == 1 ? "after a power cycle" : "but kept power (the base still powered it)"));
                    powerToken = 0; powerSawGone = false;
                }
                // the screen's RAM files are only still there if the wheel kept power: our token in the marker word says
                // so (read before the build query, which clears that word)
                bool kept = status?.IsSupportedApp == true && ram.TokenMatches(status.Marker);
                if (ram.Count > 0 && !kept && status?.IsSupportedApp == true)
                    // (build 11: a session that ended without handing back left the screen's answer count in the status
                    // word; the token's second copy says whether the wheel kept power. Older builds don't answer: null)
                    try { using (var c = new FxConnection(p)) kept = ram.TokenWordMatches(FxLink.Peek32(c, p, FxLink.TokenAt)); } catch { }
                if (ram.Count > 0 && !kept)
                {
                    ram.Forget();
                    SimHub.Logging.Current.Info("[FXProRpmSync] USB mode: the wheel lost power, the screen's RAM files are gone");
                }
                build = (status?.IsSupportedApp == true ? FxUsb.QueryBuild(p) : null) ?? -1;
                // (testing: the wheel treated as an older patch build, to try what users of that build get)
                if (build > MaxBuild) build = MaxBuild;
                // a power-cycle check is still waiting (ExpectPowerCycle; e.g. this was a re-probe after a lend, or a retry):
                // the build query just cleared the marker word, so put the token back before anything reads it again
                if (powerToken != 0 && status?.IsSupportedApp == true)
                    try { using (var c = new FxConnection(p)) c.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes((uint)powerToken)); } catch { }
                // Just after a power cycle the wheel app doesn't answer the build query yet (seen 3 times 2026-09-30/10-01:
                // no build, so the dash button stayed in its old slot and did nothing): ask again for a few seconds before
                // taking it for a build that doesn't answer (stock, 4-6). The session opens once the answer is in.
                if (build <= 0 && status?.IsSupportedApp == true && buildTries < 6)
                {
                    buildTries++;
                    status = null;
                    nextProbe = DateTime.UtcNow.AddSeconds(1);
                    return;
                }
                if (build > 0 && buildTries > 0) SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: the wheel answered the build query after {buildTries} retries");
                buildTries = 0;
                if (build > 0) SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: the wheel runs patch build {build}");
                if (status?.IsSupportedApp == true) FxUsb.ReleaseInputReports(p);
            }
        }

        private volatile int build = -1; // -1 = unknown (read by the UI thread)

        /// <summary>The RAM drive's power token where a later connect looks for it: the status word, and (build 11, where
        /// the status word shows the screen's answer count while a session runs) a word of the control block.</summary>
        private void WriteToken()
        {
            var c = conn;
            if (c == null) return;
            try
            {
                int token = ram.Token();
                if (screen?.Mirror != true) c.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes((uint)token));
                if (build >= FxLink.ServiceBuild) c.WriteRam(FxLink.TokenAt, BitConverter.GetBytes(FxLink.TokenWord(token)));
            }
            catch { }
        }

        // ---------- build 10: compact screen commands, the wheel read back (FxLink) ----------

        /// <summary>The wheel's expander read back as built (null: not asked yet on this connection).</summary>
        private bool? expanderIntact;
        // (when the screen first wasn't done with the last update, for the gate's own timeout)
        private double gateSince, gateRetryAt;
        /// <summary>The screen-answer gate on or off for this run whatever the setting says (`/api/wheel/link?gate=`).</summary>
        public static bool? GateOverride;
        private int gateTimeouts; private long gateMarkers; private bool screenStuckLogged;
        private long dashUpdates;
        /// <summary>Dash updates drawn since the plugin started, and the rate of the dash showing (diagnostics; read without asking the wheel anything).</summary>
        public static long DashUpdatesTotal; public static int DashRateNow;
        public static bool GateProbe;
        /// <summary>Testing (`/api/wheel/link?as=9`): the wheel's patch build is taken to be at most this.</summary>
        public static int MaxBuild = int.MaxValue;
        public void Reprobe() { reprobe = true; wake.Set(); }
        public static long ProbeUpdates, ProbeCommands, ProbeSlow;
        public static double ProbeRealMs, ProbeModelMs, ProbeSlowRealMs, ProbeSlowModelMs;
        /// <summary>For the settings page and the API: "compact" / why not.</summary>
        public string FastLinkState { get; private set; } = "off";

        /// <summary>After taking the screen: compact mode, when the wheel runs build 10+, the setting allows it and the
        /// expander's flash page reads back exactly as built.</summary>
        private void StartFastLink()
        {
            try
            {
                DashRenderer.FrameBudgetBytes = DashRenderer.PlainFrameBudgetBytes; FrameHold.SetRate(25000);
                if (model != WheelModel.FxPro || screen == null || conn == null) { FastLinkState = "off"; return; }
                if (build < FxLink.Build) { FastLinkState = "off (needs wheel patch build 10)"; return; }
                if (!S.FastLink) { FastLinkState = "off (switched off)"; return; }
                FxLink.StatusWord = () => S.ScreenRamDrive ? (uint)ram.Token() : 0u;
                if (expanderIntact == null)
                {
                    var page = FxLink.Page(build);
                    var sum = page.Length > 0 ? FxLink.Sum(conn, path, FxLink.ExpandAt, page.Length) : null;
                    expanderIntact = page.Length > 0 && sum == page.Sum;
                    SimHub.Logging.Current.Info(expanderIntact == true
                        ? "[FXProRpmSync] USB mode: the wheel's compact-command code reads back intact: compact screen commands on"
                        : page.Length == 0 ? $"[FXProRpmSync] USB mode: wheel patch build {build} is newer than this plugin knows: plain screen commands (as build 9)"
                        : $"[FXProRpmSync] USB mode: the wheel's compact-command code reads back as {(sum.HasValue ? sum.Value.ToString("X8") : "nothing")}, not {page.Sum:X8}: plain screen commands (as build 9)");
                }
                // Which speed the screen is on: its own 512000, or 921600 when a session that used it ended without
                // handing back (the wheel's UART and the screen keep their speeds until the wheel is powered off).
                int at = 0;
                foreach (int speed in new[] { 512000, 921600 })
                {
                    screen.AssumeLinkSpeed(speed);
                    if (ScreenAnswers()) { at = speed; break; }
                }
                // (once more after a moment: right after SimHub starts the screen can still be busy with what the session
                // before left it, and a session that takes that for "no answer" runs on the slow link until SimHub restarts)
                if (at == 0)
                {
                    Thread.Sleep(700);
                    foreach (int speed in new[] { 512000, 921600 })
                    {
                        screen.AssumeLinkSpeed(speed);
                        if (ScreenAnswers()) { at = speed; break; }
                    }
                }
                if (at == 0)
                {
                    screen.AssumeLinkSpeed(512000);
                    FastLinkState = "off (the screen doesn't answer)";
                    SimHub.Logging.Current.Warn("[FXProRpmSync] USB mode: the screen answers at neither 512000 nor 921600: plain screen commands at 512000");
                    return;
                }
                if (at != 512000) SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: the screen was left at {at}");
                if (expanderIntact != true) { if (at != 512000) screen.SetLinkSpeed(512000); FastLinkState = "off (the wheel's code for it didn't read back right)"; return; }
                screen.EnableCompact();
                FastLinkState = "compact";
                FxHostScreen.CompactRate = FxHostScreen.CompactRate512;
                if (S.FastLinkSpeed != 921600 && at == 921600) screen.SetLinkSpeed(512000);
                if (S.FastLinkSpeed == 921600)
                {
                    // the faster wire, kept only if the screen answers on it
                    screen.SetLinkSpeed(921600);
                    if (ScreenAnswers())
                    {
                        FxHostScreen.CompactRate = FxHostScreen.CompactRate921;
                        FastLinkState = "compact, 921600";
                    }
                    else
                    {
                        screen.AssumeLinkSpeed(512000);   // the screen didn't follow: the wheel back to its speed
                        SimHub.Logging.Current.Warn("[FXProRpmSync] USB mode: the screen didn't answer at 921600: staying at 512000" + (ScreenAnswers() ? "" : " (no answer there either)"));
                    }
                }
                // the bytes of value changes an update may send grow with the link (1500 at plain text's 25 KB/s)
                DashRenderer.FrameBudgetBytes = (int)(DashRenderer.PlainFrameBudgetBytes * FxHostScreen.CompactRate / 25000); FrameHold.SetRate(FxHostScreen.CompactRate);
                // build 11: the wheel shows what the screen has answered, so an update waits for the one before to be done
                // and small ones that draw over themselves go as atoms (FxHostScreen.Mirror, FrameHold.Atoms)
                FxLink.AfterQuery = null; FxLink.BeforeQuery = null;
                if (build >= FxLink.ServiceBuild && (GateOverride ?? S.ScreenGate))
                {
                    screen.EnableMirror();
                    var sc = screen;
                    FxLink.BeforeQuery = () => { if (screen == sc) sc.SuspendMirror(); };
                    FxLink.AfterQuery = _ => { if (screen == sc) sc.RearmMirror(); };
                    WriteToken();
                    if (screen.Mirror) FastLinkState += ", screen gate";
                }
                gateSince = 0;
                SimHub.Logging.Current.Info("[FXProRpmSync] USB mode: screen link " + FastLinkState + $", paced at {FxHostScreen.CompactRate / 1000:0} KB/s of screen text");
            }
            catch (Exception ex)
            {
                FastLinkState = "off (" + ex.Message + ")";
                SimHub.Logging.Current.Warn("[FXProRpmSync] USB mode: compact screen commands not started: " + ex.Message);
            }
        }

        /// <summary>The screen answers a command that asks it to (the link works at its current speed).</summary>
        private bool ScreenAnswers()
        {
            var c = conn; var sc = screen; var p = path;
            // (the wheel's ring of replies takes no more once it's full, and nothing but us empties it)
            var full = FxLink.Peek16(c, p, FxLink.RxHead);
            if (full.HasValue) c.WriteRam(FxLink.RxTail, BitConverter.GetBytes((uint)full.Value));
            var h0 = FxLink.Peek(c, p, FxLink.RxHead);
            if (h0 == null) return false;
            sc.Cmd("printh 5A"); sc.Flush();
            var t = System.Diagnostics.Stopwatch.StartNew();
            while (t.ElapsedMilliseconds < 400)
            {
                var h = FxLink.Peek(c, p, FxLink.RxHead);
                if (h.HasValue && h.Value != h0.Value) return true;
            }
            return false;
        }

        // ---- a measured burst of drawing (the designer API's /api/wheel/stress), run on the USB thread
        private sealed class StressRun { public double Seconds; public string Kind; public object Result; public readonly ManualResetEventSlim Done = new ManualResetEventSlim(); }
        private volatile StressRun stress;

        /// <summary>Draws flat out for `seconds` (kind "fills": a grid of small rectangles; "text": numbers) and reports what
        /// went out, what the wheel skipped, what the screen complained about, and how long the screen took to catch up.</summary>
        public object Stress(double seconds, string kind)
        {
            if (screen == null || conn == null) return new { error = "the plugin isn't holding the screen" };
            var run = new StressRun { Seconds = Math.Max(1, Math.Min(30, seconds)), Kind = kind == "text" || kind == "picture" || kind == "present" || kind == "bigfill" || kind == "spaced" || kind == "queued" || kind == "atom" || kind == "texttime" || kind == "exec" ? kind : "fills" };
            stress = run; Wake();
            return run.Done.Wait(TimeSpan.FromSeconds(run.Seconds + (kind == "texttime" || kind == "queued" || kind == "exec" ? 240 : 30))) ? run.Result : new { error = "timed out" };
        }

        /// <summary>
        /// What the screen itself takes for one thing, measured: a short burst of the same command (small enough for the
        /// screen's 4 KB queue), then a command it answers; the time until the answer, less the same with nothing before
        /// it, over the count. "picture": the biggest picture of the dash showing, from the RAM drive. "present": a held
        /// frame (ref_stop, a small fill, ref_star). "bigfill": a 400 x 240 rectangle.
        /// </summary>
        /// <summary>Test: the raw pictures the "queued" measurement puts on the RAM drive stay there, drawn over their tiles (to look at).</summary>
        internal static bool keepRaw;

        private object TimeScreen(string kind)
        {
            // (the measurements pile commands up at the screen on purpose)
            bool pace = FxHostScreen.PacePictures, gate = screen?.Mirror == true && kind != "exec";
            FxHostScreen.PacePictures = false;
            if (gate) screen.DisableMirror();
            try { return TimeScreenCore(kind); }
            finally { FxHostScreen.PacePictures = pace; if (gate) try { screen?.EnableMirror(); } catch { } }
        }

        private object TimeScreenCore(string kind)
        {
            var sc = screen; var c = conn; var p = path;
            if (build < FxLink.Build) return new { error = "needs wheel patch build 10" };
            double Answer()
            {
                var full = FxLink.Peek16(c, p, FxLink.RxHead);
                if (full.HasValue) c.WriteRam(FxLink.RxTail, BitConverter.GetBytes((uint)full.Value));
                var h0 = FxLink.Peek(c, p, FxLink.RxHead);
                var t = System.Diagnostics.Stopwatch.StartNew();
                sc.Cmd("printh 5A"); sc.Flush();
                while (t.ElapsedMilliseconds < 6000)
                {
                    var h = FxLink.Peek(c, p, FxLink.RxHead);
                    if (h.HasValue && h0.HasValue && h.Value != h0.Value) return t.Elapsed.TotalMilliseconds;
                }
                return -1;
            }
            Thread.Sleep(300);
            if (kind == "spaced")
            {
                // One held frame at a time with a pause before each (as a dash sends them), against the same without the
                // hold: what showing a frame costs when it isn't back to back with the last one. Many trials: the answer's
                // own timing is coarse, the average isn't.
                double With(bool held, int pauseMs)
                {
                    double sum = 0; int n = 0;
                    for (int k = 0; k < 30; k++)
                    {
                        Thread.Sleep(pauseMs);
                        if (held) sc.Cmd("ref_stop");
                        sc.Cmd("fill 0,0,8,8," + (k % 2 == 0 ? 31 : 63488));
                        if (held) sc.Cmd("ref_star");
                        double a = Answer();
                        if (a >= 0) { sum += a; n++; }
                    }
                    return n == 0 ? -1 : sum / n;
                }
                double bare40 = With(false, 40), held40 = With(true, 40), bare17 = With(false, 5), held17 = With(true, 5);
                return new { kind, note = "ms from sending to the screen's answer, averaged over 30; held minus bare = what a held frame costs",
                             bareAfter40ms = Math.Round(bare40, 1), heldAfter40ms = Math.Round(held40, 1), costAfter40ms = Math.Round(held40 - bare40, 1),
                             bareAfter5ms = Math.Round(bare17, 1), heldAfter5ms = Math.Round(held17, 1), costAfter5ms = Math.Round(held17 - bare17, 1), linkSpeed = sc.LinkSpeed };
            }
            if (kind == "atom")
            {
                // `com_stop` / `com_star` (screen firmware FUN_000076AC, the hook that sees each command as it arrives):
                // after com_stop the screen keeps what comes in its buffer without carrying it out, com_star lets it go
                // on. Shown here: a command sent after com_stop isn't answered until com_star is.
                double before = Answer();
                if (before < 0) return new { error = "the screen doesn't answer" };
                var full = FxLink.Peek16(c, p, FxLink.RxHead);
                if (full.HasValue) c.WriteRam(FxLink.RxTail, BitConverter.GetBytes((uint)full.Value));
                var h0 = FxLink.Peek(c, p, FxLink.RxHead);
                sc.Cmd("com_stop"); sc.Cmd("printh 5A"); sc.Flush();
                Thread.Sleep(500);
                var h1 = FxLink.Peek(c, p, FxLink.RxHead);
                bool paused = h0.HasValue && h1.HasValue && h0.Value == h1.Value;
                var t = System.Diagnostics.Stopwatch.StartNew();
                sc.Cmd("com_star"); sc.Flush();
                double resumed = -1;
                while (t.ElapsedMilliseconds < 3000)
                {
                    var h = FxLink.Peek(c, p, FxLink.RxHead);
                    if (h.HasValue && h1.HasValue && h.Value != h1.Value) { resumed = t.Elapsed.TotalMilliseconds; break; }
                }
                int again = 0;
                double after = -1;
                for (; again < 4 && (after = Answer()) < 0; again++) { sc.Cmd("com_star"); sc.Flush(); Thread.Sleep(200); }
                return new { kind, answersBeforeMs = Math.Round(before, 1), heldBackWhileStopped = paused, answeredAfterResumeMs = Math.Round(resumed, 1),
                             answersAfterMs = Math.Round(after, 1), extraResumesSent = again, ok = paused && resumed >= 0 && after >= 0 };
            }
            if (kind == "exec")
            {
                // What the screen takes for a command, to a fraction of a ms (build 11): a batch is sent after `com_stop`,
                // so all of it waits in the screen's buffer; `com_star` lets it go and `printh` behind it is answered when
                // the batch is done. The wheel's count of answers is read every ~0.3 ms. Two batch sizes: the slope is one
                // command, whatever letting go and answering cost by themselves.
                if (!sc.Mirror) return new { error = "needs wheel patch build 11 with the screen gate on" };
                bool Wait(int from, int ms)
                {
                    var t = System.Diagnostics.Stopwatch.StartNew();
                    while (t.ElapsedMilliseconds < ms) if (((sc.AnswerCount() - from) & 0xFF) == 1) return true;
                    return false;
                }
                double Batch(Func<int, string> cmd, int n)
                {
                    var times = new List<double>();
                    for (int rep = 0; rep < 5; rep++)
                    {
                        // the screen idle and answering first
                        int c0 = sc.AnswerCount();
                        sc.Cmd("printh 5A"); sc.Flush();
                        if (!Wait(c0, 1500)) return -1;
                        Thread.Sleep(40);
                        c0 = sc.AnswerCount();
                        sc.Cmd("com_stop");
                        for (int k = 0; k < n; k++) sc.Cmd(cmd(k));
                        sc.Flush();
                        Thread.Sleep(30);                               // (all of it at the screen)
                        sc.Cmd("com_star"); sc.Cmd("printh 5A"); sc.Flush();
                        var t = System.Diagnostics.Stopwatch.StartNew();
                        bool ok = Wait(c0, 2500);
                        double ms = t.Elapsed.TotalMilliseconds;
                        if (!ok) { sc.Cmd("com_star"); sc.Flush(); Thread.Sleep(300); return -1; }
                        times.Add(ms);
                    }
                    times.Sort();
                    return times[times.Count / 2];
                }
                var files = ShownTiles?.Files.Where(f => ram.Has(f.Name)).OrderBy(f => f.R.Width * f.R.Height).ToList() ?? new List<ScreenTile>();
                var samples = new List<(string Name, Func<int, string> Cmd, int Bytes)>
                {
                    ("fill 8x8", k => "fill 300,200,8,8," + (k % 2 == 0 ? "0" : "31"), 20),
                    ("fill 2x85 (a bar's step)", k => "fill 300,200,2,85," + (k % 2 == 0 ? "0" : "31"), 21),
                    ("fill 229x58", k => "fill 300,200,229,58," + (k % 2 == 0 ? "0" : "31"), 23),
                    ("fill 400x240", k => "fill 200,120,400,240," + (k % 2 == 0 ? "0" : "31"), 25),
                    ("text font 10 (16 px) 5 letters, 85x16 solid", k => "xstr 300,200,85,16,10,65535,0,0,1,1,\"" + (k % 2 == 0 ? "0.5%F" : "1.5%R") + "\"", 47),
                    ("text font 60 (24 px) 8 letters, 120x24 solid", k => "xstr 300,200,120,24,60,65535,0,1,1,1,\"" + (k % 2 == 0 ? "LAST LAP" : "BEST LAP") + "\"", 50),
                    ("text font 101 (32 px) 5 letters, 107x32 solid", k => "xstr 300,200,107,32,101,65535,0,0,1,1,\"" + (k % 2 == 0 ? "0.5%F" : "1.5%R") + "\"", 48),
                    ("text font 101 (32 px) 5 letters, 107x32 no background", k => "xstr 300,200,107,32,101,65535,0,0,1,3,\"" + (k % 2 == 0 ? "0.5%F" : "1.5%R") + "\"", 48),
                    ("text font 101 (32 px) 1 letter, 107x32 solid", k => "xstr 300,200,107,32,101,65535,0,0,1,1,\"" + (k % 2 == 0 ? "0" : "1") + "\"", 44),
                    ("text font 63 (56 px) 3 letters, 126x56 solid", k => "xstr 300,200,126,56,63,65535,4365,0,1,1,\"" + (k % 2 == 0 ? "152" : "208") + "\"", 49),
                    ("text font 73 (58 px) 8 letters, 229x58 solid", k => "xstr 300,200,229,58,73,65535,0,0,1,1,\"" + (k % 2 == 0 ? "0.23.950" : "1.48.117") + "\"", 53),
                    ("text font 73 (58 px) 8 letters, 229x58 no background", k => "xstr 300,200,229,58,73,65535,0,0,1,3,\"" + (k % 2 == 0 ? "0.23.950" : "1.48.117") + "\"", 53),
                    ("text font 102 (gear, 128 px) 1 letter, 130x130 solid", k => "xstr 300,200,130,130,102,65535,0,1,1,1,\"" + (k % 2 == 0 ? "4" : "5") + "\"", 46),
                };
                foreach (var tile in new[] { files.FirstOrDefault(), files.Count > 0 ? files[files.Count / 3] : null, files.Count > 0 ? files[files.Count * 2 / 3] : null, files.LastOrDefault() }.Where(f => f != null).Distinct())
                {
                    var tl = tile;
                    samples.Add(($"picture {tl.R.Width}x{tl.R.Height} {(ScreenTiles.IsRawName(tl.Name) ? "raw" : "JPEG")} ({tl.Jpeg.Length} B)", k => ScreenTiles.Ramv(tl, 0, 0), 42));
                }
                var rows = new List<object>();
                foreach (var sm in samples)
                {
                    // (at most ~2.2 KB waiting in the screen's 4 KB buffer)
                    int many = Math.Min(48, 2200 / sm.Bytes), few = many / 4;
                    double a = Batch(sm.Cmd, few), b = a < 0 ? -1 : Batch(sm.Cmd, many);
                    if (a < 0 || b < 0) { rows.Add(new { what = sm.Name, error = "no answer" }); break; }
                    rows.Add(new { what = sm.Name, few, many, msFew = Math.Round(a, 1), msMany = Math.Round(b, 1), msEach = Math.Round((b - a) / (many - few), 3) });
                }
                return new { kind, note = "ms each = (the big batch - the small one) / the difference in commands; medians of five", rows, linkSpeed = sc.LinkSpeed };
            }
            if (kind == "texttime")
            {
                // What the screen takes to draw a text, by font, box and background. In compact mode a text is a few bytes,
                // so a burst arrives far faster than the screen draws it and waits in its buffer: the time to the answer
                // of a command behind it is the drawing. Two burst sizes (the slope is one command's time), the median of
                // five each (the answer's own timing is ~15 ms coarse).
                double Burst(Func<int, string> cmd, int n)
                {
                    var times = new List<double>();
                    for (int rep = 0; rep < 5; rep++)
                    {
                        Thread.Sleep(120);
                        var t = System.Diagnostics.Stopwatch.StartNew();
                        for (int k = 0; k < n; k++) sc.Cmd(cmd(k));
                        sc.Flush();
                        double sent = t.Elapsed.TotalMilliseconds;
                        double a = Answer();
                        if (a >= 0) times.Add(sent + a);
                    }
                    times.Sort();
                    return times.Count == 0 ? -1 : times[times.Count / 2];
                }
                var samples = new (string Name, string Head, string[] Texts)[]
                {
                    ("fill 8x8", "fill 300,200,8,8,", new[] { "0", "31" }),
                    ("fill 229x58", "fill 300,200,229,58,", new[] { "0", "31" }),
                    ("font 10 (16 px) box 85x16 solid", "xstr 300,200,85,16,10,65535,0,0,1,1,", new[] { "0.5%F", "1.5%R" }),
                    ("font 101 (32 px) box 107x32 solid", "xstr 300,200,107,32,101,65535,0,0,1,1,", new[] { "0.5%F", "1.5%R" }),
                    ("font 101 (32 px) box 320x32 solid", "xstr 300,200,320,32,101,65535,0,0,1,1,", new[] { "0.5%F", "1.5%R" }),
                    ("font 101 (32 px) box 107x32 no background", "xstr 300,200,107,32,101,65535,0,0,1,3,", new[] { "0.5%F", "1.5%R" }),
                    ("font 63 (56 px) box 126x56 solid", "xstr 300,200,126,56,63,65535,4365,0,1,1,", new[] { "152", "208" }),
                    ("font 63 (56 px) box 126x56 no background", "xstr 300,200,126,56,63,65535,4365,0,1,3,", new[] { "152", "208" }),
                    ("font 73 (58 px) box 229x58 solid", "xstr 300,200,229,58,73,65535,0,0,1,1,", new[] { "0.23.950", "1.48.117" }),
                    ("font 73 (58 px) box 229x58 no background", "xstr 300,200,229,58,73,65535,0,0,1,3,", new[] { "0.23.950", "1.48.117" }),
                    ("font 73 (58 px) box 229x58 solid, 1 letter", "xstr 300,200,229,58,73,65535,0,0,1,1,", new[] { "0", "1" }),
                    ("font 102 (gear, 128 px) box 130x130 solid", "xstr 300,200,130,130,102,65535,0,1,1,1,", new[] { "4", "5" }),
                    ("font 102 (gear, 128 px) box 130x130 no background", "xstr 300,200,130,130,102,65535,0,1,1,3,", new[] { "4", "5" }),
                };
                var rows = new List<object>();
                foreach (var sm in samples)
                {
                    bool fill = sm.Head.StartsWith("fill");
                    string Make(int k) => sm.Head + (fill ? sm.Texts[k % 2] : "\"" + sm.Texts[k % 2] + "\"");
                    double few = Burst(Make, 10), many = Burst(Make, 50);
                    rows.Add(new { what = sm.Name, ms10 = Math.Round(few), ms50 = Math.Round(many), msEach = Math.Round((many - few) / 40, 2) });
                }
                return new { kind, note = "ms each = (burst of 50 - burst of 10) / 40, medians of five", rows, linkSpeed = sc.LinkSpeed };
            }
            if (kind == "queued")
            {
                // What the screen takes for a picture by itself, small ones too. Sent one after the other they come
                // slower than the screen draws them (one a USB report), so the time measured would be the sending. Here
                // the screen is kept busy first (held frames: 15 ms each), the pictures pile up in its command buffer
                // meanwhile, and it then draws them back to back: the time to its answer, less the same without
                // pictures, over the count.
                var files = ShownTiles?.Files.Where(f => ram.Has(f.Name)).OrderBy(f => f.R.Width * f.R.Height).ToList();
                if (files == null || files.Count == 0) return new { error = "the dash showing has no picture on the screen's RAM drive" };
                double Run(ScreenTile tile, int n, int blocks)
                {
                    double best = double.MaxValue;
                    for (int rep = 0; rep < 4; rep++)
                    {
                        Thread.Sleep(200);
                        var t = System.Diagnostics.Stopwatch.StartNew();
                        for (int k = 0; k < blocks; k++) { sc.Cmd("ref_stop"); sc.Cmd("fill 0,0,8,8," + (k % 2 == 0 ? 31 : 63488)); sc.Cmd("ref_star"); }
                        for (int k = 0; k < n; k++) sc.Cmd(ScreenTiles.Ramv(tile, 0, 0));
                        sc.Flush();
                        double sent = t.Elapsed.TotalMilliseconds;
                        double a = Answer();
                        if (a >= 0) best = Math.Min(best, sent + a);
                    }
                    return best;
                }
                var rows = new List<object>();
                foreach (var tile in new[] { files[0], files[files.Count / 4], files[files.Count / 2], files[files.Count - 1] }.Distinct())
                {
                    int px = tile.R.Width * tile.R.Height;
                    // (the screen's buffer is 4 KB: ~40 bytes a picture; a big picture takes long enough with few)
                    int n = px > 12000 ? 24 : 70, blocks = 14;
                    double with = Run(tile, n, blocks), without = Run(tile, 0, blocks);
                    rows.Add(new { picture = $"{tile.R.Width}x{tile.R.Height}", bytes = tile.Jpeg.Length, count = n, withMs = Math.Round(with), withoutMs = Math.Round(without),
                                   msEach = Math.Round((with - without) / n, 2), microsecondsPerPixel = Math.Round((with - without) / n * 1000 / px, 3) });
                }
                // the same pictures as raw pixels in the screen's own container (ScreenTiles.RawPicture): no JPEG to decode
                var keep = new HashSet<string>(ShownTiles.Files.Select(f => f.Name));
                var raws = new List<object>();
                foreach (var tile in new[] { files[0], files[files.Count / 4], files[files.Count / 2] }.Distinct().Where(f => f.R.Width * f.R.Height <= 20000))
                {
                    var raw = ScreenTiles.RawPicture(tile);
                    if (raw == null) continue;
                    bool ok = false;
                    Held(() => { ok = ram.Upload(sc, raw, keep, lastDash); ram.Unstick(sc, raw.Name); });
                    if (!ok) { raws.Add(new { picture = $"{tile.R.Width}x{tile.R.Height}", error = "no room on the RAM drive" }); continue; }
                    Thread.Sleep(300);
                    int px = tile.R.Width * tile.R.Height, n = 70, blocks = 14;
                    double with = Run(raw, n, blocks), without = Run(raw, 0, blocks);
                    raws.Add(new { picture = $"{tile.R.Width}x{tile.R.Height}", bytes = raw.Jpeg.Length, count = n, withMs = Math.Round(with), withoutMs = Math.Round(without),
                                   msEach = Math.Round((with - without) / n, 2), microsecondsPerPixel = Math.Round((with - without) / n * 1000 / px, 3) });
                    if (!keepRaw) Held(() => ram.Delete(sc, raw.Name));
                }
                return new { kind, note = "pictures queued behind held frames, drawn back to back", rows, raw = raws, linkSpeed = sc.LinkSpeed };
            }
            double idle = (Answer() + Answer() + Answer()) / 3;   // what asking costs by itself
            int count; int pixels = 0; string what; var cmds = new List<string>();
            if (kind == "picture")
            {
                var tile = ShownTiles?.Files.OrderByDescending(f => f.R.Width * f.R.Height).FirstOrDefault();
                if (tile == null || !ram.Has(tile.Name)) return new { error = "the dash showing has no picture on the screen's RAM drive" };
                count = 40; pixels = tile.R.Width * tile.R.Height; what = $"picture {tile.R.Width}x{tile.R.Height} ({tile.Jpeg.Length} B)";
                for (int k = 0; k < count; k++) cmds.Add(ScreenTiles.Ramv(tile, 0, 0));
            }
            else if (kind == "bigfill")
            {
                count = 60; pixels = 400 * 240; what = "fill 400x240";
                for (int k = 0; k < count; k++) cmds.Add("fill 200,120,400,240," + (k % 2 == 0 ? 31 : 63488));
            }
            else
            {
                count = 40; what = "held frame (ref_stop, fill 8x8, ref_star)";
                for (int k = 0; k < count; k++) { cmds.Add("ref_stop"); cmds.Add("fill 0,0,8,8," + (k % 2 == 0 ? 31 : 63488)); cmds.Add("ref_star"); }
            }
            var runs = new List<double>();
            for (int rep = 0; rep < 3; rep++)
            {
                var t = System.Diagnostics.Stopwatch.StartNew();
                foreach (var cmd in cmds) sc.Cmd(cmd);
                sc.Flush();
                double sentMs = t.Elapsed.TotalMilliseconds;
                double a = Answer();
                if (a < 0) return new { error = "the screen didn't answer after the burst", what };
                // from the burst's first byte to the answer, less what an answer takes with nothing before it
                runs.Add(sentMs + a - idle);
                Thread.Sleep(300);
            }
            double ms = runs.Min() / count;
            return new { kind, what, count, burstsMs = runs.Select(x => Math.Round(x)).ToArray(), idleAnswerMs = Math.Round(idle, 1), msEach = Math.Round(ms, 2),
                         microsecondsPerPixel = pixels > 0 ? (double?)Math.Round(ms * 1000 / pixels, 3) : null, linkSpeed = sc.LinkSpeed };
        }

        private void RunStress(StressRun run)
        {
            var sc = screen; var c = conn; var p = path;
            try
            {
                if ((pendingTiles?.Count ?? 0) > 0 || (backgroundTiles?.Count ?? 0) > 0) { run.Result = new { error = "pictures are going up to the screen" }; return; }
                bool readBack = build >= FxLink.Build;
                if (run.Kind == "picture" || run.Kind == "present" || run.Kind == "bigfill" || run.Kind == "spaced" || run.Kind == "queued" || run.Kind == "atom" || run.Kind == "texttime" || run.Kind == "exec") { run.Result = TimeScreen(run.Kind); lastDash = -1; screenKey = null; return; }
                uint skipped0 = readBack ? FxLink.Peek32(c, p, FxLink.DroppedAt) ?? 0 : 0;
                if (readBack) { var h = FxLink.Peek16(c, p, FxLink.RxHead); if (h.HasValue) c.WriteRam(FxLink.RxTail, BitConverter.GetBytes((uint)h.Value)); }
                long usb0 = sc.Bytes, text0 = sc.TextBytes; long cmds = 0;
                var t = System.Diagnostics.Stopwatch.StartNew();
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                int pass = 0;
                int[] colours = { 63488, 2016, 31, 65504, 63519, 2047, 65535 };
                while (t.Elapsed.TotalSeconds < run.Seconds)
                {
                    int colour = colours[pass % colours.Length];
                    if (run.Kind == "fills")
                        for (int y = 0; y < 10 && t.Elapsed.TotalSeconds < run.Seconds; y++)
                            for (int x = 0; x < 16; x++) { sc.Cmd(string.Format(ci, "fill {0},{1},48,44,{2}", x * 50, y * 48, colour)); cmds++; }
                    else
                        for (int y = 0; y < 8 && t.Elapsed.TotalSeconds < run.Seconds; y++)
                            for (int x = 0; x < 6; x++) { sc.Cmd(string.Format(ci, "xstr {0},{1},128,56,4,{2},0,1,1,1,\"{3}\"", x * 132, y * 58, colour, (pass * 37 + x * 7 + y) % 1000)); cmds++; }
                    pass++;
                }
                // the last pass whole, in white: what the screen must show when it lost nothing
                if (run.Kind == "fills") for (int y = 0; y < 10; y++) for (int x = 0; x < 16; x++) { sc.Cmd(string.Format(ci, "fill {0},{1},48,44,65535", x * 50, y * 48)); cmds++; }
                sc.Flush();
                double sent = t.Elapsed.TotalSeconds;
                long usb = sc.Bytes - usb0, text = sc.TextBytes - text0;
                // how far behind the screen is: a command it answers, sent last
                double? catchUpMs = null; string said = null; uint? skipped = null; int? waiting = null;
                if (readBack)
                {
                    int? tail = FxLink.Peek16(c, p, FxLink.TxTail), head = FxLink.Peek16(c, p, FxLink.TxHead);
                    if (tail.HasValue && head.HasValue) waiting = (head.Value + FxLink.TxSize - tail.Value) % FxLink.TxSize;
                    var h0 = FxLink.Peek(c, p, FxLink.RxHead);
                    var pt = System.Diagnostics.Stopwatch.StartNew();
                    sc.Cmd("printh 5A"); sc.Flush();
                    while (pt.ElapsedMilliseconds < 4000)
                    {
                        var h = FxLink.Peek(c, p, FxLink.RxHead);
                        if (h.HasValue && h0.HasValue && h.Value != h0.Value) { catchUpMs = Math.Round(pt.Elapsed.TotalMilliseconds); break; }
                    }
                    Thread.Sleep(100);
                    int? rxHead = FxLink.Peek16(c, p, FxLink.RxHead), rxTail = FxLink.Peek16(c, p, FxLink.RxTail);
                    if (rxHead.HasValue && rxTail.HasValue)
                    {
                        int n = (rxHead.Value + 512 - rxTail.Value) % 512;
                        var bytes = new List<string>();
                        for (int k = Math.Max(0, n - 16); k < n; k++) { var b = FxLink.Peek(c, p, FxLink.RxRing + (uint)((rxTail.Value + k) % 512)); bytes.Add(b.HasValue ? b.Value.ToString("X2") : "??"); }
                        said = n + " bytes: " + string.Join(" ", bytes);
                        c.WriteRam(FxLink.RxTail, BitConverter.GetBytes((uint)rxHead.Value));
                    }
                    skipped = (FxLink.Peek32(c, p, FxLink.DroppedAt) ?? skipped0) - skipped0;
                }
                run.Result = new
                {
                    kind = run.Kind, compact = sc.Compact, linkSpeed = sc.LinkSpeed, compactRate = FxHostScreen.CompactRate, seconds = Math.Round(sent, 2), commands = cmds,
                    commandsPerSecond = Math.Round(cmds / sent), textBytesPerSecond = Math.Round(text / sent), usbBytesPerSecond = Math.Round(usb / sent),
                    wheelSkipped = skipped, wheelQueueAtEnd = waiting, screenCatchUpMs = catchUpMs, screenSaid = said,
                };
                // the dash back as it was
                lastDash = -1; screenKey = null;
            }
            catch (Exception ex) { run.Result = new { error = ex.Message }; }
            finally { run.Done.Set(); }
        }

        /// <summary>
        /// The link to the screen, for the designer API: the wheel's counters and what the screen answered. `compact`:
        /// switch compact mode (true only works when the expander read back intact). `probe`: sends a command the screen
        /// answers with one byte and times the answer (how far the screen is behind what was sent).
        /// </summary>
        /// <summary>
        /// What the screen says it is (`connect`), or null when it can't be asked: the wheel needs patch build 10 or later
        /// and an open session (USB mode showing a dash or the screensaver), with no pictures going up.
        /// </summary>
        public ScreenIdentity AskScreenIdentity()
        {
            var c = conn; var sc = screen; var p = path;
            if (c == null || sc == null || p == null || build < FxLink.Build) return null;
            if ((pendingTiles?.Count ?? 0) > 0 || (backgroundTiles?.Count ?? 0) > 0) return null;
            try
            {
                using (FxLink.Batch(c))
                for (int attempt = 0; attempt < 2; attempt++)
                {
                    uint? from = FxLink.Peek32(c, p, FxLink.RxHead);
                    if (!from.HasValue || from.Value >= 512) return null;
                    sc.Cmd("connect"); sc.Flush();
                    Thread.Sleep(300);
                    uint to = FxLink.Peek32(c, p, FxLink.RxHead) ?? from.Value;
                    var text = new System.Text.StringBuilder();
                    for (uint k = from.Value; k != to && text.Length < 200; k = (k + 1) % 512)
                    {
                        var b = FxLink.Peek(c, p, FxLink.RxRing + k);
                        if (b.HasValue && b.Value >= 32 && b.Value < 127) text.Append((char)b.Value);
                    }
                    var id = ScreenIdentity.Parse(text.ToString());
                    if (id != null) return id;
                }
            }
            catch { }
            return null;
        }

        public object LinkInfo(bool? compact = null, bool probe = false, bool identify = false, int? speed = null)
        {
            var c = conn; var sc = screen; var p = path;
            if (c == null || p == null) return new { error = "the wheel isn't open (USB mode must be showing something)" };
            if (build < FxLink.Build) return new { build = (int)build, fastLink = FastLinkState, note = "read-back and compact commands need wheel patch build 10" };
            if (compact == false && sc != null) { sc.DisableCompact(); FastLinkState = "off (switched off for now)"; }
            if (compact == true && sc != null && expanderIntact == true) { sc.EnableCompact(); FastLinkState = "compact"; }
            if (speed.HasValue && sc != null) sc.SetLinkSpeed(speed.Value);
            double? probeMs = null;
            // (a command sent while a picture is going up would land in the middle of its file)
            if ((probe || identify) && ((pendingTiles?.Count ?? 0) > 0 || (backgroundTiles?.Count ?? 0) > 0))
                return new { build = (int)build, fastLink = FastLinkState, note = "pictures are going up to the screen: ask again when they're done" };
            using (FxLink.Batch(c)) return LinkInfoCore(c, sc, p, probe, identify);
        }

        private object LinkInfoCore(FxConnection c, FxHostScreen sc, string p, bool probe, bool identify)
        {
            double? probeMs = null;
            uint? head0 = FxLink.Peek32(c, p, FxLink.RxHead);
            if (probe && sc != null && head0.HasValue)
            {
                var t = System.Diagnostics.Stopwatch.StartNew();
                sc.Cmd("printh 5A"); sc.Flush();
                while (t.ElapsedMilliseconds < 1500)
                {
                    var h = FxLink.Peek(c, p, FxLink.RxHead);
                    if (h.HasValue && h.Value != (byte)head0.Value) { probeMs = t.Elapsed.TotalMilliseconds; break; }
                }
            }
            // `identify`: the screen says what it is. TJC screens answer `connect` with "comok <touch>,<address>,<model>,
            // <firmware version>,<MCU code>,<serial>,<flash size>": the model and firmware a screen image must match.
            string identity = null;
            ScreenIdentity asked = identify ? AskScreenIdentity() : null;
            if (false)
            {
                uint from = FxLink.Peek32(c, p, FxLink.RxHead) ?? head0.Value;
                sc.Cmd("connect"); sc.Flush();
                Thread.Sleep(250);
                uint to = FxLink.Peek32(c, p, FxLink.RxHead) ?? from;
                var text = new System.Text.StringBuilder();
                for (uint k = from; k != to && text.Length < 160; k = (k + 1) % 512)
                {
                    var b = FxLink.Peek(c, p, FxLink.RxRing + k);
                    if (b.HasValue && b.Value >= 32 && b.Value < 127) text.Append((char)b.Value);
                }
                identity = text.Length > 0 ? text.ToString() : "(no answer)";
            }
            uint? head = FxLink.Peek32(c, p, FxLink.RxHead), tail = FxLink.Peek32(c, p, FxLink.RxTail);
            // (the tail first: both move while they're read, and this way the figure errs on the high side)
            int? txTail = FxLink.Peek16(c, p, FxLink.TxTail), txHead = FxLink.Peek16(c, p, FxLink.TxHead);
            // what the screen said since last time (at most the last 24 bytes), then the ring emptied: the stock app never
            // reads it, and a full ring takes no more
            var said = new List<string>(); int saidBytes = 0;
            if (head.HasValue && tail.HasValue && head.Value < 512 && tail.Value < 512)
            {
                int n = (int)((head.Value + 512 - tail.Value) % 512); saidBytes = n;
                for (int k = Math.Max(0, n - 24); k < n; k++)
                {
                    var b = FxLink.Peek(c, p, FxLink.RxRing + (uint)((tail.Value + k) % 512));
                    said.Add(b.HasValue ? b.Value.ToString("X2") : "??");
                }
                if (n > 0) c.WriteRam(FxLink.RxTail, BitConverter.GetBytes(head.Value));
                // (build 11's service keeps the ring empty: the last bytes behind its head, as they still stand there)
                if (n == 0 && sc?.Mirror == true)
                    for (int k = 32; k >= 1; k--)
                    {
                        var b = FxLink.Peek(c, p, FxLink.RxRing + (uint)((head.Value + 512 - k) % 512));
                        said.Add(b.HasValue ? b.Value.ToString("X2") : "??");
                    }
            }
            return new
            {
                build = (int)build, fastLink = FastLinkState, expanderIntact,
                compactRate = FxHostScreen.CompactRate, linkSpeed = sc?.LinkSpeed,
                commandsExpanded = FxLink.Peek32(c, p, FxLink.ExpandedAt), commandsSkipped = FxLink.Peek32(c, p, FxLink.DroppedAt),
                uartWaiting = txHead.HasValue && txTail.HasValue ? (int?)((txHead.Value + FxLink.TxSize - txTail.Value) % FxLink.TxSize) : null,
                screenSaid = string.Join(" ", said), screenSaidBytes = saidBytes, probeMs, screenIdentity = identity,
                screen = asked?.ToString(),
                headerWouldBeRefused = asked == null ? null : ScreenImage.ForWheelApp(WheelVersion).FirstOrDefault()?.Mismatch(asked),
                usbBytes = sc?.Bytes, textBytes = sc?.TextBytes,
                screenGate = sc?.Mirror, markersAnswered = sc?.MarkersAnswered, framesWaited = sc?.FramesWaited, resyncs = sc?.Resyncs, atomsSent = FrameHold.AtomFrames,
                statusReads = sc?.GateReads, statusReadMs = sc == null ? (double?)null : Math.Round(sc.GateReadMs, 2), dashRate = DashRate, dashUpdates = dashUpdates,
            };
        }
        private int buildTries;

        /// <summary>The patch build the wheel reported (7+), 0 if it doesn't report one (stock or builds 4-6), null = unknown.</summary>
        public int? FirmwareBuild => status == null || build < 0 ? (int?)null : build;

        /// <summary>The wheel runs the patch: it said so (build 7+), or the user confirmed it.</summary>
        private bool Patched(UsbSettings s) => model == WheelModel.Fx ? status != null && build > 0 : s.FirmwareConfirmed || (status != null && build > 0);

        /// <summary>The wheel runs the patch (reported by the wheel or confirmed by the user).</summary>
        public bool FirmwarePatched => Patched(S);

        // Was 6 s: a wheel talked to while still booting froze its screen once (build 4 era). Zero while the user tests
        // connecting straight away (2026-09-29); put it back if the screen freezes after a restart.
        private static readonly TimeSpan BootGrace = TimeSpan.Zero;
        private DateTime appearedAt;

        private void Open()
        {
            if (model == WheelModel.GtNeo)
            {
                neo = new NeoLedLink(path);
                appliedVersion = -1;
                screenKey = null;
                lastDash = lastDemo = clock.Elapsed.TotalSeconds;
                SimHub.Logging.Current.Info("[FXProRpmSync] USB mode connected to the GT Neo");
                return;
            }
            if (model == WheelModel.Fx)
            {
                fx = new FxConnection(path);
                FxWheel.ReleaseInputReports(fx); // the stock app can stop its button reports by itself (FxWheel.InputReadyWord)
                appliedVersion = -1;
                screenKey = null;
                lastDash = lastDemo = clock.Elapsed.TotalSeconds;
                SimHub.Logging.Current.Info("[FXProRpmSync] USB mode connected to the FX (" + (build > 0 ? "full colour" : "8 colours") + ")");
                return;
            }
            conn = new FxConnection(path);
            sentBrightness = -1; // sent with the first settings pass
            // our token in the marker word (echoed by the status report): still there next time = the wheel kept power
            if (S.ScreenRamDrive) WriteToken();
            // Wheel app build 8: where the dash button reports (CTRL+0x168), whether the upper paddles are sent
            // (CTRL+0x169 bit 0) and as which buttons (CTRL+0x16A/0x16B), as outputs 0-39 (build 9: 0-47, buttons
            // 41-48 being its own); written before the button mode that enables them. Unused RAM on older builds.
            int oldDash = S.DashSlot;
            if (FxProControls.Normalize(S, build)) plugin.SaveSettings();
            int slot = WriteButtonSlots();
            WheelButtons.DashButton = build >= 8 ? slot : WheelButtons.LegacyDashButton;
            // the default binding follows the dash button (40 on builds 5-7; on build 8+ 40 is a stock control again)
            if (build >= 8 && S.WheelButtons != null && S.WheelButtons.TryGetValue("next", out var next)
                && (next == WheelButtons.LegacyDashButton || next == oldDash) && next != slot)
                S.WheelButtons["next"] = slot;
            // Wheel app build 5: the dash button becomes a controller button (40 on builds 5-7, DashSlot on 8+) and stops
            // switching the wheel's own pages (no flash save). Harmless on older builds (unused RAM). Cleared again in Deactivate.
            try { conn.WriteRam(FxConnection.Ctrl + 0x160, BitConverter.GetBytes(ButtonMagic)); } catch { }
            // A reconnect after the link dropped (wheel kept powered by the base) can leave its button reports stuck.
            if (status?.IsSupportedApp == true) FxUsb.ReleaseInputReports(conn);
            appliedVersion = -1;
            screenKey = null;
            lastDash = lastDemo = clock.Elapsed.TotalSeconds;
            SimHub.Logging.Current.Info("[FXProRpmSync] USB mode connected to the wheel");
        }

        /// <summary>
        /// Copies the lights from the settings when they changed, then puts on the screen what it should show now:
        /// asleep: dark (backlight off); while `source` (a game, the demo, the test, the designer): the car's custom dash,
        /// or the wheel's own dash for cars set to it; otherwise the screensaver if on, else the wheel's own screen.
        /// Something is redrawn only when what it's built from changed.
        /// </summary>
        private void ApplySettings(UsbSettings s, bool source, bool testing, bool sleeping)
        {
            if (slotsChanged && conn != null)
            {
                slotsChanged = false;
                if (FxProControls.Normalize(S, build)) plugin.SaveSettings();
                int dash = WriteButtonSlots();
                if (build >= 8) WheelButtons.DashButton = dash;
            }
            int version = Volatile.Read(ref settingsVersion);
            string car = plugin.DashCarKey;
            if (version != appliedVersion || car != lightsCar) // lights can be set per car and per game
            {
                appliedVersion = version;
                lightsCar = car;
                try { lights = plugin.ActiveLightsFor(plugin.DashCarKey).Clone(); } catch { lights = lights ?? LightPresets.For(model)[0].Clone(); }
                reverseRev = false; // the LED order is mapped (WheelView); the old "fill from the right" is gone
                lightProps = lights.Bindings().Where(b => b.StartsWith("prop:", StringComparison.OrdinalIgnoreCase) || SimHubFormulas.IsFormula(b)).ToArray();
                UpdateProps();
            }
            // checked every frame: night mode can start or end on its schedule without a settings change
            if (model.HasScreen && !sleeping && !dimmed && Brightness(s) != sentBrightness) SendBrightness(s);
            // Idle with "keep the lights on between sessions" off: SimPro's lights, even while a screensaver holds the screen
            bool wantLeds = sleeping || (s.DrawsLights && (source || s.IdleLights || LightsPreviewNow != null));
            if (wantLeds && leds == null)
            {
                leds = neo ?? (fx != null ? (build > 0 ? new FxRgbLedLink(fx) : (ILedLink)new FxPaletteLedLink(fx)) : new FxLedLink(conn));
                leds.Enable();
            }
            else if (!wantLeds && leds != null) { leds.Disable(); leds = null; LastFrame = null; ScreenMirror.Leds(null); }
            if (!model.HasScreen) return; // the rest is the screen
            // What the screen should show
            string key = null;
            DashDefinition pd = previewDash, want = null;
            string wantPage = null; // a wheel dash: its page (null = leave the wheel's)
            SaverItem item = null;
            int reloads = Volatile.Read(ref dashReloads);
            if (source || sleeping || !s.ScreenSaver) saverSince = -1;
            if (sleeping) key = "sleep";
            else if (s.ScreenOff && !testing && pd == null) key = "screenoff";
            else if (source)
            {
                if (pd != null) key = "preview|" + previewKey;
                else
                {
                    var (wheelDash, id) = plugin.UsbDashFor(plugin.DashCarKey);
                    if (SwapDash && !demoOn && !testing)
                    {
                        // the quick toggle: a custom dash <-> the wheel's own
                        if (!wheelDash) { wheelDash = true; id = null; }
                        else
                        {
                            wheelDash = false;
                            id = plugin.UsbRotation(plugin.DashCarKey, out _, out _).Concat(s.DefaultDashes ?? new List<string>())
                                       .Where(r => !DashRef.IsWheel(r)).Select(DashRef.Id).FirstOrDefault() ?? BuiltInDashes.MustangId;
                        }
                    }
                    if (demoOn && demoDashId != null)
                    {
                        // the demo of one dash from the dashes page: one of the plugin's, or a wheel dash ("w:N")
                        wheelDash = DashRef.IsWheel(demoDashId);
                        id = wheelDash ? DashRef.Id(demoDashId) : demoDashId;
                    }
                    else if (testing)
                    {
                        // the firmware test is about the plugin's dashes. (The demo used to be too: a rotation with wheel dashes in it
                        // showed the first custom one whenever the dash button reached a wheel dash, i.e. nothing happened. The demo
                        // now shows the wheel's own dash page, fed the simulated lap by FeedWheelDash.)
                        if (wheelDash) id = plugin.Settings.Usb.DefaultDashes.Where(r => !DashRef.IsWheel(r)).Select(DashRef.Id).FirstOrDefault();
                        wheelDash = false;
                    }
                    if (!wheelDash) key = $"dash|{id ?? BuiltInDashes.MustangId}|{s.PadLeft}|{s.PadTop}|{reloads}|{(s.RamFor(id ?? BuiltInDashes.MustangId) ? "ram" : "")}";
                    else wantPage = id;
                }
            }
            else if (s.ScreenSaver)
            {
                // the default, or the one whose turn it is (counted from when the screensaver came on)
                var cycle = s.SaverCycle();
                if (saverSince < 0) saverSince = clock.Elapsed.TotalSeconds;
                int turn = cycle.Count < 2 ? 0 : (int)((clock.Elapsed.TotalSeconds - saverSince) / (s.SaverSwitchMinutes * 60.0)) % cycle.Count;
                item = IdleScreens.Find(s, cycle[turn]);
                SaverShown = item.Id;
                // with the RAM drive flag, like a dash's key: switching picture memory on (the screen check) starts the saver
                // again through PrepareSaverTiles, which loads its pictures and the whole rotation behind the loading screen
                key = $"saver|{item.Id}|{s.PadLeft}|{s.PadTop}|{reloads}|{(s.ScreenRamDrive ? "ram" : "")}";
            }

            WheelPage = source && key == null ? (wantPage ?? "") : null;
            ScreenMirror.WheelDash(string.IsNullOrEmpty(WheelPage) ? null : WheelPage);
            if (key == null) { ReleaseScreen(wantPage); ShowPage(wantPage); return; }
            if (screen != null && key == screenKey) return;
            screenKey = key;
            renderer = null; dash = null; saver = null; tiledSaver = null;
            pendingTiles = null; backgroundTiles = null; loadingTotal = 0; loadingKeep = null;
            if (screen == null)
            {
                // always onto page 0, even from one of the wheel's own dashes: drawing on that dash's page kept its
                // screen timers, which brought its widgets back over the plugin's dash
                screen = new FxHostScreen(conn)
                {
                    Waiting = () => SendLeds(clock.Elapsed.TotalSeconds),
                    // gaps in long bursts for the wheel's button reports (paddle shifts): see FxHostScreen.ReportGapMs
                    LastReport = () => plugin.Buttons is WheelButtons b && b.Found ? b.LastReportTicks : 0,
                };
                screen.Take(endHold: true);
                shownPage = null;
                StartFastLink();
            }

            if (key == "sleep" || key == "screenoff")
            {
                foreach (var c in new[] { "page 0", "vis 255,0", "cls 0", "dim=0" }) screen.Cmd(c);
                screen.Flush();
                dimmed = true;
                SimHub.Logging.Current.Info(key == "sleep" ? "[FXProRpmSync] USB mode asleep" : "[FXProRpmSync] USB mode screen off");
                return;
            }
            Undim();

            var errors = new List<string>();
            if (item != null)
            {
                // an animated GIF plays when the screen has the RAM drive (a saver that draws itself, like the painted ones);
                // without, it's its first frame as a picture dash
                want = item.Kind == SaverKind.Logo ? null : IdleScreens.DashFor(item, DashLibrary.Load(errors), s.ScreenRamDrive && model == WheelModel.FxPro);
                if (want == null)
                {
                    saver = IdleScreens.Animated(item, s.LastSession, s.PadLeft, s.PadTop) ?? new ScreenSaver();
                    loadingTitle = item.Name;
                    PrepareSaverTiles();
                    if (pendingTiles != null) DrawLoading();
                    else saver.Start();
                    SimHub.Logging.Current.Info("[FXProRpmSync] USB mode screensaver: " + item.Name);
                    return;
                }
            }
            else
            {
                string id = key.Split('|')[1];
                want = pd ?? DashLibrary.Load(errors).FirstOrDefault(d => d.Id == id) ?? BuiltInDashes.MustangGt3();
            }
            dash = want;
            var pp = pd != null ? previewPages : null;
            int Wanted(int set) => set < pp.Length && pp[set] >= 0 && pp[set] < dash.PageCountOf(set) ? pp[set] : 0;
            page = pp != null ? Wanted(0) : pd != null && previewPage >= 0 ? Math.Min(previewPage, dash.PageCount - 1) : SavedPage(s, dash);
            for (int set = 1; set < DashPages.MaxSets; set++)
                setPages[set - 1] = pp != null ? Wanted(set) : pd != null && previewPage >= 0 ? previewPage % dash.PageCountOf(set) : SavedPage(s, dash, set);
            Interlocked.Exchange(ref pageSteps, 0);
            for (int set = 0; set < DashPages.MaxSets; set++) Interlocked.Exchange(ref setSteps[set], 0);
            var room = DashRenderer.Room(dash);
            int padL = pd != null ? previewLeft : s.PadLeft, padT = pd != null ? previewTop : s.PadTop;
            renderer = new DashRenderer(screen, dash, Math.Min(Math.Max(0, padL), room.Right), Math.Min(Math.Max(0, padT), room.Down));
            UpdateDashProps();
            ScriptsFolder = dash.ScriptsFolder;
            FormulaBudgetMs = dash.PagedBindings ? 6 : 0;
            dashIsSaver = item != null;
            DashRate = rateWanted = RateFor(dash, demoOn || frameTesting || item != null); // (screensavers too: 60 unless they or the user say otherwise)
            rateFrames = rateLate = rateStrikes = 0; rateWindowAt = 0; rateLowered = false;
            DashProblems = renderer.Check();
            loadingTitle = dash.Name;
            // a picture screensaver is drawn from the RAM like a dash (all its colours: with rectangles it was a few), the
            // clock and library savers of plain shapes are not
            PrepareTiles(item == null || IdleScreens.DrawnFromRam(dash));
            if (pendingTiles != null) DrawLoading();
            else renderer.DrawAll();
            lastDash = clock.Elapsed.TotalSeconds;
            SimHub.Logging.Current.Info("[FXProRpmSync] USB mode " + (item != null ? "screensaver: " : "dash on: ") + dash.Name);
        }

        private double lastSessionSave;

        /// <summary>Keeps the session's car, best lap, laps and position for the pit board screensaver (every 2 s).</summary>
        private void RememberSession(UsbSettings s, DashValues v, double now)
        {
            if (v == null || !v.Running || now - lastSessionSave < 2) return;
            lastSessionSave = now;
            double best = v.Number("bestLapTime") ?? 0;
            if (best <= 0) return; // nothing worth showing yet
            var ls = s.LastSession ?? new LastSession();
            ls.Car = plugin.CurrentCarNameForDash ?? ls.Car;
            ls.Game = plugin.CurrentGameForDash ?? ls.Game;
            ls.BestLap = best;
            ls.Laps = (int)(v.Number("completedLaps") ?? ls.Laps);
            ls.Position = (int)(v.Number("position") ?? 0);
            ls.When = DateTime.Now;
            s.LastSession = ls;
        }

        private int sentBrightness = -1;
        private double saverSince = -1; // when the screensaver came on (its rotation counts from there)

        /// <summary>The screensaver whose turn it is (id), while one shows.</summary>
        public string SaverShown { get; private set; }

        /// <summary>The backlight now: the setting (day / night), lowered while the dash dims itself ("dim" elements, e.g.
        /// headlights on).</summary>
        private int Brightness(UsbSettings s)
        {
            int b = s.ScreenBrightnessNow(plugin.NightActive), dim = renderer?.DimPercent ?? 0;
            return dim <= 0 ? b : Math.Max(5, (int)Math.Round(b * (100 - dim) / 100.0));
        }

        /// <summary>The quick toggle (UsbWheelDashToggle): show the wheel's own dash instead of the car's custom one, or the
        /// other way round, until toggled back. Not saved.</summary>
        public bool SwapDash { get => swapDash; set { swapDash = value; wake.Set(); } }
        private volatile bool swapDash;
        private string lightsCar;

        /// <summary>The backlight setting straight to the screen (works whether the plugin owns the screen or not).</summary>
        private void SendBrightness(UsbSettings s)
        {
            sentBrightness = Brightness(s);
            var cmd = System.Text.Encoding.ASCII.GetBytes("dim=" + sentBrightness);
            var bytes = new byte[cmd.Length + 3];
            Array.Copy(cmd, bytes, cmd.Length);
            bytes[cmd.Length] = bytes[cmd.Length + 1] = bytes[cmd.Length + 2] = 0xFF;
            try { conn.ScreenBytes(bytes, bytes.Length); } catch { }
        }

        private string screenKey;             // what the screen shows now (see ApplySettings)
        private bool dimmed;

        /// <summary>The backlight back on after sleep.</summary>
        private void Undim()
        {
            if (!dimmed || screen == null) return;
            dimmed = false;
            screen.Cmd("dim=" + Brightness(plugin.Settings.Usb));
            screen.Flush();
            SimHub.Logging.Current.Info("[FXProRpmSync] USB mode awake");
        }

        /// <summary>The wheel's own dash back (`page dp`, or `page N` for one of its dashes); the lights stay.</summary>
        private void ReleaseScreen(string page = null)
        {
            if (screen == null) return;
            try { Undim(); screen.Release(page != null ? "page " + page : "page dp"); } catch { }
            screen.Dispose();
            screen = null; renderer = null; dash = null; screenKey = null; saver = null;
            shownPage = page;
            SimHub.Logging.Current.Info("[FXProRpmSync] USB mode released the screen (" + (page != null ? "wheel dash " + page : "wheel's own dash") + ")");
        }

        /// <summary>
        /// The wheel's own dash `page` (a screen page number): sent straight to the screen, which the wheel then keeps
        /// until its dash button (its page task only resends a page when its index changes, and without the flash save).
        /// </summary>
        private void ShowPage(string page)
        {
            if (page == null || page == shownPage || screen != null) return;
            shownPage = page;
            var cmd = System.Text.Encoding.ASCII.GetBytes("page " + page);
            var bytes = new byte[cmd.Length + 3];
            Array.Copy(cmd, bytes, cmd.Length);
            bytes[cmd.Length] = bytes[cmd.Length + 1] = bytes[cmd.Length + 2] = 0xFF;
            conn.ScreenBytes(bytes, bytes.Length);
            SimHub.Logging.Current.Info("[FXProRpmSync] USB mode wheel dash " + page);
        }

        private string shownPage;

        /// <summary>'FXB1' at CTRL+0x160: wheel app build 5 reports the dash button (FXProDashes build_btnpatch.py).</summary>
        private const uint ButtonMagic = 0x46584231;

        /// <summary>A wheel dash is on the screen with the plugin feeding it: its page ("" = the wheel's choice), else null.</summary>
        public string WheelPage { get; private set; }

        private volatile byte[] wheelRam;
        private long wheelRamTicks;
        private double lastWheelRam;
        private DemoCar wheelDemo;
        private SimProTelemetry wheelDemoData;
        private double wheelDemoLast;

        /// <summary>The wheel dashes' data from SimHub (WheelTelemetry layout), from DataUpdate.</summary>
        public void PublishWheelTelemetry(byte[] ram)
        {
            wheelRam = ram;
            Interlocked.Exchange(ref wheelRamTicks, DateTime.UtcNow.Ticks);
        }

        /// <summary>10 times a second while a wheel dash shows: its data into the wheel's RAM (live, or the demo lap).</summary>
        private void FeedWheelDash(double now, bool demoLap)
        {
            if (WheelPage == null || screen != null || now - lastWheelRam < 0.1) return;
            lastWheelRam = now;
            byte[] ram;
            if (demoLap)
            {
                if (wheelDemo == null) { wheelDemo = new DemoCar(); wheelDemoData = new SimProTelemetry(); wheelDemoLast = now; }
                wheelDemo.Step(now - wheelDemoLast, wheelDemoData);
                wheelDemoLast = now;
                ram = WheelTelemetry.Build(wheelDemoData);
            }
            else
            {
                wheelDemo = null;
                if (DateTime.UtcNow.Ticks - Interlocked.Read(ref wheelRamTicks) > TimeSpan.FromSeconds(2).Ticks) return;
                ram = wheelRam;
            }
            if (ram != null) conn.WriteRamBlock(WheelTelemetry.Address, ram);
        }

        private void RunFrame(UsbSettings s, bool source, bool testing, bool sleeping)
        {
            ApplySettings(s, source, testing, sleeping);
            double now = clock.Elapsed.TotalSeconds;
            DashValues v;
            bool previewDemo = previewDash != null && !LiveFresh;
            var run = scenarioRun;
            if (run != null && run.Finished(now)) { scenarioRun = null; demoOn = false; run = null; }
            if (run != null)
            {
                v = run.Values(now);
                Volatile.Write(ref latest, v);
                State = "Scenario";
                Detail = $"Playing \"{run.Scenario.Title}\": {run.NoteAt(now)}.";
            }
            else if (testing || demoOn || previewDemo)
            {
                if (demo == null) { demo = new UsbDemo(); lastDemo = demoStart = now; showcase = null; }
                demo.UseDash(dash);
                v = demo.Step(now - lastDemo);
                lastDemo = now;
                // the demo on the wheel takes the dash's overlays in turn (flags, pit screens, warnings...): the whole dash
                // shows, not just what the simulated lap reaches
                if (demoOn && !testing && dash != null)
                {
                    if (showcase == null || showcaseFor != dash) { showcase = new OverlayShowcase(dash); showcaseFor = dash; }
                    showcase.Apply(v, now - demoStart);
                }
                Volatile.Write(ref latest, v);
                State = testing ? "Test" : previewDemo ? "Designer preview" : "Demo";
                Detail = testing ? (model.HasScreen ? "Showing the demo for a few seconds: the dash should be steady, with no stock dash flickering through." : "Showing the lights on a simulated lap for a few seconds.")
                       : previewDemo ? "Showing the dash from the designer with the simulated lap." : "Running a simulated lap on the wheel.";
            }
            else if (source)
            {
                v = latest;
                RememberSession(s, v, now);
                State = previewDash != null ? "Designer preview" : "Active";
                Detail = previewDash != null ? "Showing the dash from the designer with live data." : !s.DrawsLights ? (model.HasScreen ? "Driving the dash from SimHub; the lights are SimPro's" : "The lights are SimPro's") + (s.RevLightsViaSimPro ? ", with each car's rev lights set there." : ".")
                       : model.HasScreen ? "Driving the dash and lights from SimHub." : "Driving the lights from SimHub.";
            }
            else if (sleeping)
            {
                v = new DashValues();
                State = "Sleeping";
                Detail = (model.HasScreen ? "Lights and screen off." : "Lights off.") + " Starting a game wakes the wheel.";
            }
            else
            {
                v = new DashValues(); // no game: ambient lights only, rev lights dark, no alerts
                IdleScreens.IdleValues(v, now, s.LastSession);
                bool onScreen = screen != null;
                State = onScreen ? "Standing by" : "Lights on";
                Detail = (onScreen ? "Showing the screensaver" + (leds != null ? " and your lights" : "") : "Showing your lights") +
                         ". The dash takes over the screen when a game runs.";
            }
            if (model.HasScreen && source && screen == null) Detail += " This car uses the wheel's own dash.";
            if (model.HasScreen && s.ScreenOff && !sleeping) Detail += " Screen off (the lights keep running).";

            frameS = s; frameV = v; frameSource = source; frameTesting = testing; frameSleeping = sleeping;
            var stressNow = stress;
            if (stressNow != null) { stress = null; RunStress(stressNow); }
            FeedWheelDash(now, demoOn || testing);
            SendLeds(now);
            ApplyPageSteps(s);
            // (a 60 fps dash: on a fixed 1/60 s grid, and an update that comes late is left out, not caught up)
            double period = 1.0 / Math.Max(10, DashRate);
            bool due = renderer != null && pendingTiles == null && now - lastDash >= period - 0.0015;
            // The screen isn't done with the last update yet (build 11, FxHostScreen.ScreenCaughtUp): this one waits, so
            // the screen is never sent more than an update ahead. (Left out long enough, frames count as late, and a
            // dash that keeps doing it goes to 30 below.) No answer for two seconds: the gate is switched off rather
            // than the dash left standing.
            if (due && screen?.Mirror == true && !screen.ScreenCaughtUp())
            {
                due = false;
                if (gateSince == 0) gateSince = now;
                else if (now - gateSince > 2)
                {
                    SimHub.Logging.Current.Warn("[FXProRpmSync] USB mode: the screen hasn't answered for 2 s: going on without waiting for it (no atoms); trying again in 10 s");
                    try
                    {
                        // what the wheel says about it: is its mode still on, where its count stands, the last the screen said
                        var gc = conn; var gp = path; double gap = screen.MaxGapMs; int longGaps = screen.LongGaps; int cnt = screen.AnswerCount();
                        string mode = "?", said = "?";
                        using (FxLink.Batch(gc))
                        {
                            var m = FxLink.Peek(gc, gp, FxLink.MirrorAt); var h = FxLink.Peek16(gc, gp, FxLink.RxHead); var tl = FxLink.Peek16(gc, gp, FxLink.RxTail);
                            mode = (m.HasValue ? m.Value.ToString("X8") : "none") + $" head {h} tail {tl}";
                        }
                        SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode gate trace: count {cnt}, wheel mode {mode}, longest pause between screen packets {gap:0} ms ({longGaps} over 900 ms), markers answered {screen.MarkersAnswered}, resyncs {screen.Resyncs}");
                        screen.MaxGapMs = 0;
                    }
                    catch (Exception ex) { SimHub.Logging.Current.Info("[FXProRpmSync] USB mode gate trace failed: " + ex.Message); }
                    screen.BarAtoms();
                    screen.DisableMirror();
                    gateSince = 0; gateRetryAt = now + 10;
                    // (three times running: the screen has stopped taking commands; only a power cycle brings it back)
                    if (++gateTimeouts >= 3 && !screenStuckLogged)
                    {
                        screenStuckLogged = true;
                        SimHub.Logging.Current.Error("[FXProRpmSync] USB mode: the wheel's screen has stopped answering. Power cycle the wheel (base off and USB unplugged for 5 seconds).");
                    }
                }
            }
            else if (due) { gateSince = 0; if (screen?.Mirror == true && screen.MarkersAnswered > gateMarkers) { gateMarkers = screen.MarkersAnswered; gateTimeouts = 0; } }
            // (the gate back on after it was given up: one missed answer shouldn't cost the whole session)
            if (gateRetryAt > 0 && now >= gateRetryAt && screen != null && !screen.Mirror && build >= FxLink.ServiceBuild && (GateOverride ?? s.ScreenGate) && expanderIntact == true)
            {
                gateRetryAt = 0;
                try { screen.EnableMirror(); } catch { }
            }
            if (due)
            {
                // A dash that can't keep its rate (updates that take the link or the screen longer than a frame, so
                // frames are left out) looks worse than the same dash at a steady half of it: 60 goes to 30 when more
                // than a sixth of the frames were left out in each of two 3 s stretches. Until the dash changes.
                if (DashRate > 30)
                {
                    rateFrames++;
                    if (now - lastDash >= 2 * period) rateLate += Math.Min(10, (int)((now - lastDash) / period) - 1);
                    if (now - rateWindowAt >= 3)
                    {
                        rateStrikes = rateWindowAt > 0 && rateLate * 6 > rateFrames + rateLate ? rateStrikes + 1 : 0;
                        rateWindowAt = now; rateLate = rateFrames = 0;
                        if (rateStrikes >= 2 && s.AutoFrameRate)
                        {
                            SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: this dash can't keep {DashRate} updates a second here: showing it at 30");
                            DashRate = 30; rateStrikes = 0; rateLowered = true;
                        }
                    }
                }
                lastDash = now - lastDash < 2 * period ? lastDash + period : now;   // (on a fixed grid at every rate: counted from `now` each time, 10 a second came out as 9)
                v.Page = page;
                for (int set = 1; set < DashPages.MaxSets; set++) v.SetPage(set, setPages[set - 1]);
                var force = previewDash != null ? previewForce : null;
                if (force != null) foreach (var kv in force) v.Set(kv.Key, kv.Value);
                long bytes0 = screen?.Bytes ?? 0;
                int native0 = renderer.NativeEvents;
                var took = System.Diagnostics.Stopwatch.StartNew();
                var drew = new Dictionary<DashElement, int>();
                renderer.DrawCounts = drew;
                screen?.WantMarker();
                double probeModel0 = screen?.ModelSeconds ?? 0; long probeCmds0 = screen?.Commands ?? 0;
                renderer.Update(v, now);
                renderer.DrawCounts = null;
                dashUpdates++; DashUpdatesTotal++; DashRateNow = DashRate;
                screen?.SendMarker();
                // diagnostics (`/api/wheel/frames?probe=1`): wait here for the screen's answer and note how long the update
                // took it, next to what the model says for the same commands
                if (GateProbe && screen?.Mirror == true)
                {
                    double model = (screen.ModelSeconds - probeModel0) * 1000; long cmds = screen.Commands - probeCmds0;
                    if (cmds > 0)
                    {
                        while (took.Elapsed.TotalMilliseconds < 400 && !screen.ScreenCaughtUp()) { }
                        double real = took.Elapsed.TotalMilliseconds;
                        ProbeUpdates++; ProbeRealMs += real; ProbeModelMs += model; ProbeCommands += cmds;
                        if (real > 14) { ProbeSlow++; ProbeSlowRealMs += real; ProbeSlowModelMs += model; }
                    }
                }
                // a slow update (what the screen takes over half a second for) in the log, with what it drew: the wheel's
                // hiccups are hard to see anywhere else
                long sent = (screen?.Bytes ?? 0) - bytes0;
                if ((sent > 6000 || took.Elapsed.TotalSeconds > 0.5) && now - lastSlowLog > 2)
                {
                    lastSlowLog = now;
                    SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: a slow dash update: {sent / 1024.0:0.0} KB in {took.Elapsed.TotalSeconds:0.00} s, " +
                        $"{renderer.NativeEvents - native0} shapes drawn by the screen; drew {drew.Count}: " +
                        string.Join(", ", drew.Keys.Take(12).Select(e => e.Name ?? e.Type)));
                }
            }
            // The logo goes out in slices (~24 commands per frame) so the lights keep animating while it draws in.
            if (saver != null && screen != null && pendingTiles == null) saver.Step(screen, now, 24);
            if (screen != null) UploadTiles(now);
        }

        // ---------- The screen's RAM drive (tiles) ----------

        /// <summary>Used bytes and files on the screen's RAM drive, for the settings page.</summary>
        public int RamUsed => ram?.Used ?? 0;
        public int RamFiles => ram?.Count ?? 0;
        /// <summary>Just the pictures' bytes (RamUsed also counts each file's overhead).</summary>
        public int RamData => ram?.DataBytes ?? 0;
        /// <summary>Pictures are going up to the screen now (a dash's, or the rotation in the background).</summary>
        public bool RamLoading => pendingTiles != null || backgroundTiles != null;
        /// <summary>What the RAM drive is doing (settings page), or null.</summary>
        public string RamStatus { get; private set; }

        /// <summary>Shows a test picture from the screen's RAM drive for a few seconds (settings page Test).</summary>

        /// <summary>
        /// With the RAM drive on: the dash's tiles. Drawn from them at once if they're all on the screen; else the missing
        /// ones go up first (UploadTiles) behind a loading screen, then the dash is drawn from them. Not drawn with fills
        /// meanwhile: the screen repaints its page (page 0's own "Check1" picture) after every file it receives or
        /// deletes, which wiped the dash (seen on the wheel 2026-09-30).
        /// </summary>
        private void PrepareTiles(bool realDash)
        {
            pendingTiles = null; loadingTotal = 0; loadingKeep = null; backgroundTiles = null; backgroundTotal = 0;
            if (!S.ScreenRamDrive || model != WheelModel.FxPro || renderer == null) { RamStatus = null; return; }
            if (!realDash)
            {
                // A screensaver that needs no pictures itself (the clock): the rotation's pictures go up now, behind the
                // loading screen, as they do with a picture screensaver. Without this they only went up once the first
                // dash showed, in the background while driving.
                RamStatus = null;
                double t0 = clock.Elapsed.TotalSeconds;
                WriteToken();
                var keepAll = new HashSet<string>();
                var rotation = RotationFiles(keepAll, 0, t0, 0);
                if (rotation.Count > 0)
                {
                    loadingKeep = keepAll; loadingTitle = "Your dashes";
                    pendingTiles = rotation; loadingTotal = rotation.Count; loadStart = t0;
                    RamStatus = $"Loading your dashes' pictures into the screen ({rotation.Count} to go)...";
                }
                return;
            }
            // a dash whose pictures can't all be on the drive at once (a big photo): the upload would push everything else
            // out and still fail, so it's drawn with rectangles from the start
            bool fits = DashRam.Bytes(new[] { dash }) <= ScreenRam.Budget;
            if (!S.DashUsesRam(dash?.Id) || !fits)
            {
                // this dash is set to skip the screen's RAM: drawn with rectangles, nothing of it uploaded. The rest of the
                // rotation still goes up in the background, for the dashes that do use the RAM.
                loadingKeep = new HashSet<string>();
                var others = RotationFiles(loadingKeep, 0, clock.Elapsed.TotalSeconds, 1);
                if (others.Count > 0) { backgroundTiles = others; backgroundTotal = others.Count; }
                nextBackground = clock.Elapsed.TotalSeconds + 1;
                RamStatus = fits ? "This dash is drawn without the screen's RAM (set on the Dashes page)."
                                 : "This dash's pictures are too big for the screen's RAM: drawn with rectangles.";
                return;
            }
            // our token in the marker word (also when the drive was just switched on): it tells a later reconnect that
            // the wheel kept power
            WriteToken();
            var tiles = renderer.EnableTiles();
            var files = tiles.Files.ToList();
            double now = clock.Elapsed.TotalSeconds;
            ram.Touch(files.Select(f => f.Name), now);
            var missing = files.Where(f => !ram.Has(f.Name)).OrderBy(f => f.Jpeg.Length).ToList();
            loadingKeep = new HashSet<string>(files.Select(f => f.Name));
            // the rest of the rotation (in rotation order, as long as it fits) goes up in the background once this dash
            // shows; switching to those is then instant
            var background = RotationFiles(loadingKeep, files.Sum(f => ScreenRam.Accounted(f.Jpeg.Length)), now, 1);
            if (background.Count > 0) { backgroundTiles = background; backgroundTotal = background.Count; }
            nextBackground = now + 1; // a second of the dash first
            if (missing.Count == 0)
            {
                renderer.UseTiles(true);
                RamStatus = $"Dash drawn from the screen's RAM ({tiles.Bytes / 1024} KB).";
                return;
            }
            // first time this dash shows (since the wheel was powered on): its own files behind a loading screen
            pendingTiles = missing; loadingTotal = missing.Count; loadStart = now;
            RamStatus = $"Loading pictures into the screen ({missing.Count} to go)...";
        }

        /// <summary>
        /// The rotation's files not on the screen yet, from its `from`th dash on (1 = the one after the current, 0 = the
        /// current too), in rotation order, as long as they fit with `total` bytes already taken. Added to `keep` (not
        /// evicted for each other) and touched just after the shown one's in the eviction order.
        /// </summary>
        private List<ScreenTile> RotationFiles(HashSet<string> keep, int total, double now, int from)
        {
            var list = new List<ScreenTile>();
            if (!S.PreloadRotation) return list;
            var rot = plugin.UsbRotation(plugin.DashCarKey, out _, out int cur);
            for (int k = from; k < rot.Count; k++)
            {
                var r = rot[(((cur + k) % rot.Count) + rot.Count) % rot.Count];
                if (DashRef.IsWheel(r) || !S.DashUsesRam(DashRef.Id(r))) continue;
                var other = DashRam.TilesOf(DashCache.Find(DashRef.Id(r)));
                if (other == null) continue;
                var extra = other.Files.Where(f => !keep.Contains(f.Name)).ToList();
                int add = extra.Sum(f => ScreenRam.Accounted(f.Jpeg.Length));
                if (total + add > ScreenRam.Budget) break; // the rest stays for later (loaded when it shows)
                total += add;
                foreach (var f in extra) keep.Add(f.Name);
                ram.Touch(other.Files.Select(f => f.Name), now - 1);
                list.AddRange(extra.Where(f => !ram.Has(f.Name)));
            }
            return list;
        }

        /// <summary>
        /// With the RAM drive on: the screensaver's art as tiles, and with it the whole rotation (as far as it fits),
        /// all behind the loading screen when any of it isn't on the screen (after the wheel is switched on: ~15 s). The
        /// screensaver then runs smoothly and the first dash shows at once.
        /// </summary>
        private void PrepareSaverTiles()
        {
            pendingTiles = null; loadingTotal = 0; loadingKeep = null; backgroundTiles = null; backgroundTotal = 0; tiledSaver = null;
            if (!S.ScreenRamDrive || model != WheelModel.FxPro || !(saver is ITiledSaver ts)) return;
            ScreenTiles tiles;
            try { tiles = ts.Tiles; } catch { return; }
            if (tiles == null) return;
            tiledSaver = ts;
            try { conn?.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes((uint)ram.Token())); } catch { }
            var files = tiles.Files.ToList();
            double now = clock.Elapsed.TotalSeconds;
            ram.Touch(files.Select(f => f.Name), now);
            loadingKeep = new HashSet<string>(files.Select(f => f.Name));
            // the rotation goes up with it behind the loading screen, not behind the running screensaver: each file
            // freezes the screen for ~0.3 s, which made the screensaver choppy for half a minute (2026-10-01)
            var rotation = RotationFiles(loadingKeep, files.Sum(f => ScreenRam.Accounted(f.Jpeg.Length)), now, 0);
            var missing = files.Where(f => !ram.Has(f.Name)).Concat(rotation).ToList();
            if (missing.Count == 0) { ts.UseTiles = true; return; }
            if (rotation.Count > 0) loadingTitle = "Your dashes";
            pendingTiles = missing; loadingTotal = missing.Count; loadStart = now;
        }

        /// <summary>Tiles of what shows now: the dash's or the screensaver's.</summary>
        private ScreenTiles ShownTiles => renderer?.Tiles ?? tiledSaver?.Tiles;

        /// <summary>Draws what shows now in full: from its tiles, or (they don't fit) as before.</summary>
        private void DrawShown(bool fromTiles, double now)
        {
            if (renderer != null) { renderer.UseTiles(fromTiles && renderer.Tiles != null); renderer.DrawAll(); return; } // no tiles: a dash set to skip the RAM
            if (saver == null) return;
            if (tiledSaver != null) tiledSaver.UseTiles = fromTiles;
            saver.Start();
            if (fromTiles) saver.Step(screen, now, 10000); // a few commands: all of it in this frame
        }

        private int loadingTotal;

        /// <summary>A plain loading screen with a progress bar, drawn after each file (the screen has just repainted its page).</summary>
        /// <summary>What's loading, for the loading screen (the dash's or the screensaver's name).</summary>
        private string loadingTitle;

        private static readonly LedColor[] LedLit =
        {
            new LedColor(0, 224, 112, 80), new LedColor(255, 176, 0, 80), new LedColor(255, 32, 32, 80),
        };

        /// <summary>Loading progress 0-1, or null when nothing loads behind the loading screen.</summary>
        private double? LoadingProgress =>
            pendingTiles == null || loadingTotal <= 0 ? (double?)null : Math.Max(0, Math.Min(1, (loadingTotal - pendingTiles.Count) / (double)loadingTotal));

        /// <summary>
        /// A plain loading screen with a progress bar, drawn after each file (the screen has just repainted its page); the
        /// wheel's rev lights fill along (SendLeds). Kept tiny on purpose: a painted one (a rev counter of big filled
        /// circles, ~1 Mpx) kept the screen busy past the next file's start, which then went astray (2026-10-01).
        /// </summary>
        private void DrawLoading()
        {
            if (pendingTiles == null || screen == null) return;
            if (loadingTotal < pendingTiles.Count) loadingTotal = pendingTiles.Count;
            const int x = 250, y = 250, w = 300, h = 12;
            int fill = (int)Math.Round(w * (LoadingProgress ?? 0));
            screen.Cmd("page 0"); screen.Cmd("vis 255,0"); screen.Cmd("cls 0");
            screen.Cmd(renderer != null ? "xstr 200,200,400,32,5,50712,0,1,1,3,\"LOADING DASH\"" : "xstr 200,200,400,32,5,50712,0,1,1,3,\"LOADING\"");
            screen.Cmd($"fill {x},{y},{w},{h},12678");
            if (fill > 0) screen.Cmd($"fill {x},{y},{fill},{h},63488");
            screen.Flush();
        }

        /// <summary>While the loading screen shows: the wheel's rev lights fill like its bar (a copy of the frame).</summary>
        private LedColor[] LoadingOverlay(LedColor[] frame)
        {
            var p = LoadingProgress;
            if (p == null || frame == null || !model.Has(LedGroup.Rev)) return frame;
            var rev = model.Leds(LedGroup.Rev);
            var f = (LedColor[])frame.Clone();
            int lit = (int)Math.Floor(p.Value * rev.Length + 1e-9);
            for (int i = 0; i < rev.Length; i++)
                if (rev[i] < f.Length) f[rev[i]] = i < lit ? LedLit[i * 3 / rev.Length] : new LedColor(0, 0, 0, 0);
            return f;
        }

        /// <summary>
        /// The screen draws into a frame it shows only when told: `ref_stop` holds what the panel shows (the screen's
        /// present step checks 0x7A104C+0xF2), `ref_star` shows the frame drawn since. Used around anything that makes the
        /// screen repaint its page (a file received or deleted repaints page 0's own "Check1" picture), so only the frame
        /// drawn after it is ever seen. Always paired.
        /// </summary>
        private void Held(Action draw)
        {
            screen.Cmd("ref_stop");
            screen.Flush();
            FrameHold.Outer++; // (the dash drawn inside doesn't show its own frames: ref_star isn't counted by the screen)
            try { draw(); }
            finally { FrameHold.Outer--; try { screen.Cmd("ref_star"); screen.Flush(); } catch { } }
        }

        private readonly Thread rearmThread;

        /// <summary>How long without an input report before the wheel's send flag is set again: short enough that a paddle
        /// shift isn't lost to a stuck flag. The wheel sends one about every millisecond, but not always: while the screen
        /// takes files it pauses 50-160 ms at a time (2026-11-15, 45 of them in a 6.4 s load), and those re-arms are harmless
        /// (the load took as long as before, no write failed).</summary>
        private static readonly long RearmAfterTicks = TimeSpan.FromMilliseconds(50).Ticks;

        /// <summary>A stop at least this long is logged on its own line; shorter ones (mostly the wheel's own pauses, above)
        /// are only counted, in one line per <see cref="ShortStopSummaryTicks"/> and when the session ends.</summary>
        private const long LogStopMs = 200;
        private static readonly long ShortStopSummaryTicks = TimeSpan.FromMinutes(10).Ticks;

        /// <summary>A stop still going after this is logged once (re-arming goes on): a stop that never ends would otherwise
        /// leave nothing in the log, since a stop is logged when the reports come back.</summary>
        private static readonly long StillStoppedTicks = TimeSpan.FromSeconds(1).Ticks;

        /// <summary>
        /// The stock bug behind dead buttons after a USB hiccup (FXProDashes firmware-notes.md "stuck buttons"): a report
        /// lost with a dropped link leaves the wheel's send flag cleared for good. Re-armed on every connect, but a drop
        /// too brief for the plugin to see (2026-10-01: buttons dead while connected) needs this: no report for 50 ms
        /// while the reader is open = stuck, so the flag is set again (one RAM write, harmless when not stuck). On a
        /// thread of its own, checked every 10 ms: in the frame loop, once a second, a stop lasted 1-2 s (more behind a
        /// slow dash update) and lost paddle shifts (2026-11-14). A stop of 200 ms or more is logged with how long the
        /// buttons were silent, once the reports are back; shorter ones are summed up (ShortStops); one still going after a
        /// second is warned about once.
        /// </summary>
        private void KeepInputReports()
        {
            long stoppedAt = 0, rearmedAt = 0;
            int rearms = 0;
            bool warned = false;
            int shortStops = 0;
            long shortLongestMs = 0, shortSince = 0;
            void ShortStops()
            {
                if (shortStops == 0) return;
                SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: the wheel's button reports stopped {shortStops} time" +
                    (shortStops > 1 ? "s" : "") + $" for under {LogStopMs} ms in the last {Math.Max(1, (DateTime.UtcNow.Ticks - shortSince) / TimeSpan.TicksPerMinute)} min " +
                    $"(longest {shortLongestMs} ms); started again each time");
                shortStops = 0; shortLongestMs = 0;
            }
            while (!stop)
            {
                Thread.Sleep(10);
                try
                {
                    // the USB thread sets these up and clears them; a session closed under us only fails the write
                    var c = Volatile.Read(ref conn);
                    var f = Volatile.Read(ref fx);
                    var m = model;
                    var target = m == WheelModel.Fx ? f : m == WheelModel.FxPro ? c : null;
                    var b = plugin.Buttons;
                    if (target == null || b == null || !b.Found) { ShortStops(); stoppedAt = 0; rearms = 0; warned = false; continue; }
                    long last = b.LastReportTicks, now = DateTime.UtcNow.Ticks;
                    if (stoppedAt != 0 && last > stoppedAt)
                    {
                        long ms = (last - stoppedAt) / TimeSpan.TicksPerMillisecond;
                        if (ms >= LogStopMs)
                            SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: the wheel's button reports had stopped for " +
                                $"{ms} ms; started them again" + (rearms > 1 ? $" ({rearms} re-arms)" : ""));
                        else
                        {
                            if (shortStops++ == 0) shortSince = now;
                            shortLongestMs = Math.Max(shortLongestMs, ms);
                        }
                        stoppedAt = 0; rearms = 0; warned = false;
                    }
                    if (shortStops > 0 && now - shortSince >= ShortStopSummaryTicks) ShortStops();
                    if (stoppedAt != 0 && !warned && now - stoppedAt >= StillStoppedTicks)
                    {
                        SimHub.Logging.Current.Warn($"[FXProRpmSync] USB mode: the wheel's button reports are still stopped after " +
                            $"{(now - stoppedAt) / TimeSpan.TicksPerMillisecond} ms ({rearms} re-arms); still trying");
                        warned = true;
                    }
                    if (now - Math.Max(last, rearmedAt) < RearmAfterTicks) continue;
                    if (stoppedAt == 0) stoppedAt = last;
                    if (target == f) FxWheel.ReleaseInputReports(f); else FxUsb.ReleaseInputReports(c);
                    rearmedAt = now;
                    rearms++;
                }
                catch (Exception ex) { SimHub.Logging.Current.Debug("[FXProRpmSync] input re-arm: " + ex.Message); }
            }
        }

        private void UploadTiles(double now)
        {
            if (ramClear) { ramClear = false; ClearRam(); return; }
            var shown = ShownTiles;
            if (pendingTiles == null) { UploadBackground(now); return; } // also while the dash shown is drawn without the RAM
            if (shown == null && loadingKeep == null) return;   // (nothing of its own to show from RAM, and no rotation loading)
            // several files a frame (up to ~0.5 s; the lights keep going through the screen's pacing), the loading
            // screen redrawn after each (the screen repaints its page when a file arrives)
            var budget = System.Diagnostics.Stopwatch.StartNew();
            var keep = loadingKeep ?? new HashSet<string>(shown.Files.Select(f => f.Name));
            while (pendingTiles.Count > 0 && budget.ElapsedMilliseconds < 500)
            {
                var t = pendingTiles[0];
                pendingTiles.RemoveAt(0);
                bool ok = true;
                // One file per hold, then the loading screen drawn again. Several files back to back in one hold (to
                // redraw less often) lost files and left the screen stuck on the wheel (2026-10-01): the screen repaints
                // its page after each file, and what arrives meanwhile isn't reliably taken.
                Held(() =>
                {
                    ok = ram.Has(t.Name) || ram.Upload(screen, t, keep, now);
                    // the batch's end (or a failure): make sure the screen is back in command mode before drawing
                    if (!ok || pendingTiles.Count == 0) ram.Unstick(screen, t.Name);
                    if (!ok) DrawShown(false, now);
                    else if (pendingTiles.Count > 0) DrawLoading();
                    else DrawShown(true, now);
                });
                if (!ok)
                {
                    pendingTiles = null; loadingTotal = 0; loadingKeep = null;
                    RamStatus = "The dash's pictures don't fit in the screen's RAM: drawn with rectangles.";
                    return;
                }
            }
            if (pendingTiles.Count > 0) { RamStatus = $"Loading pictures into the screen ({pendingTiles.Count} to go)..."; return; }
            int loaded = loadingTotal;
            loadingTotal = 0; pendingTiles = null;
            nextBackground = clock.Elapsed.TotalSeconds + 1;
            plugin.SaveSettings(); // the file list, so a SimHub restart knows what the screen has
            string what = renderer != null ? "dash" : "screensaver";
            if (shown == null)
            {
                // only the rotation was loaded (the screensaver showing needs no pictures)
                RamStatus = $"Your dashes' pictures are in the screen's RAM ({ram.Used / 1024} KB in use).";
                SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: rotation preloaded behind the loading screen ({loaded} files in {clock.Elapsed.TotalSeconds - loadStart:0.0} s); " +
                    $"{ram.Evicted} files evicted to make room; drive {ram.Used / 1024} KB in {ram.Count} files");
                ram.Evicted = 0; loadingKeep = null;
                return;
            }
            RamStatus = $"The {what} drawn from the screen's RAM ({shown.Bytes / 1024} KB; {ram.Used / 1024} KB in use).";
            SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: {what} tiles on the screen ({shown.FileCount} files, {shown.Bytes / 1024} KB); " +
                $"loaded {loaded} files in {clock.Elapsed.TotalSeconds - loadStart:0.0} s (waits {ScreenRam.ArmMs}/{ScreenRam.PacketMs}/{ScreenRam.DoneMs} ms); " +
                $"{ram.Evicted} files evicted to make room; drive {ram.Used / 1024} KB in {ram.Count} files");
            ram.Evicted = 0;
        }

        /// <summary>
        /// The rest of the rotation, one file at a time while the dash shows, only while the car stands still, is in the
        /// pit lane or in a menu: each file pauses the dash's values for ~0.3 s, which made it choppy on track (seen on
        /// the wheel 2026-09-30). Each goes up with the panel held (ref_stop) and the dash redrawn from its tiles in the
        /// same frame (the screen repaints its page after a file). Waits doubled: there's no hurry, and a lost file here
        /// would freeze the dash until the batch's end. Back to command mode (Unstick) after the last one.
        /// </summary>
        private void UploadBackground(double now)
        {
            if (backgroundTiles == null || now < nextBackground) return;
            if (saver != null && (tiledSaver == null || !tiledSaver.UseTiles || saver.Drawing)) return; // a saver drawn with fills would be wiped
            var v = frameV;
            bool quiet = saver != null || v == null || !v.Running || v.InMenu || v.InPitLane || v.SpeedKmh < 5;
            if (!quiet)
            {
                if (backgroundTiles.Count > 0) RamStatus = $"Dash drawn from the screen's RAM; the rest of the rotation ({backgroundTiles.Count} files) loads when you stop or pit.";
                return;
            }
            var t = backgroundTiles[0];
            backgroundTiles.RemoveAt(0);
            bool last = backgroundTiles.Count == 0, ok = true;
            var keep = loadingKeep ?? new HashSet<string>((ShownTiles?.Files ?? Enumerable.Empty<ScreenTile>()).Select(f => f.Name));
            int a = ScreenRam.ArmMs, pk = ScreenRam.PacketMs, d = ScreenRam.DoneMs;
            Held(() =>
            {
                ScreenRam.ArmMs = a * 2; ScreenRam.PacketMs = pk * 2; ScreenRam.DoneMs = d * 2;
                try { ok = ram.Has(t.Name) || ram.Upload(screen, t, keep, now); }
                finally { ScreenRam.ArmMs = a; ScreenRam.PacketMs = pk; ScreenRam.DoneMs = d; }
                if (!ok || last) ram.Unstick(screen, t.Name);
                DrawShown(true, now);
            });
            nextBackground = clock.Elapsed.TotalSeconds + 0.1; // values update in between
            if (!ok) { backgroundTiles = null; return; } // no room: the rest loads when it shows
            if (!last) { RamStatus = $"Dash drawn from the screen's RAM; loading the rest of the rotation ({backgroundTiles.Count} to go)..."; return; }
            backgroundTiles = null;
            plugin.SaveSettings();
            RamStatus = $"Dash drawn from the screen's RAM; rotation loaded ({ram.Used / 1024} KB in use).";
            SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: rotation preloaded in the background ({backgroundTotal} files); {ram.Evicted} files evicted; drive {ram.Used / 1024} KB in {ram.Count} files");
            ram.Evicted = 0;
        }

        // ---------- Developer hooks (designer API /api/wheel/ram...) ----------

        /// <summary>The RAM drive as the plugin sees it, and the upload waits.</summary>
        public object RamInfo() => new
        {
            on = S.ScreenRamDrive, preload = S.PreloadRotation, used = ram.Used, data = ram.DataBytes, files = ram.Count,
            budget = ScreenRam.Budget, overhead = ScreenRam.FileOverhead,
            waits = new { arm = ScreenRam.ArmMs, packet = ScreenRam.PacketMs, done = ScreenRam.DoneMs }, status = RamStatus,
        };

        /// <summary>Upload waits for this session (tuning on the wheel).</summary>
        public void RamWaits(int? arm, int? packet, int? done)
        {
            if (arm.HasValue) ScreenRam.ArmMs = Math.Max(0, arm.Value);
            if (packet.HasValue) ScreenRam.PacketMs = Math.Max(0, packet.Value);
            if (done.HasValue) ScreenRam.DoneMs = Math.Max(0, done.Value);
        }

        /// <summary>The budget (KB, accounted) and the per-file overhead (bytes) for this session (tuning on the wheel).</summary>
        public void RamBudget(int? budgetKb, int? overheadBytes)
        {
            if (overheadBytes.HasValue) ScreenRam.FileOverhead = Math.Max(0, overheadBytes.Value);
            if (budgetKb.HasValue) ScreenRam.Budget = Math.Max(16, Math.Min(budgetKb.Value, 1024)) * 1024;
            SimHub.Logging.Current.Info($"[FXProRpmSync] USB mode: screen RAM budget {ScreenRam.Budget / 1024} KB, {ScreenRam.FileOverhead} B per file (this session)");
        }

        /// <summary>Deletes everything the plugin put on the screen; the dash is shown (and loaded) again.</summary>
        public void RamClear() { ramClear = true; Wake(); }

        private void ClearRam()
        {
            var names = (S.ScreenRam?.Files.Keys ?? Enumerable.Empty<string>()).ToList();
            // first back to command mode, whatever state an upload left the screen in (a screen swallowing commands would take none
            // of the deletes), then each file deleted with the screen's wait
            Held(() => { ram.Unstick(screen, null); foreach (var n in names) ram.Delete(screen, n); });
            ram.Forget();
            plugin.SaveSettings();
            screenKey = null;
            RamStatus = $"Deleted {names.Count} files from the screen's RAM.";
        }

        // what the current frame's lights are made from (SendLeds also runs while the screen waits for its pacing)
        private UsbSettings frameS;
        private DashValues frameV;
        private bool frameSource, frameTesting, frameSleeping;

        private void SendLeds(double now)
        {
            var s = frameS; var v = frameV; bool source = frameSource, testing = frameTesting;
            if (s == null || v == null) return;
            if (leds != null && now - lastLed >= 1.0 / 30)
            {
                lastLed = now;
                LedColor[] frame = null;
                if (TestingLeds) { frame = Volatile.Read(ref testLeds); LightsState = "test frame"; }
                else if (frameSleeping) { frame = new LedColor[engine.Count]; LightsState = "off (sleeping)"; }
                else if (scenarioRun != null) { var run = scenarioRun; frame = run.Frame(now, reverseRev); LightsState = "scenario: " + run.Scenario.Title; }
                else if (LightsPreviewNow is LightsPreview pv && LightsPreviewAllowed)
                {
                    // the Lights tab's "Preview as": the page's simulated values and state through this wheel's own lights
                    frame = engine.Render(lights, pv.Values, null, now, reverseRev, pv.Moment);
                    LightsState = "preview · " + CarStateTracker.Name(pv.Moment.State).ToLowerInvariant();
                }
                else if (s.LightsFrom == LightsSource.AtsrHub && !testing)
                {
                    if (ExternalFresh) { frame = Volatile.Read(ref external); LightsState = "ATSR-Hub"; }
                    else LightsState = "no data from ATSR-Hub" + (string.IsNullOrEmpty(s.AtsrDevice) ? " (no device picked)" : " for \"" + s.AtsrDevice + "\"") + ", showing the built-in lights";
                }
                else if (s.LightsFrom == LightsSource.SimHubDevice && !testing)
                {
                    if (DeviceFresh) { frame = Volatile.Read(ref device); LightsState = "SimHub device"; }
                    else LightsState = "no data from SimHub's device \"FX Pro wheel (USB mode)\" (add it in SimHub > Devices), showing the built-in lights";
                }
                else LightsState = testing && s.LightsFrom != LightsSource.BuiltIn ? "built-in (test)" : "built-in";
                // lights drawn by another program: a car alongside still shows (the preset's spotter alerts only)
                if (frame != null && frame.Length == engine.Count && !testing && !TestingLeds && !frameSleeping && scenarioRun == null && s.SpotterOverExternal && s.LightsFrom != LightsSource.BuiltIn)
                {
                    var over = engine.OverlaySpotter(frame, lights, v, now);
                    if (!ReferenceEquals(over, frame)) { frame = over; LightsState += " + spotter"; }
                }
                if (frame == null || frame.Length != engine.Count)
                {
                    var st = carState.Update(v, now);
                    var moment = LightMoment.Of(st, carState.Progress(now), plugin.CarLimiterFor(plugin.DashCarKey));
                    if (extras == null)
                    {
                        extras = new RevExtrasState(() => plugin.Settings.Usb.PitSpeeds ?? (plugin.Settings.Usb.PitSpeeds = new Dictionary<string, double>()),
                                                    learned => plugin.Settings.Usb.PitSpeeds = learned);
                        extras.PitSpeedLearned += () => plugin.SaveSettings();
                    }
                    moment.Extras = extras.Update(v, now, plugin.DashCarKey, plugin.LaunchFor(plugin.DashCarKey));
                    frame = engine.Render(lights, v, source && !testing && !demoOn ? plugin.CurrentLightsLayout : null, now, reverseRev, moment);
                    LightsState += " · " + CarStateTracker.Name(moment.State).ToLowerInvariant();
                }
                if (!frameSleeping && !TestingLeds) frame = LoadingOverlay(frame);
                if (s.PressLights && !frameSleeping && !TestingLeds) frame = PressOverlay(frame, s);
                // every frame passes here (presets, ATSR-Hub, alerts, idle, tests, the API), so the ceiling holds for all
                byte ceiling = s.LedCeilingNow(plugin.NightActive);
                leds.Send(frame, ceiling);
                LastFrame = frame;
                ScreenMirror.Leds(model.HasScreen ? frame : null);
            }
        }

        /// <summary>The buttons held now lit in the press colour, over whatever the frame shows (a copy).</summary>
        private LedColor[] PressOverlay(LedColor[] frame, UsbSettings s)
        {
            ulong down = plugin.Buttons?.Down ?? 0;
            var map = s.ButtonLeds;
            if (down == 0 || map == null || map.Count == 0) return frame;
            var (r, g, b) = LightEngine.Rgb(s.PressColor);
            var copy = (LedColor[])frame.Clone();
            foreach (var kv in map)
                if (kv.Key >= 1 && kv.Key <= 64 && (down >> (kv.Key - 1) & 1) != 0 && kv.Value >= 0 && kv.Value < copy.Length)
                    copy[kv.Value] = new LedColor(r, g, b, 90);
            return copy;
        }

        /// <summary>Gives the screen back (stock dash) and the LEDs (SimPro's colours).</summary>
        private void Deactivate(bool quiet = false)
        {
            if (fx != null)
            {
                try { leds?.Disable(); } catch { }
                try { fx.Dispose(); } catch { }
                fx = null; leds = null; demo = null; LastFrame = null;
                if (!quiet) SimHub.Logging.Current.Info("[FXProRpmSync] USB mode released the FX");
                return;
            }
            if (neo != null)
            {
                try { leds?.Disable(); } catch { }
                neo.Dispose();
                neo = null; leds = null; demo = null; LastFrame = null;
                if (!quiet) SimHub.Logging.Current.Info("[FXProRpmSync] USB mode released the GT Neo");
                return;
            }
            if (conn == null) return;
            try { leds?.Disable(); } catch { }
            try { screen?.Release(); } catch { }
            try { conn.WriteRam(FxConnection.Ctrl + 0x160, BitConverter.GetBytes(0u)); } catch { }
            screen?.Dispose();
            try { conn.Dispose(); } catch { }
            conn = null; screen = null; leds = null; renderer = null; dash = null; demo = null; saver = null; screenKey = null; dimmed = false;
            shownPage = null; WheelPage = null;
            LastFrame = null;
            ScreenMirror.Held(false); ScreenMirror.Leds(null);
            if (!quiet) SimHub.Logging.Current.Info("[FXProRpmSync] USB mode released the wheel");
        }

        public void Dispose()
        {
            stop = true;
            wake.Set();
            thread.Join(3000);
            rearmThread.Join(1000);
        }
    }
}
