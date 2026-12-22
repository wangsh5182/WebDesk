using System;
using System.Drawing;
using System.Windows.Forms;

namespace WebDesktop
{
    internal sealed class ShortcutSettingsForm : Form
    {
        private readonly Func<ShortcutBindings, string> apply;
        private readonly Label detail = new Label { AutoSize = true, ForeColor = Color.Maroon, MaximumSize = new Size(445, 0) };
        private readonly Label switchNotice = new Label { AutoSize = true, ForeColor = Color.Maroon, MaximumSize = new Size(445, 0) };
        private readonly ShortcutBox previous;
        private readonly ShortcutBox next;
        private readonly ShortcutBox previousMode;
        private readonly ShortcutBox nextMode;
        private readonly ShortcutBox toggle;
        private readonly ShortcutBox manage;

        internal ShortcutSettingsForm(ShortcutBindings current, Func<ShortcutBindings, string> apply, Icon icon)
        {
            this.apply = apply;
            Text = "快捷键设置";
            Icon = icon;
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(500, 370);

            var layout = new TableLayoutPanel {
                Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Padding = new Padding(18, 16, 18, 8), ColumnCount = 3, RowCount = 9
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            for (int row = 0; row < layout.RowCount; row++) layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var hint = new Label {
                Text = "选中输入框后按组合键。点击「清空」可取消对应快捷键。",
                AutoSize = true, MaximumSize = new Size(445, 0), Margin = new Padding(0, 0, 0, 10)
            };
            layout.Controls.Add(hint, 0, 0);
            layout.SetColumnSpan(hint, 3);

            previous = AddShortcut(layout, 1, ShortcutBindings.PreviousEngineLabel, current.PreviousEngine);
            next = AddShortcut(layout, 2, ShortcutBindings.NextEngineLabel, current.NextEngine);
            previousMode = AddShortcut(layout, 3, ShortcutBindings.PreviousModeLabel, current.PreviousMode);
            nextMode = AddShortcut(layout, 4, ShortcutBindings.NextModeLabel, current.NextMode);
            toggle = AddShortcut(layout, 5, ShortcutBindings.ToggleSearchBarLabel, current.ToggleSearchBar);
            manage = AddShortcut(layout, 6, ShortcutBindings.ToggleEngineManagerLabel, current.ToggleEngineManager);

            switchNotice.Margin = new Padding(0, 8, 0, 0);
            layout.Controls.Add(switchNotice, 0, 7);
            layout.SetColumnSpan(switchNotice, 3);
            detail.Margin = new Padding(0, 6, 0, 0);
            layout.Controls.Add(detail, 0, 8);
            layout.SetColumnSpan(detail, 3);
            UpdateSwitchNotice();

            var body = new Panel { Dock = DockStyle.Fill, AutoScroll = true };
            body.Controls.Add(layout);
            var buttons = new FlowLayoutPanel {
                AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                WrapContents = false, FlowDirection = FlowDirection.RightToLeft,
                Dock = DockStyle.Bottom, Padding = new Padding(15, 5, 15, 9)
            };
            var save = new Button { Text = "保存", AutoSize = true };
            var cancel = new Button { Text = "取消", AutoSize = true };
            save.Click += delegate { Submit(); };
            cancel.Click += delegate { Close(); };
            buttons.Controls.AddRange(new Control[] { cancel, save });
            Controls.Add(body);
            Controls.Add(buttons);
            AcceptButton = save;
            CancelButton = cancel;
        }

        private ShortcutBox AddShortcut(TableLayoutPanel layout, int row, string label, Keys binding)
        {
            var caption = new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left };
            var input = new ShortcutBox(binding, message => detail.Text = message) { AccessibleName = label, Anchor = AnchorStyles.Left | AnchorStyles.Right };
            var clear = new Button { Text = "清空", AutoSize = true, AccessibleName = "清空「" + label + "」快捷键" };
            input.BindingChanged += UpdateSwitchNotice;
            clear.Click += delegate { input.SetBinding(Keys.None); };
            layout.Controls.Add(caption, 0, row);
            layout.Controls.Add(input, 1, row);
            layout.Controls.Add(clear, 2, row);
            return input;
        }

        private void UpdateSwitchNotice()
        {
            string notice = ShortcutBindings.EngineSwitchNotice(previous.Binding, next.Binding);
            if (previousMode.Binding == Keys.None && nextMode.Binding == Keys.None)
            {
                const string modeNotice = "两个模式切换快捷键均未设置。请录入可用的组合键以切换普通搜索和 AI 搜索。";
                notice = notice == null ? modeNotice : notice + "\n" + modeNotice;
            }
            switchNotice.Text = notice ?? String.Empty;
            switchNotice.Visible = notice != null;
        }

        private ShortcutBox FocusedInput
        {
            get {
                var input = ActiveControl as ShortcutBox;
                return input != null && input.Focused ? input : null;
            }
        }

        internal bool IsRecording { get { return !IsDisposed && IsHandleCreated && FocusedInput != null; } }

        internal bool QueueCapture(Keys keys)
        {
            if (!IsRecording) return false;
            ShortcutBox field = FocusedInput;
            BeginInvoke(new Action(delegate { if (!IsDisposed) field.SetBinding(keys); }));
            return true;
        }

        private void Submit()
        {
            ShortcutBindings bindings;
            if (!ShortcutBindings.TryCreate(previous.Binding, next.Binding, toggle.Binding, manage.Binding,
                previousMode.Binding, nextMode.Binding, out bindings))
            {
                detail.Text = "已设置的快捷键不能重复。";
                return;
            }
            foreach (ShortcutBox field in new[] { previous, next, previousMode, nextMode, toggle, manage })
            {
                if (field.Binding == field.OriginalBinding) continue;
                string conflict = ShortcutConflicts.Check(field.Binding);
                if (conflict == null) continue;
                detail.Text = "「" + field.AccessibleName + "」的 " + field.Text + " " + conflict;
                field.Focus();
                return;
            }
            string error = apply(bindings);
            if (error == null) Close();
            else detail.Text = error;
        }

        private sealed class ShortcutBox : TextBox
        {
            private static readonly KeysConverter Converter = new KeysConverter();
            private readonly Action<string> report;
            internal readonly Keys OriginalBinding;
            internal Keys Binding { get; private set; }
            internal event Action BindingChanged;

            internal ShortcutBox(Keys binding, Action<string> report)
            {
                this.report = report;
                OriginalBinding = binding;
                ReadOnly = true;
                ShortcutsEnabled = false;
                SetBinding(binding);
            }

            internal void SetBinding(Keys keys)
            {
                Binding = keys;
                Text = keys == Keys.None ? String.Empty : Converter.ConvertToString(keys);
                report("");
                if (BindingChanged != null) BindingChanged();
            }

            protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
            {
                if (keyData == Keys.Tab || keyData == (Keys.Shift | Keys.Tab) ||
                    keyData == Keys.Escape || keyData == Keys.Enter || DesktopShortcuts.WindowsKeyDown())
                    return base.ProcessCmdKey(ref msg, keyData);
                if (ShortcutBindings.IsModifier(keyData & Keys.KeyCode)) return true;
                if (keyData == Keys.Delete || keyData == Keys.Back) SetBinding(Keys.None);
                else if (ShortcutBindings.IsValid(keyData)) SetBinding(keyData);
                else
                {
                    report("请使用 Ctrl、Alt 或 Shift 加一个按键，也可以使用 F1 到 F24。");
                }
                return true;
            }
        }
    }
}
