using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using System.Xml;
using System.Xml.Linq;

namespace WebDesktop
{
    internal sealed class Preferences
    {
        internal static readonly string DataFolder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Data");
        private static readonly string FileName = Path.Combine(DataFolder, "settings.xml");
        private const int SettingsVersion = 3;
        internal const int DefaultTransparency = 30;
        internal const int MaxTransparency = 60;
        internal readonly SearchEngines Engines;
        internal readonly SearchEngines AiEngines;
        internal readonly int Transparency;
        internal readonly ShortcutBindings Shortcuts;

        internal Preferences(SearchEngines engines, SearchEngines aiEngines, int transparency, ShortcutBindings shortcuts)
        {
            Engines = engines;
            AiEngines = aiEngines;
            Transparency = transparency;
            Shortcuts = shortcuts;
        }

        internal static bool TryParseAddress(string input, out Uri uri)
        {
            uri = null;
            string text = (input ?? "").Trim();
            if (text.Length == 0 || text.IndexOfAny(new char[] { '\r', '\n', '\t', '\\' }) >= 0)
                return false;
            if (text.IndexOf("://", StringComparison.Ordinal) < 0)
            {
                int colon = text.IndexOf(':');
                int boundary = text.IndexOfAny(new char[] { '/', '?', '#' });
                if (colon >= 0 && (boundary < 0 || colon < boundary) && !text.StartsWith("["))
                {
                    string port = text.Substring(colon + 1, (boundary < 0 ? text.Length : boundary) - colon - 1);
                    int value;
                    if (!Int32.TryParse(port, out value) || value < 1 || value > 65535)
                        return false;
                }
                text = "https://" + text;
            }
            return BrowserSurface.TryGetWebUri(text, out uri) && uri.UserInfo.Length == 0;
        }

