using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace WebDesktop
{
    internal enum DesktopShortcutAction
    {
        PreviousEngine,
        NextEngine,
        PreviousMode,
        NextMode,
        ToggleSearchBar,
        ToggleEngineManager
    }

    internal sealed class ShortcutBindings
    {
        internal const string PreviousEngineLabel = "上一个搜索引擎";
        internal const string NextEngineLabel = "下一个搜索引擎";
        internal const string PreviousModeLabel = "上一种搜索模式";
        internal const string NextModeLabel = "下一种搜索模式";
        internal const string ToggleSearchBarLabel = "显示或隐藏搜索栏";
        internal const string ToggleEngineManagerLabel = "显示或隐藏引擎管理";
        private const Keys AllowedModifiers = Keys.Control | Keys.Alt | Keys.Shift;

        internal static readonly ShortcutBindings Default = new ShortcutBindings(
            Keys.Alt | Keys.Up, Keys.Alt | Keys.Down, Keys.Alt | Keys.H, Keys.Alt | Keys.G,
            Keys.Alt | Keys.Shift | Keys.Up, Keys.Alt | Keys.Shift | Keys.Down);

        internal readonly Keys PreviousEngine;
        internal readonly Keys NextEngine;
        internal readonly Keys ToggleSearchBar;
        internal readonly Keys ToggleEngineManager;
        internal readonly Keys PreviousMode;
        internal readonly Keys NextMode;

        private ShortcutBindings(Keys previousEngine, Keys nextEngine, Keys toggleSearchBar, Keys toggleEngineManager,
            Keys previousMode, Keys nextMode)
        {
            PreviousEngine = previousEngine;
            NextEngine = nextEngine;
            ToggleSearchBar = toggleSearchBar;
            ToggleEngineManager = toggleEngineManager;
            PreviousMode = previousMode;
            NextMode = nextMode;
        }

        internal static bool TryCreate(Keys previousEngine, Keys nextEngine, Keys toggleSearchBar,
            Keys toggleEngineManager, Keys previousMode, Keys nextMode, out ShortcutBindings bindings)
        {
            bindings = null;
            var assigned = new HashSet<Keys>();
            foreach (Keys key in new[] { previousEngine, nextEngine, toggleSearchBar, toggleEngineManager,
                previousMode, nextMode })
                if (key != Keys.None && (!IsValid(key) || !assigned.Add(key))) return false;
            bindings = new ShortcutBindings(previousEngine, nextEngine, toggleSearchBar, toggleEngineManager,
                previousMode, nextMode);
            return true;
        }

        internal ShortcutBindings WithOptionalBindings(Keys? previousMode, Keys? nextMode)
        {
            // 已保存的快捷键优先，升级时只给空缺的新项目补上可用的默认组合。
            var assigned = new HashSet<Keys> { PreviousEngine, NextEngine, ToggleSearchBar, ToggleEngineManager };
            Keys previous = AvailableBinding(previousMode.GetValueOrDefault(), assigned);
            Keys next = AvailableBinding(nextMode.GetValueOrDefault(), assigned);
            if (!previousMode.HasValue) previous = AvailableBinding(Default.PreviousMode, assigned);
            if (!nextMode.HasValue) next = AvailableBinding(Default.NextMode, assigned);
            return new ShortcutBindings(PreviousEngine, NextEngine, ToggleSearchBar, ToggleEngineManager, previous, next);
        }

        private static Keys AvailableBinding(Keys binding, HashSet<Keys> assigned)
        {
            return IsValid(binding) && assigned.Add(binding) ? binding : Keys.None;
        }

        internal ShortcutBindings KeepBindings(Func<string, Keys, bool> keep)
        {
            Keys previous = keep(PreviousEngineLabel, PreviousEngine) ? PreviousEngine : Keys.None;
            Keys next = keep(NextEngineLabel, NextEngine) ? NextEngine : Keys.None;
            Keys toggle = keep(ToggleSearchBarLabel, ToggleSearchBar) ? ToggleSearchBar : Keys.None;
            Keys manage = keep(ToggleEngineManagerLabel, ToggleEngineManager) ? ToggleEngineManager : Keys.None;
            Keys previousMode = keep(PreviousModeLabel, PreviousMode) ? PreviousMode : Keys.None;
            Keys nextMode = keep(NextModeLabel, NextMode) ? NextMode : Keys.None;
            if (previous == PreviousEngine && next == NextEngine && toggle == ToggleSearchBar && manage == ToggleEngineManager &&
                previousMode == PreviousMode && nextMode == NextMode)
                return this;
            return new ShortcutBindings(previous, next, toggle, manage, previousMode, nextMode);
        }

        internal static string EngineSwitchNotice(Keys previous, Keys next)
        {
            if (previous == Keys.None && next == Keys.None)
                return "两个引擎切换快捷键均未设置。请在「快捷键设置」录入并保存可用的组合键。搜索栏会使用上次选中的可用引擎，该引擎不可用时使用默认引擎。";
            if (previous != Keys.None && next != Keys.None) return null;
            string label = previous == Keys.None ? PreviousEngineLabel : NextEngineLabel;
            return "「" + label + "」快捷键未设置。请在「快捷键设置」录入并保存可用的组合键。";
        }

        internal static ShortcutBindings FromLegacy(Keys previousEngine, Keys nextEngine, Keys toggleSearchBar)
        {
            if (toggleSearchBar == Default.ToggleEngineManager && previousEngine != Default.ToggleSearchBar &&
                nextEngine != Default.ToggleSearchBar)
                toggleSearchBar = Default.ToggleSearchBar;

            // Keep the saved actions if they already use the new management shortcut.
            foreach (Keys manage in new[] { Default.ToggleEngineManager,
                Keys.Alt | Keys.Shift | Keys.H, Keys.Control | Keys.Shift | Keys.G })
            {
                ShortcutBindings bindings;
                if (TryCreate(previousEngine, nextEngine, toggleSearchBar, manage, Keys.None, Keys.None, out bindings))
                    return bindings;
            }
            return Default;
        }

        internal static bool IsValid(Keys keys)
        {
            Keys key = keys & Keys.KeyCode;
            if (key == Keys.None || key == Keys.LWin || key == Keys.RWin || IsModifier(key) ||
                key == Keys.ProcessKey || key == Keys.Packet || !Enum.IsDefined(typeof(Keys), key))
                return false;
            if ((keys & ~(Keys.KeyCode | AllowedModifiers)) != Keys.None) return false;
            return (keys & AllowedModifiers) != Keys.None || (key >= Keys.F1 && key <= Keys.F24);
        }

        internal static bool IsModifier(Keys key)
        {
            return (key >= Keys.ShiftKey && key <= Keys.Menu) || (key >= Keys.LShiftKey && key <= Keys.RMenu);
        }

        internal bool UsesKey(Keys key)
        {
            return key != Keys.None && ((PreviousEngine & Keys.KeyCode) == key || (NextEngine & Keys.KeyCode) == key ||
                (PreviousMode & Keys.KeyCode) == key || (NextMode & Keys.KeyCode) == key ||
                (ToggleSearchBar & Keys.KeyCode) == key || (ToggleEngineManager & Keys.KeyCode) == key);
        }

        internal DesktopShortcutAction? Match(Keys keys)
        {
            if (keys == Keys.None) return null;
            if (keys == PreviousEngine) return DesktopShortcutAction.PreviousEngine;
            if (keys == NextEngine) return DesktopShortcutAction.NextEngine;
            if (keys == PreviousMode) return DesktopShortcutAction.PreviousMode;
            if (keys == NextMode) return DesktopShortcutAction.NextMode;
            if (keys == ToggleSearchBar) return DesktopShortcutAction.ToggleSearchBar;
            if (keys == ToggleEngineManager) return DesktopShortcutAction.ToggleEngineManager;
            return null;
        }
    }

    internal sealed class DesktopShortcuts : IDisposable
    {
        private const int KeyboardLowLevel = 13;
        private const int AltDown = 0x20;
        private const int KeyReleased = 0x80;
        private readonly Func<ShortcutBindings> readBindings;
        private readonly Func<DesktopShortcutAction, bool> canHandle;
        private readonly Action<DesktopShortcutAction> queueAction;
        private readonly Func<bool> isRecording;
        private readonly Func<Keys, bool> queueCapture;
        private readonly KeyboardCallback callback;
        private readonly HashSet<Keys> captured = new HashSet<Keys>();
        private IntPtr hook;

        internal DesktopShortcuts(Func<ShortcutBindings> readBindings, Func<DesktopShortcutAction, bool> canHandle,
            Action<DesktopShortcutAction> queueAction,
            Func<bool> isRecording, Func<Keys, bool> queueCapture)
        {
            this.readBindings = readBindings;
            this.canHandle = canHandle;
            this.queueAction = queueAction;
            this.isRecording = isRecording;
            this.queueCapture = queueCapture;
            callback = OnKeyboard;
            hook = SetWindowsHookEx(KeyboardLowLevel, callback, GetModuleHandle(null), 0);
        }

        internal bool IsInstalled { get { return hook != IntPtr.Zero; } }

        private IntPtr OnKeyboard(int code, IntPtr message, IntPtr data)
        {
            if (code == 0)
            {
                var key = (Keys)Marshal.ReadInt32(data);
                ShortcutBindings bindings = readBindings();
                bool recording = isRecording();
                if (recording || bindings.UsesKey(key) || captured.Contains(key))
                {
                    var input = (KeyboardInput)Marshal.PtrToStructure(data, typeof(KeyboardInput));
                    if (HandleKey(bindings, key, input.Flags, recording)) return new IntPtr(1);
                }
            }
            return CallNextHookEx(hook, code, message, data);
        }

        private bool HandleKey(ShortcutBindings bindings, Keys key, int flags, bool recording)
        {
            if ((flags & KeyReleased) != 0) return captured.Remove(key);
            // Opening or hiding a window can change focus before this key is released.
            if (captured.Contains(key)) return true;
            if (WindowsKeyDown()) return false;

            Keys keys = key;
            if ((flags & AltDown) != 0) keys |= Keys.Alt;
            if (IsDown(Keys.ControlKey)) keys |= Keys.Control;
            if (IsDown(Keys.ShiftKey)) keys |= Keys.Shift;
            if (recording)
            {
                if (!ShortcutBindings.IsValid(keys) || keys == (Keys.Shift | Keys.Tab)) return false;
                if (!queueCapture(keys)) return false;
                captured.Add(key);
                return true;
            }
            DesktopShortcutAction? action = bindings.Match(keys);
            if (!action.HasValue || !canHandle(action.Value)) return false;
            captured.Add(key);
            queueAction(action.Value);
            return true;
        }

        internal static bool WindowsKeyDown()
        {
            return IsDown(Keys.LWin) || IsDown(Keys.RWin);
        }

        internal static bool IsDown(Keys key)
        {
            return (GetAsyncKeyState((int)key) & 0x8000) != 0;
        }

        public void Dispose()
        {
            if (hook == IntPtr.Zero) return;
            UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct KeyboardInput
        {
            public uint VirtualKey;
            public uint ScanCode;
            public int Flags;
            public uint Time;
            public UIntPtr ExtraInfo;
        }

        private delegate IntPtr KeyboardCallback(int code, IntPtr message, IntPtr data);

        [DllImport("user32.dll", EntryPoint = "SetWindowsHookExW")]
        private static extern IntPtr SetWindowsHookEx(int type, KeyboardCallback callback, IntPtr module, uint threadId);
        [DllImport("user32.dll")]
        private static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
        [DllImport("user32.dll")]
        private static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        private static extern IntPtr GetModuleHandle(string moduleName);
    }
}
