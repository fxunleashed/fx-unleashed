using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace User.FXProRpmSync
{
    /// <summary>
    /// The FX Pro's firmware tools on the Wheel tab: the screen's picture memory (RAM drive) on and off by a header-only
    /// upload (ScreenFlasher), as one guided flow: send (~10 s), the user watches the screen's own check and says what it
    /// showed, power-cycles the wheel (the plugin notices: UsbController.ExpectPowerCycle), then the safe screen check
    /// (ScreenCheckPanel) confirms the result and sets the picture-memory switch. Also screen recovery (a screen without
    /// pages after an upload: find its speed, put the stock header back; FXProDashes docs/screen-images.md, the 2026-09-30
    /// runbook), and the wheel app's update mode for a SimPro reinstall (FXProDashes tools/usb/boot-mode.ps1).
    /// </summary>
    internal sealed class FirmwareCard : ContentControl
    {
        private readonly FXProRpmSyncPlugin plugin;
        private UsbSettings S => plugin.Settings.Usb;
        private UsbController Usb => plugin.Usb;

        private readonly TextBlock memState, simproState, recoverSpeedText, fullState;
        private readonly CheckBox ack;
        private readonly Button turnOn, turnOff, recover, updateMode, addFull, writeFull, getFull, repair;
        // the repair run: the whole image, then picture memory, with one question at the start
        private bool repairChain;
        private Action afterPower;
        private int repairSpeed = 512000;
        private readonly Button[] pings;
        private readonly Expander recovery;
        private volatile bool busy;
        private int recoverSpeed = 9600;

        // the guided flow
        private enum Step { None, Sending, Watching, PowerCycle, Checking, Done, Failed, Message }
        private Step step = Step.None;
        private string flowMode;                 // "ramfs", "stock" or "full"
        private ManualResetEvent answered;
        private volatile bool answeredOk;
        private DateTime backAt;
        private bool keptPowerShown;
        private readonly Border stepBox;
        private readonly TextBlock stepNo, stepTitle, stepText, stepStatus;
        private readonly ProgressBar progress;
        private readonly WrapPanel stepButtons;
        private readonly ScreenCheckPanel afterCheck;

        /// <summary>Written to the wheel's marker word after a confirmed upload; only a power loss clears it (UsbController.ExpectPowerCycle).</summary>
        private const int PowerToken = 0x5A;

        private const string SimProExe = @"C:\Program Files (x86)\SIMAGIC\Simpro3\bin\simpro3.exe";
        private static readonly string SimProWheelFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            @"SIMAGIC\Simpro3\firmware\wheel\fx_pro\FXPro_App-V1.3.11.0-00000000.sfu");
        private const string StockWheelSha = "16dd09cf2e76d6ee34e2c16d7aa2b6c2f3ae407a2b909298fee98a46248eb6cf";

        private static string AckText => Legal.FirmwareWarning + "\n\nThe screen's picture memory: the plugin rewrites only the first " +
            "128 KB of the screen's image (its header), never the rest. The screen checks its whole image afterwards and shows " +
            "\"Update Successed\" or \"Update Failed\". After a failed one the screen shows no dash until the right header is " +
            "put back (Screen recovery, below). Turning it off puts Simagic's header back byte for byte.";

        public FirmwareCard(FXProRpmSyncPlugin plugin)
        {
            this.plugin = plugin;
            var body = new StackPanel();
            body.Children.Add(Theme.Eyebrow("Firmware", Theme.Red));
            body.Children.Add(Theme.Title("Screen memory and recovery", 18));

            // ----- the RAM drive -----
            body.Children.Add(Theme.Note("Picture memory lets the plugin keep dash backgrounds and pictures in the screen itself and swap them " +
                "instantly, instead of drawing them piece by piece. Turning it on or off takes about a minute: 10 seconds to send, the screen's " +
                "own check, a power cycle of the wheel, then a quick check of the screen. Wheel on the base, USB plugged in, no game running. " +
                "Not sure whether yours already has it? Use \"Check my screen\" in the card above.", new Thickness(0, 6, 0, 8)));
            memState = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text, Margin = new Thickness(0, 0, 0, 8) };
            body.Children.Add(memState);
            body.Children.Add(new Expander
            {
                Header = new TextBlock { Text = "Before you start: the risks", Foreground = Theme.Text2 },
                Content = Legal.Block(AckText),
                Margin = new Thickness(0, 0, 0, 6),
            });
            ack = Theme.Switch("I've read the risks and want to go ahead", S.ScreenFirmwareAck == Legal.Hash(AckText), v =>
            {
                S.ScreenFirmwareAck = v ? Legal.Hash(AckText) : null;
                plugin.SaveSettings();
                Refresh();
            });
            body.Children.Add(ack);
            var memButtons = new WrapPanel { Margin = new Thickness(0, 8, 0, 0) };
            turnOn = Theme.Btn("Turn picture memory on", () => Flash("ramfs", 512000), primary: true);
            turnOff = Theme.Btn("Turn it off (Simagic's header)", () => Flash("stock", 512000));
            memButtons.Children.Add(turnOn);
            memButtons.Children.Add(turnOff);
            body.Children.Add(memButtons);

            // ----- the step box: one step at a time, big and plain -----
            stepNo = new TextBlock { FontFamily = Theme.Display, FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = Theme.Red };
            stepTitle = new TextBlock { FontFamily = Theme.Display, FontSize = 22, FontWeight = FontWeights.Bold, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) };
            stepText = new TextBlock { FontSize = 14.5, Foreground = Theme.Text, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0), LineHeight = 21 };
            stepStatus = new TextBlock { FontSize = 13, Foreground = Theme.Text2, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
            progress = new ProgressBar { Height = 8, Maximum = 1, Margin = new Thickness(0, 12, 0, 0), Visibility = Visibility.Collapsed };
            stepButtons = new WrapPanel { Margin = new Thickness(0, 12, 0, 0) };
            afterCheck = new ScreenCheckPanel(plugin, button: false);
            afterCheck.Answered += CheckAnswered;
            var stepInner = new StackPanel();
            foreach (UIElement e in new UIElement[] { stepNo, stepTitle, stepText, progress, stepStatus, stepButtons, afterCheck }) stepInner.Children.Add(e);
            stepBox = new Border
            {
                BorderThickness = new Thickness(2), CornerRadius = new CornerRadius(10), Padding = new Thickness(20, 16, 20, 18),
                Margin = new Thickness(0, 14, 0, 4), Child = stepInner, Visibility = Visibility.Collapsed,
            };
            body.Children.Add(stepBox);

            // ----- screen recovery -----
            var rec = new StackPanel();
            rec.Children.Add(Theme.Note("For a screen that stays white, shows \"Data ERROR!\" or no dash after an upload, while the wheel itself " +
                "(buttons, lights) works. It puts Simagic's header back.", new Thickness(0, 4, 0, 8)));
            rec.Children.Add(Theme.Note("The quick way: the plugin does every step below for you. It gets Simagic's 1.3.11 screen image, writes the whole of it " +
                "(about 11 minutes), then turns picture memory on. Use it for a screen that shows no dash after an upload, and for one that answers " +
                "\"Update Failed\" to picture memory.", new Thickness(0, 0, 0, 6)));
            var repairRow = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            repair = Theme.Btn("Repair the screen for me", () => Repair(true), primary: true);
            repairRow.Children.Add(repair);
            rec.Children.Add(repairRow);
            rec.Children.Add(Theme.Note("Or step by step:", new Thickness(0, 0, 0, 6)));
            rec.Children.Add(StepLine("1", "Switch the base off and unplug the wheel's USB for a few seconds, then start it again (base on, USB in)."));
            rec.Children.Add(StepLine("2", "Find the speed the screen listens at: try each. The right one turns the screen red and dips its backlight for 4 seconds."));
            var pingRow = new WrapPanel { Margin = new Thickness(36, 0, 0, 8) };
            pings = ScreenFlasher.Speeds.Select(b => Theme.Btn("Try " + b, () => Ping(b))).ToArray();
            foreach (var p in pings) pingRow.Children.Add(p);
            rec.Children.Add(pingRow);
            rec.Children.Add(StepLine("3", "Pick the speed that turned it red, then put the header back. A screen without its dash usually listens at 9600."));
            var pick = Theme.Segmented(ScreenFlasher.Speeds.Select(b => b.ToString()).ToArray(), Array.IndexOf(ScreenFlasher.Speeds, recoverSpeed),
                i => { recoverSpeed = ScreenFlasher.Speeds[i]; Refresh(); }, out _);
            pick.Margin = new Thickness(36, 0, 0, 8);
            rec.Children.Add(pick);
            recoverSpeedText = Theme.Note("", new Thickness(36, 0, 0, 6));
            rec.Children.Add(recoverSpeedText);
            var recRow = new WrapPanel { Margin = new Thickness(36, 0, 0, 8) };
            recover = Theme.Btn("Put Simagic's header back", () => Flash("stock", recoverSpeed));
            recRow.Children.Add(recover);
            rec.Children.Add(recRow);
            rec.Children.Add(StepLine("4", "The steps above then guide you: watch the screen, power-cycle the wheel, check the screen."));

            // ----- the whole image: support only (a screen whose image isn't the recorded one) -----
            var full = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            full.Children.Add(new TextBlock { Text = "Whole screen image", FontFamily = Theme.Display, FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Theme.Text });
            full.Children.Add(Theme.Note("For a screen that answers \"Update Failed\" to every " +
                "picture-memory upload: its image isn't the one the plugin's header is made for. This writes Simagic's whole 1.3.11 screen image, the one " +
                "the header is made for: about 11 minutes (22 at 115200). Afterwards, picture memory is turned on as usual. It is also the recovery if this " +
                "upload itself is interrupted: power-cycle the wheel, find the speed (step 2), pick it (step 3) and write the whole image again.",
                new Thickness(0, 4, 0, 8)));
            fullState = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text, Margin = new Thickness(0, 0, 0, 8) };
            full.Children.Add(fullState);
            var fullRow = new WrapPanel();
            getFull = Theme.Btn("Download the screen image", () => GetFullImage(null));
            fullRow.Children.Add(getFull);
            addFull = Theme.Btn("Add it from a file...", AddFullImage);
            writeFull = Theme.Btn("Write the whole image", () => Flash("full", recoverSpeed));
            fullRow.Children.Add(addFull);
            fullRow.Children.Add(writeFull);
            full.Children.Add(fullRow);
            rec.Children.Add(new Border { BorderBrush = Theme.Line, BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(36, 6, 0, 0), Child = full });
            recovery = new Expander
            {
                Header = new TextBlock { Text = "Screen recovery", FontFamily = Theme.Display, FontSize = 15 },
                Content = rec, Margin = new Thickness(0, 10, 0, 0),
            };
            body.Children.Add(recovery);

            // ----- the firmware: update mode for a SimPro flash -----
            var wh = new StackPanel();
            wh.Children.Add(Theme.Note("For a wheel whose firmware misbehaves, or to go back to Simagic's stock firmware: flash Simagic's original with SimPro (Settings > Update > Manual Firmware Flash). " +
                "If SimPro can't start the flash (it sits at 0% or doesn't find the wheel), put the wheel in update mode first.", new Thickness(0, 4, 0, 8)));
            simproState = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text, Margin = new Thickness(0, 0, 0, 8) };
            wh.Children.Add(simproState);
            wh.Children.Add(StepLine("1", "Check the line above: SimPro's firmware folder must have Simagic's own 1.3.11 file: that is the file you flash to go back to stock."));
            wh.Children.Add(StepLine("2", "Put the wheel in update mode. It restarts into its updater and stays there, even after a power cycle, until SimPro finishes an install. Its screen and lights stop until then; the base keeps working."));
            var whRow = new WrapPanel { Margin = new Thickness(36, 0, 0, 8) };
            updateMode = Theme.Btn("Put the wheel in update mode", EnterUpdateMode);
            whRow.Children.Add(updateMode);
            whRow.Children.Add(Theme.Btn("Open SimPro", () => { try { Process.Start(SimProExe); } catch (Exception e) { MessageBox.Show("Couldn't start SimPro: " + e.Message); } }));
            wh.Children.Add(whRow);
            wh.Children.Add(StepLine("3", "In SimPro (started directly, as this button does), open Settings > Update, scroll to Manual Firmware Flash, press Flash on the FX PRO row and select Simagic's 1.3.11 file from that folder. Don't unplug or switch off until it's done."));
            wh.Children.Add(StepLine("4", "If it sits at 0%, close SimPro completely and open it again with the wheel already in update mode, then flash again."));
            body.Children.Add(new Expander
            {
                Header = new TextBlock { Text = "Wheel firmware recovery", FontFamily = Theme.Display, FontSize = 15 },
                Content = wh, Margin = new Thickness(0, 6, 0, 0),
            });

            Content = Theme.CardBox(body);
            Refresh();
        }

        private static FrameworkElement StepLine(string n, string text)
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var num = new TextBlock { Text = n + ".", Width = 36, Foreground = Theme.Red, FontFamily = Theme.Display, FontWeight = FontWeights.Bold };
            DockPanel.SetDock(num, Dock.Left);
            row.Children.Add(num);
            row.Children.Add(new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text2 });
            return row;
        }

        private bool FlowActive => step == Step.Sending || step == Step.Watching || step == Step.PowerCycle || step == Step.Checking;

        /// <summary>Called by the Wheel tab's refresh timer.</summary>
        public void Refresh()
        {
            var u = Usb;
            var img = ScreenFlasher.Choose(u, S, out var refusal);
            bool? on = ScreenFlasher.RamDriveOn(S);
            var last = S.ScreenFlashes?.LastOrDefault();
            memState.Text = (on == true ? "Picture memory is on" : on == false ? "Picture memory is off (Simagic's header)"
                    : last.Result == "failed" ? "The last upload failed: use Screen recovery below"
                    : "The last upload wasn't finished: check the screen in the card above, or use Screen recovery if it has no dash")
                + (last != null ? $"  ·  last change {last.When:d MMM HH:mm}" : "")
                + (refusal != null ? "\n" + refusal : img != null ? $"\nScreen image: {img.Id}" : "");
            bool can = !busy && !FlowActive && img != null && ack.IsChecked == true && ScreenFlasher.InProgress == null;
            turnOn.IsEnabled = can && on != true;
            turnOff.IsEnabled = can && on != false;
            recover.IsEnabled = can;
            bool hasFull = img != null && img.HasFullImage;
            fullState.Text = img == null ? "" : hasFull ? $"✓ Screen image {img.Id} is on this PC, checked byte for byte." : "The screen image isn't on this PC yet (9 MB download).";
            fullState.Visibility = fullState.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            addFull.IsEnabled = !busy && !FlowActive && img != null;
            getFull.IsEnabled = !busy && !FlowActive && img != null && !hasFull;
            repair.IsEnabled = can;
            writeFull.IsEnabled = can && hasFull;
            foreach (var p in pings) p.IsEnabled = !busy && !FlowActive && img != null;
            recoverSpeedText.Text = recoverSpeed == 9600 ? "At 9600 the plugin wakes the screen's updater first (com_star), as in the runbook; the data then goes at full speed."
                : recoverSpeed == 115200 ? "At 115200 the upload is slower (about 20 s)." : "The normal speed: for a screen whose dash still works.";

            string simpro = SimProFileState();
            simproState.Text = (u?.WheelFound == true && u.InUpdateMode ? "The wheel is in update mode now: flash Simagic's 1.3.11 in SimPro (Settings > Update > Manual Firmware Flash).\n" : "") + simpro;
            updateMode.IsEnabled = !busy && !FlowActive && u?.WheelFound == true && !u.InUpdateMode;
            PollPowerCycle();
        }

        private DateTime checkedStamp;
        private string checkedState;

        /// <summary>Whether SimPro's 1.3.11 wheel file is Simagic's (hashed again only when the file changes).</summary>
        private string SimProFileState()
        {
            try
            {
                if (!File.Exists(SimProWheelFile)) return "SimPro's wheel file wasn't found (is SimPro 3 installed?).";
                var stamp = File.GetLastWriteTimeUtc(SimProWheelFile);
                if (stamp == checkedStamp && checkedState != null) return checkedState;
                bool stock;
                using (var sha = SHA256.Create()) using (var f = File.OpenRead(SimProWheelFile))
                    stock = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant() == StockWheelSha;
                checkedStamp = stamp;
                return checkedState = stock ? "✓ SimPro's folder has Simagic's stock 1.3.11 file: flash this one to go back to stock."
                    : "✗ the 1.3.11 file in SimPro's folder isn't Simagic's stock file: don't flash it to go back to stock.";
            }
            catch (Exception e) { return "Couldn't check SimPro's wheel file: " + e.Message; }
        }

        private bool Confirm(string text) =>
            MessageBox.Show(text, "FX Pro", MessageBoxButton.OKCancel, MessageBoxImage.Warning) == MessageBoxResult.OK;

        /// <summary>Runs `work` with the wheel lent by USB mode, off the UI thread; `failed` gets the error on the UI thread.</summary>
        private void Run(string reason, Action<string> work, Action<string> failed = null, Action then = null)
        {
            if (busy || Usb == null) return;
            busy = true;
            Refresh();
            Task.Run(() =>
            {
                string error = null;
                try
                {
                    using (var lend = Usb.Lend(reason))
                    {
                        if (lend == null) throw new Exception("USB mode didn't let go of the wheel.");
                        var path = FxUsb.FindPath() ?? throw new Exception("The wheel isn't connected over USB.");
                        work(path);
                    }
                }
                catch (Exception e) { error = e.Message; SimHub.Logging.Current.Error("[FXProRpmSync] firmware tool: " + e); }
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    if (error != null)
                    {
                        if (failed != null) failed(error);
                        else ShowStep(Step.Message, "", "Stopped", error + " Leave the wheel as it is; a power cycle and Screen recovery put the screen right.", Theme.Amber);
                    }
                    Refresh();
                    if (error == null) then?.Invoke();
                }));
            });
        }

        // ---------- the step box ----------

        private void ShowStep(Step s, string number, string title, string text, Brush edge, params Button[] buttons)
        {
            step = s;
            stepBox.Visibility = Visibility.Visible;
            stepBox.BorderBrush = edge;
            stepBox.Background = edge == Theme.Red ? Theme.RedWash : Theme.Raised;
            stepNo.Text = number;
            stepNo.Visibility = string.IsNullOrEmpty(number) ? Visibility.Collapsed : Visibility.Visible;
            stepTitle.Text = title;
            stepText.Text = text;
            Status("");
            progress.Visibility = Visibility.Collapsed;
            stepButtons.Children.Clear();
            foreach (var b in buttons) { b.Margin = new Thickness(0, 0, 10, 6); stepButtons.Children.Add(b); }
            stepButtons.Visibility = buttons.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
            if (s != Step.Checking) afterCheck.Clear();
            Refresh();
        }

        private void Status(string text)
        {
            stepStatus.Text = text ?? "";
            stepStatus.Visibility = string.IsNullOrEmpty(text) ? Visibility.Collapsed : Visibility.Visible;
        }

        private void CloseStep() { step = Step.None; stepBox.Visibility = Visibility.Collapsed; afterCheck.Clear(); Refresh(); }
        private Button CloseButton() => Theme.Btn("Close", CloseStep);

        private void Ping(int baud)
        {
            ShowStep(Step.Message, "", $"Trying {baud}", "Watch the screen: the right speed turns it red and dips the backlight for 4 seconds.", Theme.Line2);
            Run("Testing the screen's speed", path =>
            {
                ScreenFlasher.Ping(path, baud);
                Dispatcher.BeginInvoke(new Action(() => ShowStep(Step.Message, "", $"Tried {baud}",
                    "Did the screen turn red? Then that's its speed: pick it in step 3 below. Nothing? Try the next speed.", Theme.Line2, CloseButton())));
            });
        }

        private void Flash(string mode, int screenAt, bool confirmed = false)
        {
            var img = ScreenFlasher.Choose(Usb, S, out var refusal);
            if (img == null) { ShowStep(Step.Message, "", "Not sent", refusal, Theme.Amber, CloseButton()); return; }
            byte[] block;
            try { block = mode == "full" ? img.LoadFull() : img.Build(mode); }
            catch (Exception e) { ShowStep(Step.Message, "", "Not sent", e.Message, Theme.Amber, CloseButton()); return; }
            // What the screen says it is, where the wheel lets the plugin hear it (patch build 10+). A header only passes the
            // screen's own check when everything else on the screen is the recorded image: on a screen that reports another
            // model or firmware it ends in "Update Failed", so it isn't sent. The whole image puts the screen on the
            // recorded one first.
            ScreenIdentity screen = null;
            try { screen = Usb?.AskScreenIdentity(); } catch { }
            string mismatch = img.Mismatch(screen);
            if (mode != "full" && mismatch != null)
            {
                ScreenFlasher.Record(S, img, mode, "refused", screen);
                plugin.SaveSettings();
                if (recovery != null) recovery.IsExpanded = true;
                ShowStep(Step.Message, "", "Not sent: this screen needs the whole image first",
                    $"The screen was asked what it is, and it isn't on the image this header belongs to: {mismatch}. " +
                    "A header sent to it would end in \"Update Failed\" and change nothing. Nothing was sent.\n\n" +
                    $"What to do: the screen needs Simagic's whole {img.Id} image first (about 11 minutes); then picture memory turns on. " +
                    "\"Repair the screen for me\" does both in one run and asks once before it starts.",
                    Theme.Amber, Theme.Btn("Repair the screen for me", () => Repair(false), primary: true), CloseButton());
                repairChain = false;
                return;
            }
            if (confirmed) { }
            else if (mode == "full") { if (!ConfirmFull(img, screenAt)) return; }
            else
            {
            string what = mode == "ramfs" ? "turn the screen's picture memory on" : "put Simagic's header back on the screen (picture memory off)";
            if (!Confirm($"This will {what} (screen image {img.Id}).\n\n" +
                         "What happens:\n" +
                         "1. The plugin sends the screen's new header (about 10 seconds).\n" +
                         "2. You watch the wheel's screen: it checks itself, then restarts into its dash if it worked (its \"Update Successed\" flashes by too fast to see), or stops on \"Update Failed\". You say which.\n" +
                         "3. You power-cycle the wheel: base off AND USB unplugged for 5 seconds, then both back.\n" +
                         "4. The plugin checks the screen (a green card in the middle of red means picture memory is on, a solid red screen means it's off) and tells you the result.\n\n" +
                         "Wheel on the base, USB plugged in, no game running. Don't unplug or switch off before step 3. Go ahead?")) return;
            }

            // From now on the screen's picture memory is unknown: nothing may use it until the check at the end says so,
            // and whatever was in it is gone (the screen restarts after the upload).
            ScreenFlasher.Record(S, img, mode, "sent", screen);
            S.ScreenRamDrive = false;
            Usb?.CancelPowerCycle();
            Usb?.ForgetScreenFiles();
            Usb?.SettingsChanged();
            plugin.SaveSettings();

            flowMode = mode;
            answeredOk = false;
            keptPowerShown = false;
            answered = new ManualResetEvent(false);
            var hold = answered;
            if (mode == "full")
                ShowStep(Step.Sending, "STEP 1 OF 4", "Writing the whole screen image",
                    $"About {(screenAt == 115200 ? 22 : 11)} minutes. The screen shows red \"USART Update\" text with its own progress. Until it's done: " +
                    "don't unplug the wheel, don't switch the base off, keep SimHub open and don't change the game in SimHub. The PC is kept awake meanwhile.", Theme.Red);
            else
                ShowStep(Step.Sending, "STEP 1 OF 4", "Sending the screen's header",
                    "About 10 seconds. Don't unplug the wheel or switch the base off.", Theme.Red);
            progress.Visibility = Visibility.Visible;
            progress.Value = 0;
            Run("Updating the screen", path =>
            {
                ScreenFlasher.Upload(path, block, screenAt, (t, f) => Dispatcher.BeginInvoke(new Action(() =>
                {
                    if (f >= 1 && step == Step.Sending) ShowWatching();
                    else if (step == Step.Sending) { progress.Value = f; Status(t); }
                })), hold, mode == "full" ? img : null);
                // a confirmed upload: mark the wheel so the plugin can tell a real power cycle from a USB replug
                if (answeredOk)
                {
                    using (var c = new FxConnection(path)) c.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes((uint)PowerToken));
                    Usb.ExpectPowerCycle(PowerToken);
                }
            }, error =>
            {
                if (mode == "full") recovery.IsExpanded = true;
                ShowStep(Step.Failed, "", "The upload stopped", error + "\n\n" + (mode == "full"
                    ? "If any of the image was sent, the screen's image is incomplete and it will show no dash; writing the whole image again puts it right. " +
                      "Power-cycle the wheel (base off and USB unplugged for 5 seconds), then follow Screen recovery below (opened for you): find the speed, " +
                      "pick it, and press \"Write the whole image\"."
                    : "Leave the wheel as it is. If the screen has no dash after a power cycle, open Screen recovery below."), Theme.Amber, CloseButton());
            });
        }

        /// <summary>The whole image from support: checked byte for byte against the record, then kept in the plugin's folder.</summary>
        private void AddFullImage()
        {
            var dlg = new Microsoft.Win32.OpenFileDialog { Title = "The screen image file from FX Unleashed support", Filter = "Screen image from support (*.zip;*.tft)|*.zip;*.tft|All files (*.*)|*.*" };
            if (dlg.ShowDialog() != true) return;
            var file = dlg.FileName;
            ShowStep(Step.Message, "", "Checking the file...", "", Theme.Line2);
            busy = true;
            Refresh();
            Task.Run(() =>
            {
                var img = ScreenImage.ImportFull(file, out var error);
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    if (img == null) ShowStep(Step.Message, "", "Not added", error, Theme.Amber, CloseButton());
                    else
                    {
                        SimHub.Logging.Current.Info("[FXProRpmSync] screen: whole image " + img.Id + " added and checked");
                        ShowStep(Step.Message, "", "Screen image added",
                            $"It is Simagic's {img.Id} image, byte for byte. \"Write the whole image\" in Screen recovery is now available.", Theme.Green, CloseButton());
                    }
                    Refresh();
                }));
            });
        }

        /// <summary>The whole image fetched by the plugin (ScreenImage.FullUrl), checked as a picked file is; then `then`.</summary>
        private void GetFullImage(Action then)
        {
            var img = ScreenFlasher.Choose(Usb, S, out var refusal);
            if (img == null) { ShowStep(Step.Message, "", "Not started", refusal, Theme.Amber, CloseButton()); return; }
            if (busy) return;
            ShowStep(Step.Message, "", "Getting the screen image", $"Simagic's {img.Id} screen image, 9 MB. It's checked byte for byte before anything is sent to the wheel.", Theme.Line2);
            progress.Visibility = Visibility.Visible;
            progress.Value = 0;
            busy = true;
            Refresh();
            Task.Run(() =>
            {
                string error = img.DownloadFull(f => Dispatcher.BeginInvoke(new Action(() => progress.Value = f)));
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    busy = false;
                    progress.Visibility = Visibility.Collapsed;
                    if (error != null)
                    {
                        repairChain = false;
                        if (recovery != null) recovery.IsExpanded = true;
                        ShowStep(Step.Message, "", "The screen image wasn't downloaded",
                            error + " Nothing was sent to the wheel.\n\nTry again, or ask for the file on the Discord and add it with \"Add it from a file...\" (Screen recovery, below).",
                            Theme.Amber, Theme.Btn("Try again", () => GetFullImage(then), primary: true), CloseButton());
                    }
                    else
                    {
                        SimHub.Logging.Current.Info("[FXProRpmSync] screen: whole image " + img.Id + " downloaded and checked");
                        if (then != null) { step = Step.None; then(); }
                        else ShowStep(Step.Message, "", "Screen image ready", $"It is Simagic's {img.Id} image, byte for byte.", Theme.Green, CloseButton());
                    }
                    Refresh();
                }));
            });
        }

        /// <summary>
        /// The whole route in one run, with one question at the start: get the image if it isn't here, a power cycle when the
        /// screen may be without its dash (`powerCycleFirst`: after a failed upload it listens at another speed only from
        /// power on), the screen's speed (asked of the screen on wheel patch build 10+, else the one picked in step 3), the
        /// whole image, and after its check picture memory (CheckAnswered).
        /// </summary>
        private void Repair(bool powerCycleFirst)
        {
            var img = ScreenFlasher.Choose(Usb, S, out var refusal);
            if (img == null) { ShowStep(Step.Message, "", "Not started", refusal, Theme.Amber, CloseButton()); return; }
            if (busy) { Status("One moment: the last step is still finishing. Press it again in a few seconds."); return; }
            if (ack.IsChecked != true)
            {
                ShowStep(Step.Message, "", "Tick the box first", "The repair writes to the screen: read the risks at the top of this card and tick the box, then press it again.", Theme.Amber, CloseButton());
                return;
            }
            if (!img.HasFullImage) { GetFullImage(() => Repair(powerCycleFirst)); return; }
            repairSpeed = powerCycleFirst ? recoverSpeed : 512000;
            if (!Confirm($"This repairs the screen in one run: it writes Simagic's WHOLE {img.Id} screen image (checked byte for byte), then turns picture memory on.\n\n" +
                         "What happens:\n" +
                         (powerCycleFirst ? "- You power-cycle the wheel (base off AND USB unplugged for 5 seconds). The plugin carries on when it's back.\n" : "") +
                         (powerCycleFirst ? $"- The image goes at the speed picked in Screen recovery step 3: {recoverSpeed} now (9600 is right for a screen without its dash; for one whose dash still shows, pick 512000 first).\n" : "- The image goes at the screen's normal speed (its dash still works).\n") +
                         "- The whole image is written: about 11 minutes. The screen shows only its own red update text.\n" +
                         "- You say what the screen did, power-cycle the wheel, and the plugin checks the screen.\n" +
                         "- Picture memory is turned on the same way (about a minute, one more power cycle).\n\n" +
                         "Until the steps say so: don't unplug the wheel or switch the base off, keep SimHub open, don't change the game in SimHub, no game running.\n\n" +
                         "If it's interrupted, the screen shows no dash (white) until this is run again: the wheel itself, the base and the screen's own settings aren't touched. " +
                         "Whatever image the screen has now is replaced for good. Go ahead?")) return;
            repairChain = true;
            SimHub.Logging.Current.Info("[FXProRpmSync] screen: repair started" + (powerCycleFirst ? " (power cycle first)" : ""));
            if (!powerCycleFirst) { RepairWrite(); return; }
            keptPowerShown = false;
            afterPower = RepairWrite;
            Run("Marking the wheel", path =>
            {
                using (var c = new FxConnection(path)) c.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes((uint)PowerToken));
                Usb.ExpectPowerCycle(PowerToken);
            }, error => { repairChain = false; afterPower = null; ShowStep(Step.Message, "", "Not started", error, Theme.Amber, CloseButton()); },
            () =>
            {
                ShowStep(Step.PowerCycle, "REPAIR", "Power-cycle the wheel",
                    "Switch the base OFF and unplug the wheel's USB cable. Wait 5 seconds. Then plug the USB back in and switch the base on.\n" +
                    "A screen without its dash only takes a new image from power on. The plugin carries on by itself when the wheel is back.",
                    Theme.Red, Theme.Btn("Skip: it was just power-cycled", () => { afterPower = null; Usb?.CancelPowerCycle(); step = Step.None; RepairWrite(); }));
                Status("Waiting for the wheel to switch off...");
                backAt = DateTime.MinValue;
            });
        }

        /// <summary>
        /// The repair's upload, on the two routes that have been run on a wheel: a screen whose dash still works takes the
        /// whole image at its normal 512000; one without its dash, after the power cycle, at the speed picked in Screen
        /// recovery step 3 (9600 unless changed, as in the runbook).
        /// </summary>
        private void RepairWrite()
        {
            Flash("full", repairSpeed, confirmed: true);
            if (step != Step.Sending) repairChain = false;
        }

        private bool ConfirmFull(ScreenImage img, int screenAt) => Confirm(
            $"This rewrites the screen's WHOLE image with Simagic's {img.Id} image (checked byte for byte).\n\n" +
            $"It takes about {(screenAt == 115200 ? 22 : 11)} minutes. While it runs the screen shows only its own red update text. " +
            "Until the steps say so:\n" +
            "  - don't unplug the wheel or switch the base off,\n" +
            "  - keep SimHub open, don't change the game in SimHub, don't let the PC shut down.\n\n" +
            "If it's interrupted anyway, the screen shows no dash (white) until the whole image is written again from Screen recovery: " +
            "the wheel itself, the base and the screen's own settings aren't touched. Whatever image the screen has now is replaced for good; " +
            "afterwards it has the same image as screens that take picture memory.\n\n" +
            "Then, as usual: watch the screen, power-cycle the wheel, and the plugin checks the screen. Go ahead?");

        private void ShowWatching()
        {
            ShowStep(Step.Watching, "STEP 2 OF 4", "Watch the wheel's screen",
                "It's checking its whole image now (up to a minute; the progress may sit at 100% meanwhile).\n" +
                "If it worked, the screen simply restarts into its dash. Its \"Update Successed\" message flashes by too fast to see: " +
                "that's normal, a restart into the dash means it passed.\n" +
                "If it didn't, it stops on \"Update Failed:check Error!\" and stays there. What happened?", Theme.Red,
                Theme.Btn("It restarted into the dash", () => Answer("ok"), primary: true),
                Theme.Btn("It stopped on \"Update Failed\" (or went white)", () => Answer("failed")));
        }

        private void Answer(string result)
        {
            ScreenFlasher.Answer(S, result);
            S.ScreenRamDrive = false; // set again by the check after the power cycle
            Usb?.SettingsChanged();
            plugin.SaveSettings();
            answeredOk = result == "ok";
            bool uploadDone = !busy; // answered after the upload stopped holding the screen (3 minutes): mark the wheel here
            answered?.Set();
            if (answeredOk && uploadDone)
                Run("Marking the wheel", path =>
                {
                    using (var c = new FxConnection(path)) c.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes((uint)PowerToken));
                    Usb.ExpectPowerCycle(PowerToken);
                });
            if (answeredOk) ShowPowerCycle(null);
            else if (flowMode == "full")
            {
                recovery.IsExpanded = true;
                ShowStep(Step.Failed, "", "The whole image didn't take",
                    "The screen found the image incomplete, so it shows no dash yet. It still takes the upload (its settings are kept apart from the " +
                    "image), and writing the whole image again puts it right. Power-cycle the wheel (base off and USB unplugged for 5 seconds), then follow " +
                    "Screen recovery below (opened for you): find the speed (usually 9600 now), pick it, and press \"Write the whole image\". " +
                    "If it fails twice, stop there and send support SimHub's log (SimHub\\Logs\\SimHub.txt).\n\n" +
                    "Or let the plugin do it: \"Repair the screen for me\" asks for the power cycle, finds the speed and writes the image again.",
                    Theme.Amber, Theme.Btn("Repair the screen for me", () => Repair(true), primary: true), CloseButton());
                repairChain = false;
            }
            else
            {
                recovery.IsExpanded = true;
                ShowStep(Step.Failed, "", "The screen needs Simagic's header back",
                    "Nothing is broken: the screen's image is intact, only its header doesn't match it, so the screen won't show a dash yet. " +
                    "Follow Screen recovery just below (opened for you): power-cycle the wheel, find the speed the screen listens at, then put the header back.\n\n" +
                    "A header that fails means this screen isn't on the image the header is made for. \"Repair the screen for me\" fixes that for good: " +
                    "it writes Simagic's whole 1.3.11 image (about 11 minutes), then turns picture memory on.",
                    Theme.Amber, Theme.Btn("Repair the screen for me", () => Repair(true), primary: true), CloseButton());
                repairChain = false;
            }
        }

        private void ShowPowerCycle(string note)
        {
            ShowStep(Step.PowerCycle, "STEP 3 OF 4", "Power-cycle the wheel",
                "Switch the base OFF and unplug the wheel's USB cable. Wait 5 seconds. Then plug the USB back in and switch the base on.\n" +
                "The screen only sets up its picture memory when it starts from power off. The plugin carries on by itself when the wheel is back.",
                Theme.Red, Theme.Btn("Skip: check the screen now", StartCheck));
            Status(note ?? "Waiting for the wheel to switch off...");
            backAt = DateTime.MinValue;
        }

        /// <summary>Step 3: wait for the power cycle (from the Wheel tab's refresh timer).</summary>
        private void PollPowerCycle()
        {
            if (step != Step.PowerCycle || busy) return;
            var u = Usb;
            if (u == null) return;
            int r = u.PowerCycleResult;
            if (r == 0) { Status(u.WheelFound ? "Waiting for the wheel to switch off..." : "Wheel off. Plug the USB back in and switch the base on."); return; }
            if (r == 2)
            {
                if (keptPowerShown) return;
                keptPowerShown = true;
                // the build query on reconnect cleared the token: mark the wheel again and keep waiting
                Run("Marking the wheel", path =>
                {
                    using (var c = new FxConnection(path)) c.WriteRam(FxUsb.MarkerWord, BitConverter.GetBytes((uint)PowerToken));
                    u.ExpectPowerCycle(PowerToken);
                    Dispatcher.BeginInvoke(new Action(() =>
                    {
                        keptPowerShown = false;
                        Status("The wheel came back but never lost power: the base kept it on. Switch the base OFF too (and unplug USB), then back on.");
                    }));
                });
                return;
            }
            // back after a power loss: give the screen a few seconds to start, and the plugin to find the wheel's build
            if (backAt == DateTime.MinValue) backAt = DateTime.UtcNow;
            Status("The wheel is back. Getting ready to check the screen...");
            if (DateTime.UtcNow - backAt > TimeSpan.FromSeconds(5) && u.WheelFound && u.SupportedApp && u.FirmwarePatched)
            {
                if (afterPower != null) { var next = afterPower; afterPower = null; u.CancelPowerCycle(); step = Step.None; next(); }
                else StartCheck();
            }
        }

        private void StartCheck()
        {
            Usb?.CancelPowerCycle();
            ShowStep(Step.Checking, "STEP 4 OF 4", "Checking the screen",
                flowMode == "ramfs" ? "Expect a green card on red: picture memory is on." : "Expect all red: picture memory is off.", Theme.Red);
            afterCheck.Run();
        }

        private void CheckAnswered(string result)
        {
            string expected = flowMode == "ramfs" ? "on" : "off";
            if (result == expected && flowMode == "full" && repairChain)
            {
                // (asked once, at the start of the repair)
                SimHub.Logging.Current.Info("[FXProRpmSync] screen: repair: the whole image is on, turning picture memory on");
                step = Step.None;
                Flash("ramfs", 512000, confirmed: true);
                if (step == Step.None || step == Step.Message) repairChain = false;   // (it didn't start: what it showed says why)
            }
            else if (result == expected && flowMode == "full")
                ShowStep(Step.Done, "", "Done: the screen has Simagic's 1.3.11 image",
                    "It is now the image the plugin's header is made for. To turn picture memory on, close this and press \"Turn picture memory on\" above " +
                    "(about a minute, as usual).", Theme.Green, CloseButton());
            else if (result == expected)
            {
                repairChain = false;
                ShowStep(Step.Done, "", flowMode == "ramfs" ? "Done: picture memory is on" : "Done: picture memory is off",
                    flowMode == "ramfs" ? "Your dashes and screensavers are now drawn from pictures kept in the screen. The first time each one shows it loads for a few seconds."
                                        : "The screen has Simagic's header again, byte for byte. Dashes are drawn with rectangles.", Theme.Green, CloseButton());
            }
            else if (result == "no-reply")
            {
                recovery.IsExpanded = true;
                ShowStep(Step.Failed, "", "The screen isn't responding",
                    "It doesn't take commands at the normal speed, which happens when it has no dash. Follow Screen recovery just below (opened for you).", Theme.Amber, CloseButton());
            }
            else
                ShowStep(Step.Done, "", flowMode == "ramfs" ? "The screen still has no picture memory" : "The screen still has picture memory",
                    "The upload didn't change it. Was the wheel fully powered off (base off and USB unplugged)? Check again, or run the steps once more.",
                    Theme.Amber, Theme.Btn("Check again", StartCheck, primary: true), CloseButton());
        }

        private void EnterUpdateMode()
        {
            if (!Confirm("The wheel restarts into its updater and stays there (even after a power cycle) until SimPro finishes an install. " +
                         "Its screen and lights stop until then; the base keeps working.\n\nThen: open SimPro and flash Simagic's 1.3.11 (Settings > Update > Manual Firmware Flash). Go ahead?")) return;
            ShowStep(Step.Message, "", "Putting the wheel in update mode...", "", Theme.Line2);
            Run("Putting the wheel in update mode", path =>
            {
                string err = FxUsb.EnterBootloader(path);
                if (err != null) throw new Exception(err);
                Thread.Sleep(3000);
                Dispatcher.BeginInvoke(new Action(() => ShowStep(Step.Message, "", "The wheel is in update mode",
                    "When it's back (a few seconds), open SimPro and flash Simagic's 1.3.11 (Settings > Update > Manual Firmware Flash).", Theme.Line2, CloseButton())));
            });
        }
    }
}