        internal static Preferences Read()
        {
            try
            {
                if (File.Exists(FileName))
                {
                    using (var reader = XmlReader.Create(FileName, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                    {
                        XElement root = XDocument.Load(reader).Root;
                        if (root != null && root.Name == "webDesktop")
                        {
                            int version;
                            Int32.TryParse((string)root.Attribute("version"), out version);
                            return new Preferences(ReadEngines(root, SearchEngines.Initial, version < 2),
                                ReadEngines(root.Element("aiEngines"), SearchEngines.InitialAi, false),
                                ParseTransparency((string)root.Attribute("transparency")),
                                ReadShortcuts(root.Element("shortcuts")));
                        }
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            catch (XmlException) { }
            return new Preferences(SearchEngines.Initial(), SearchEngines.InitialAi(), ReadLegacyTransparency(), ShortcutBindings.Default);
        }

        private static ShortcutBindings ReadShortcuts(XElement element)
        {
            if (element == null) return ShortcutBindings.Default;
            Keys previous, next, toggle, manage;
            if (!TryReadBinding(element.Attribute("previous"), out previous) ||
                !TryReadBinding(element.Attribute("next"), out next) ||
                !TryReadBinding(element.Attribute("toggle"), out toggle))
                return ShortcutBindings.Default;

            XAttribute managerShortcut = element.Attribute("manage");
            ShortcutBindings bindings;
            if (managerShortcut == null) bindings = ShortcutBindings.FromLegacy(previous, next, toggle);
            else if (!TryReadBinding(managerShortcut, out manage) ||
                !ShortcutBindings.TryCreate(previous, next, toggle, manage, Keys.None, Keys.None, out bindings))
                bindings = ShortcutBindings.Default;
            return bindings.WithOptionalBindings(ReadOptionalBinding(element.Attribute("previousMode")),
                ReadOptionalBinding(element.Attribute("nextMode")));
        }

        private static Keys? ReadOptionalBinding(XAttribute setting)
        {
            if (setting == null) return null;
            Keys binding;
            return TryReadBinding(setting, out binding) ? binding : Keys.None;
        }

        private static bool TryReadBinding(XAttribute setting, out Keys binding)
        {
            binding = Keys.None;
            if (setting == null) return false;
            if (String.IsNullOrWhiteSpace(setting.Value)) return true;
            int value;
            if (!Int32.TryParse(setting.Value, out value)) return false;
            binding = (Keys)value;
            return true;
        }

        private static XAttribute WriteBinding(string name, Keys binding)
        {
            if (binding == Keys.None) return new XAttribute(name, String.Empty);
            return new XAttribute(name, (int)binding);
        }

        private static SearchEngines ReadEngines(XElement root, Func<SearchEngines> initial, bool addLegacyEngines)
        {
            if (root == null) return initial();
            var items = new List<SearchEngine>();
            var ids = new HashSet<Guid>();
            bool anyEnabled = false;
            foreach (XElement entry in root.Elements("engine"))
            {
                Guid id;
                Uri home;
                bool enabled;
                string name = ((string)entry.Attribute("name") ?? "").Trim();
                if (name.Length == 0 || !Guid.TryParse((string)entry.Attribute("id"), out id) ||
                    !Boolean.TryParse((string)entry.Attribute("enabled"), out enabled) ||
                    !TryParseAddress(entry.Value, out home) || !ids.Add(id)) continue;
                items.Add(new SearchEngine(id, name, home, enabled));
                anyEnabled |= enabled;
            }
            if (!anyEnabled) return initial();

            if (addLegacyEngines)
            {
                foreach (SearchEngine builtIn in SearchEngines.AdditionalBuiltIns())
                    if (!items.Exists(engine => engine.Home == builtIn.Home)) items.Add(builtIn);
            }

            Guid defaultId, currentId;
            Guid.TryParse((string)root.Attribute("default"), out defaultId);
            Guid.TryParse((string)root.Attribute("current"), out currentId);
            return new SearchEngines(items, defaultId, currentId);
        }

        private static int ReadLegacyTransparency()
        {
            try
            {
                string source = Path.Combine(DataFolder, "homepage.txt");
                if (!File.Exists(source))
                    source = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                        "WebDesktop", "homepage.txt");
                if (File.Exists(source))
                {
                    using (var reader = File.OpenText(source))
                    {
                        reader.ReadLine();
                        return ParseTransparency(reader.ReadLine());
                    }
                }
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            return DefaultTransparency;
        }

        private static int ParseTransparency(string text)
        {
            int percent;
            return Int32.TryParse(text, out percent) && percent >= 0 && percent <= MaxTransparency
                ? percent : DefaultTransparency;
        }

        internal void Write()
        {
            XElement root = WriteEngines("webDesktop", Engines);
            root.Add(new XAttribute("version", SettingsVersion), new XAttribute("transparency", Transparency));
            root.Add(new XElement("shortcuts", WriteBinding("previous", Shortcuts.PreviousEngine),
                WriteBinding("next", Shortcuts.NextEngine), WriteBinding("toggle", Shortcuts.ToggleSearchBar),
                WriteBinding("manage", Shortcuts.ToggleEngineManager), WriteBinding("previousMode", Shortcuts.PreviousMode),
                WriteBinding("nextMode", Shortcuts.NextMode)));
            root.Add(WriteEngines("aiEngines", AiEngines));

            Directory.CreateDirectory(DataFolder);
            string pending = Path.Combine(DataFolder, Guid.NewGuid().ToString("N") + ".tmp");
            try
            {
                root.Save(pending);
                if (File.Exists(FileName))
                    File.Replace(pending, FileName, null);
                else
                    File.Move(pending, FileName);
            }
            finally
            {
                if (File.Exists(pending)) File.Delete(pending);
            }
        }

        private static XElement WriteEngines(string name, SearchEngines engines)
        {
            var element = new XElement(name, new XAttribute("default", engines.Default.Id), new XAttribute("current", engines.Current.Id));
            foreach (SearchEngine engine in engines.Items)
            {
                element.Add(new XElement("engine", new XAttribute("id", engine.Id), new XAttribute("name", engine.Name),
                    new XAttribute("enabled", engine.Enabled), engine.Home.AbsoluteUri));
            }
            return element;
        }
    }

    internal sealed class SettingsForm : Form
    {
        private readonly Label detail = new Label();
        private readonly TrackBar transparency = new TrackBar();
        private readonly Func<int, string> apply;

        internal SettingsForm(int currentTransparency, Func<int, string> apply, Icon icon)
        {
            this.apply = apply;
            Text = "设置透明度";
            Icon = icon;
            Font = new Font("Microsoft YaHei UI", 9F);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            StartPosition = FormStartPosition.CenterScreen;
            MaximizeBox = false;
            MinimizeBox = false;
            BackColor = Color.White;
            ClientSize = new Size(482, 220);

            var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20, 18, 20, 16), ColumnCount = 2, RowCount = 5 };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            var opacityLabel = new Label { Text = "网页内容透明度(&T)", AutoSize = true, Anchor = AnchorStyles.Left };
            var percent = new Label { AutoSize = true, Anchor = AnchorStyles.Right };
            transparency.Dock = DockStyle.Top;
            transparency.Margin = new Padding(0, 8, 0, 0);
            transparency.Maximum = Preferences.MaxTransparency;
            transparency.TickFrequency = 10;
            transparency.AccessibleName = "网页内容透明度";
            transparency.Value = currentTransparency;
            percent.Text = transparency.Value + "%";
            transparency.ValueChanged += delegate { percent.Text = transparency.Value + "%"; };
            detail.AutoSize = true;
            detail.MaximumSize = new Size(430, 0);
            detail.Margin = new Padding(0, 8, 0, 0);
            detail.Text = "透明度越高，搜索控件越淡。";
            detail.ForeColor = Color.FromArgb(68, 81, 85);

            var footer = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true,
                FlowDirection = FlowDirection.RightToLeft, WrapContents = false };
            Button save = new Button { Text = "应用到桌面", ForeColor = Color.White, BackColor = Color.FromArgb(18, 103, 99), FlatStyle = FlatStyle.Flat };
            save.FlatAppearance.BorderSize = 0;
            save.Size = new Size(116, 35);
            save.Margin = new Padding(0);
            save.Click += delegate { Submit(); };
            footer.Controls.Add(save);
            layout.Controls.Add(opacityLabel, 0, 0);
            layout.Controls.Add(percent, 1, 0);
            layout.Controls.Add(transparency, 0, 1);
            layout.SetColumnSpan(transparency, 2);
            layout.Controls.Add(detail, 0, 2);
            layout.SetColumnSpan(detail, 2);
            layout.Controls.Add(footer, 0, 4);
            layout.SetColumnSpan(footer, 2);
            Controls.Add(layout);
            AcceptButton = save;
        }

        private void Submit()
        {
            string error = apply(transparency.Value);
            if (error == null) Close();
            else ShowIssue(error);
        }

        internal void ShowIssue(string message)
        {
            detail.Text = message;
            detail.ForeColor = Color.FromArgb(151, 61, 35);
        }

        protected override bool ProcessDialogKey(Keys keyData)
        {
            if (keyData == Keys.Escape) { Close(); return true; }
            return base.ProcessDialogKey(keyData);
        }
    }
}
