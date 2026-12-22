using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using Rectangle = System.Drawing.Rectangle;

namespace WebDesktop
{
    public sealed class BrowserSurface : Grid, IDisposable
    {
        private const double SearchBarWidth = 640;
        private const double SearchBarMargin = 16;
        private const double IdleViewportHeight = 320;
        internal static readonly Size CompactWindowSize = new Size(SearchBarWidth + SearchBarMargin, IdleViewportHeight);
        private static readonly Rectangle[] EmptyRegions = new Rectangle[0];
        private readonly Action<Uri> openExternal;
        private readonly Action<string> copyAiQuery;
        private readonly BrowserPaste browserPaste;
        private readonly Grid webContent = new Grid { Opacity = 0, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Top };
        private readonly Canvas searchBar = new Canvas { Visibility = Visibility.Collapsed };
        private readonly Border fieldFrame = new Border {
            BorderBrush = new SolidColorBrush(Color.FromRgb(130, 144, 159)),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6)
        };
        private readonly TextBox localQuery = new TextBox {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Padding = new Thickness(11, 0, 11, 0),
            Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 16, FontFamily = new FontFamily("Microsoft YaHei UI"),
            VerticalContentAlignment = VerticalAlignment.Center
        };
        private readonly Button engineButton = new Button { Cursor = System.Windows.Input.Cursors.Hand, Template = CreateButtonTemplate() };
        private readonly TextBlock engineButtonText = new TextBlock {
            Foreground = Brushes.White, FontSize = 16, FontFamily = new FontFamily("Microsoft YaHei UI"),
            TextAlignment = TextAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(3, 0, 3, 0), VerticalAlignment = VerticalAlignment.Center
        };
        private WebView2CompositionControl view;
        private bool disposed;
        private bool initializing;
        private bool ready;
        private bool aiSearch;
        private bool keepFullViewport;
        private uint browserProcessId;
        private Uri home;
        private Uri requested;
        private ulong? homeNavigation;
        private readonly string regionPrefix = "desktop-regions-" + Guid.NewGuid().ToString("N") + "|";
        private string documentPrefix;
        private string query = "";
        private Rectangle[] webRegions = EmptyRegions;
        private int webRegionViewportWidth;

        public event Action<string> StatusChanged;
        public event Action<string> Problem;
        public event Action<Rectangle[]> ContentRegionsChanged;
        internal event Action PreferredWindowSizeChanged;
        internal bool UsesCompactWindow { get; private set; }

        internal string DraftQuery
        {
            get { return query; }
            set { query = value; }
        }

        public BrowserSurface() : this(OpenInDefaultBrowser)
        {
            browserPaste = new BrowserPaste();
        }

        public BrowserSurface(Action<Uri> openExternal) : this(openExternal, CopyAiQuery) { }

        internal BrowserSurface(Action<Uri> openExternal, Action<string> copyAiQuery)
        {
            if (openExternal == null) throw new ArgumentNullException("openExternal");
            if (copyAiQuery == null) throw new ArgumentNullException("copyAiQuery");
            this.openExternal = openExternal;
            this.copyAiQuery = copyAiQuery;
            fieldFrame.Child = localQuery;
            System.Windows.Automation.AutomationProperties.SetName(localQuery, "搜索关键词");
            localQuery.TextChanged += delegate { query = localQuery.Text; };
            engineButton.Content = engineButtonText;
            engineButton.Click += delegate { SubmitLocalQuery(); };
            searchBar.Children.Add(fieldFrame);
            searchBar.Children.Add(engineButton);
            Children.Add(searchBar);
            Children.Add(webContent);
            Loaded += delegate {
                RefreshSurface();
                if (home != null && requested == null && documentPrefix == null) LoadCurrentHome();
            };
            SizeChanged += delegate { RefreshSurface(); };
        }

