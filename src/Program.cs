using System;
using System.Drawing;
using System.IO;
using System.Security;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Interop;
using Microsoft.Win32;
using Wpf = System.Windows;

namespace WebDesktop
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            bool first;
            const string instance = @"Local\WebDesktop.5F387601";
            using (var guard = new Mutex(false, instance, out first))
            {
                if (!first) return;
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                // Run the WPF dispatcher so the desktop editor processes composed text.
                WindowsFormsHost.EnableWindowsFormsInterop();
                var dispatcher = Wpf.Threading.Dispatcher.CurrentDispatcher;
                using (var app = new DesktopApp(Array.IndexOf(args, DesktopApp.StartHiddenArgument) >= 0))
                {
                    app.ThreadExit += delegate { dispatcher.BeginInvokeShutdown(Wpf.Threading.DispatcherPriority.Normal); };
                    Wpf.Threading.Dispatcher.Run();
                }
                GC.KeepAlive(guard);
            }
        }
    }

    internal sealed class DesktopWindow : Wpf.Window
    {
        private const int WmMouseActivate = 0x0021;
        private const int HtClient = 1;
        private const int MaActivate = 1;
        internal readonly BrowserSurface Browser = new BrowserSurface();
        internal Rectangle[] VisibleContent { get; private set; }
        internal event Action RegionsChanged;
        internal IntPtr Handle { get { return new WindowInteropHelper(this).Handle; } }

        internal DesktopWindow()
        {
            Title = "网页桌面";
            WindowStyle = Wpf.WindowStyle.None;
            ResizeMode = Wpf.ResizeMode.NoResize;
            AllowsTransparency = true;
            ShowActivated = false;
            ShowInTaskbar = false;
            WindowStartupLocation = Wpf.WindowStartupLocation.Manual;
            // Explorer sets the final bounds after attaching the native window.
            Left = Top = -32000;
            Width = 320;
            Height = 200;
            // Zero-alpha pixels in a layered window pass mouse clicks to Explorer.
            // One alpha step keeps the empty input clickable within its native region.
            Background = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromArgb(1, 0, 0, 0));
            VisibleContent = new Rectangle[0];
            Content = Browser;
            SourceInitialized += delegate { HwndSource.FromHwnd(Handle).AddHook(OnWindowMessage); };
            Closed += delegate { Browser.Dispose(); };
            Browser.ContentRegionsChanged += delegate(Rectangle[] regions) {
                VisibleContent = regions;
                if (RegionsChanged != null) RegionsChanged();
            };
        }

        internal void Navigate(SearchEngine engine, bool aiSearch)
        {
            Browser.LoadHome(engine.Home, engine.Name, aiSearch);
        }

        internal IntPtr EnsureHandle()
        {
            return new WindowInteropHelper(this).EnsureHandle();
        }

        internal Size PreferredSizeInPixels(IntPtr handle)
        {
            if (!Browser.UsesCompactWindow) return Size.Empty;
            var source = HwndSource.FromHwnd(handle);
            if (source == null || source.CompositionTarget == null) return Size.Empty;
            var scale = source.CompositionTarget.TransformToDevice;
            Wpf.Size logical = BrowserSurface.CompactWindowSize;
            return new Size((int)Math.Ceiling(logical.Width * scale.M11), (int)Math.Ceiling(logical.Height * scale.M22));
        }

        private static IntPtr OnWindowMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message != WmMouseActivate || (lParam.ToInt64() & 0xffff) != HtClient) return IntPtr.Zero;
            // Activate on this click and deliver it to the WebView in the same input sequence.
            handled = true;
            return new IntPtr(MaActivate);
        }
    }

    internal sealed class DesktopApp : ApplicationContext
    {
        private readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        private readonly Wpf.Threading.Dispatcher dispatcher = Wpf.Threading.Dispatcher.CurrentDispatcher;
        private readonly NotifyIcon tray;
        private readonly Icon appIcon;
        private readonly DesktopShortcuts shortcuts;
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly ToolStripMenuItem toggleSearchBarItem = new ToolStripMenuItem();
        private readonly ToolStripMenuItem shortcutSettingsItem = new ToolStripMenuItem("快捷键设置");
        private readonly ToolStripMenuItem startup = new ToolStripMenuItem("开启开机启动");
        internal const string StartHiddenArgument = "--start-hidden";
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = "WebDesktop";
        private static readonly string LegacyStartupCommand = "\"" + Application.ExecutablePath + "\"";
        private static readonly string StartupCommand = LegacyStartupCommand + " " + StartHiddenArgument;
        private DesktopWindow desktop;
        private SettingsForm transparencySettings;
        private ShortcutSettingsForm shortcutSettings;
        private SearchEnginesForm engineSettings;
        private bool aiSearch;
        private bool restoreDesktopOnManagerHide;
        private Preferences preferences = Preferences.Read();
        private Rectangle[] icons;
        private bool attached;
        private bool readingIcons;
        private int generation;
        private readonly System.Diagnostics.Stopwatch iconAge = new System.Diagnostics.Stopwatch();
        private bool enabled;
        private bool startupShortcutsResolved;
        private bool exiting;
        private bool needsNavigation = true;
        private string draftQuery = "";
        private string hostError;
        private int tick;

        private SearchEngines CurrentEngines { get { return aiSearch ? preferences.AiEngines : preferences.Engines; } }

        internal DesktopApp(bool startHidden)
        {
            enabled = !startHidden;
            appIcon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            toggleSearchBarItem.Click += delegate { SetEnabled(!enabled); };
            menu.Items.Add(toggleSearchBarItem);
            menu.Items.Add("管理搜索引擎", null, delegate { ShowSearchEngines(); });
            menu.Items.Add("设置透明度", null, delegate { ShowTransparencySettings(); });
            shortcutSettingsItem.Click += delegate { ShowShortcutSettings(); };
            menu.Items.Add(shortcutSettingsItem);
            menu.Items.Add(startup);
            menu.Items.Add("退出网页桌面", null, delegate { ExitThread(); });
            menu.Opening += delegate { UpdateStartup(false); };
            startup.Click += delegate { UpdateStartup(true); };
            tray = new NotifyIcon { Text = "网页桌面", Icon = appIcon, ContextMenuStrip = menu, Visible = true };
            tray.MouseDoubleClick += delegate(object sender, MouseEventArgs args) {
                if (args.Button == MouseButtons.Left) SetEnabled(true);
            };
            shortcuts = new DesktopShortcuts(
                delegate { return preferences.Shortcuts; }, CanHandleShortcut,
                QueueShortcut, delegate { return shortcutSettings != null && shortcutSettings.IsRecording; },
                delegate(Keys keys) { return shortcutSettings != null && shortcutSettings.QueueCapture(keys); });
            timer.Interval = 400;
            timer.Tick += delegate {
                if (desktop != null) desktop.Browser.UpdateMouseHitTesting();
                if (enabled && (tick++ % 5 == 0)) Attach();
                if (enabled && attached)
                {
                    if (icons != null && iconAge.ElapsedMilliseconds > 3500)
                    {
                        icons = null;
                        ApplyRegion();
                    }
                    if (!readingIcons) ReadIcons();
                }
            };
            if (enabled)
            {
                UpdateStartup(false, upgradeLegacy: true);
                ResolveStartupShortcuts();
                if (enabled) timer.Start();
            }
            UpdateTrayText();
        }

        private void ResolveStartupShortcuts()
        {
            if (startupShortcutsResolved) return;
            startupShortcutsResolved = true;
            ShortcutBindings resolved = preferences.Shortcuts.KeepBindings(ConfirmStartupShortcut);
            if (resolved != preferences.Shortcuts)
            {
                preferences = new Preferences(preferences.Engines, preferences.AiEngines, preferences.Transparency, resolved);
                string error = WritePreferences(preferences);
                if (error != null)
                    MessageBox.Show(error + "\n本次运行已清空你拒绝保留的快捷键。", "WebDesk 快捷键设置",
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            if (!shortcuts.IsInstalled)
                tray.ShowBalloonTip(5000, "网页桌面", "无法启用桌面快捷键。", ToolTipIcon.Warning);
            else NotifyMissingEngineShortcuts();
        }

        private static bool ConfirmStartupShortcut(string label, Keys binding)
        {
            string conflict = ShortcutConflicts.Check(binding);
            if (conflict == null) return true;
            string combination = new KeysConverter().ConvertToString(binding);
            string message = "「" + label + "」的 " + combination + " " + conflict +
                "\n\n是否保留这个快捷键？选择「否」会清空此项设置。";
            return MessageBox.Show(message, "WebDesk 快捷键冲突", MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void Attach()
        {
            if (exiting || !enabled) return;
            if (desktop == null)
            {
                desktop = new DesktopWindow();
                desktop.Browser.DraftQuery = draftQuery;
                desktop.Browser.Problem += delegate(string reason) {
                    MessageBox.Show(reason, "桌面搜索 · " + CurrentEngines.Current.Name,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                desktop.RegionsChanged += ApplyRegion;
                DesktopWindow window = desktop;
                window.Browser.PreferredWindowSizeChanged += delegate {
                    dispatcher.BeginInvoke(new Action(delegate {
                        if (desktop == window && attached) Attach();
                    }));
                };
                desktop.Closing += delegate(object sender, System.ComponentModel.CancelEventArgs e) {
                    if (enabled && !exiting)
                    {
                        e.Cancel = true;
                        // Leave the Closing event before releasing the render window.
                        desktop.Dispatcher.BeginInvoke(new Action(delegate { if (!exiting) SetEnabled(false); }));
                    }
                };
                desktop.Closed += delegate { ForgetDesktop(); desktop = null; };
                needsNavigation = true;
            }
            string error;
            bool boundsChanged;
            // A visible top-level window can dismiss Windows' Show Desktop state.
            // Attach the hidden HWND to Explorer before WPF makes it visible.
            IntPtr handle = desktop.EnsureHandle();
            attached = false;
            if (!DesktopHost.TryAttach(handle, desktop.PreferredSizeInPixels(handle), out boundsChanged, out error))
            {
                ForgetDesktop();
                desktop.Hide();
                ReportIssue(error);
                return;
            }
            if (!desktop.IsVisible) desktop.Show();
            if (boundsChanged) desktop.UpdateLayout();
            attached = true;
            desktop.Browser.Opacity = (100 - preferences.Transparency) / 100.0;
            if (!ApplyCurrentRegion())
            {
                HideFailedOverlay();
                return;
            }
            if (needsNavigation)
            {
                needsNavigation = false;
                desktop.Navigate(CurrentEngines.Current, aiSearch);
            }
        }

        private void ForgetDesktop()
        {
            attached = false;
            icons = null;
            generation++;
        }

        private void ReportIssue(string error)
        {
            if (error == hostError) return;
            hostError = error;
            tray.ShowBalloonTip(5000, "网页桌面", error, ToolTipIcon.Warning);
        }

        private void HideFailedOverlay()
        {
            ForgetDesktop();
            desktop.Hide();
            DesktopHost.Detach(desktop.Handle);
            ReportIssue("暂时无法应用网页透明区域，正在重试。");
        }

        private bool ApplyCurrentRegion()
        {
            return DesktopHost.TrySetRegion(desktop.Handle, enabled ? desktop.VisibleContent : null, icons);
        }

        private void ApplyRegion()
        {
            if (attached && !exiting && desktop != null && desktop.Handle != IntPtr.Zero && !ApplyCurrentRegion())
                HideFailedOverlay();
        }

        private async void ReadIcons()
        {
            readingIcons = true;
            int currentGeneration = generation;
            try
            {
                var next = await Task.Run(delegate {
                    Rectangle[] bounds;
                    return DesktopIcons.TryRead(out bounds) ? bounds : null;
                });
                if (exiting || !attached || currentGeneration != generation) return;
                if (next != null) { iconAge.Restart(); hostError = null; }
                else ReportIssue("暂时无法读取桌面图标位置，网页会在资源管理器就绪后显示。");
                if (!System.Collections.StructuralComparisons.StructuralEqualityComparer.Equals(next, icons))
                {
                    icons = next;
                    ApplyRegion();
                }
            }
            finally { readingIcons = false; }
        }

        private void UpdateStartup(bool toggle, bool upgradeLegacy = false)
        {
            try
            {
                using (var key = toggle ? Registry.CurrentUser.CreateSubKey(RunKey) : Registry.CurrentUser.OpenSubKey(RunKey))
                {
                    startup.Enabled = true;
                    startup.Text = StartupMenuText(key, toggle);
                    if (!upgradeLegacy || !HasLegacyStartupEntry(key)) return;
                }
                using (var key = Registry.CurrentUser.OpenSubKey(RunKey, true))
                {
                    if (HasLegacyStartupEntry(key)) key.SetValue(RunValue, StartupCommand, RegistryValueKind.String);
                }
            }
            catch (UnauthorizedAccessException e) { ReportStartupError(e); }
            catch (SecurityException e) { ReportStartupError(e); }
            catch (IOException e) { ReportStartupError(e); }
        }

        internal static string StartupMenuText(RegistryKey key, bool toggle)
        {
            if (toggle)
            {
                if (key == null) throw new UnauthorizedAccessException("无法写入当前用户的启动项。");
                if (HasStartupEntry(key)) key.DeleteValue(RunValue, false);
                else key.SetValue(RunValue, StartupCommand, RegistryValueKind.String);
            }
            return HasStartupEntry(key) ? "关闭开机启动" : "开启开机启动";
        }

        private static bool HasStartupEntry(RegistryKey key)
        {
            return key != null && !String.IsNullOrWhiteSpace(key.GetValue(RunValue) as string);
        }

        private static bool HasLegacyStartupEntry(RegistryKey key)
        {
            return key != null && String.Equals(key.GetValue(RunValue) as string, LegacyStartupCommand,
                StringComparison.OrdinalIgnoreCase);
        }

        private void ReportStartupError(Exception error)
        {
            startup.Enabled = false;
            tray.ShowBalloonTip(5000, "无法访问开机启动设置", error.Message, ToolTipIcon.Warning);
        }

        private void SetEnabled(bool value)
        {
            enabled = value;
            if (value)
            {
                // 开机隐藏启动时等到用户唤醒再提示快捷键冲突。
                ResolveStartupShortcuts();
                if (!enabled || exiting) return;
                Attach();
                if (attached && !readingIcons) ReadIcons();
                timer.Start();
            }
            else
            {
                timer.Stop();
                // Disposing the WebView stops capture of the desktop-sized render surface.
                if (desktop != null) draftQuery = desktop.Browser.DraftQuery;
                CloseDesktop();
            }
            UpdateTrayText();
        }

        private void CloseDesktop()
        {
            if (desktop == null) return;
            desktop.Hide();
            DesktopHost.Detach(desktop.Handle);
            desktop.Close();
        }

        private void UpdateTrayText()
        {
            bool missingSwitch = preferences.Shortcuts.PreviousEngine == Keys.None || preferences.Shortcuts.NextEngine == Keys.None;
            string status = "网页桌面 V" + typeof(Program).Assembly.GetName().Version.ToString(2);
            if (!enabled) status += " · 搜索栏休眠中";
            tray.Text = missingSwitch ? status + " · 切换键待设置" : status;
            toggleSearchBarItem.Text = enabled ? "隐藏搜索栏" : "唤醒搜索栏";
            shortcutSettingsItem.Text = missingSwitch ? "快捷键设置（切换键待设置）" : "快捷键设置";
        }

        private void NotifyMissingEngineShortcuts()
        {
            string notice = ShortcutBindings.EngineSwitchNotice(preferences.Shortcuts.PreviousEngine, preferences.Shortcuts.NextEngine);
            if (notice != null) tray.ShowBalloonTip(8500, "搜索引擎切换", notice, ToolTipIcon.Warning);
        }

        private void ShowTransparencySettings()
        {
            if (transparencySettings == null || transparencySettings.IsDisposed)
            {
                transparencySettings = new SettingsForm(preferences.Transparency, delegate(int transparency) {
                    return ApplyPreferences(new Preferences(preferences.Engines, preferences.AiEngines, transparency, preferences.Shortcuts));
                }, appIcon);
                transparencySettings.Show();
            }
            if (hostError != null) transparencySettings.ShowIssue(hostError);
            transparencySettings.WindowState = FormWindowState.Normal;
            transparencySettings.Activate();
        }

        private void ShowShortcutSettings()
        {
            if (shortcutSettings == null || shortcutSettings.IsDisposed)
            {
                shortcutSettings = new ShortcutSettingsForm(preferences.Shortcuts, delegate(ShortcutBindings updated) {
                    return ApplyPreferences(new Preferences(preferences.Engines, preferences.AiEngines, preferences.Transparency, updated));
                }, appIcon);
                shortcutSettings.Show();
            }
            shortcutSettings.WindowState = FormWindowState.Normal;
            shortcutSettings.Activate();
        }

        private void ShowSearchEngines()
        {
            if (engineSettings == null || engineSettings.IsDisposed)
            {
                engineSettings = new SearchEnginesForm(useAi => useAi ? preferences.AiEngines : preferences.Engines,
                    ApplyEngines, aiSearch, appIcon);
            }
            if (!engineSettings.Visible)
            {
                restoreDesktopOnManagerHide = DesktopHost.IsDesktopForeground();
                engineSettings.Show();
            }
            engineSettings.WindowState = FormWindowState.Normal;
            engineSettings.Activate();
        }

        private bool CanHandleShortcut(DesktopShortcutAction action)
        {
            if (exiting) return false;
            if (action == DesktopShortcutAction.ToggleEngineManager)
                return (engineSettings != null && Form.ActiveForm == engineSettings) || DesktopHost.IsDesktopForeground();
            return (action == DesktopShortcutAction.ToggleSearchBar || (enabled && attached)) && DesktopHost.IsDesktopForeground();
        }

        private void QueueShortcut(DesktopShortcutAction action)
        {
            dispatcher.BeginInvoke(new Action(delegate {
                if (exiting) return;
                if (action == DesktopShortcutAction.ToggleSearchBar)
                {
                    SetEnabled(!enabled);
                    return;
                }
                if (action == DesktopShortcutAction.ToggleEngineManager)
                {
                    if (engineSettings == null || !engineSettings.Visible) ShowSearchEngines();
                    else
                    {
                        if (restoreDesktopOnManagerHide && Form.ActiveForm == engineSettings)
                            DesktopHost.ActivateDesktop();
                        engineSettings.Hide();
                    }
                    return;
                }
                if (!enabled || !attached) return;
                if (action == DesktopShortcutAction.PreviousMode || action == DesktopShortcutAction.NextMode)
                {
                    // 两种模式按任意方向循环都会到另一种。
                    aiSearch = !aiSearch;
                    needsNavigation = true;
                    Attach();
                    return;
                }
                int direction = action == DesktopShortcutAction.PreviousEngine ? -1 : 1;
                string error = ApplyEngines(CurrentEngines.MoveCurrent(direction), aiSearch);
                if (error != null) tray.ShowBalloonTip(5000, "桌面搜索", error, ToolTipIcon.Warning);
            }));
        }

        private string ApplyEngines(SearchEngines updated, bool updateAi)
        {
            if (updated == (updateAi ? preferences.AiEngines : preferences.Engines)) return null;
            return ApplyPreferences(new Preferences(updateAi ? preferences.Engines : updated,
                updateAi ? updated : preferences.AiEngines, preferences.Transparency, preferences.Shortcuts));
        }

        private string ApplyPreferences(Preferences updated)
        {
            string error = WritePreferences(updated);
            if (error != null) return error;

            bool shortcutsChanged = updated.Shortcuts != preferences.Shortcuts;
            SearchEngine previous = CurrentEngines.Current;
            SearchEngine current = (aiSearch ? updated.AiEngines : updated.Engines).Current;
            needsNavigation |= previous.Id != current.Id || previous.Home != current.Home || previous.Name != current.Name;
            preferences = updated;
            if (enabled) Attach();
            if (shortcutsChanged)
            {
                UpdateTrayText();
                NotifyMissingEngineShortcuts();
            }
            return null;
        }

        private static string WritePreferences(Preferences updated)
        {
            try { updated.Write(); }
            catch (IOException ex) { return "无法保存设置。\n" + ex.Message; }
            catch (UnauthorizedAccessException ex) { return "无法保存设置。\n" + ex.Message; }
            return null;
        }

        protected override void ExitThreadCore()
        {
            exiting = true;
            timer.Stop();
            shortcuts.Dispose();
            tray.Visible = false;
            if (transparencySettings != null) transparencySettings.Dispose();
            if (shortcutSettings != null) shortcutSettings.Dispose();
            if (engineSettings != null) engineSettings.Dispose();
            CloseDesktop();
            base.ExitThreadCore();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                shortcuts.Dispose();
                tray.Dispose();
                menu.Dispose();
                appIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
