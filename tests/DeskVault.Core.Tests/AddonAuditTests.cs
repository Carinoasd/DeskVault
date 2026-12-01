using DeskVault.Core.Models;

namespace DeskVault.Core.Tests;

/// <summary>
/// 1.2 add-on, phase 7 in the WPF app: small dialogs size to their content without WPF-UI's minimum height, and
/// every recycle-bin icon follows the bin. (The red danger buttons are audited in <see cref="SourceAuditTests"/>.)
/// </summary>
public class AddonAuditTests
{
    private static string App(params string[] parts) => DockAppAuditTests.App(parts);

    /// <summary>
    /// FluentWindow sets a minimum height of its own, which stops SizeToContent="Height" from shrinking a small dialog
    /// (the recycle-bin confirmation had a large empty band under its buttons). Every dialog that sizes to its content
    /// clears it.
    /// </summary>
    [Fact]
    public void ContentSizedFluentDialogs_ClearTheMinimumHeight_AndKeepATidyBottomMargin()
    {
        var views = Path.Combine(DockAppAuditTests.AppPath(), "Views");
        var sized = 0;
        foreach (var file in Directory.EnumerateFiles(views, "*.xaml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(file);
            var open = text.IndexOf("<ui:FluentWindow", StringComparison.Ordinal);
            if (open < 0) continue;
            var root = text[open..text.IndexOf('>', open)];
            if (!root.Contains("SizeToContent=\"Height\"", StringComparison.Ordinal)) continue;
            sized++;
            Assert.True(root.Contains("MinHeight=\"0\"", StringComparison.Ordinal), Path.GetFileName(file) + " sizes to its content but keeps FluentWindow's minimum height");
        }
        Assert.True(sized >= 3, "InputDialog, CountdownEditDialog and UpdateDialog size to their content");
        // About 20 DIP under the buttons, like the sides.
        Assert.Contains("<StackPanel Margin=\"24,4,24,20\">", App("Views", "InputDialog.xaml"));
    }

    /// <summary>
    /// Emptying the bin or recycling from a shelf or the dock refreshes every recycle-bin icon (shelf tiles and the
    /// dock), and the dock bin's "empty" command is greyed out while the bin is already empty.
    /// </summary>
    [Fact]
    public void EveryRecycleBinIcon_FollowsTheBin()
    {
        var shelf = App("Services", "ShelfCommands.cs");
        var changed = DockAppAuditTests.MethodBody(shelf, "public static void RecycleBinChanged()");
        Assert.Contains("AppHost.Current.Shelves?.RefreshRecycleBinState();", changed);
        Assert.Contains("AppHost.Current.Dock?.RefreshRecycleBin();", changed);
        foreach (var method in new[]
                 {
                     "public static void RecycleDropped(", "public static void EmptyRecycleBin(", "public static void RecycleEntries(",
                 })
            Assert.Contains("RecycleBinChanged();", DockAppAuditTests.MethodBody(shelf, method));

        var dock = App("Services", "DockService.cs");
        Assert.Contains("m.Item(\"S.Virtual.EmptyRecycleBin\", \"\\uE74D\", () => ShelfCommands.EmptyRecycleBin(null), IconService.RecycleBinFull);", dock);
        Assert.Contains("public void RefreshRecycleBin()", dock);
    }

    /// <summary>
    /// Phase 8: a stack opens as a fan (Auto up to 8 entries, Fan always, bottom dock only) or as the grid; the fan
    /// unfolds in 200 ms and folds back in 120 ms, keeps the keyboard and quick preview of the grid, is transparent
    /// between its entries, and is closed with the other pop-ups.
    /// </summary>
    [Fact]
    public void Stacks_OpenAsAFanOrAGrid_AndTheFanIsReleasedLikeTheOtherPopups()
    {
        var c = App("Services", "DockPopups.cs");
        var show = DockAppAuditTests.MethodBody(c, "private void ShowStack(");
        Assert.Contains("var entries = DockStackPopup.EntriesOf(item);", show);
        Assert.Contains("entries.Count > 0 && DockFanLayout.UseFan(settings.DockStackStyle, entries.Count, settings.DockEdge)", show);
        Assert.Contains("if (_fan.TryShowFor(slot, entries, rect, monitor, settings.DockEdge))", show);
        // The grid gets the entries already read: the folder is read once per click.
        Assert.Contains("_stack.ShowFor(slot, rect, monitor, settings.DockEdge, entries);", show);
        // A second click on the open stack folds it away.
        Assert.Contains("if (_fan?.IsOpen == true && _fan.SlotKey == slot.Key)", show);
        Assert.Contains("_fan.Dismissed += (_, _) => _dock.EngagementEnded();", show);
        var closeAll = DockAppAuditTests.MethodBody(c, "public void CloseAll()");
        Assert.Contains("_fan?.Close();", closeAll);
        Assert.Contains("_fan = null;", closeAll);
        Assert.Contains("_fan?.Dismiss();", DockAppAuditTests.MethodBody(c, "internal void DemoDismissStack()"));
        // No live preview pops up over an open fan.
        Assert.Contains("_stack?.IsOpen == true || _fan?.IsOpen == true) return;", DockAppAuditTests.MethodBody(c, "private void ShowPreview("));

        var fan = App("Views", "DockFanPopup.cs");
        Assert.Contains("AllowsTransparency = true;", fan);
        Assert.Contains("Background = Brushes.Transparent;", fan);
        Assert.Contains("TimeSpan.FromMilliseconds(200)", fan);
        Assert.Contains("TimeSpan.FromMilliseconds(120)", fan);
        Assert.Contains("EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }", DockAppAuditTests.MethodBody(fan, "private void Unfold()"));
        Assert.Contains("entry.Root.BeginAnimation(OpacityProperty, To(1));", DockAppAuditTests.MethodBody(fan, "private void Unfold()"));
        Assert.Contains("fade.Completed += (_, _) => Finish(generation);", DockAppAuditTests.MethodBody(fan, "public void Dismiss()"));
        Assert.Contains("entries.Take(DockFanLayout.MaxItems)", fan);
        Assert.Contains("if (!layout.Fits) return false;", fan);
        Assert.Contains("edge != DockEdge.Bottom", fan);
        foreach (var key in new[] { "case Key.Escape:", "case Key.Enter:", "case Key.Space when _selected >= 0 && _selected < _paths.Count:", "case Key.Up:", "case Key.Down:" })
            Assert.Contains(key, fan);
        Assert.Contains("QuickPreviewWindow.ShowFor(_paths, _selected,", fan);
        Assert.Contains("if (!QuickPreviewWindow.IsOpen) Dismiss();", fan);
        Assert.Contains("DockService.OpenStackFolder(slot);", fan);
        Assert.Contains("\"S.Dock.OpenFolder\" : \"S.Dock.OpenShelf\"", fan);
        Assert.Contains("Text = \"\\uE8A7\",", fan);
        // Released: the theme subscription, the running animations and the entries (their icons).
        var closed = DockAppAuditTests.MethodBody(fan, "protected override void OnClosed(EventArgs e)");
        foreach (var expected in new[] { "ThemeService.ThemeChanged -= OnThemeChanged;", "StopAnimations();", "_canvas.Children.Clear();" })
            Assert.Contains(expected, closed);
        var finish = DockAppAuditTests.MethodBody(fan, "private void Finish(int generation)");
        Assert.Contains("if (generation != _generation) return;", finish);
        Assert.Contains("_canvas.Children.Clear();", finish);
        Assert.Contains("Dismissed?.Invoke(this, EventArgs.Empty);", finish);
        // Smooth: transforms and opacity only, no live shadow or blur.
        Assert.DoesNotMatch(@"DropShadowEffect|BlurEffect|\.Effect\s*=", fan);
    }

    private static string Win32(string file) =>
        File.ReadAllText(Path.Combine(Path.GetDirectoryName(DockAppAuditTests.AppPath())!, "DeskVault.Win32", file)).Replace("\r\n", "\n");

    private static readonly System.Text.RegularExpressions.Regex DiskOrClipboard = new(
        @"System\.IO|\bFile\.|FileStream|\bStream\b|\.Save\(|Encoder|Clipboard|Directory\.|Path\.|WriteAllBytes|Isolated");

    /// <summary>
    /// Phase 9: the genie's picture of a window lives in memory only. The capture reads the one window being
    /// minimised (PrintWindow into its own DIB, never the screen), releases every GDI object, and writes nothing
    /// anywhere; the sandbox-only WindowSnapshot keeps its own-process lock; the pictures, cards and thumbnails are
    /// built in memory, and the thumbnails go when their window is restored or closed, the dock stops, or DeskVault exits.
    /// </summary>
    [Fact]
    public void GeniePictures_NeverTouchTheDisk_AndAreReleased()
    {
        var capture = Win32("GenieFrameCapture.cs");
        Assert.DoesNotMatch(DiskOrClipboard, capture);
        Assert.DoesNotMatch(@"GetDesktopWindow|CopyFromScreen|\bBitBlt\(|GetWindowDC", capture);
        Assert.Contains("PrintWindow(hwnd, fullDc, PW_RENDERFULLCONTENT)", capture);
        Assert.Contains("IsHungAppWindow(hwnd)", capture);
        Assert.Contains("if (GenieFrameCheck.IsNearlyBlack(pixels)) return null;", capture);
        var release = capture[capture.IndexOf("finally", StringComparison.Ordinal)..];
        foreach (var expected in new[] { "NativeMethods.DeleteObject(full);", "NativeMethods.DeleteObject(small);", "DeleteDC(fullDc);", "DeleteDC(smallDc);", "ReleaseDC(IntPtr.Zero, screen);" })
            Assert.Contains(expected, release);
        Assert.Contains("work.WaitAsync(timeout)", capture);
        // The diagnostics snapshot is untouched: DeskVault's own windows only.
        Assert.Contains("if (processId != (uint)Environment.ProcessId) return null;", Win32("WindowSnapshot.cs"));

        var effects = App("Services", "GenieEffects.cs");
        Assert.DoesNotMatch(DiskOrClipboard, effects);
        Assert.Contains("ExitResources.Shared.Register(\"Dock minimised-window thumbnails\", ReleaseOnExit);", effects);
        Assert.Contains("public const int ThumbnailSize = 400;", effects);
        Assert.Contains("new WriteableBitmap(source)", effects);
        var service = App("Services", "DockService.cs");
        Assert.Contains("MinimizedThumbnails.Prune(minimized.Select(w => w.Handle));", DockAppAuditTests.MethodBody(service, "private List<DockSlotData> BuildSlots()"));
        Assert.Contains("MinimizedThumbnails.Clear();", DockAppAuditTests.MethodBody(service, "private void Stop()"));
        Assert.Contains("MinimizedThumbnails.Remove(hwnd);", DockAppAuditTests.MethodBody(service, "private void RestoreWithEffect(DockSlotData origin, IntPtr hwnd)"));
        Assert.DoesNotMatch(DiskOrClipboard, App("Views", "GenieOverlayWindow.cs"));
    }

    /// <summary>
    /// The genie overlay: never activated, clicks go through, only as large as the path of the picture, frame loop
    /// only while animating (vertex positions and opacity, nothing allocated but value types), everything released and
    /// closed at the end, after a safety timeout, or by the exit list.
    /// </summary>
    [Fact]
    public void GenieOverlay_IsClickThrough_AndGoneWhenTheAnimationEnds()
    {
        var w = App("Views", "GenieOverlayWindow.cs");
        foreach (var expected in new[]
                 {
                     "AllowsTransparency = true;", "ShowActivated = false;", "Topmost = true;", "ShowInTaskbar = false;",
                     "DesktopLayerHelper.ApplyClickThroughStyle(_hwnd);", "TimeSpan.FromMilliseconds(280)", "TimeSpan.FromMilliseconds(240)",
                     "new OrthographicCamera(", "_model.BackMaterial = material;", "CompositionTarget.Rendering += OnRendering;",
                     "ExitResources.Shared.Register(\"Genie animation overlay\"",
                 })
            Assert.Contains(expected, w);
        var layer = Win32("DesktopLayerHelper.cs");
        Assert.Contains("ex |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE | WS_EX_TRANSPARENT | WS_EX_LAYERED;", DockAppAuditTests.MethodBody(layer, "public static void ApplyClickThroughStyle(IntPtr hwnd)"));
        var draw = DockAppAuditTests.MethodBody(w, "private void Draw(double t)");
        Assert.DoesNotMatch(@"new (?!Point3D\()|\.Select\(|\.ToList\(|\.ToArray\(|=>", draw);
        Assert.Contains("_mesh.Positions = next;", draw);
        Assert.Contains("CompositionTarget.Rendering -= OnRendering;", DockAppAuditTests.MethodBody(w, "private void StopRendering()"));
        var closed = DockAppAuditTests.MethodBody(w, "protected override void OnClosed(EventArgs e)");
        foreach (var expected in new[] { "StopRendering();", "_mesh.Positions = null;", "_model.Material = null;", "_viewport.Children.Clear();", "_exitToken?.Dispose();", "Interlocked.Decrement(ref _live);" })
            Assert.Contains(expected, closed);
        Assert.Contains("Close();", DockAppAuditTests.MethodBody(w, "private void Finish()"));
        Assert.Contains("_safety.Tick += (_, _) => Finish();", w);
    }

    /// <summary>
    /// Clicking the foreground program's icon minimises it with the chosen effect (Genie / Scale / None); a minimised
    /// window's tile restores it with the reverse animation and then activates it; its menu restores or asks it to close.
    /// </summary>
    [Fact]
    public void MinimiseAndRestore_FromTheDock()
    {
        var service = App("Services", "DockService.cs");
        Assert.Contains("MinimizeWithEffect(slot, entry.Windows[0].Handle);", service);
        var minimise = DockAppAuditTests.MethodBody(service, "private async void MinimizeWithEffect(DockSlotData slot, IntPtr hwnd)");
        Assert.Contains("s.DockMinimizeEffect == DockMinimizeEffect.None", minimise);
        Assert.Contains("GenieFrameCapture.CaptureAsync(hwnd, GenieEffects.AnimationSize, CaptureTimeout)", minimise);
        Assert.Contains("GenieEffects.GlassCard(", minimise);
        // The picture covers the window first, then the window is minimised underneath it.
        Assert.True(minimise.IndexOf("GenieOverlayWindow.Play(", StringComparison.Ordinal) < minimise.LastIndexOf("DockHitTestHelper.Minimize(hwnd);", StringComparison.Ordinal));
        var restore = DockAppAuditTests.MethodBody(service, "private void RestoreWithEffect(DockSlotData origin, IntPtr hwnd)");
        Assert.Contains("restore: true, s.DockMinimizeEffect, () => DockHitTestHelper.Activate(hwnd));", restore);
        Assert.Contains("DockHitTestHelper.RestoredBounds(hwnd)", restore);
        Assert.Contains("private void RestoreMinimized(DockSlotData slot) => RestoreWithEffect(slot, slot.WindowHandle);", service);
        Assert.Contains("case DockSlotKind.MinimizedWindow:\n                RestoreMinimized(slot);", service);
        var menu = DockAppAuditTests.MethodBody(service, "private void BuildMenu(MenuBuilder m, DockSlotData slot)");
        Assert.Contains("m.Item(\"S.Dock.RestoreWindow\"", menu);
        Assert.Contains("DockHitTestHelper.GentleClose(slot.WindowHandle)", menu);
        var slots = DockAppAuditTests.MethodBody(service, "private List<DockSlotData> BuildSlots()");
        Assert.Contains("if (s.DockShowMinimized)", slots);
        Assert.Contains("Kind = DockSlotKind.MinimizedWindow", slots);
        // Between the stacks and the Recycle Bin.
        Assert.True(slots.IndexOf("Kind = DockSlotKind.Stack", StringComparison.Ordinal) < slots.IndexOf("Kind = DockSlotKind.MinimizedWindow", StringComparison.Ordinal));
        Assert.True(slots.IndexOf("Kind = DockSlotKind.MinimizedWindow", StringComparison.Ordinal) < slots.IndexOf("Kind = DockSlotKind.RecycleBin", StringComparison.Ordinal));
        var window = App("Views", "DockWindow.cs");
        Assert.Contains("if (data.Kind == DockSlotKind.MinimizedWindow) return CreateMinimizedTile(owner, data);", window);
        Assert.Contains("Width = 18,", DockAppAuditTests.MethodBody(window, "        private FrameworkElement CreateMinimizedTile(DockWindow owner, DockSlotData data)"));
    }

    private static IEnumerable<string> ShippingSources() =>
        Directory.EnumerateFiles(Path.GetDirectoryName(DockAppAuditTests.AppPath())!, "*.*", SearchOption.AllDirectories)
            .Where(f => (f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) || f.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase))
                        && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")
                        && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"));

