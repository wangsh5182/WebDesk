using System;
using System.Drawing;
using System.Windows.Forms;

namespace WebDesktop
{
    internal sealed class SearchEnginesForm : Form
    {
        private readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill, AccessibleName = "搜索类型" };
        private readonly TabPage aiTab = new TabPage("AI 搜索");
        private readonly ListView ordinaryList;
        private readonly ListView aiList;
        private readonly Button edit = new Button { Text = "修改" };
        private readonly Button toggle = new Button { Text = "启用" };
        private readonly Button setDefault = new Button { Text = "设为默认" };
        private readonly Button delete = new Button { Text = "删除" };
        private readonly Func<bool, SearchEngines> read;
        private readonly Func<SearchEngines, bool, string> save;

        private bool IsAiTab { get { return tabs.SelectedTab == aiTab; } }
        private SearchEngines Engines { get { return read(IsAiTab); } }
        private ListView CurrentList { get { return IsAiTab ? aiList : ordinaryList; } }

        internal SearchEnginesForm(Func<bool, SearchEngines> read, Func<SearchEngines, bool, string> save, bool aiSearch, Icon icon)
        {
            this.read = read;
            this.save = save;
            Text = "管理搜索引擎";
            Icon = icon;
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(660, 368);
            MinimumSize = new Size(575, 316);
            MinimizeBox = false;

            var ordinaryTab = new TabPage("普通搜索");
            ordinaryList = CreateList("普通搜索引擎");
            aiList = CreateList("AI 搜索引擎");
            ordinaryTab.Controls.Add(ordinaryList);
            aiTab.Controls.Add(aiList);
            tabs.TabPages.AddRange(new[] { ordinaryTab, aiTab });
            tabs.SelectedTab = aiSearch ? aiTab : ordinaryTab;

            var footer = new Panel { Dock = DockStyle.Bottom, Height = 54, Width = ClientSize.Width };
            var add = new Button { Text = "添加" };
            var close = new Button { Text = "关闭" };
            add.SetBounds(10, 10, 74, 32);
            edit.SetBounds(90, 10, 74, 32);
            toggle.SetBounds(170, 10, 74, 32);
            setDefault.SetBounds(250, 10, 94, 32);
            delete.SetBounds(350, 10, 74, 32);
            close.SetBounds(576, 10, 74, 32);
            close.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            add.Click += delegate { EditEngine(null); };
            edit.Click += delegate { EditSelected(); };
            toggle.Click += delegate {
                SearchEngine engine = SelectedEngine();
                if (engine != null) Save(Engines.SetEnabled(engine.Id, !engine.Enabled), engine.Id);
            };
            setDefault.Click += delegate {
                SearchEngine engine = SelectedEngine();
                if (engine != null) Save(Engines.SetDefault(engine.Id), engine.Id);
            };
            delete.Click += delegate { DeleteSelected(); };
            close.Click += delegate { Close(); };
            CancelButton = close;

            footer.Controls.AddRange(new Control[] { add, edit, toggle, setDefault, delete, close });
            Controls.Add(tabs);
            Controls.Add(footer);
            tabs.SelectedIndexChanged += delegate { if (Visible) ReloadCurrentTab(); };
            VisibleChanged += delegate { if (Visible) ReloadCurrentTab(); };
        }

        private ListView CreateList(string accessibleName)
        {
            var list = new ListView {
                Dock = DockStyle.Fill, AccessibleName = accessibleName, View = View.Details,
                FullRowSelect = true, MultiSelect = false, HideSelection = false
            };
            list.Columns.Add("名称", 135);
            list.Columns.Add("主页 URL", 360);
            list.Columns.Add("状态", 128);
            list.SelectedIndexChanged += delegate { UpdateButtons(); };
            list.DoubleClick += delegate { EditSelected(); };
            return list;
        }

        private void ReloadCurrentTab()
        {
            SearchEngine engine = SelectedEngine() ?? Engines.Current;
            Reload(engine.Id);
        }

        private SearchEngine SelectedEngine()
        {
            ListView list = CurrentList;
            return list.SelectedItems.Count == 0 ? null : Engines.Find((Guid)list.SelectedItems[0].Tag);
        }

        private void EditSelected()
        {
            SearchEngine engine = SelectedEngine();
            if (engine != null) EditEngine(engine);
        }

