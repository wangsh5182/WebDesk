using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WebDesktop
{
    internal static class ShortcutConflicts
    {
        private const int AlreadyRegistered = 1409;
        private const int ProbeId = 1;
        private static readonly HashSet<Keys> SystemShortcuts = new HashSet<Keys> {
            Keys.Alt | Keys.Tab,
            Keys.Alt | Keys.Shift | Keys.Tab,
            Keys.Alt | Keys.Escape,
            Keys.Alt | Keys.Shift | Keys.Escape,
            Keys.Alt | Keys.F4,
            Keys.Alt | Keys.Space,
            Keys.Alt | Keys.PrintScreen,
            Keys.Control | Keys.Escape,
            Keys.Control | Keys.Shift | Keys.Escape,
            Keys.Control | Keys.Alt | Keys.Delete
        };

        internal static string Check(Keys combination)
        {
            if (combination == Keys.None) return null;
            Keys key = combination & Keys.KeyCode;
            if (key == Keys.F12 || SystemShortcuts.Contains(combination))
                return "由 Windows 保留，请换一个组合键。";

            uint modifiers = 0;
            if ((combination & Keys.Alt) != 0) modifiers |= 1;
            if ((combination & Keys.Control) != 0) modifiers |= 2;
            if ((combination & Keys.Shift) != 0) modifiers |= 4;

            // Probe the Windows registration table without keeping a global shortcut.
            try
            {
                using (var probe = new ProbeWindow())
                {
                    if (!RegisterHotKey(probe.Handle, ProbeId, modifiers, (uint)key))
                    {
                        int error = Marshal.GetLastWin32Error();
                        return error == AlreadyRegistered
                            ? "已被 Windows 或其他程序占用，请换一个组合键。"
                            : "无法使用，请换一个组合键（Windows 错误 " + error + "）。";
                    }
                    if (!UnregisterHotKey(probe.Handle, ProbeId))
                        return "无法完成检查，请重试。";
                }
            }
            catch (Win32Exception error)
            {
                return "无法检查该组合键（Windows 错误 " + error.NativeErrorCode + "）。";
            }
            return null;
        }

        private sealed class ProbeWindow : NativeWindow, IDisposable
        {
            internal ProbeWindow()
            {
                CreateHandle(new CreateParams { Parent = new IntPtr(-3) });
            }

            public void Dispose()
            {
                DestroyHandle();
            }
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool UnregisterHotKey(IntPtr window, int id);
    }
}