    /// <summary>
    /// Phase 10: the top bar's readings are read-only Win32 / .NET queries once a second (no WMI, no performance
    /// counters anywhere in DeskVault), taken only while a bar shows them; the bar is off by default, 28 DIP, topmost,
    /// never activated, steps aside for full-screen programs (1.2.1: not for quiet mode turned on by hand), and everything
    /// it creates is released.
    /// </summary>
    [Fact]
    public void TopBar_IsLight_OffByDefault_AndReleased()
    {
        foreach (var file in ShippingSources())
            Assert.DoesNotMatch(@"System\.Management|ManagementObject|PerformanceCounter|Win32_PerfFormatted|Win32_Processor|\bwmic\b", File.ReadAllText(file));
        var reader = Win32("SystemMetricsReader.cs");
        foreach (var expected in new[] { "GetSystemTimes(out var idle, out var kernel, out var user)", "GlobalMemoryStatusEx(ref status)", "NetworkInterface.GetAllNetworkInterfaces()", "NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel" })
            Assert.Contains(expected, reader);
        Assert.False(new AppSettings().TopBarEnabled);

        var window = App("Views", "TopBarWindow.cs");
        foreach (var expected in new[]
                 {
                     "Topmost = true;", "ShowActivated = false;", "ShowInTaskbar = false;", "DesktopLayerHelper.ApplyToolWindowStyle(_hwnd, noActivate: true);",
                     "BorderThickness = new Thickness(0, 0, 0, 1)", "TimeSpan.FromMilliseconds(120)", "TopBarLayout.Height",
                 })
            Assert.Contains(expected, window);
        var service = App("Services", "TopBarService.cs");
        Assert.Contains("Interval = TimeSpan.FromSeconds(1)", service);
        var evaluate = DockAppAuditTests.MethodBody(service, "private void Evaluate()");
        Assert.Contains("var quiet = TopBarLayout.StepsAsideForQuiet(AppHost.Current.Quiet?.AutomaticReason ?? QuietReason.None, _fullScreenApp);", evaluate);
        Assert.Contains("var sample = anyShown && (s.TopBarShowNetwork || s.TopBarShowSystem);", evaluate);
        Assert.Contains("quiet.Changed += OnQuietChanged;", service);
        Assert.Contains("ExitResources.Shared.Register(\"Top bar windows, reserved space, timers and foreground hook\", ReleaseOnExit);", service);
        var stop = DockAppAuditTests.MethodBody(service, "private void Stop()");
        foreach (var expected in new[] { "_metrics.Stop();", "_clock.Stop();", "_hideGrace.Stop();", "_foreground?.Dispose();", "bar.Close();", "strip.Close();", "_menuAnchor?.Close();", "quiet.Changed -= OnQuietChanged;", "token?.Dispose();" })
            Assert.Contains(expected, stop);
        // The menu: dashboard, launchpad, search, tidy, quiet, turn off.
        var menu = DockAppAuditTests.MethodBody(service, "private void ShowMenu()");
        foreach (var key in new[] { "S.Tray.OpenDashboard", "S.Tray.Launchpad", "S.Tray.Search", "S.Tidy.Preview", "S.TopBar.Quiet", "S.TopBar.TurnOff" })
            Assert.Contains($"\"{key}\"", menu);
        Assert.Contains("ProcessLauncher.Open(\"ms-settings:sound\");", service);
        Assert.Contains("DashboardLauncher.Show(DashboardPage.Notes);", service);

        var host = App("Services", "AppHost.cs");
        Assert.Contains("TopBar = new TopBarService();", host);
        Assert.Contains("TopBar.Start();", host);
        Assert.Contains("TopBar?.Dispose();", DockAppAuditTests.MethodBody(host, "public void Dispose()"));
        Assert.Contains(".Check(\"S.Tray.TopBar\", s.TopBarEnabled,", App("Services", "TrayService.cs"));
    }

