using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace CodexModelSwitcher
{
    internal static class Ui
    {
        internal static Button Button(string title, Action click)
        {
            var button = new Button { Text = title, UseMnemonic = false, AutoSize = true, MinimumSize = new Size(86, 32), Margin = new Padding(0, 0, 8, 8) };
            button.Click += delegate { click(); };
            return button;
        }
        internal static Label Label(string text, bool bold = false)
        {
            return new Label { Text = text, AutoSize = true, Margin = new Padding(0, 5, 8, 6),
                Font = new Font("Segoe UI", bold ? 11F : 9.5F, bold ? FontStyle.Bold : FontStyle.Regular) };
        }
        internal static FlowLayoutPanel Row(params Control[] controls)
        {
            var row = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Top,
                WrapContents = true, Margin = new Padding(0, 5, 0, 2) };
            row.Controls.AddRange(controls);
            return row;
        }
        internal static ComboBox Choices(params string[] values)
        {
            var combo = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
            combo.DrawMode = DrawMode.OwnerDrawFixed;
            combo.DrawItem += delegate(object sender, DrawItemEventArgs e)
            {
                if (e.Index < 0) return;
                bool selected = (e.State & DrawItemState.Selected) != 0 && (e.State & DrawItemState.ComboBoxEdit) == 0;
                Color background = selected ? Color.FromArgb(77, 56, 176) : combo.BackColor;
                using (var brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, e.Bounds);
                Rectangle area = e.Bounds;
                area.Inflate(-2, 0);
                TextRenderer.DrawText(e.Graphics, combo.GetItemText(combo.Items[e.Index]), combo.Font, area,
                    selected ? Color.White : combo.ForeColor, TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                e.DrawFocusRectangle();
            };
            combo.Items.AddRange(values);
            combo.SelectedIndex = values.Length == 0 ? -1 : 0;
            return combo;
        }
        internal static bool Confirm(IWin32Window owner, string text, string title)
        {
            return MessageBox.Show(owner, text, title, MessageBoxButtons.OKCancel,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) == DialogResult.OK;
        }
        internal static string SafeError(Exception error)
        {
            return error is UserError ? error.Message : error is UnauthorizedAccessException
                ? "Windows denied access. Check the target folder and files." : error is System.Security.Cryptography.CryptographicException
                ? "Windows could not decrypt this item for the current account."
                : error is System.IO.IOException ? "Windows could not complete the file operation. Check for a file lock or insufficient disk space."
                : "The operation could not complete. Check the configuration or registry format.";
        }
    }

    internal sealed class EditForm : Form
    {
        private readonly TableLayoutPanel fields;
        internal EditForm(string title, int height, bool dark)
        {
            Text = title;
            AutoScaleDimensions = new SizeF(96, 96);
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            ClientSize = new Size(570, height);
            MinimizeBox = false;
            MaximizeBox = false;
            ShowInTaskbar = false;
            Font = new Font("Segoe UI", 9.5F);
            fields = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(14), ColumnCount = 2,
                GrowStyle = TableLayoutPanelGrowStyle.AddRows, AutoScroll = true };
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 34));
            fields.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 66));
            Controls.Add(fields);
            Shown += delegate { Theme.Apply(this, dark); };
        }
        internal void Add(string label, Control field)
        {
            int row = fields.RowCount++;
            fields.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            fields.Controls.Add(Ui.Label(label), 0, row);
            field.Dock = DockStyle.Top;
            field.Margin = new Padding(0, 3, 12, 4);
            fields.Controls.Add(field, 1, row);
        }
        internal void Actions(Action save)
        {
            var ok = Ui.Button("Save", delegate
            {
                try { save(); DialogResult = DialogResult.OK; }
                catch (Exception ex) { MessageBox.Show(this, Ui.SafeError(ex), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
            });
            var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true, MinimumSize = new Size(86, 32) };
            Add("", Ui.Row(ok, cancel));
            AcceptButton = ok;
            CancelButton = cancel;
        }
    }

    internal static class ProviderEditors
    {
        internal static Provider Edit(IWin32Window owner, Provider original, bool isNew, bool dark, IEnumerable<string> used)
        {
            Provider updated = original == null ? new Provider { Id = "", Name = "", Protocol = Registry.Responses,
                Auth = Registry.Bearer, CredentialRef = Guid.NewGuid().ToString("N"), Models = new List<Model>() }
                : Registry.Copy(original);
            using (var dialog = new EditForm(isNew ? "Add provider" : "Edit provider", 490, dark))
            {
                var id = Box(updated.Id);
                id.ReadOnly = !isNew;
                var name = Box(updated.Name);
                var url = Box(updated.BaseUrl);
                ComboBox protocol = Ui.Choices(Registry.Responses, Registry.Chat);
                protocol.SelectedItem = updated.Protocol;
                ComboBox auth = Ui.Choices(Registry.Bearer, Registry.None);
                auth.SelectedItem = updated.Auth;
                var idle = Number(updated.StreamIdleMs, 1800000);
                var retries = Number(updated.RequestRetries, 10);
                var headers = Box(updated.Headers == null ? "" : string.Join(Environment.NewLine, updated.Headers.Select(p => p.Key + ": " + p.Value)));
                headers.Multiline = true;
                headers.Height = 65;
                headers.ScrollBars = ScrollBars.Vertical;
                dialog.Add("Provider ID", id);
                dialog.Add("Display name", name);
                dialog.Add("API base URL", url);
                dialog.Add("Protocol", protocol);
                dialog.Add("Authentication", auth);
                dialog.Add("Stream timeout (ms)", idle);
                dialog.Add("Request retries", retries);
                dialog.Add("Non-secret headers", headers);
                dialog.Add("", Ui.Label("One name: value per line. Use 0 for defaults."));
                dialog.Actions(delegate
                {
                    updated.Id = id.Text.Trim();
                    updated.Name = name.Text.Trim();
                    updated.BaseUrl = url.Text.Trim();
                    updated.Protocol = (string)protocol.SelectedItem;
                    updated.Auth = (string)auth.SelectedItem;
                    updated.StreamIdleMs = (int)idle.Value;
                    updated.RequestRetries = (int)retries.Value;
                    updated.Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (string line in headers.Lines.Where(l => !string.IsNullOrWhiteSpace(l)))
                    {
                        int split = line.IndexOf(':');
                        if (split <= 0 || updated.Headers.ContainsKey(line.Substring(0, split).Trim()))
                            throw new UserError("Enter unique HTTP headers as name: value.");
                        updated.Headers.Add(line.Substring(0, split).Trim(), line.Substring(split + 1).Trim());
                    }
                    if (updated.DeepSeekOptions && !string.IsNullOrEmpty(updated.BaseUrl) &&
                        Registry.NormalEndpoint(updated.BaseUrl) != Registry.DeepSeekUrl) updated.DeepSeekOptions = false;
                    Registry.Validate(updated, false);
                    if (isNew && used.Contains(updated.Id)) throw new UserError("This provider ID already exists.");
                    if (!isNew && original.BaseUrl != updated.BaseUrl && CredentialStore.HasKey(original) &&
                        !Ui.Confirm(dialog, "Change the endpoint from\n" + original.BaseUrl + "\nto\n" +
                            (string.IsNullOrWhiteSpace(updated.BaseUrl) ? "(unset)" : updated.BaseUrl) +
                            "?\n\nThe existing key stays bound to the old endpoint. Save a key separately for the new endpoint.", "Confirm endpoint change"))
                        throw new UserError("Endpoint change cancelled. The provider was not saved.");
                });
                return dialog.ShowDialog(owner) == DialogResult.OK ? updated : null;
            }
        }

        internal static Model EditModel(IWin32Window owner, Model existing, Provider provider, bool dark)
        {
            using (var dialog = new EditForm(existing == null ? "Add model" : "Edit model", 420, dark))
            {
                var initial = existing ?? new Model();
                var id = Box(initial.Id);
                var name = Box(initial.Name);
                var effort = Ui.Choices(Registry.ReasoningOptions);
                effort.SelectedItem = initial.Reasoning ?? "";
                var context = Number(initial.ContextWindow, int.MaxValue);
                var tools = Ui.Choices("Unknown", "Yes", "No");
                tools.SelectedItem = initial.Tools ?? "Unknown";
                var vision = Ui.Choices("Unknown", "Yes", "No");
                vision.SelectedItem = initial.Vision ?? "Unknown";
                var overrideEffort = Ui.Choices(Registry.ReasoningOptions);
                overrideEffort.SelectedItem = initial.OverridesReasoning ?? "";
                var overrideContext = Number(initial.OverrideContextWindow, int.MaxValue);
                dialog.Add("Model ID", id); dialog.Add("Display name", name); dialog.Add("Reasoning effort", effort);
                dialog.Add("Context window", context); dialog.Add("Tool calling", tools); dialog.Add("Vision", vision);
                dialog.Add("Override reasoning", overrideEffort); dialog.Add("Override context", overrideContext);
                Model result = null;
                dialog.Actions(delegate
                {
                    result = new Model { Id = id.Text.Trim(), Name = name.Text.Trim(), Reasoning = (string)effort.SelectedItem,
                        ContextWindow = (int)context.Value, Tools = (string)tools.SelectedItem, Vision = (string)vision.SelectedItem,
                        OverridesReasoning = (string)overrideEffort.SelectedItem, OverrideContextWindow = (int)overrideContext.Value };
                    Provider copy = Registry.Copy(provider);
                    if (existing != null) copy.Models.RemoveAll(m => m.Id == existing.Id);
                    copy.Models.Add(result);
                    Registry.Validate(copy, false);
                });
                return dialog.ShowDialog(owner) == DialogResult.OK ? result : null;
            }
        }

        internal static void SaveKey(IWin32Window owner, Provider provider, bool dark)
        {
            Registry.Validate(provider, true);
            if (provider.Auth != Registry.Bearer) throw new UserError("This provider does not use a stored API key.");
            using (var dialog = new EditForm("Save API key", 205, dark))
            {
                var key = new TextBox { UseSystemPasswordChar = true, MaxLength = 2048 };
                dialog.Add("Approved endpoint", Ui.Label(provider.BaseUrl));
                dialog.Add("API key", key);
                dialog.Actions(delegate { CredentialStore.Save(provider, key.Text); });
                dialog.ShowDialog(owner);
            }
        }
        private static TextBox Box(string text) { return new TextBox { Text = text ?? "" }; }
        private static NumericUpDown Number(int value, int max)
        {
            return new NumericUpDown { Maximum = max, Value = Math.Max(0, Math.Min(value, max)), ThousandsSeparator = true };
        }
    }

    internal static class Theme
    {
        internal static bool IsDark(string preference)
        {
            if (preference == "Dark") return true;
            if (preference == "Light") return false;
            return Convert.ToInt32(Microsoft.Win32.Registry.GetValue(
                @"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1) ?? 1) == 0;
        }
        internal static void Apply(Control control, bool dark)
        {
            Color page = dark ? Color.FromArgb(29, 28, 42) : Color.FromArgb(246, 245, 252);
            Color surface = dark ? Color.FromArgb(42, 40, 59) : Color.White;
            Color ink = dark ? Color.FromArgb(239, 236, 255) : Color.FromArgb(32, 28, 55);
            control.ForeColor = ink;
            control.BackColor = control is Button || control is TextBoxBase || control is ComboBox ||
                control is ListBox || control is ListView || control is NumericUpDown ? surface : page;
            Button button = control as Button;
            if (button != null)
            {
                button.FlatStyle = FlatStyle.Flat;
                button.FlatAppearance.BorderColor = dark ? Color.FromArgb(91, 81, 126) : Color.FromArgb(203, 194, 232);
                if (Equals(button.Tag, "primary")) { button.BackColor = Color.FromArgb(77, 56, 176); button.ForeColor = Color.White; }
            }
            foreach (Control child in control.Controls) Apply(child, dark);
        }
    }
}
