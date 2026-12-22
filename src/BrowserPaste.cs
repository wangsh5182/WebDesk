using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using System.Windows.Forms;

namespace WebDesktop
{
    internal sealed class BrowserPaste
    {
        private static readonly TimeSpan LoadTimeout = TimeSpan.FromSeconds(12);
        private static readonly Regex PromptLabel = new Regex(
            @"\b(ask|prompt|composer|message|chat[-_ ]?input|question)\b|提问|提示词|问问|发(?:送)?消息|输入.{0,16}(问题|消息|内容|描述)|告诉我|开始对话",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex OtherField = new Regex(
            @"\b(e-?mail|phone|password|user[-_ ]?name|verification|captcha|log[-_ ]?in|sign[-_ ]?in|filter|feedback)\b|登录|注册|密码|验证码|邮箱|手机|筛选|反馈|search.{0,18}(history|chat|conversation)|搜索.{0,18}(历史|对话|聊天)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex SignIn = new Regex(
            @"\b(sign[-_ ]?in|log[-_ ]?in|sign[-_ ]?up|authenticate|oauth|passport)\b|登录|注册|验证码",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Regex AddressLabel = new Regex(
            @"address (and search bar|bar)|search or (type|enter|paste).*(address|url)|地址(和搜索)?栏|搜索或(键入|输入).*(网址|地址)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        private static readonly Condition VisibleDocument = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Document),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false));
        private static readonly Condition VisibleEdit = new AndCondition(
            new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Edit),
            new PropertyCondition(AutomationElement.IsOffscreenProperty, false),
            new PropertyCondition(AutomationElement.IsEnabledProperty, true));

        private CancellationTokenSource pending;

        internal void Start(Uri site, string question, uint clipboardVersion)
        {
            Cancel();
            pending = new CancellationTokenSource();
            CancellationToken cancellation = pending.Token;
            // UI Automation 可能跨进程等待浏览器，不能阻塞桌面搜索栏。
            Task.Run(() => WaitForEditor(site, question, clipboardVersion, cancellation));
        }

        internal void Cancel()
        {
            if (pending == null) return;
            pending.Cancel();
            pending.Dispose();
            pending = null;
        }

        private static void WaitForEditor(Uri site, string question, uint clipboardVersion, CancellationToken cancellation)
        {
            var watch = Stopwatch.StartNew();
            IntPtr browserWindow = IntPtr.Zero;
            AutomationElement page = null;
            Thread.Sleep(300);
            while (CanProceed(watch, clipboardVersion, cancellation))
            {
                try
                {
                    IntPtr foreground = DesktopHost.GetForegroundWindow();
                    if (browserWindow != IntPtr.Zero && foreground != browserWindow) return;
                    if (IsBrowser(foreground))
                    {
                        var root = AutomationElement.FromHandle(foreground);
                        var document = root.FindFirst(TreeScope.Descendants, VisibleDocument);
                        Uri address = ReadAddress(root, document, site);
                        if (document != null && IsSameSite(site, address) && !SignIn.IsMatch(address.AbsolutePath))
                        {
                            if (page != null && !Automation.Compare(page, document)) return;
                            browserWindow = foreground;
                            page = document;
                            var editor = FindEditor(document);
                            if (editor != null)
                            {
                                if (TryFill(root, document, editor, foreground, site, question, clipboardVersion, watch, cancellation))
                                    return;
                            }
                        }
                        else if (page != null) return;
                    }
                }
                catch (ElementNotAvailableException) { }
                catch (InvalidOperationException) { }
                catch (COMException) { }
                catch (UnauthorizedAccessException) { return; }
                Thread.Sleep(250);
            }
        }

        private static bool CanProceed(Stopwatch watch, uint clipboardVersion, CancellationToken cancellation)
        {
            return !cancellation.IsCancellationRequested && watch.Elapsed < LoadTimeout &&
                (clipboardVersion == 0 || ClipboardSequenceNumber() == clipboardVersion);
        }

        private static bool IsBrowser(IntPtr window)
        {
            uint processId;
            if (window == IntPtr.Zero || DesktopHost.GetWindowThreadProcessId(window, out processId) == 0) return false;
            try
            {
                using (var process = Process.GetProcessById((int)processId))
                {
                    string name = process.ProcessName;
                    return name.Equals("chrome", StringComparison.OrdinalIgnoreCase) ||
                        name.Equals("msedge", StringComparison.OrdinalIgnoreCase);
                }
            }
            catch (ArgumentException) { return false; }
        }

        private static Uri ReadAddress(AutomationElement root, AutomationElement document, Uri site)
        {
            if (document == null) return null;
            string value = ReadValue(document);
            if (!String.IsNullOrWhiteSpace(value)) return ParseAddress(value, site);

            foreach (AutomationElement edit in root.FindAll(TreeScope.Descendants, VisibleEdit))
            {
                var field = edit.Current;
                if ((field.AutomationId == "addressEditBox" || AddressLabel.IsMatch(field.Name ?? "")) &&
                    !IsInside(edit, document) && !field.HasKeyboardFocus)
                    return ParseAddress(ReadValue(edit), site);
            }
            return null;
        }

        private static Uri ParseAddress(string value, Uri site)
        {
            if (String.IsNullOrWhiteSpace(value)) return null;
            string text = value.Trim();
            if (text.IndexOf("://", StringComparison.Ordinal) < 0) text = site.Scheme + "://" + text;
            Uri result;
            return BrowserSurface.TryGetWebUri(text, out result) ? result : null;
        }

        private static bool IsSameSite(Uri site, Uri address)
        {
            return address != null && site.Scheme == address.Scheme && site.Port == address.Port &&
                String.Equals(site.IdnHost, address.IdnHost, StringComparison.OrdinalIgnoreCase);
        }

        private static string ReadValue(AutomationElement element)
        {
            object pattern;
            return element.TryGetCurrentPattern(ValuePattern.Pattern, out pattern)
                ? ((ValuePattern)pattern).Current.Value : null;
        }

        private static AutomationElement FindEditor(AutomationElement document)
        {
            if (SignIn.IsMatch(document.Current.Name ?? "")) return null;
            AutomationElement best = null;
            int bestRank = 0;
            foreach (AutomationElement element in document.FindAll(TreeScope.Descendants, VisibleEdit))
            {
                var field = element.Current;
                if (field.IsPassword) return null;
                if (!field.IsKeyboardFocusable || field.BoundingRectangle.IsEmpty) continue;

                string label = field.Name + " " + field.HelpText + " " + field.AutomationId;
                if (OtherField.IsMatch(label)) continue;
                bool prompt = PromptLabel.IsMatch(label);
                bool multiLine = field.BoundingRectangle.Height >= 42;
                if (!prompt && !multiLine) continue;

                int rank = (prompt ? 4 : 0) + (multiLine ? 2 : 0) + (field.HasKeyboardFocus ? 1 : 0);
                if (rank == bestRank) best = null;
                else if (rank > bestRank)
                {
                    bestRank = rank;
                    best = element;
                }
            }
            return best;
        }

        private static bool IsInside(AutomationElement element, AutomationElement ancestor)
        {
            while (element != null)
            {
                if (Automation.Compare(element, ancestor)) return true;
                element = TreeWalker.ControlViewWalker.GetParent(element);
            }
            return false;
        }

        private static bool TryFill(AutomationElement root, AutomationElement page, AutomationElement editor,
            IntPtr window, Uri site, string question, uint clipboardVersion, Stopwatch watch, CancellationToken cancellation)
        {
            object pattern;
            var value = editor.TryGetCurrentPattern(ValuePattern.Pattern, out pattern) ? (ValuePattern)pattern : null;
            if (value != null && value.Current.IsReadOnly) return true;
            string existing = value == null ? null : value.Current.Value;
            if (existing == null && editor.TryGetCurrentPattern(TextPattern.Pattern, out pattern))
                existing = ((TextPattern)pattern).DocumentRange.GetText(32);
            if (existing == null || !String.IsNullOrWhiteSpace(existing.Trim('\u200b', '\ufeff'))) return true;

            if (!CanProceed(watch, clipboardVersion, cancellation) ||
                DesktopHost.GetForegroundWindow() != window || !IsSameSite(site, ReadAddress(root, page, site)))
                return true;

            if (clipboardVersion != 0)
            {
                if (ModifierDown()) return false;
                editor.SetFocus();
                // 全局粘贴前重新核对焦点、窗口和剪贴板，避免把内容送到地址栏或其他程序。
                if (IsSameSite(site, ReadAddress(root, page, site)) && IsInside(AutomationElement.FocusedElement, editor) &&
                    DesktopHost.GetForegroundWindow() == window && !ModifierDown() &&
                    CanProceed(watch, clipboardVersion, cancellation))
                {
                    PasteClipboard();
                    return true;
                }
            }

            if (value != null && DesktopHost.GetForegroundWindow() == window && CanProceed(watch, clipboardVersion, cancellation) &&
                IsSameSite(site, ReadAddress(root, page, site)) && String.IsNullOrWhiteSpace(value.Current.Value))
                value.SetValue(question);
            return true;
        }

        private static void PasteClipboard()
        {
            var keys = new[] { Key(0x11, false), Key(0x56, false), Key(0x56, true), Key(0x11, true) };
            int size = Marshal.SizeOf(typeof(Input));
            uint sent = SendInput((uint)keys.Length, keys, size);
            if (sent > 0 && sent < keys.Length) SendInput(2, new[] { Key(0x56, true), Key(0x11, true) }, size);
        }

        private static bool ModifierDown()
        {
            return DesktopShortcuts.IsDown(Keys.ControlKey) || DesktopShortcuts.IsDown(Keys.ShiftKey) ||
                DesktopShortcuts.IsDown(Keys.Menu) || DesktopShortcuts.WindowsKeyDown();
        }

        private static Input Key(ushort code, bool release)
        {
            return new Input { Type = 1, Data = new InputData { Keyboard = new KeyboardInput {
                VirtualKey = code, Flags = release ? 2u : 0u
            } } };
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Input
        {
            internal uint Type;
            internal InputData Data;
        }

        [StructLayout(LayoutKind.Explicit)]
        private struct InputData
        {
            [FieldOffset(0)] internal KeyboardInput Keyboard;
            [FieldOffset(0)] internal MouseInput Mouse;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            internal ushort VirtualKey, ScanCode;
            internal uint Flags, Time;
            internal UIntPtr ExtraInfo;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct MouseInput
        {
            internal int X, Y;
            internal uint MouseData, Flags, Time;
            internal UIntPtr ExtraInfo;
        }

        [DllImport("user32.dll", EntryPoint = "GetClipboardSequenceNumber")]
        internal static extern uint ClipboardSequenceNumber();

        [DllImport("user32.dll", SetLastError = true)]
        private static extern uint SendInput(uint count, Input[] input, int size);
    }
}