    /// <summary>
    /// Phase 10: the weather is off by default and then makes no request at all (no network client exists until it is
    /// on and has a city); when on it talks only to Open-Meteo over HTTPS, without cookies or redirects, 8 seconds per
    /// request, every 30 minutes, and lets the client go when turned off or on exit.
    /// </summary>
    [Fact]
    public void Weather_IsOffByDefault_AndOnlyEverAsksOpenMeteo()
    {
        var s = new AppSettings();
        Assert.False(s.DockShowWeather);
        Assert.Equal("", s.DockWeatherCity);
        var weather = App("Services", "WeatherService.cs");
        // One place creates the client, and only RefreshAsync (weather on, a city set) asks for it.
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(weather, @"new HttpClient\("));
        Assert.Contains("new HttpClient(", DockAppAuditTests.MethodBody(weather, "private HttpClient EnsureClient()"));
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(weather, @"EnsureClient\(\)").Count);
        var refresh = DockAppAuditTests.MethodBody(weather, "public async Task RefreshAsync()");
        Assert.True(refresh.IndexOf("if (!s.DockShowWeather || s.DockWeatherCity.Length == 0 || _busy) return;", StringComparison.Ordinal)
                    < refresh.IndexOf("EnsureClient()", StringComparison.Ordinal));
        Assert.Contains("if (uri == null || !WeatherModel.IsAllowed(uri)) return null;", weather);
        foreach (var expected in new[] { "AllowAutoRedirect = false,", "UseCookies = false,", "Timeout = WeatherModel.RequestTimeout", "Interval = WeatherModel.RefreshInterval" })
            Assert.Contains(expected, weather);
        var apply = DockAppAuditTests.MethodBody(weather, "private void Apply()");
        Assert.True(apply.IndexOf("if (!s.DockShowWeather)", StringComparison.Ordinal) < apply.IndexOf("RefreshAsync()", StringComparison.Ordinal));
        var release = DockAppAuditTests.MethodBody(weather, "private void Release()");
        foreach (var expected in new[] { "_refresh.Stop();", "_cancel?.Cancel();", "_http?.Dispose();", "_http = null;", "token?.Dispose();" })
            Assert.Contains(expected, release);
        Assert.Contains("ExitResources.Shared.Register(\"Weather network client and refresh timer\", ReleaseOnExit);", weather);
        // No other DeskVault code talks to a weather service.
        foreach (var file in ShippingSources().Where(f => !f.EndsWith("WeatherService.cs", StringComparison.Ordinal) && !f.EndsWith("WeatherModel.cs", StringComparison.Ordinal)))
            Assert.DoesNotContain("open-meteo.com", File.ReadAllText(file), StringComparison.OrdinalIgnoreCase);

        var dock = App("Services", "DockService.cs");
        Assert.Contains("if (s.DockShowWeather)", DockAppAuditTests.MethodBody(dock, "private List<DockSlotData> BuildSlots()"));
        var popups = App("Services", "DockPopups.cs");
        Assert.Contains("_weather?.Close();", DockAppAuditTests.MethodBody(popups, "public void CloseAll()"));
        Assert.Contains("_weather.Dismissed += (_, _) => _dock.EngagementEnded();", popups);
        var card = App("Views", "DockWeatherPopup.cs");
        var closed = DockAppAuditTests.MethodBody(card, "protected override void OnClosed(EventArgs e)");
        Assert.Contains("ThemeService.ThemeChanged -= OnThemeChanged;", closed);
        Assert.Contains("weather.Changed -= OnWeatherChanged;", closed);
        Assert.Contains("if (Deactivated", card.Replace("Deactivated += (_, _) => Dismiss();", "if (Deactivated"));
    }

    /// <summary>The top bar's text, the quiet glyph and the weather tile's word meet WCAG AA on their surfaces.</summary>
    [Fact]
    public void TopBarAndWeather_MeetWcagAA()
    {
        var p = DockAppAuditTests.Palette();
        var failures = new List<string>();
        void Check(string text, string surface, bool darkText, bool darkSurface)
        {
            var t = darkText ? p[text].Dark : p[text].Light;
            var b = darkSurface ? p[surface].Dark : p[surface].Light;
            var ratio = DockAppAuditTests.WorstContrast(t, b);
            if (ratio < 4.5) failures.Add($"{text} ({(darkText ? "dark" : "light")}) on {surface} ({(darkSurface ? "dark" : "light")}): {ratio:0.00}:1");
        }
        foreach (var key in new[] { "TopBar.Text", "TopBar.SubText", "TopBar.Active" })
        {
            foreach (var style in new[] { "Glass", "Flat" })
            {
                Check(key, $"TopBar.{style}.Background", false, false);
                Check(key, $"TopBar.{style}.Background", true, true);
            }
            // The deep-dark style is dark in both themes: its text is always the light-on-dark kind.
            Check(key, "TopBar.DeepDark.Background", true, false);
            Check(key, "TopBar.DeepDark.Background", true, true);
        }
        foreach (var sky in new[] { "ClearDay", "ClearNight", "PartlyCloudy", "Cloudy", "Fog", "Drizzle", "Rain", "Snow", "Thunder", "None" })
            Check("Weather.Text", $"Weather.{sky}.Bottom", false, false);
        Assert.True(failures.Count == 0, string.Join("\n", failures));
        // Every kind of weather has its sky (and a clear night its own).
        foreach (var kind in Enum.GetNames<Core.Dock.WeatherKind>().Where(k => k != "Clear").Concat(new[] { "ClearDay", "ClearNight", "None" }))
            Assert.True(p.ContainsKey($"Weather.{kind}.Top") && p.ContainsKey($"Weather.{kind}.Bottom"), kind);
    }

    [Fact]
    public void DockPage_OffersTheAddOnSettings()
    {
        var page = App("Views", "Pages", "DockPage.xaml");
        foreach (var binding in new[]
                 {
                     "StackStyleIndex", "MinimizeEffectIndex", "ShowMinimized", "ShowWeather", "WeatherCity, UpdateSourceTrigger=PropertyChanged",
                     "ApplyWeatherCityCommand", "WeatherUnitIndex", "TopBarEnabled", "TopBarVisibilityIndex", "TopBarAllMonitors",
                     "TopBarShowNetwork", "TopBarShowSystem", "TopBarShowShortcuts", "TopBarShowClock",
                 })
            Assert.Contains("{Binding " + binding, page);
        // The top bar is the last section of the page.
        Assert.True(page.LastIndexOf("S.Dock.TopBar}", StringComparison.Ordinal) > page.LastIndexOf("S.Dock.Stacks}", StringComparison.Ordinal));
        var vm = App("ViewModels", "Dashboard", "DockPageViewModel.cs");
        Assert.Contains("Save(s => s.DockWeatherCity = city);", vm);
        Assert.Contains("Core.Dock.WeatherModel.CleanCity(WeatherCity)", vm);
    }
}