        private static ControlTemplate CreateButtonTemplate()
        {
            var frame = new FrameworkElementFactory(typeof(Border));
            frame.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromRgb(40, 88, 165)));
            frame.SetValue(Border.CornerRadiusProperty, new CornerRadius(6));
            var content = new FrameworkElementFactory(typeof(ContentPresenter));
            content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
            frame.AppendChild(content);
            return new ControlTemplate(typeof(Button)) { VisualTree = frame };
        }

        private sealed class SearchWebView : WebView2CompositionControl
        {
            protected override void OnRender(DrawingContext drawingContext)
            {
                // Give WPF a hit surface even before WebView2 paints its first transparent frame.
                drawingContext.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
                base.OnRender(drawingContext);
            }
        }

        public static bool TryGetWebUri(string text, out Uri uri)
        {
            uri = null;
            Uri parsed;
            if (String.IsNullOrWhiteSpace(text) || !Uri.TryCreate(text, UriKind.Absolute, out parsed))
                return false;
            if ((parsed.Scheme != Uri.UriSchemeHttps && parsed.Scheme != Uri.UriSchemeHttp)
                || parsed.Host.Length == 0 || parsed.UserInfo.Length != 0)
                return false;
            uri = parsed;
            return true;
        }

        public void LoadHome(Uri page)
        {
            LoadHome(page, "搜索");
        }

        internal void LoadHome(Uri page, string buttonName, bool aiSearch = false)
        {
            Uri validPage;
            if (page == null || !page.IsAbsoluteUri || !TryGetWebUri(page.AbsoluteUri, out validPage))
                throw new ArgumentException("需要有效的 HTTP 或 HTTPS 网址。", "page");
            if (browserPaste != null) browserPaste.Cancel();
            home = validPage;
            this.aiSearch = aiSearch;
            engineButtonText.Text = buttonName;
            engineButton.ToolTip = (aiSearch ? "AI 搜索 · " : "") + buttonName;
            System.Windows.Automation.AutomationProperties.SetName(engineButton, buttonName);
            System.Windows.Automation.AutomationProperties.SetName(localQuery, aiSearch ? "AI 提问" : "搜索关键词");
            ResetDocument();
            if (aiSearch) ReleaseWebView();
            else if (IsLoaded) LoadCurrentHome();
        }

        private async void LoadCurrentHome()
        {
            if (initializing || disposed || aiSearch) return;
            WebView2CompositionControl currentView = view;
            try
            {
                if (!ready)
                {
                    currentView = null;
                    ReleaseWebView();
                    view = currentView = new SearchWebView { DefaultBackgroundColor = System.Drawing.Color.Transparent };
                    initializing = true;
                    currentView.IsKeyboardFocusWithinChanged += delegate { UpdateWebViewport(); };
                    webContent.Children.Add(currentView);
                    var folder = Path.Combine(Preferences.DataFolder, "BrowserProfile");
                    var environment = await CoreWebView2Environment.CreateAsync(null, folder);
                    if (currentView != view) return;
                    await currentView.EnsureCoreWebView2Async(environment);
                    if (currentView != view) return;
                    var core = currentView.CoreWebView2;
                    browserProcessId = core.BrowserProcessId;
                    core.Settings.IsZoomControlEnabled = false;
                    UpdateMouseHitTesting();
                    core.NavigationStarting += OnNavigationStarting;
                    core.DOMContentLoaded += OnDomContentLoaded;
                    core.NavigationCompleted += OnNavigationCompleted;
                    core.NewWindowRequested += OnNewWindow;
                    core.LaunchingExternalUriScheme += delegate(object sender, CoreWebView2LaunchingExternalUriSchemeEventArgs args) { args.Cancel = true; };
                    core.ProcessFailed += OnProcessFailed;
                    core.WebMessageReceived += OnRegionMessage;
                    await core.AddScriptToExecuteOnDocumentCreatedAsync(BrowserRegions.Script(regionPrefix));
                    if (currentView != view) return;
                    ready = true;
                }
                if (aiSearch) return;
                requested = home;
                homeNavigation = null;
                currentView.CoreWebView2.Navigate(requested.AbsoluteUri);
                Notify(StatusChanged, "正在加载网页");
            }
            catch (WebView2RuntimeNotFoundException)
            {
                if (disposed || currentView != view) return;
                ready = false;
                ResetDocument("需要 Microsoft Edge WebView2 运行时。安装后请退出并重新打开网页桌面。");
            }
            catch (Exception ex)
            {
                if (disposed || currentView != view) return;
                ready = false;
                ResetDocument("网页加载失败。\n" + ex.Message);
            }
            finally { if (currentView == view) initializing = false; }
        }

        private bool IsCurrentWebView(object sender)
        {
            return view != null && ReferenceEquals(view.CoreWebView2, sender);
        }

        private void OnRegionMessage(object sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            var core = (CoreWebView2)sender;
            if (!IsCurrentWebView(core) ||
                documentPrefix == null || !String.Equals(args.Source, core.Source, StringComparison.Ordinal)) return;
            string message;
            try { message = args.TryGetWebMessageAsString(); }
            catch (ArgumentException) { return; } // Other page scripts may post structured messages.
            string queryPrefix = documentPrefix + "q|";
            if (message != null && message.StartsWith(queryPrefix, StringComparison.Ordinal))
            {
                query = message.Substring(queryPrefix.Length);
                return;
            }
            var source = PresentationSource.FromVisual(this);
            if (source == null || source.CompositionTarget == null) return;
            var scale = source.CompositionTarget.TransformToDevice;
            var pixels = new System.Drawing.Size((int)Math.Ceiling(webContent.ActualWidth * scale.M11),
                (int)Math.Ceiling(webContent.ActualHeight * scale.M22));
            Rectangle[] regions = BrowserRegions.Decode(message, documentPrefix, pixels);
            if (regions != null)
            {
                // 页面可能按视口大小切换布局。缩小后失去搜索框时，当前页面使用完整工作区。
                if (webRegions.Length >= 2 && regions.Length < 2 && UsesCompactWindow)
                    keepFullViewport = true;
                if (webRegions.Length < 2 && regions.Length >= 2)
                    core.PostWebMessageAsString(documentPrefix + "q|" + query);
                webRegions = regions;
                webRegionViewportWidth = pixels.Width;
                RefreshSurface();
            }
        }

        private void ResetDocument(string status = null)
        {
            documentPrefix = null;
            requested = null;
            homeNavigation = null;
            keepFullViewport = false;
            webRegions = EmptyRegions;
            webRegionViewportWidth = 0;
            RefreshSurface();
            if (status != null) Notify(StatusChanged, status);
        }

        private void RefreshSurface()
        {
            if (disposed) return;
            bool showPage = webRegions.Length >= 2;
            bool focusPage = showPage && localQuery.IsKeyboardFocused;
            bool focusLocal = !showPage && view != null && view.IsKeyboardFocusWithin;
            searchBar.Visibility = home != null ? Visibility.Visible : Visibility.Collapsed;
            // The native bar stays in place. A usable page paints only its text and suggestions over it.
            webContent.Opacity = showPage ? 1 : 0;
            webContent.IsHitTestVisible = showPage;
            localQuery.Visibility = showPage ? Visibility.Hidden : Visibility.Visible;
            if (!showPage && localQuery.Text != query) localQuery.Text = query;
            engineButton.IsHitTestVisible = engineButton.Focusable = engineButton.IsDefault = !showPage;

            if (focusPage && view.Focus())
                view.CoreWebView2.PostWebMessageAsString(documentPrefix + "f|");
            else if (focusLocal && localQuery.Focus())
                localQuery.CaretIndex = localQuery.Text.Length;

            UpdateWebViewport();
            double bar = Math.Min(SearchBarWidth, Math.Max(0, ActualWidth - SearchBarMargin));
            double button = Math.Min(84, Math.Min(bar, ActualWidth * 0.24));
            double height = Math.Min(ActualHeight, 40);
            double left = (ActualWidth - bar) / 2;
            var fieldBounds = new Rect(left, 0, Math.Max(0, bar - button - 6), height);
            var buttonBounds = new Rect(left + bar - button, 0, button, height);
            PlaceControl(fieldFrame, fieldBounds);
            PlaceControl(engineButton, buttonBounds);

            var source = PresentationSource.FromVisual(this);
            if (ContentRegionsChanged == null || source == null || source.CompositionTarget == null) return;
            if (home == null || button == 0 || height == 0)
            {
                ContentRegionsChanged(EmptyRegions);
                return;
            }
            var scale = source.CompositionTarget.TransformToDevice;
            // 窗口宽度变化后，联想词的可点击区域以网页上报的新坐标为准。
            bool suggestionsInCurrentViewport = showPage && webRegionViewportWidth == (int)Math.Ceiling(ActualWidth * scale.M11);
            var regions = new Rectangle[suggestionsInCurrentViewport ? webRegions.Length : 2];
            regions[0] = ToPixels(fieldBounds, scale);
            regions[1] = ToPixels(buttonBounds, scale);
            if (regions.Length > 2) Array.Copy(webRegions, 2, regions, 2, regions.Length - 2);
            ContentRegionsChanged(regions);
        }

        private void UpdateWebViewport()
        {
            if (disposed) return;
            // 网页识别搜索框、获得输入焦点或显示联想词时使用完整工作区。
            bool idle = !keepFullViewport && view != null && webRegions.Length == 2 && !view.IsKeyboardFocusWithin;
            webContent.Height = idle ? Math.Min(ActualHeight, IdleViewportHeight) : ActualHeight;

            bool compact = aiSearch || idle;
            if (UsesCompactWindow == compact) return;
            UsesCompactWindow = compact;
            if (PreferredWindowSizeChanged != null) PreferredWindowSizeChanged();
        }

        private static void PlaceControl(FrameworkElement control, Rect bounds)
        {
            Canvas.SetLeft(control, bounds.X);
            control.Width = bounds.Width;
            control.Height = bounds.Height;
        }

        private static Rectangle ToPixels(Rect bounds, Matrix scale)
        {
            if (bounds.Width == 0) return Rectangle.Empty;
            return Rectangle.FromLTRB((int)Math.Floor(bounds.Left * scale.M11), (int)Math.Floor(bounds.Top * scale.M22),
                (int)Math.Ceiling(bounds.Right * scale.M11), (int)Math.Ceiling(bounds.Bottom * scale.M22));
        }

        private void OnNavigationStarting(object sender, CoreWebView2NavigationStartingEventArgs e)
        {
            Uri target;
            if (aiSearch || !IsCurrentWebView(sender) || !TryGetWebUri(e.Uri, out target))
            {
                e.Cancel = true;
                return;
            }
            // Only the requested top-level load and its HTTP redirects replace the desktop.
            if (!e.IsRedirected && requested != null &&
                target.Scheme == requested.Scheme && target.IdnHost == requested.IdnHost &&
                target.Port == requested.Port && target.PathAndQuery == requested.PathAndQuery &&
                target.Fragment == requested.Fragment)
            {
                homeNavigation = e.NavigationId;
                return;
            }
            if (e.IsRedirected && homeNavigation == e.NavigationId) return;
            e.Cancel = true;
            if (e.IsUserInitiated && webRegions.Length >= 2) OpenExternal(target);
        }

        private void OnNavigationCompleted(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (!IsCurrentWebView(sender) || e.NavigationId != homeNavigation) return;
            requested = null;
            homeNavigation = null;
            if (e.IsSuccess && e.HttpStatusCode < 400)
            {
                ConfigureDocument((CoreWebView2)sender);
                Notify(StatusChanged, "加载完成");
            }
            else if (e.WebErrorStatus != CoreWebView2WebErrorStatus.OperationCanceled)
            {
                ResetDocument("无法加载搜索引擎主页。请检查网址和网络。\n" +
                    (e.HttpStatusCode >= 400 ? "HTTP " + e.HttpStatusCode : e.WebErrorStatus.ToString()));
            }
        }

        private void OnDomContentLoaded(object sender, CoreWebView2DOMContentLoadedEventArgs e)
        {
            if (IsCurrentWebView(sender) && e.NavigationId == homeNavigation) ConfigureDocument((CoreWebView2)sender);
        }

        private void ConfigureDocument(CoreWebView2 core)
        {
            if (documentPrefix != null) return;
            UpdateMouseHitTesting();
            documentPrefix = regionPrefix + Guid.NewGuid().ToString("N") + "|";
            core.PostWebMessageAsString(documentPrefix + "h|" + home.AbsoluteUri);
        }

        private void OnNewWindow(object sender, CoreWebView2NewWindowRequestedEventArgs e)
        {
            e.Handled = true;
            Uri target;
            if (IsCurrentWebView(sender) && e.IsUserInitiated && webRegions.Length >= 2 && TryGetWebUri(e.Uri, out target)) OpenExternal(target);
        }

        private void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            if (!IsCurrentWebView(sender) || (e.ProcessFailedKind != CoreWebView2ProcessFailedKind.BrowserProcessExited &&
                e.ProcessFailedKind != CoreWebView2ProcessFailedKind.RenderProcessExited)) return;
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited) browserProcessId = 0;
            ready = false;
            ResetDocument("网页进程已退出。请重新切换搜索引擎或重启网页桌面。");
        }

        private static void OpenInDefaultBrowser(Uri uri)
        {
            using (var process = Process.Start(new ProcessStartInfo(uri.AbsoluteUri) { UseShellExecute = true })) { }
        }

        private void SubmitLocalQuery()
        {
            if (home == null) return;
            if (browserPaste != null) browserPaste.Cancel();

            if (aiSearch)
            {
                SubmitAiQuery();
                return;
            }

            string keyword = localQuery.Text.Trim();
            Uri target = home;
            if (keyword.Length != 0 && home.AbsolutePath == "/" &&
                (home.IdnHost == "www.baidu.com" || home.IdnHost == "baidu.com"))
            {
                string encoded = WebUtility.UrlEncode(keyword);
                if (!TryGetWebUri("https://www.baidu.com/s?wd=" + encoded, out target))
                {
                    Notify(Problem, "百度搜索关键词太长，请缩短后重试。");
                    return;
                }
            }
            OpenExternal(target);
        }

        private static void CopyAiQuery(string question)
        {
            var text = new System.Windows.Forms.DataObject(System.Windows.Forms.DataFormats.UnicodeText, question);
            System.Windows.Forms.Clipboard.SetDataObject(text, true, 3, 50);
        }

        private void SubmitAiQuery()
        {
            string question = localQuery.Text;
            if (String.IsNullOrWhiteSpace(question))
            {
                OpenExternal(home);
                return;
            }

            uint clipboardVersion = 0;
            string problem = null;
            try
            {
                copyAiQuery(question);
                if (browserPaste != null) clipboardVersion = BrowserPaste.ClipboardSequenceNumber();
            }
            catch (ExternalException) { problem = "剪贴板暂时无法写入。需要粘贴时，请在桌面搜索栏重新复制。"; }

            if (OpenExternal(home) && browserPaste != null) browserPaste.Start(home, question, clipboardVersion);
            if (problem != null) Notify(Problem, problem);
        }

        private bool OpenExternal(Uri target)
        {
            try { openExternal(target); return true; }
            catch (Exception ex) { Notify(Problem, "无法打开默认浏览器。\n" + ex.Message); return false; }
        }

        private void Notify(Action<string> handler, string text)
        {
            if (!disposed && handler != null) handler(text);
        }

        internal void UpdateMouseHitTesting()
        {
            if (!disposed) DesktopHost.PassClicksThroughBrowserHost(browserProcessId);
        }

        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            if (browserPaste != null) browserPaste.Cancel();
            ReleaseWebView();
        }

        private void ReleaseWebView()
        {
            WebView2CompositionControl previous = view;
            view = null;
            browserProcessId = 0;
            initializing = false;
            ready = false;
            if (previous == null) return;
            webContent.Children.Remove(previous);
            previous.Dispose();
        }
    }
}
