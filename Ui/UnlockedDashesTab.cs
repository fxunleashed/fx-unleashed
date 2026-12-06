using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace User.FXProRpmSync
{
    /// <summary>
    /// Unlocked mode, dashes. Each car has a list of dashes it switches between (a button bound to the UsbNextDash
    /// action steps through it); cars without one use the default list. A list can mix the plugin's dashes and the
    /// wheel's own. Below: the library (your dashes and every wheel dash) with a live preview, the saved cars, and where
    /// the dash sits on the screen.
    /// </summary>
    public class UnlockedDashesTab : StackPanel
    {
        private readonly FXProRpmSyncPlugin plugin;
        private UsbSettings S => plugin.Settings.Usb;
        private UsbController Usb => plugin.Usb;

        private readonly ComboBox targetBox;
        private readonly StackPanel listPanel, carsList;
        private readonly WrapPanel customTiles, wheelTiles;
        private readonly Image previewImage = new Image { Stretch = Stretch.Uniform };
        private readonly Border demoChip;
        private readonly LiveDashPreview preview;
        private readonly TextBlock focusName, focusInfo, focusProblems, designerInfo;
        private readonly WrapPanel focusButtons;
        private readonly StackPanel focusRam = new StackPanel();
        private (List<DashDefinition>, bool) libraryStamp;
        private readonly Dictionary<string, (Border Tile, WrapPanel Badges)> tiles = new Dictionary<string, (Border, WrapPanel)>();

        /// <summary>The list being edited: null = the default one, else a car key.</summary>
        private string target;
        private bool targetChosen;
        private string focus; // a DashRef
        private string shownState;
        private bool loading;

        private readonly DispatcherTimer dashTimer = new DispatcherTimer(DispatcherPriority.Normal) { Interval = TimeSpan.FromMilliseconds(100) };
        private readonly DispatcherTimer slowTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        private readonly DispatcherTimer saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };

        public UnlockedDashesTab(FXProRpmSyncPlugin plugin)
        {
            this.plugin = plugin;
            // dash files dropped anywhere on the tab are imported (a panel only receives drops when it has a background)
            Background = Brushes.Transparent;
            AllowDrop = true;
            DragOver += (s, e) => { e.Effects = DroppedDashFiles(e).Any() ? DragDropEffects.Copy : DragDropEffects.None; e.Handled = true; };
            Drop += (s, e) => { var files = DroppedDashFiles(e).ToList(); e.Handled = true; if (files.Count > 0) ImportFiles(files); };
            preview = new LiveDashPreview(previewImage, () => plugin.Usb, d => S.RamFor(d.Id));

            // ----- The list -----
            var list = new StackPanel();
            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 14) };
            targetBox = new ComboBox { Width = 340, VerticalAlignment = VerticalAlignment.Center };
            targetBox.SelectionChanged += (s, e) =>
            {
                if (loading || !(targetBox.SelectedItem is ComboBoxItem i)) return;
                target = (string)i.Tag; targetChosen = true;
                Refresh(true);
            };
            var targetRow = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            targetRow.Children.Add(targetBox);
            var addCar = Theme.Btn("Add a car…", AddCar, icon: "");
            addCar.Margin = new Thickness(8, 0, 0, 0);
            targetRow.Children.Add(addCar);
            DockPanel.SetDock(targetRow, Dock.Right);
            head.Children.Add(targetRow);
            var headText = new StackPanel();
            headText.Children.Add(Theme.Eyebrow("Dashes"));
            headText.Children.Add(Theme.Title("What the screen shows", 20));
            head.Children.Add(headText);
            list.Children.Add(head);
            listPanel = new StackPanel();
            list.Children.Add(listPanel);
            var bindings = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            bindings.Children.Add(new Border { Height = 1, Background = Theme.Line, Margin = new Thickness(0, 0, 0, 14) });
            bindings.Children.Add(Theme.Eyebrow("Switch while driving"));
            bindings.Children.Add(new WheelButtonBinding(plugin, "next", "Next dash"));
            bindings.Children.Add(new WheelButtonBinding(plugin, "prev", "Previous dash"));
            bindings.Children.Add(new WheelButtonBinding(plugin, "pagenext", "Next page"));
            bindings.Children.Add(new WheelButtonBinding(plugin, "pageprev", "Previous page"));
            // dashes whose parts flip on their own (the AMR's fuel, lap times and tyres): Next / Previous page flip them
            // all; these flip one set each, the same buttons for every such dash
            var sets = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            sets.Children.Add(new TextBlock
            {
                Text = "Some dashes have parts that flip on their own (fuel, lap times, tyres). Next page flips them all; these flip one set each, for every dash that has them.",
                Foreground = Theme.Text3, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
            });
            for (int set = 1; set <= DashPages.MaxSets; set++)
            {
                sets.Children.Add(new WheelButtonBinding(plugin, "pagenext" + set, "Next page " + set));
                sets.Children.Add(new WheelButtonBinding(plugin, "pageprev" + set, "Previous page " + set));
            }
            bindings.Children.Add(new Expander { Header = "More sets of pages (dashes with parts that flip on their own)", Content = sets, Margin = new Thickness(0, 6, 0, 0) });
            var other = new StackPanel { Margin = new Thickness(0, 6, 0, 0) };
            other.Children.Add(Theme.Binding("Next dash", "UsbNextDash"));
            other.Children.Add(Theme.Binding("Previous dash", "UsbPreviousDash"));
            other.Children.Add(Theme.Binding("Next page", "UsbDashNextPage"));
            other.Children.Add(Theme.Binding("Previous page", "UsbDashPreviousPage"));
            for (int set = 1; set <= DashPages.MaxSets; set++)
            {
                other.Children.Add(Theme.Binding("Next page " + set, "UsbDashNextPage" + set));
                other.Children.Add(Theme.Binding("Previous page " + set, "UsbDashPreviousPage" + set));
            }
            bindings.Children.Add(new Expander { Header = "A keyboard key or another controller instead (through SimHub)", Content = other, Margin = new Thickness(0, 6, 0, 0) });
            list.Children.Add(bindings);
            Children.Add(Theme.CardBox(list));

            // ----- Library -----
            var lib = new StackPanel();
            var libHead = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            var tools = new StackPanel { Orientation = Orientation.Horizontal };
            tools.Children.Add(Theme.Btn("Import a file…", () => ImportFiles(null)));
            tools.Children.Add(Theme.Btn("Designer", () => OpenDesigner(null), icon: ""));
            tools.Children.Add(Theme.Btn("Folder", OpenDashFolder, icon: ""));
            tools.Children.Add(Theme.Btn("Reload", () => { DashCache.All(force: true); BuildLibrary(); Usb?.ReloadDashes(); }, icon: ""));
            foreach (Button b in tools.Children) b.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(tools, Dock.Right);
            libHead.Children.Add(tools);
            var libText = new StackPanel();
            libText.Children.Add(Theme.Eyebrow("Library"));
            libText.Children.Add(Theme.Title("Pick a dash", 20));
            libHead.Children.Add(libText);
            lib.Children.Add(libHead);

            var focusGrid = new Grid { Margin = new Thickness(0, 0, 0, 18) };
            focusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            focusGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            RenderOptions.SetBitmapScalingMode(previewImage, BitmapScalingMode.HighQuality);
            demoChip = new Border
            {
                Background = Theme.B("#CC000000"), CornerRadius = new CornerRadius(4), Padding = new Thickness(7, 2, 7, 3), Margin = new Thickness(8),
                HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
                Child = new TextBlock { Text = "DEMO LAP", FontFamily = Theme.Display, FontSize = 10.5, FontWeight = FontWeights.Bold, Foreground = Theme.Text2 },
            };
            var screen = new Grid();
            screen.Children.Add(previewImage);
            screen.Children.Add(demoChip);
            focusGrid.Children.Add(new Border
            {
                Width = 480, Height = 288, Background = Brushes.Black, CornerRadius = new CornerRadius(8), BorderBrush = Theme.Line2,
                BorderThickness = new Thickness(1), Margin = new Thickness(0, 0, 20, 0), Child = screen, ClipToBounds = true,
            });
            var info = new StackPanel();
            focusName = Theme.Title("", 22);
            info.Children.Add(focusName);
            focusInfo = Theme.Note("", new Thickness(0, 6, 0, 12));
            info.Children.Add(focusInfo);
            focusButtons = new WrapPanel();
            info.Children.Add(focusButtons);
            focusRam.Margin = new Thickness(0, 12, 0, 0);
            info.Children.Add(focusRam);
            focusProblems = new TextBlock { TextWrapping = TextWrapping.Wrap, Foreground = Theme.Amber, FontSize = 12, Margin = new Thickness(0, 8, 0, 0) };
            info.Children.Add(focusProblems);
            Grid.SetColumn(info, 1);
            focusGrid.Children.Add(info);
            lib.Children.Add(focusGrid);

            lib.Children.Add(Theme.Eyebrow("Your dashes"));
            customTiles = new WrapPanel();
            lib.Children.Add(customTiles);
            lib.Children.Add(new Border { Height = 8 });
            lib.Children.Add(Theme.Eyebrow("The wheel's own dashes"));
            wheelTiles = new WrapPanel();
            lib.Children.Add(new ScrollViewer { Content = wheelTiles, MaxHeight = 380, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Margin = new Thickness(0, 0, 0, 4) });
            designerInfo = Theme.Note("", new Thickness(0, 8, 0, 0));
            lib.Children.Add(designerInfo);
            Children.Add(Theme.CardBox(lib));

            // ----- Online library -----
            var online = new StackPanel();
            online.Children.Add(Theme.Eyebrow("Library"));
            online.Children.Add(Theme.Note("Dashes made by the community: preview, install in a click (no restart), use for the current car."));
            online.Children.Add(new Expander { Header = "Browse the library", Content = new LibraryPanel(plugin, "dash", BuildLibrary), Margin = new Thickness(0, 8, 0, 0), IsExpanded = true });
            Children.Add(Theme.CardBox(online));

            // ----- Saved cars -----
            var cars = new StackPanel();
            cars.Children.Add(Theme.Eyebrow("Cars with their own dashes"));
            carsList = new StackPanel();
            cars.Children.Add(carsList);
            Children.Add(Theme.CardBox(cars));

            // ----- What some values mean (the wheel's own dashes and the plugin's) -----
            var data = new StackPanel();
            data.Children.Add(Theme.Eyebrow("Values"));
            var fs = plugin.Settings.Feed;
            var gaps = new ComboBox { Width = 380 };
            foreach (var (label, mode) in new[] { ("Auto: race = by position in my class, other sessions = on track", GapMode.Auto), ("By race position, in my class", GapMode.RaceClass),
                                                   ("By race position, overall", GapMode.RaceOverall), ("On track (nearest car, any class or lap)", GapMode.OnTrack) })
                gaps.Items.Add(new ComboBoxItem { Content = label, Tag = mode });
            gaps.SelectedItem = gaps.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (GapMode)i.Tag == fs.Gaps) ?? gaps.Items[0];
            gaps.SelectionChanged += (s, e) => { if (gaps.SelectedItem is ComboBoxItem i) { fs.Gaps = (GapMode)i.Tag; plugin.SaveSettings(); } };
            data.Children.Add(Theme.Field("Gap ahead / behind", gaps, 150));
            var delta = new ComboBox { Width = 380 };
            foreach (var (label, src) in new[] { ("Session best lap", DeltaSource.SessionBest), ("All-time best lap", DeltaSource.AllTimeBest) })
                delta.Items.Add(new ComboBoxItem { Content = label, Tag = src });
            delta.SelectedItem = delta.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (DeltaSource)i.Tag == fs.Delta) ?? delta.Items[0];
            delta.SelectionChanged += (s, e) => { if (delta.SelectedItem is ComboBoxItem i) { fs.Delta = (DeltaSource)i.Tag; plugin.SaveSettings(); } };
            data.Children.Add(Theme.Field("Delta against", delta, 150));
            data.Children.Add(new Expander { Header = "The wheel's own dashes: use another SimHub value", Content = new WheelValuesPanel(plugin), Margin = new Thickness(0, 8, 0, 0) });
            Children.Add(Theme.CardBox(data));

            // ----- How often a dash is updated -----
            var rate = new StackPanel();
            rate.Children.Add(Theme.Eyebrow("Updates a second"));
            rate.Children.Add(Theme.Note("A dash made for it is updated up to 60 times a second. Limit it here for every dash, or for one dash in its panel above. " +
                                         "A dash too busy for its rate is shown at a steady lower one by itself."));
            var limit = new ComboBox { Width = 380 };
            foreach (var (label, value) in RateChoices("No limit (each dash at its own rate)"))
                limit.Items.Add(new ComboBoxItem { Content = label, Tag = value });
            limit.SelectedItem = limit.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == S.FrameRateLimit) ?? limit.Items[0];
            limit.SelectionChanged += (s, e) => { if (limit.SelectedItem is ComboBoxItem i) { S.FrameRateLimit = (int)i.Tag; plugin.SaveSettings(); } };
            rate.Children.Add(Theme.Field("Every dash", limit, 150));
            dataRateNote = Theme.Note("", new Thickness(0, 8, 0, 0));
            rate.Children.Add(dataRateNote);
            Children.Add(Theme.CardBox(rate));

            // ----- Position -----
            var pos = new StackPanel();
            pos.Children.Add(Theme.Eyebrow("Position on the screen"));
            pos.Children.Add(Theme.Note("The wheel's bezel covers the screen's edges: move the dash in from the left and the top."));
            pos.Children.Add(Theme.Field("From the left", Theme.SliderField(0, 20, S.PadLeft, 1, v => $"{v:0} px", v => { S.PadLeft = (int)v; Changed(); })));
            pos.Children.Add(Theme.Field("From the top", Theme.SliderField(0, 38, S.PadTop, 1, v => $"{v:0} px", v => { S.PadTop = (int)v; Changed(); })));
            Children.Add(Theme.CardBox(pos));

            dashTimer.Tick += (s, e) => { if (!DashRef.IsWheel(focus)) { preview.Show(DashCache.Find(DashRef.Id(focus)), S.PadLeft, S.PadTop); preview.Tick(); } };
            slowTimer.Tick += (s, e) => Refresh(false);
            slowTimer.Tick += (s, e) => ShowDataRate();
            ShowDataRate();
            saveTimer.Tick += (s, e) => { saveTimer.Stop(); plugin.SaveSettings(); };
            Loaded += (s, e) =>
            {
                dashTimer.Start(); slowTimer.Start();
                using (UiProfiler.Time("dashes list")) Refresh(true);
                // the library after the page has shown (and only again when the dashes or the RAM drive changed)
                Dispatcher.BeginInvoke(new Action(() =>
                {
                    var stamp = (DashCache.All(), S.ScreenRamDrive);
                    if (libraryStamp.Equals(stamp)) return;
                    libraryStamp = stamp;
                    using (UiProfiler.Time("dashes library")) BuildLibrary();
                }), DispatcherPriority.Background);
            };
            Unloaded += (s, e) =>
            {
                dashTimer.Stop(); slowTimer.Stop(); preview.Dispose();
                if (saveTimer.IsEnabled) { saveTimer.Stop(); plugin.SaveSettings(); }
            };

            var now = plugin.UsbRotation(plugin.DashCarKey, out _, out int cur);
            focus = now[((cur % now.Count) + now.Count) % now.Count];
        }

        private void Changed()
        {
            Usb?.SettingsChanged();
            saveTimer.Stop();
            saveTimer.Start();
        }

        /// <summary>Shows a car's list (from Car tuning's "Dashes" button).</summary>
        public void Target(string carKey)
        {
            target = carKey; targetChosen = true;
            if (IsLoaded) Refresh(true);
        }

        /// <summary>Any car SimHub has seen: it gets its own list (a copy of the default to start from).</summary>
        private void AddCar()
        {
            var car = CarPicker.Pick(this, plugin, "Choose a car");
            if (car == null) return;
            if (plugin.GetUsbCarDash(car.Key) == null)
            {
                var def = plugin.UsbRotation(null, out _, out int cur);
                plugin.SetUsbRotation(car.Key, def, cur, car);
            }
            Target(car.Key);
        }

        // ---------- The list being edited ----------

        private List<string> TargetList(out bool own, out int current) => plugin.UsbRotation(target, out own, out current);

        private string TargetName => target == null ? "the default" : target == plugin.DashCarKey ? (plugin.CurrentCarNameForDash ?? "this car") : (plugin.GetUsbCarDash(target)?.CarName ?? target);

        private void Save(List<string> refs, int current)
        {
            plugin.SetUsbRotation(target, refs, current);
            Refresh(true);
        }

        private void Refresh(bool force)
        {
            string car = plugin.DashCarKey;
            if (!targetChosen) target = car != null && plugin.GetUsbCarDash(car) != null ? car : null;
            var refs = TargetList(out bool own, out int current);
            string state = $"{car}|{target}|{own}|{current}|{string.Join(",", refs)}|{Usb?.DemoOn}|{Usb?.DemoDashId}|{plugin.AllUsbCarDashes().Count}";
            if (!force && state == shownState) return;
            shownState = state;
            designerInfo.Text = plugin.Designer?.Running == true ? "Designer running at " + plugin.Designer.Url + "  ·  API for agents at " + plugin.Designer.Url + "api" : "";

            // the choice of list
            loading = true;
            targetBox.Items.Clear();
            targetBox.Items.Add(new ComboBoxItem { Content = "Default (cars without their own)", Tag = null });
            if (car != null) targetBox.Items.Add(new ComboBoxItem { Content = "This car: " + plugin.CurrentCarNameForDash, Tag = car });
            foreach (var c in plugin.AllUsbCarDashes().Where(c => c.CarKey != car))
                targetBox.Items.Add(new ComboBoxItem { Content = c.CarName + "  (" + c.Game + ")", Tag = c.CarKey });
            targetBox.SelectedItem = targetBox.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == target) ?? targetBox.Items[0];
            loading = false;

            listPanel.Children.Clear();
            if (target != null && !own)
            {
                listPanel.Children.Add(Theme.Note($"{TargetName} uses the default dashes ({string.Join(", ", refs.Select(DashRef.Name))})."));
                listPanel.Children.Add(Theme.Btn("Give it its own dashes", () => Save(refs, current), primary: true, icon: ""));
            }
            else
            {
                var strip = new WrapPanel();
                for (int i = 0; i < refs.Count; i++) strip.Children.Add(ListItem(refs, i, current));
                listPanel.Children.Add(strip);
                listPanel.Children.Add(RamTotal(refs));
                var row = new WrapPanel { Margin = new Thickness(0, 6, 0, -8) };
                if (refs.Count > 1)
                {
                    row.Children.Add(Theme.Btn("Previous", () => Save(refs, current - 1), primary: true, icon: ""));
                    row.Children.Add(Theme.Btn("Next", () => Save(refs, current + 1), primary: true, icon: ""));
                }
                // the demo lap through this list (what runs now: the current car's, or the default with no car), switched
                // with the dash button like in a session
                if (Usb != null && target == plugin.DashCarKey)
                {
                    bool demoing = Usb.DemoOn && Usb.DemoDashId == null;
                    row.Children.Add(Theme.Btn(demoing ? "Stop the demo" : "Demo on the wheel", () => { Usb?.SetDemo(!demoing); Refresh(true); },
                        icon: demoing ? "" : ""));
                    // the dash showing now flips its pages (a dash with pages, e.g. the Mustang's tyres / delta strip)
                    var shownRef = refs.Count > 0 ? refs[Math.Max(0, Math.Min(refs.Count - 1, current))] : null;
                    var shown = shownRef != null && !DashRef.IsWheel(shownRef) ? DashCache.Find(DashRef.Id(shownRef)) : null;
                    bool paged = shown != null && (shown.PageCount > 1 || shown.SetCount > 1);
                    foreach (var (text, step, icon) in new[] { ("Previous page", -1, ""), ("Next page", +1, "") })
                    {
                        var b = Theme.Btn(text, () => Usb?.StepPage(step), icon: icon);
                        b.IsEnabled = demoing && paged;
                        b.ToolTip = !paged ? "This dash has no pages" : demoing ? "Flips the dash on the wheel (in a session: the wheel buttons bound below)" : "Start the demo to flip its pages here";
                        ToolTipService.SetShowOnDisabled(b, true);
                        row.Children.Add(b);
                    }
                    if (shown != null) AddSetButtons(row.Children, shown, demoing);
                }
                if (target != null) row.Children.Add(Theme.Btn("Back to the default", () => { plugin.DeleteUsbCarDash(target); if (target != plugin.DashCarKey) target = null; Refresh(true); }, icon: ""));
                listPanel.Children.Add(row);
                if (refs.Count == 1) listPanel.Children.Add(new TextBlock { Text = "Add more from the library below to switch between them.", Foreground = Theme.Text3, FontSize = 11.5, Margin = new Thickness(0, 10, 0, 0) });
            }
            RefreshBadges();
            ShowFocus();
            RefreshCars();
        }

        /// <summary>One dash of the list: its picture, number and name; click = show it now; arrows move it; × removes it.</summary>
        private FrameworkElement ListItem(List<string> refs, int i, int current)
        {
            string r = refs[i];
            bool now = ((current % refs.Count) + refs.Count) % refs.Count == i;
            var body = new StackPanel();
            var pic = new Grid();
            pic.Children.Add(new Border { Width = 176, Height = 106, Background = Brushes.Black, CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = Picture(r, S.RamFor(DashRef.Id(r))) });
            var badge = new WrapPanel { Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top };
            badge.Children.Add(Badge((i + 1).ToString(), Theme.B("#3A3F4A")));
            if (now) badge.Children.Add(Badge("NOW", Theme.Red));
            pic.Children.Add(badge);
            var fps = FpsPill(r);
            if (fps != null) pic.Children.Add(fps);
            body.Children.Add(pic);
            var name = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            var actions = new StackPanel { Orientation = Orientation.Horizontal };
            if (i > 0) actions.Children.Add(Mini("", "Earlier", () => { var l = new List<string>(refs); l.RemoveAt(i); l.Insert(i - 1, r); Save(l, now ? i - 1 : current); }));
            if (i < refs.Count - 1) actions.Children.Add(Mini("", "Later", () => { var l = new List<string>(refs); l.RemoveAt(i); l.Insert(i + 1, r); Save(l, now ? i + 1 : current); }));
            if (refs.Count > 1 || target != null) actions.Children.Add(Mini("", "Remove", () => { var l = new List<string>(refs); l.RemoveAt(i); Save(l, Math.Min(current, Math.Max(0, l.Count - 1))); }));
            DockPanel.SetDock(actions, Dock.Right);
            name.Children.Add(actions);
            name.Children.Add(new TextBlock { Text = DashRef.Name(r), FontFamily = Theme.Display, FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center });
            body.Children.Add(name);
            body.Children.Add(RamSize(r, toggle: true));
            var tile = Theme.Tile(body, 198, () => { focus = r; if (!now) Save(refs, i); else { RefreshBadges(); ShowFocus(); } }, now ? "Showing now" : "Show this one now");
            tile.Padding = new Thickness(10);
            Theme.Select(tile, now);
            return tile;
        }

        // ---------- Screen RAM (dash tiles, FXProDashes docs/screen-images.md) ----------

        /// <summary>
        /// A dash's size on the screen's RAM drive (worked out in the background). With `toggle` and the drive on, a tick too:
        /// whether the dash goes up to the screen's RAM (the default) or is drawn with rectangles, which takes no RAM and no
        /// loading (for simple dashes).
        /// </summary>
        private FrameworkElement RamSize(string r, bool toggle = false)
        {
            var tb = new TextBlock { Foreground = Theme.Text3, FontSize = 11, Margin = new Thickness(0, 2, 0, 0) };
            if (DashRef.IsWheel(r)) { tb.Text = "Built into the wheel: no screen RAM"; return tb; }
            string id = DashRef.Id(r);
            var d = DashCache.Find(id);
            bool drive = S.ScreenRamDrive, uses = S.DashUsesRam(id), live = drive && !uses;
            if (live && !toggle) { tb.Text = "Drawn without the screen's RAM"; return tb; }
            var ui = TaskScheduler.FromCurrentSynchronizationContext();
            if (live) tb.Text = "Drawn live, no screen RAM";
            else
            {
                tb.Text = "Screen RAM: ...";
                Task.Run(() => DashRam.Bytes(d)).ContinueWith(t => tb.Text = "Screen RAM: " + DashRam.Text(t.Result), ui);
            }
            if (!(toggle && drive)) return tb;
            tb.Margin = new Thickness(0);
            var cb = new CheckBox
            {
                IsChecked = uses, Content = tb, Margin = new Thickness(0, 4, 0, 0),
                ToolTip = "Copy this dash's pictures to the screen's RAM (on) or draw it live with rectangles (off).\n" +
                          "Off: nothing of it is uploaded, it takes no RAM and no loading time. Good for simple dashes.\n" +
                          "The others in this list still use the RAM.",
            };
            cb.Checked += (s, e) => SetRam(id, true);
            cb.Unchecked += (s, e) => SetRam(id, false);
            return cb;
        }

        /// <summary>Turns the screen's RAM on or off for one dash (the wheel redraws it at once if it shows).</summary>
        private void SetRam(string id, bool on)
        {
            S.SetDashUsesRam(id, on);
            Changed();
            Refresh(true);
            RebuildLibraryTile(DashRef.Custom(id));
        }

        /// <summary>Redraws one library tile (its picture and RAM line), leaving the rest of the library alone.</summary>
        private void RebuildLibraryTile(string r)
        {
            if (!tiles.TryGetValue(r, out var old)) return;
            int at = customTiles.Children.IndexOf(old.Tile);
            var d = DashCache.Find(DashRef.Id(r));
            if (at < 0 || d == null) return;
            customTiles.Children.RemoveAt(at);
            customTiles.Children.Insert(at, LibraryTile(r, d.Name, d.Author, 226, 124));
            RefreshBadges();
        }

        /// <summary>The list's total against the screen's RAM drive: whether all of it stays loaded (instant switching).</summary>
        private TextBlock RamTotal(List<string> refs)
        {
            var tb = new TextBlock { FontSize = 11.5, Margin = new Thickness(0, 10, 0, 0), TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text3 };
            var dashes = refs.Where(x => !DashRef.IsWheel(x) && S.DashUsesRam(DashRef.Id(x))).Select(x => DashCache.Find(DashRef.Id(x))).Where(d => d != null).ToList();
            bool on = S.ScreenRamDrive;
            if (dashes.Count == 0)
            {
                if (on && refs.Any(x => !DashRef.IsWheel(x))) tb.Text = "Screen RAM for this list: none (every dash in it is drawn live).";
                return tb;
            }
            tb.Text = "Screen RAM: working it out...";
            var ui = TaskScheduler.FromCurrentSynchronizationContext();
            Task.Run(() => DashRam.Bytes(dashes)).ContinueWith(t =>
            {
                int b = t.Result, budget = ScreenRam.Budget;
                bool fits = b <= budget;
                tb.Text = $"Screen RAM for this list: {DashRam.Text(b)} of {budget / 1024} KB" + (on && dashes.Count < refs.Count(x => !DashRef.IsWheel(x)) ? " (dashes set to draw live not counted)" : "") +
                          (!on ? "  ·  used once the screen's RAM drive is on (Wheel page)."
                           : fits ? "  ·  all of them stay loaded: switching between them is instant."
                           : "  ·  more than fits at once: a dash that isn't loaded takes a few seconds the first time it shows (drawn with rectangles meanwhile).");
                tb.Foreground = on && !fits ? Theme.Amber : Theme.Text3;
            }, ui);
            return tb;
        }

        private static Button Mini(string glyph, string tip, Action click)
        {
            var b = Theme.Btn("", click);
            b.Content = new TextBlock { Text = glyph, FontFamily = Theme.Icons, FontSize = 10 };
            b.Width = 24; b.Height = 22; b.Padding = new Thickness(0); b.Margin = new Thickness(4, 0, 0, 0); b.ToolTip = tip;
            return b;
        }

        private static UIElement Picture(string r, bool ram)
        {
            if (DashRef.IsWheel(r))
            {
                var src = DashRef.Id(r) == null ? null : DashSection.ThumbSource(DashRef.Id(r));
                if (src != null) return new Image { Source = src, Stretch = Stretch.Uniform };
                var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                sp.Children.Add(new TextBlock { Text = "", FontFamily = Theme.Icons, FontSize = 26, Foreground = Theme.Text2, HorizontalAlignment = HorizontalAlignment.Center });
                sp.Children.Add(new TextBlock { Text = "Whatever the wheel shows", Foreground = Theme.Text3, FontSize = 11, Margin = new Thickness(0, 6, 0, 0) });
                return sp;
            }
            var img = new Image { Stretch = Stretch.Uniform };
            RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
            var d = DashCache.Find(DashRef.Id(r));
            DashPictures.ShowStill(img, d, ram);
            return img;
        }

        // ---------- Library ----------

        private void BuildLibrary()
        {
            customTiles.Children.Clear();
            wheelTiles.Children.Clear();
            tiles.Clear();
            foreach (var d in DashCache.All()) customTiles.Children.Add(LibraryTile(DashRef.Custom(d.Id), d.Name, d.Author, 226, 124));
            foreach (var w in DashCatalog.All.Where(x => x.Id != DashCatalog.SettingsPageId))
                wheelTiles.Children.Add(LibraryTile(DashRef.Wheel(w.Id), w.Name, "Wheel dash " + w.Id, 170, 102));
            RefreshBadges();
        }

        private Border LibraryTile(string r, string name, string sub, double width, double height)
        {
            var body = new StackPanel();
            var frame = new Grid();
            frame.Children.Add(new Border { Height = height, Background = Brushes.Black, CornerRadius = new CornerRadius(6), Child = Picture(r, S.RamFor(DashRef.Id(r))), ClipToBounds = true });
            var badges = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(6) };
            frame.Children.Add(badges);
            var fps = FpsPill(r);
            if (fps != null) frame.Children.Add(fps);
            body.Children.Add(frame);
            body.Children.Add(new TextBlock { Text = name, FontFamily = Theme.Display, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 0), TextTrimming = TextTrimming.CharacterEllipsis });
            body.Children.Add(new TextBlock { Text = sub ?? " ", Foreground = Theme.Text3, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis });
            if (!DashRef.IsWheel(r)) body.Children.Add(RamSize(r));
            var tile = Theme.Tile(body, width, () => { focus = r; RefreshBadges(); ShowFocus(); });
            tile.Padding = new Thickness(8);
            tiles[r] = (tile, badges);
            return tile;
        }

        /// <summary>
        /// "60 FPS" on the picture of a dash that runs at 60 updates a second (DashDefinition.FrameRate): white on black
        /// with a red rim and a lit dot, top right. Null for any other dash.
        /// </summary>
        private static FrameworkElement FpsPill(string r)
        {
            if (DashRef.IsWheel(r)) return null;
            DashDefinition d = null;
            try { d = DashCache.Find(DashRef.Id(r)); } catch { }
            if (d == null || d.Rate < 60) return null;
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new System.Windows.Shapes.Ellipse { Width = 6, Height = 6, Fill = Theme.Red, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 5, 0) });
            row.Children.Add(new TextBlock { Text = "60", FontFamily = Theme.Display, FontSize = 11, FontWeight = FontWeights.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(new TextBlock { Text = " FPS", FontFamily = Theme.Display, FontSize = 9, FontWeight = FontWeights.SemiBold, Foreground = Theme.B("#C9CDD4"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 1, 0, 0) });
            return new Border
            {
                Background = Theme.B("#E6000000"), BorderBrush = Theme.Red, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(9),
                Padding = new Thickness(7, 1, 8, 2), Margin = new Thickness(6), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top,
                Child = row, Opacity = UsbController.SlowData ? 0.5 : 1,
                ToolTip = UsbController.SlowData ? "Made for 60 updates a second. SimHub is sending data 10 times a second (the free version), so it is updated 10 times a second: 60 needs a licensed SimHub."
                                                 : "This dash runs at up to 60 updates a second (with SimHub's data at 60 a second: a licensed SimHub; 10 a second without)",
                Effect = new System.Windows.Media.Effects.DropShadowEffect { Color = Color.FromRgb(255, 31, 45), BlurRadius = 8, ShadowDepth = 0, Opacity = 0.55 },
            };
        }

        private static Border Badge(string text, Brush bg) => new Border
        {
            Background = bg, CornerRadius = new CornerRadius(4), Padding = new Thickness(6, 1, 6, 2), Margin = new Thickness(0, 0, 4, 4),
            Child = new TextBlock { Text = text, FontFamily = Theme.Display, FontSize = 10, FontWeight = FontWeights.Bold, Foreground = Brushes.White },
        };

        private void RefreshBadges()
        {
            var refs = TargetList(out _, out _);
            foreach (var kv in tiles)
            {
                kv.Value.Badges.Children.Clear();
                int at = refs.IndexOf(kv.Key);
                if (at >= 0) kv.Value.Badges.Children.Add(Badge("#" + (at + 1), Theme.Red));
                Theme.Select(kv.Value.Tile, kv.Key == focus);
            }
        }

        private void ShowFocus()
        {
            bool wheel = DashRef.IsWheel(focus);
            var d = wheel ? null : DashCache.Find(DashRef.Id(focus));
            focusName.Text = DashRef.Name(focus);
            focusInfo.Text = wheel
                ? (DashRef.Id(focus) == null
                    ? "The plugin gives the screen back and leaves the wheel on the dash you pick with its dash button."
                    : "One of the wheel's own dashes. The wheel draws it itself; over USB the plugin switches to it and feeds it SimHub's data (the wheel's units apply).")
                : string.Join("  ·  ", new[] { d?.Author, d?.Description, d?.BuiltIn == true ? "built in" : null }.Where(x => !string.IsNullOrWhiteSpace(x)));
            var refs = TargetList(out bool own, out int current);
            bool inList = refs.Contains(focus);
            focusButtons.Children.Clear();
            bool editable = target == null || own;
            if (!inList)
                focusButtons.Children.Add(Theme.Btn("Add to " + TargetName, () =>
                {
                    var l = new List<string>(refs) { focus };
                    Save(l, l.Count - 1);
                }, primary: true, icon: ""));
            else if (editable && (refs.Count > 1 || target != null))
                focusButtons.Children.Add(Theme.Btn("Remove from " + TargetName, () =>
                {
                    var l = new List<string>(refs); int at = l.IndexOf(focus); l.RemoveAt(at);
                    Save(l, Math.Min(current, Math.Max(0, l.Count - 1)));
                }, icon: ""));
            string demoRef = wheel ? (DashRef.Id(focus) == null ? null : focus) : d?.Id;
            if (demoRef != null)
            {
                bool demoing = Usb?.DemoOn == true && Usb.DemoDashId == demoRef;
                var demo = Theme.Btn(demoing ? "Stop the demo" : "Demo on the wheel", () =>
                {
                    Usb?.SetDemo(!demoing, demoRef);
                    ShowFocus();
                }, icon: demoing ? "" : "");
                demo.IsEnabled = Usb?.FirmwarePatched == true;
                focusButtons.Children.Add(demo);
                // its pages, while its demo runs
                if (!wheel && d != null && (d.PageCount > 1 || d.SetCount > 1))
                    foreach (var (text, step, icon) in new[] { ("Previous page", -1, ""), ("Next page", +1, "") })
                    {
                        var b = Theme.Btn(text, () => Usb?.StepPage(step), icon: icon);
                        b.IsEnabled = demoing;
                        b.ToolTip = demoing ? "Flips the dash on the wheel" : "Start the demo to flip its pages here";
                        ToolTipService.SetShowOnDisabled(b, true);
                        focusButtons.Children.Add(b);
                    }
                if (!wheel && d != null) AddSetButtons(focusButtons.Children, d, demoing);
            }
            if (!wheel && d != null)
            {
                focusButtons.Children.Add(Theme.Btn("Edit in the designer", () => OpenDesigner(d.Id), icon: ""));
                if (d.BuiltIn) focusButtons.Children.Add(Theme.Btn("Save a copy", () => SaveCopy(d), icon: ""));
                else if (d.Id.StartsWith("lib-")) focusButtons.Children.Add(Theme.Btn("Copy link", () => { focusProblems.Text = DashShareUi.CopyLink("dash", d.Id.Substring(4)); }));
                else
                {
                    focusButtons.Children.Add(Theme.Btn("Share…", () => DashShareUi.Share(Window.GetWindow(this), d)));
                    focusButtons.Children.Add(Theme.Btn("Package for the library", () => PackageDialog.Show(Window.GetWindow(this), d, "dash"), icon: ""));
                }
            }
            ShowFocusRam(wheel ? null : d);
            demoChip.Visibility = wheel ? Visibility.Collapsed : Visibility.Visible;
            if (wheel)
            {
                preview.Show(null, 0, 0);
                previewImage.Source = DashRef.Id(focus) == null ? null : DashSection.ThumbSource(DashRef.Id(focus));
            }
            else preview.Show(d, S.PadLeft, S.PadTop);
            var problems = d == null ? new List<string>() : preview.Problems.Concat(DashCache.Errors).ToList();
            focusProblems.Text = problems.Count == 0 ? "" : "⚠ " + string.Join("\n⚠ ", problems.Take(6));
        }

        /// <summary>The focused dash's switch for the screen's RAM, and what it costs drawn without it.</summary>
        private TextBlock dataRateNote;

        private static IEnumerable<(string Label, int Value)> RateChoices(string none) =>
            new[] { (none, 0), ("At most 60 a second", 60), ("At most 30 a second", 30), ("At most 15 a second", 15), ("10 a second", 10) };

        /// <summary>What SimHub's data rate means for the dashes: the free SimHub sends 10 updates a second.</summary>
        private void ShowDataRate()
        {
            if (dataRateNote == null) return;
            double hz = UsbController.DataHz;
            dataRateNote.Text = hz <= 0
                ? "SimHub sends its data 60 times a second with a licence and 10 times a second without. A dash can't show more than it gets: without a licence every dash is updated 10 times a second, whatever it was made for."
                : UsbController.SlowData
                    ? $"SimHub is sending data {hz:0} times a second (the free version): dashes are updated 10 times a second. 60 a second needs a licensed SimHub."
                    : $"SimHub is sending data {hz:0} times a second.";
            dataRateNote.Foreground = UsbController.SlowData ? Theme.B("#FFB454") : Theme.Text3;
        }

        private void ShowFocusRam(DashDefinition d)
        {
            focusRam.Children.Clear();
            if (d != null)
            {
                // this dash's own limit
                var own = new ComboBox { Width = 300 };
                foreach (var (label, value) in RateChoices("As set for every dash"))
                    own.Items.Add(new ComboBoxItem { Content = label, Tag = value });
                int now = S.DashFrameRates != null && S.DashFrameRates.TryGetValue(d.Id, out int cur) ? cur : 0;
                own.SelectedItem = own.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == now) ?? own.Items[0];
                own.SelectionChanged += (s, e) =>
                {
                    if (!(own.SelectedItem is ComboBoxItem i)) return;
                    if (S.DashFrameRates == null) S.DashFrameRates = new Dictionary<string, int>();
                    if ((int)i.Tag == 0) S.DashFrameRates.Remove(d.Id); else S.DashFrameRates[d.Id] = (int)i.Tag;
                    plugin.SaveSettings();
                };
                var row = Theme.Field("Updates a second", own, 150);
                row.Margin = new Thickness(0, 0, 0, 10);
                row.ToolTip = d.Rate >= 60 ? "This dash was made for 60 updates a second. It needs SimHub's 60 Hz data (a licensed SimHub); with the free version it is updated 10 times a second."
                                            : "How often this dash is updated at most.";
                focusRam.Children.Add(row);
            }
            if (d == null || !S.ScreenRamDrive) return;
            focusRam.Children.Add(Theme.Switch("Copy this dash to the screen's RAM", S.DashUsesRam(d.Id), v => SetRam(d.Id, v),
                "On: its pictures go up to the screen once, then it draws fast and smooth, and switching to it is instant. " +
                "Off: it is drawn live with rectangles: nothing is uploaded and it takes no RAM. Good for simple dashes."));
            var cost = new TextBlock { Foreground = Theme.Text3, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, -6, 0, 0), Text = "Drawn live: working it out..." };
            focusRam.Children.Add(cost);
            int padL = S.PadLeft, padT = S.PadTop;
            var ui = TaskScheduler.FromCurrentSynchronizationContext();
            Task.Run(() =>
            {
                var room = DashRenderer.Room(d);
                return DashTools.Check(d, Math.Min(padL, room.Right), Math.Min(padT, room.Down)).Cost;
            }).ContinueWith(t =>
            {
                if (focus == null || DashRef.IsWheel(focus) || DashRef.Id(focus) != d.Id) return;
                var c = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                cost.Text = c == null ? "" : $"Drawn live it takes ~{Math.Max(0.1, c.StaticSeconds):0.#} s to appear; in the screen's RAM it takes {DashRam.Text(DashRam.Bytes(d))}.";
            }, ui);
        }

        // ---------- Cars ----------

        private void RefreshCars()
        {
            carsList.Children.Clear();
            var all = plugin.AllUsbCarDashes();
            if (all.Count == 0) { carsList.Children.Add(new TextBlock { Text = "None yet: every car uses the default dashes.", Foreground = Theme.Text3 }); return; }
            foreach (var c in all)
            {
                var row = new DockPanel { Margin = new Thickness(0, 0, 0, 0) };
                var key = c.CarKey;
                var buttons = new StackPanel { Orientation = Orientation.Horizontal };
                buttons.Children.Add(Theme.Btn("Edit", () => { target = key; targetChosen = true; Refresh(true); }, icon: ""));
                buttons.Children.Add(Theme.Btn("Forget", () => { plugin.DeleteUsbCarDash(key); if (target == key) target = null; Refresh(true); }, icon: ""));
                foreach (Button b in buttons.Children) b.Margin = new Thickness(8, 0, 0, 0);
                DockPanel.SetDock(buttons, Dock.Right);
                row.Children.Add(buttons);
                var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                text.Children.Add(new TextBlock { Text = c.CarName, FontWeight = FontWeights.SemiBold });
                text.Children.Add(new TextBlock { Text = c.Game + "  ·  " + string.Join("  ·  ", c.Dashes.Select(DashRef.Name)), Foreground = Theme.Text3, FontSize = 11.5, TextTrimming = TextTrimming.CharacterEllipsis });
                row.Children.Add(text);
                carsList.Children.Add(new Border
                {
                    Background = key == target ? Theme.RedWash : Theme.Raised, BorderBrush = key == target ? Theme.Red : Brushes.Transparent, BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 8, 8, 8), Margin = new Thickness(0, 0, 0, 6), Child = row,
                });
            }
        }

        // ---------- Files ----------

        /// <summary>A dash with more than one set of pages: a button per set flipping that set alone (Next page 1, 2...).</summary>
        private void AddSetButtons(UIElementCollection to, DashDefinition d, bool demoing)
        {
            if (d.SetCount < 2) return;
            for (int set = 0; set < d.SetCount; set++)
            {
                if (d.PageCountOf(set) < 2) continue;
                int k = set;
                var b = Theme.Btn("Next " + d.SetName(set), () => Usb?.StepPage(k, +1));
                b.IsEnabled = demoing;
                b.ToolTip = (demoing ? "Flips this part of the dash on the wheel" : "Start the demo to flip it here")
                            + $" (in a session: Next page {set + 1})";
                ToolTipService.SetShowOnDisabled(b, true);
                to.Add(b);
            }
        }

        private void OpenDesigner(string dashId)
        {
            var url = plugin.StartDesigner();
            if (url == null) { MessageBox.Show("The designer couldn't start: port " + S.DesignerPort + " is in use. See SimHub's log.", "FX Unleashed"); return; }
            try { Process.Start(url + (string.IsNullOrEmpty(dashId) ? "" : "?dash=" + Uri.EscapeDataString(dashId))); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "FX Unleashed"); }
        }

        private void OpenDashFolder()
        {
            try { System.IO.Directory.CreateDirectory(DashLibrary.Folder); Process.Start("explorer.exe", DashLibrary.Folder); }
            catch (Exception ex) { MessageBox.Show(ex.Message, "FX Unleashed"); }
        }

        private static IEnumerable<string> DroppedDashFiles(DragEventArgs e) =>
            e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] f ? f.Where(DashShareUi.IsDashFile) : Enumerable.Empty<string>();

        /// <summary>Imports dash files (a picker when none are given), then shows the last one added.</summary>
        private void ImportFiles(IEnumerable<string> files)
        {
            var owner = Window.GetWindow(this);
            var done = files == null ? DashShareUi.ImportWithPicker(owner, plugin) : DashShareUi.Import(owner, plugin, files);
            if (done.Count == 0) return;
            DashCache.All(force: true);
            BuildLibrary();
            Usb?.ReloadDashes();
            focus = DashRef.Custom(done.Last().Dash.Id);
            RefreshBadges();
            ShowFocus();
        }

        private void SaveCopy(DashDefinition d)
        {
            try
            {
                var path = DashLibrary.Export(d);
                DashCache.All(force: true);
                BuildLibrary();
                MessageBox.Show(Window.GetWindow(this), "Saved as\n" + path + "\n\nEdit it in the designer or as JSON, then press Reload.", "FX Unleashed", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "FX Unleashed"); }
        }
    }
}