        private void EditEngine(SearchEngine original)
        {
            using (var editor = new SearchEngineEditor(original, Icon))
            {
                if (editor.ShowDialog(this) == DialogResult.OK)
                    Save(Engines.Update(editor.Engine), editor.Engine.Id);
            }
        }

        private void DeleteSelected()
        {
            SearchEngine engine = SelectedEngine();
            if (engine == null || engine.Id == Engines.Default.Id) return;
            if (MessageBox.Show(this, "确定删除「" + engine.Name + "」吗？", "删除搜索引擎",
                MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.Yes)
            {
                SearchEngines updated = Engines.Remove(engine.Id);
                Save(updated, updated.Current.Id);
            }
        }

        private void Save(SearchEngines updated, Guid selection)
        {
            string error = save(updated, IsAiTab);
            if (error == null) Reload(selection);
            else MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Error);
        }

        private void Reload(Guid selection)
        {
            SearchEngines engines = Engines;
            ListView list = CurrentList;
            ListViewItem selected = null;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (SearchEngine engine in engines.Items)
            {
                string status = engine.Enabled ? "已启用" : "已停用";
                if (engine.Id == engines.Default.Id) status = "默认 · 已启用";
                var item = new ListViewItem(new[] { engine.Name, engine.Home.AbsoluteUri, status }) { Tag = engine.Id };
                list.Items.Add(item);
                if (engine.Id == selection) selected = item;
            }
            if (selected != null)
            {
                selected.Selected = true;
                selected.Focused = true;
                selected.EnsureVisible();
            }
            list.EndUpdate();
            UpdateButtons();
        }

        private void UpdateButtons()
        {
            SearchEngine engine = SelectedEngine();
            bool selected = engine != null;
            bool isDefault = selected && engine.Id == Engines.Default.Id;
            edit.Enabled = selected;
            toggle.Enabled = selected && !isDefault;
            delete.Enabled = selected && !isDefault;
            setDefault.Enabled = selected && engine.Enabled && !isDefault;
            toggle.Text = selected && engine.Enabled ? "停用" : "启用";
            setDefault.Text = isDefault ? "默认" : "设为默认";
        }
    }

    internal sealed class SearchEngineEditor : Form
    {
        private readonly TextBox name = new TextBox();
        private readonly TextBox address = new TextBox();
        private readonly Label detail = new Label();
        private readonly SearchEngine original;

        internal SearchEngine Engine { get; private set; }

        internal SearchEngineEditor(SearchEngine original, Icon icon)
        {
            this.original = original;
            Text = original == null ? "添加搜索引擎" : "修改搜索引擎";
            Icon = icon;
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            ShowInTaskbar = false;
            MaximizeBox = false;
            MinimizeBox = false;
            ClientSize = new Size(480, 208);

            var nameLabel = new Label { Text = "按钮名称(&N)", AutoSize = true, Location = new Point(18, 18) };
            var addressLabel = new Label { Text = "主页 URL(&U)", AutoSize = true, Location = new Point(18, 75) };
            name.AccessibleName = "按钮名称";
            address.AccessibleName = "主页 URL";
            name.SetBounds(18, 39, 444, 25);
            address.SetBounds(18, 96, 444, 25);
            detail.SetBounds(18, 128, 444, 29);
            detail.ForeColor = Color.Maroon;
            if (original != null)
            {
                name.Text = original.Name;
                address.Text = original.Home.AbsoluteUri;
            }

            var save = new Button { Text = "保存" };
            var cancel = new Button { Text = "取消", DialogResult = DialogResult.Cancel };
            save.SetBounds(306, 162, 74, 32);
            cancel.SetBounds(388, 162, 74, 32);
            save.Click += delegate { Submit(); };
            AcceptButton = save;
            CancelButton = cancel;
            Controls.AddRange(new Control[] { nameLabel, name, addressLabel, address, detail, save, cancel });
        }

        private void Submit()
        {
            string text = name.Text.Trim();
            if (text.Length == 0)
            {
                detail.Text = "请输入按钮名称。";
                name.Focus();
                return;
            }
            Uri home;
            if (!Preferences.TryParseAddress(address.Text, out home))
            {
                detail.Text = "请输入有效的 HTTP 或 HTTPS 网址。";
                address.Focus();
                return;
            }
            Engine = new SearchEngine(original == null ? Guid.NewGuid() : original.Id, text, home,
                original == null || original.Enabled);
            DialogResult = DialogResult.OK;
        }
    }
}
