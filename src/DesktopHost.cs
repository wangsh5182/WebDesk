using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.InteropServices;

namespace WebDesktop
{
    // Owns one borderless HWND. All calls must run on its UI thread.
    internal static class DesktopHost
    {
        private const int GwlStyle = -16;
        private const int GwlExStyle = -20;
        private const int WsChild = 0x40000000;
        private const int WsPopup = unchecked((int)0x80000000);
        private const int WsVisible = 0x10000000;
        private const int WsExLayered = 0x00080000;
        private const int WsExTransparent = 0x00000020;
        private const uint LwaAlpha = 0x00000002;
        private const uint SwpNoActivate = 0x0010;
        private const uint SwpFrameChanged = 0x0020;
        private const uint SwpNoOwnerZOrder = 0x0200;
        private const uint RootAncestor = 2;

        private static IntPtr attachedWindow;
        private static int originalParentStyle;

        // Returns the active shell container that owns the desktop's icon view.
        // File Explorer windows can also contain SHELLDLL_DefView, so only
        // search Progman and WorkerW windows owned by the shell process.
        private static IntPtr FindDesktopContainer()
        {
            IntPtr shell = GetShellWindow();
            if (shell == IntPtr.Zero)
                return IntPtr.Zero;
            if (FindWindowEx(shell, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                return shell;

            uint shellProcess;
            GetWindowThreadProcessId(shell, out shellProcess);
            IntPtr worker = IntPtr.Zero;
            while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            {
                uint process;
                GetWindowThreadProcessId(worker, out process);
                if (process == shellProcess && IsWindowVisible(worker) &&
                    FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                    return worker;
            }
            return IntPtr.Zero;
        }

        internal static IntPtr FindDesktopIconList()
        {
            IntPtr container = FindDesktopContainer();
            if (container == IntPtr.Zero) return IntPtr.Zero;
            IntPtr view = FindWindowEx(container, IntPtr.Zero, "SHELLDLL_DefView", null);
            return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
        }

        internal static bool IsDesktopForeground()
        {
            IntPtr shell = GetShellWindow();
            if (shell == IntPtr.Zero) return false;
            IntPtr handle = attachedWindow != IntPtr.Zero && IsWindowVisible(attachedWindow)
                ? attachedWindow : FindDesktopContainer();
            IntPtr desktopRoot = GetAncestor(handle, RootAncestor);
            IntPtr shellRoot = GetAncestor(shell, RootAncestor);
            IntPtr foreground = GetForegroundWindow();
            if (IsDesktopWindow(foreground, desktopRoot, shellRoot)) return true;
            if (foreground != IntPtr.Zero && IsWindowVisible(foreground) && !IsIconic(foreground)) return false;

            // Show Desktop can leave a minimized window marked as foreground until the desktop is clicked.
            Rect area;
            if (!SystemParametersInfo(0x0030, 0, out area, 0)) return false;
            var point = new Point(area.Left + (area.Right - area.Left) / 2, area.Top + 1);
            return IsDesktopWindow(WindowFromPoint(point), desktopRoot, shellRoot);
        }

        internal static void ActivateDesktop()
        {
            IntPtr container = FindDesktopContainer();
            IntPtr window = container == IntPtr.Zero ? GetShellWindow() : GetAncestor(container, RootAncestor);
            if (window != IntPtr.Zero) SetForegroundWindow(window);
        }

        private static bool IsDesktopWindow(IntPtr window, IntPtr desktopRoot, IntPtr shellRoot)
        {
            IntPtr root = GetAncestor(window, RootAncestor);
            return root != IntPtr.Zero && (root == desktopRoot || root == shellRoot);
        }

        internal static void PassClicksThroughBrowserHost(uint browserProcessId)
        {
            if (browserProcessId == 0) return;

            // The WPF composition control captures this invisible window and forwards input itself.
            // Some WebView2 runtimes leave the layered window hit-testable at zero opacity.
            IntPtr window = IntPtr.Zero;
            while ((window = FindWindowEx(IntPtr.Zero, window, "Chrome_WidgetWin_1", null)) != IntPtr.Zero)
            {
                uint processId;
                GetWindowThreadProcessId(window, out processId);
                if (processId != browserProcessId || !IsWindowVisible(window)) continue;

                int style = GetWindowLong(window, GwlExStyle);
                if ((style & (WsExLayered | WsExTransparent)) != WsExLayered) continue;
                byte alpha;
                uint flags;
                if (GetLayeredWindowAttributes(window, IntPtr.Zero, out alpha, out flags) &&
                    (flags & LwaAlpha) != 0 && alpha == 0)
                {
                    SetWindowLong(window, GwlExStyle, style | WsExTransparent);
                }
            }
        }

        // Call on resume, then periodically while active. When nothing changes
        // there are no writes to window styles, focus, size or stacking order.
        public static bool TryAttach(IntPtr handle, Size preferredSize, out bool boundsChanged, out string error)
        {
            error = null;
            boundsChanged = false;
            if (handle == IntPtr.Zero || !IsWindow(handle))
            {
                error = "网页窗口暂时不可用。";
                return false;
            }
            IntPtr container = FindDesktopContainer();
            if (container == IntPtr.Zero)
            {
                Detach(handle);
                error = "正在等待 Windows 资源管理器的桌面。";
                return false;
            }
            try
            {
                int style = GetWindowLong(handle, GwlStyle);
                if (attachedWindow != handle)
                {
                    attachedWindow = handle;
                    originalParentStyle = style & (WsChild | WsPopup);
                }

                bool parentChanged = GetParent(handle) != container;
                int childStyle = (style & ~WsPopup) | WsChild;
                bool styleChanged = (style != childStyle);
                if (parentChanged && !SetEmptyRegion(handle))
                    throw new Win32Exception("无法初始化网页的可见区域。");
                if (styleChanged)
                    SetStyle(handle, GwlStyle, childStyle);
                if (parentChanged)
                {
                    SetParent(handle, container);
                    if (GetParent(handle) != container)
                        throw new Win32Exception("无法将网页窗口连接到 Windows 桌面。");
                }
                Rect area;
                Rect current;
                if (!SystemParametersInfo(0x0030, 0, out area, 0) || !GetWindowRect(handle, out current))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                if (!preferredSize.IsEmpty)
                {
                    int width = Math.Min(area.Right - area.Left, preferredSize.Width);
                    area.Left += (area.Right - area.Left - width) / 2;
                    area.Right = area.Left + width;
                    area.Bottom = Math.Min(area.Bottom, area.Top + preferredSize.Height);
                }
                boundsChanged = !area.Equals(current);
                bool frameChanged = parentChanged || styleChanged;
                if (!frameChanged && !boundsChanged && GetTopWindow(container) == handle)
                    return true;
                // 旧窗口的裁剪区域使用旧的窗口原点。移动后由应用按当前尺寸重新生成。
                if (boundsChanged && !parentChanged && !SetEmptyRegion(handle))
                    throw new Win32Exception("无法在调整网页窗口前刷新可见区域。");

                // Input reaches our sibling only inside its clipped region.
                MapWindowPoints(IntPtr.Zero, container, ref area, 2);
                uint flags = SwpNoActivate | SwpNoOwnerZOrder;
                if (frameChanged)
                    flags |= SwpFrameChanged;
                if (!SetWindowPos(handle, IntPtr.Zero, area.Left, area.Top,
                    area.Right - area.Left, area.Bottom - area.Top, flags))
                    throw new Win32Exception(Marshal.GetLastWin32Error());
                return true;
            }
            catch (Win32Exception ex)
            {
                Detach(handle);
                error = ex.Message;
                return false;
            }
        }

        // The host is borderless so window and client origins coincide.
        // Clip its web content against every real icon, including its label.
        // An unknown icon snapshot fails closed, leaving native input intact.
        public static bool TrySetRegion(IntPtr handle, IList<Rectangle> clientContent, IList<Rectangle> screenIcons)
        {
            Rect window;
            if (!GetWindowRect(handle, out window)) return false;
            IntPtr result = CreateRectRgn(0, 0, 0, 0);
            if (result == IntPtr.Zero) return HideOnRegionError(handle);
            try
            {
                if (clientContent != null && screenIcons != null)
                {
                    var bounds = new Rectangle(0, 0, window.Right - window.Left, window.Bottom - window.Top);
                    foreach (Rectangle rect in clientContent)
                        if (!CombineRectangle(result, Rectangle.Intersect(rect, bounds), 2)) return HideOnRegionError(handle);
                    foreach (Rectangle rect in screenIcons)
                    {
                        Rectangle local = rect;
                        local.Inflate(2, 2); // Leave space for Explorer's selection outline.
                        local.Offset(-window.Left, -window.Top);
                        if (!CombineRectangle(result, Rectangle.Intersect(local, bounds), 4)) return HideOnRegionError(handle);
                    }
                }
                IntPtr old = CreateRectRgn(0, 0, 0, 0);
                if (old != IntPtr.Zero)
                {
                    try
                    {
                        if (GetWindowRgn(handle, old) != 0 && EqualRgn(old, result)) return true;
                    }
                    finally { DeleteObject(old); }
                }
                if (SetWindowRgn(handle, result, true) == 0) return HideOnRegionError(handle);
                result = IntPtr.Zero; // USER owns a successfully assigned region.
                return true;
            }
            finally { if (result != IntPtr.Zero) DeleteObject(result); }
        }

        private static bool CombineRectangle(IntPtr result, Rectangle rect, int operation)
        {
            if (rect.Width <= 0 || rect.Height <= 0) return true;
            IntPtr part = CreateRectRgn(rect.Left, rect.Top, rect.Right, rect.Bottom);
            if (part == IntPtr.Zero) return false;
            try { return CombineRgn(result, result, part, operation) != 0; }
            finally { DeleteObject(part); }
        }

        private static bool SetEmptyRegion(IntPtr handle)
        {
            IntPtr empty = CreateRectRgn(0, 0, 0, 0);
            if (empty == IntPtr.Zero) return false;
            if (SetWindowRgn(handle, empty, true) != 0) return true;
            DeleteObject(empty);
            return false;
        }

        private static bool HideOnRegionError(IntPtr handle)
        {
            if (!SetEmptyRegion(handle)) ShowWindow(handle, 0);
            return false;
        }

        // Hide before returning the window to the top-level desktop. This
        // avoids briefly putting a full-screen window over the user's apps.
        public static void Detach(IntPtr handle)
        {
            if (handle == IntPtr.Zero || !IsWindow(handle))
                return;
            int style = GetWindowLong(handle, GwlStyle);
            if ((style & WsVisible) != 0)
                ShowWindow(handle, 0);
            if (handle != attachedWindow)
                return;
            if ((style & WsChild) != 0)
            {
                SetParent(handle, IntPtr.Zero);
                // While WS_CHILD is still set, GetParent can return the
                // system desktop (#32769) after a successful SetParent(NULL).
                IntPtr parent = GetParent(handle);
                if (parent != IntPtr.Zero && parent != GetDesktopWindow())
                    return;
            }
            int hiddenStyle = GetWindowLong(handle, GwlStyle);
            SetWindowLong(handle, GwlStyle, (hiddenStyle & ~(WsChild | WsPopup)) | originalParentStyle);
            attachedWindow = IntPtr.Zero;
        }

        private static void SetStyle(IntPtr handle, int index, int style)
        {
            // The previous style can legitimately be zero. Verify the result
            // instead of treating a zero SetWindowLong return as an error.
            SetWindowLong(handle, index, style);
            if (GetWindowLong(handle, index) != style)
                throw new Win32Exception("无法更新网页桌面的窗口样式。");
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]
        internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr handle, uint flags);
        [DllImport("user32.dll")]
        private static extern IntPtr GetDesktopWindow();
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
        [DllImport("user32.dll")]
        internal static extern uint GetWindowThreadProcessId(IntPtr handle, out uint process);
        [DllImport("user32.dll")]
        private static extern bool IsWindowVisible(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern bool IsWindow(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern IntPtr GetParent(IntPtr handle);
        [DllImport("user32.dll")]
        private static extern IntPtr GetTopWindow(IntPtr parent);
        [DllImport("user32.dll")]
        private static extern IntPtr SetParent(IntPtr child, IntPtr parent);
        [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
        private static extern int GetWindowLong(IntPtr handle, int index);
        [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
        private static extern int SetWindowLong(IntPtr handle, int index, int value);
        [DllImport("user32.dll")]
        private static extern bool GetLayeredWindowAttributes(IntPtr handle, IntPtr colorKey, out byte alpha, out uint flags);
        [DllImport("user32.dll")]
        private static extern int SetWindowRgn(IntPtr handle, IntPtr region, bool redraw);
        [DllImport("user32.dll")]
        private static extern int GetWindowRgn(IntPtr handle, IntPtr region);
        [DllImport("gdi32.dll")]
        private static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")]
        private static extern bool DeleteObject(IntPtr obj);
        [DllImport("gdi32.dll")]
        private static extern int CombineRgn(IntPtr target, IntPtr first, IntPtr second, int operation);
        [DllImport("gdi32.dll")]
        private static extern bool EqualRgn(IntPtr first, IntPtr second);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern bool SystemParametersInfo(uint action, uint param, out Rect result, uint flags);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr handle, out Rect rect);
        [DllImport("user32.dll")]
        private static extern int MapWindowPoints(IntPtr from, IntPtr to, ref Rect rect, uint count);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool SetWindowPos(IntPtr handle, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr handle, int command);
    }
}
