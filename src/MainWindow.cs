using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace CodexModelSwitcher
{
    internal sealed class MainWindow : Form
    {
        private readonly TabControl tabs = new TabControl { Dock = DockStyle.Fill, DrawMode = TabDrawMode.OwnerDrawFixed, Padding = new Point(17, 8) };
        private readonly ComboBox providerPicker = Ui.Choices();
        private readonly ComboBox modelPicker = Ui.Choices();
        private readonly ListBox providerList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly ListBox modelList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly ListBox backupList = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false, DisplayMember = "Name" };
        private readonly ListBox discovered = new ListBox { Dock = DockStyle.Fill, IntegralHeight = false };
        private readonly ListView results = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HeaderStyle = ColumnHeaderStyle.Nonclickable };
        private readonly ToolStripStatusLabel status = new ToolStripStatusLabel("Ready.")
            { Spring = true, TextAlign = ContentAlignment.MiddleLeft, AutoToolTip = true };
        private readonly ToolStripProgressBar activity = new ToolStripProgressBar { Visible = false, Width = 101 };
        private readonly Label saved = Ui.Label("");
        private readonly Label selection = Ui.Label("");
        private readonly Label modelDetails = Ui.Label("");
        private readonly Label diagnosticSelection = Ui.Label("");
        private readonly Label running = Ui.Label("Running model: Unknown");
        private readonly TextBox preview = new TextBox { Multiline = true, ReadOnly = true, Dock = DockStyle.Fill, ScrollBars = ScrollBars.Vertical };
        private readonly CheckBox testVision = new CheckBox { Text = "Include optional vision request", AutoSize = true };
        private readonly System.Windows.Forms.Timer launchTimer = new System.Windows.Forms.Timer { Interval = 300 };
        private readonly Stopwatch elapsed = new Stopwatch();
        private List<Provider> providers = new List<Provider>();
        private DesktopSettings settings = new DesktopSettings { Theme = "System" };
        private CancellationTokenSource diagnosticCancellation;
        private bool synchronizing;
        private bool dark;
        private string lastBackup, savedHash, lastDiagnosticProvider, lastDiagnosticModel, registryRevision;
        private bool loadingRegistry;
        private Button launch, test, save, saveRestart, restore, undo;
        private ExitDelay launchGate;
        private string launchPath;

        internal MainWindow()
        {
            SuspendLayout();
            Text = "Codex Model Switcher";
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            AutoScaleDimensions = new SizeF(96F, 96F);
            AutoScaleMode = AutoScaleMode.Dpi;
            ClientSize = new Size(766, 565);
            MinimumSize = new Size(650, 490);
            Font = new Font("Segoe UI", 9.5F);
            StartPosition = FormStartPosition.CenterScreen;
            KeyPreview = true;
            providerPicker.Width = 320;
            modelPicker.Width = 320;
            var shell = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1, Padding = new Padding(14, 4, 14, 8) };
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            var brand = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
            brand.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            brand.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            Image picture = Icon == null ? null : Icon.ToBitmap();
            var logo = new PictureBox { Dock = DockStyle.Fill, Image = picture, SizeMode = PictureBoxSizeMode.Zoom,
                Margin = new Padding(1, 11, 13, 11), TabStop = false };
            brand.Controls.Add(logo, 0, 0);
            brand.Controls.Add(new Label { Text = "Codex Model Switcher", Font = new Font("Segoe UI Semibold", 20F),
                Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty }, 1, 0);
            var footer = new StatusStrip { Dock = DockStyle.Fill, SizingGrip = false, Margin = Padding.Empty,
                Padding = new Padding(0, 4, 0, 0), RenderMode = ToolStripRenderMode.System };
            activity.AccessibleName = "Operation in progress";
            footer.Items.AddRange(new ToolStripItem[] { status, activity });
            shell.Controls.Add(brand, 0, 0);
            shell.Controls.Add(tabs, 0, 1);
            shell.Controls.Add(footer, 0, 2);
            Controls.Add(shell);

            Try(delegate { settings = DesktopSettings.Load() ?? settings; });
            Dashboard();
            ProvidersPage();
            DiagnosticsPage();
            BackupsPage();
            SettingsPage();
            AboutPage();
            tabs.DrawItem += DrawTab;
            providerPicker.SelectedIndexChanged += delegate { ProviderSelectionChanged(providerPicker.SelectedItem as Provider); };
            providerList.SelectedIndexChanged += delegate { ProviderSelectionChanged(providerList.SelectedItem as Provider); };
            modelPicker.SelectedIndexChanged += delegate { UpdateSelection(); };
            modelList.SelectedIndexChanged += delegate
            {
                if (!synchronizing && modelList.SelectedItem is Model) modelPicker.SelectedItem = modelList.SelectedItem;
            };
            launchTimer.Tick += delegate { LaunchTick(); };
            FormClosed += delegate
            {
                launchTimer.Dispose();
                if (diagnosticCancellation != null) diagnosticCancellation.Cancel();
                if (picture != null) picture.Dispose();
            };
            Try(ReloadRegistry);
            if (providerPicker.Items.Count == 0) ReloadProviders(Registry.Official);
            RefreshSaved(false);
            RefreshBackups();
            ApplyTheme();
            ResumeLayout(true);
        }

        private TabPage Page(string title)
        {
            var page = new TabPage(title) { Padding = new Padding(15) };
            tabs.TabPages.Add(page);
            return page;
        }

        private static TableLayoutPanel Vertical(params Control[] controls)
        {
            var grid = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = controls.Length, ColumnCount = 1, AutoScroll = true };
            foreach (Control control in controls)
            {
                grid.RowStyles.Add(new RowStyle(control.Dock == DockStyle.Fill ? SizeType.Percent : SizeType.AutoSize, 100));
                grid.Controls.Add(control);
            }
            return grid;
        }

        private void Dashboard()
        {
            save = Ui.Button("Save Configuration", delegate { SaveConfiguration(false, false); });
            save.Tag = "primary";
            launch = Ui.Button("Safe Launch", ToggleLaunch);
            saveRestart = Ui.Button("Save & Restart", delegate { SaveConfiguration(true, false); });
            restore = Ui.Button("Restore Official", delegate { SaveConfiguration(false, true); });
            var pickers = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, RowCount = 2 };
            pickers.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pickers.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            pickers.Controls.Add(Ui.Label("Provider", true), 0, 0);
            pickers.Controls.Add(Ui.Label("Model", true), 0, 1);
            providerPicker.AccessibleName = "Provider";
            modelPicker.AccessibleName = "Model";
            providerPicker.Anchor = modelPicker.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            providerPicker.MaximumSize = modelPicker.MaximumSize = new Size(410, 0);
            pickers.Controls.Add(providerPicker, 1, 0);
            pickers.Controls.Add(modelPicker, 1, 1);
            var dashboard = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
            dashboard.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            dashboard.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            dashboard.Controls.Add(Vertical(pickers,
                selection, saved, running,
                Ui.Row(Ui.Button("Preview Configuration", PreviewConfiguration), Ui.Button("Refresh", delegate { RefreshSaved(false); })),
                preview), 0, 0);
            dashboard.Controls.Add(Ui.Row(save, launch, saveRestart, restore), 0, 1);
            Page("Dashboard").Controls.Add(dashboard);
            preview.Text = "Review the managed settings before saving. Unrelated TOML and ChatGPT sign-in data are preserved.";
        }

        private void ProvidersPage()
        {
            var actions = Ui.Row(Ui.Button("Add", delegate { EditProvider(null); }),
                Ui.Button("Edit", delegate { EditProvider(CustomProvider()); }),
                Ui.Button("Duplicate", DuplicateProvider), Ui.Button("Delete", DeleteProvider),
                Ui.Button("Save API Key", delegate { ProviderEditors.SaveKey(this, CustomProvider(), dark); UpdateSelection(); }),
                Ui.Button("Remove Key", RemoveKey), Ui.Button("Export Template", ExportTemplate), Ui.Button("Import Template", ImportTemplate),
                Ui.Button("Reload Providers", ReloadRegistry));
            var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 43));
            split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 57));
            split.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            split.Controls.Add(Ui.Label("Providers", true), 0, 0);
            split.Controls.Add(Ui.Label("Models", true), 1, 0);
            split.Controls.Add(providerList, 0, 1);
            split.Controls.Add(modelList, 1, 1);
            Page("Providers").Controls.Add(Vertical(actions, split, modelDetails,
                Ui.Row(Ui.Button("Add Model", delegate { EditModel(null); }),
                    Ui.Button("Edit Model", delegate { EditModel(SelectedListModel()); }),
                    Ui.Button("Delete Model", DeleteModel), Ui.Button("Provider Docs", OpenProviderDocs))));
        }

        private void DiagnosticsPage()
        {
            foreach (string heading in new[] { "Check", "Status", "Details" }) results.Columns.Add(heading);
            results.Resize += delegate
            {
                results.Columns[0].Width = Math.Max(145, results.ClientSize.Width * 26 / 100);
                results.Columns[1].Width = Math.Max(90, results.ClientSize.Width * 17 / 100);
                results.Columns[2].Width = Math.Max(200, results.ClientSize.Width - results.Columns[0].Width - results.Columns[1].Width - 8);
            };
            test = Ui.Button("Test Connection", delegate { BeginDiagnostics(); });
            test.Tag = "primary";
            var panes = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 3, ColumnCount = 1 };
            panes.RowStyles.Add(new RowStyle(SizeType.Percent, 65));
            panes.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            panes.RowStyles.Add(new RowStyle(SizeType.Percent, 35));
            panes.Controls.Add(results, 0, 0);
            panes.Controls.Add(Ui.Label("Discovered model IDs", true), 0, 1);
            panes.Controls.Add(discovered, 0, 2);
            Page("Diagnostics").Controls.Add(Vertical(diagnosticSelection,
                Ui.Row(test, testVision, Ui.Button("Add Discovered Model", AddDiscovered)),
                Ui.Label("Live requests are opt-in and may incur a small API charge."), panes));
            ShowReport(new DiagnosticReport());
        }

        private void BackupsPage()
        {
            undo = Ui.Button("Undo Last Change", Undo);
            undo.Enabled = false;
            Page("Backup & Restore").Controls.Add(Vertical(
                Ui.Label("DPAPI-protected configuration history", true),
                Ui.Label("Complete recovery first backs up the current file. History appears after the first configuration change."),
                backupList,
                Ui.Row(Ui.Button("Restore Selected Backup", RestoreSelected), undo,
                    Ui.Button("Refresh History", RefreshBackups))));
        }

        private void SettingsPage()
        {
            ComboBox choice = Ui.Choices("System", "Light", "Dark");
            choice.SelectedItem = settings.Theme;
            var path = new TextBox { Width = 450, Text = settings.DesktopExecutable ?? "" };
            Page("Settings").Controls.Add(Vertical(Ui.Label("Appearance", true),
                Ui.Row(Ui.Label("Theme"), choice),
                Ui.Label("Desktop application", true),
                Ui.Label("Leave the path empty to use the Microsoft Store app or Windows App Paths."),
                Ui.Row(path, Ui.Button("Browse", delegate
                {
                    using (var dialog = new OpenFileDialog { Filter = "Windows executable (*.exe)|*.exe" })
                        if (dialog.ShowDialog(this) == DialogResult.OK) path.Text = dialog.FileName;
                })),
                Ui.Row(Ui.Button("Save Settings", delegate
                {
                    var candidate = new DesktopSettings { Theme = choice.SelectedItem as string ?? "System", DesktopExecutable = path.Text.Trim() };
                    if (candidate.DesktopExecutable.Length > 0 &&
                        (!Path.IsPathRooted(candidate.DesktopExecutable) || !File.Exists(candidate.DesktopExecutable) ||
                         !Path.GetExtension(candidate.DesktopExecutable).Equals(".exe", StringComparison.OrdinalIgnoreCase)))
                        throw new UserError("Choose an existing Windows executable.");
                    candidate.Save();
                    settings = candidate;
                    ApplyTheme();
                    status.Text = "Settings saved.";
                })),
                Ui.Label("Configuration scope", true),
                new TextBox { ReadOnly = true, Dock = DockStyle.Top, Text = AppPaths.Config }));
        }

        private void AboutPage()
        {
            Page("About").Controls.Add(Vertical(Ui.Label("Codex Model Switcher", true),
                Ui.Label("Universal Provider Manager 1.0.0-rc.1"),
                Ui.Label("Independent project. No affiliation with OpenAI or any provider."),
                Ui.Label("Quick start", true),
                Ui.Label("1. In Providers, choose a provider and add its model IDs as needed."),
                Ui.Label("2. If required, save an API key. Windows encrypts it for this user and endpoint."),
                Ui.Label("3. In Diagnostics, test the provider after reviewing the destination and possible fees."),
                Ui.Label("4. In Dashboard, preview and save. Exit ChatGPT from the tray before Safe Launch."),
                Ui.Label("5. Use Restore Official to return to the recorded OpenAI settings."),
                Ui.Label("Keyboard: Alt+1 through Alt+6 changes pages. Esc cancels an active test or launch.")));
        }

        private void ReloadRegistry()
        {
            if (loadingRegistry) return;
            loadingRegistry = true;
            try
            {
                string revision;
                var loaded = Registry.Load(out revision);
                providers = loaded;
                registryRevision = revision;
                var current = providerPicker.SelectedItem as Provider;
                ReloadProviders(current == null ? Registry.Official : current.Id);
                status.Text = "Provider registry ready.";
            }
            catch { registryRevision = null; throw; }
            finally { loadingRegistry = false; }
        }

        private void ReloadProviders(string id)
        {
            synchronizing = true;
            try
            {
                var entries = new[] { Registry.OfficialProvider }.Concat(providers).ToArray();
                providerList.Items.Clear(); providerPicker.Items.Clear();
                providerPicker.Items.AddRange(entries); providerList.Items.AddRange(entries);
                Provider selected = entries.FirstOrDefault(p => p.Id == id) ?? entries[0];
                providerPicker.SelectedItem = providerList.SelectedItem = selected;
            }
            finally { synchronizing = false; }
            ProviderSelectionChanged(providerPicker.SelectedItem as Provider);
        }

        private void ProviderSelectionChanged(Provider provider)
        {
            if (synchronizing || provider == null) return;
            synchronizing = true;
            try
            {
                providerPicker.SelectedItem = providerList.SelectedItem = provider;
                modelPicker.Items.Clear(); modelList.Items.Clear();
                if (provider.Models != null && provider.Models.Count > 0)
                {
                    modelPicker.Items.AddRange(provider.Models.ToArray());
                    modelList.Items.AddRange(provider.Models.ToArray());
                    modelPicker.SelectedIndex = modelList.SelectedIndex = 0;
                }
                else if (provider.Id == Registry.Official)
                {
                    modelPicker.Items.Add("Use the recorded official model");
                    modelPicker.SelectedIndex = 0;
                }
                modelPicker.Enabled = provider.Models != null && provider.Models.Count > 0;
            }
            finally { synchronizing = false; }
            UpdateSelection();
        }

        private void UpdateSelection()
        {
            Provider provider = providerPicker.SelectedItem as Provider;
            Model model = modelPicker.SelectedItem as Model;
            if (provider == null) return;
            bool official = provider.Id == Registry.Official;
            string details = official ? "Built-in sign-in"
                : provider.Protocol == Registry.Responses ? "Responses · Live compatibility not verified"
                : "Chat Completions · Direct Mode unavailable";
            selection.Text = "Selected: " + provider.Name + (model == null ? "" : " / " + model.Id) + "  —  " + details;
            string keyStatus = provider.Auth == Registry.Bearer ?
                (CredentialStore.HasKey(provider) ? "Encrypted key available" : "API key not configured") : "No API key required";
            modelDetails.Text = official ? "Use Restore Official to return to the recorded OpenAI settings."
                : model == null ? "No models. Add a model or discover IDs in Diagnostics.  ·  " + keyStatus
                    : keyStatus + "  ·  Tools: " + model.Tools + "  ·  Vision: " + model.Vision;
            string modelId = model == null ? null : model.Id;
            bool matchesDiagnostics = lastDiagnosticProvider == provider.Id && lastDiagnosticModel == modelId;
            if (lastDiagnosticProvider != null && !matchesDiagnostics && diagnosticCancellation == null)
            {
                lastDiagnosticProvider = lastDiagnosticModel = null;
                ShowReport(new DiagnosticReport());
            }
            if (diagnosticCancellation == null) diagnosticSelection.Text = official ?
                "Select an API provider to run diagnostics." : (matchesDiagnostics ? "Results for: " : "Test target: ") + provider.Name +
                    (modelId == null ? "" : " / " + modelId);
            if (providerPicker.SelectedItem is Provider && !synchronizing && modelList.Items.Contains(model ?? new Model()))
            {
                synchronizing = true;
                modelList.SelectedItem = model;
                synchronizing = false;
            }
            bool eligible = official || model != null && provider.Protocol == Registry.Responses && !string.IsNullOrWhiteSpace(provider.BaseUrl);
            save.Enabled = saveRestart.Enabled = eligible && !launchTimer.Enabled;
            test.Enabled = !official || diagnosticCancellation != null;
        }

        private void RefreshSaved(bool changed)
        {
            try { saved.Text = "Saved configuration: " + CodexConfiguration.Saved(); }
            catch (Exception ex) { saved.Text = "Saved configuration: unavailable"; status.Text = Ui.SafeError(ex); }
            if (changed) running.Text = "Running model: Restart Required (current model unknown)";
        }

        private void PreviewConfiguration()
        {
            ConfigPlan plan = CodexConfiguration.Plan((Provider)providerPicker.SelectedItem, modelPicker.SelectedItem as Model);
            preview.Text = plan.Preview + Environment.NewLine + (plan.Changed ? "This change requires a restart." : "No file change needed.");
        }

        private void SaveConfiguration(bool restart, bool official)
        {
            ConfigPlan plan = CodexConfiguration.Plan(official ? Registry.OfficialProvider : (Provider)providerPicker.SelectedItem,
                official ? null : modelPicker.SelectedItem as Model);
            preview.Text = plan.Preview;
            if (!Ui.Confirm(this, plan.Preview + (restart
                ? "\n\nSave, then wait for you to exit ChatGPT from its system tray menu before relaunching?"
                : "\n\nApply the saved configuration?"), restart ? "Save & Restart" : official ? "Restore Official" : "Save Configuration")) return;
            string backup = CodexConfiguration.Commit(plan);
            RememberChange(backup);
            if (restart) BeginLaunch();
        }

        private void RememberChange(string backup)
        {
            if (backup != null)
            {
                lastBackup = backup;
                savedHash = AtomicFiles.Hash(AtomicFiles.Read(AppPaths.Config));
                undo.Enabled = true;
            }
            RefreshSaved(backup != null);
            RefreshBackups();
            status.Text = backup != null ? "Configuration saved. Restart ChatGPT to reload it." : "No configuration change needed.";
        }

        private Provider CustomProvider()
        {
            Provider provider = providerList.SelectedItem as Provider;
            if (provider == null || provider.Id == Registry.Official) throw new UserError("Select a custom provider first. Official sign-in is managed by ChatGPT.");
            return provider;
        }

        private Model SelectedListModel()
        {
            Model model = modelList.SelectedItem as Model;
            if (model == null) throw new UserError("Select a model first.");
            return model;
        }

        private void ChangeProvider(Provider updated, string remove = null)
        {
            List<Provider> list = providers.ToList();
            if (remove != null) list.RemoveAll(p => p.Id == remove);
            if (updated != null)
            {
                int index = list.FindIndex(p => p.Id == updated.Id);
                if (index >= 0) list[index] = updated; else list.Add(updated);
            }
            if (registryRevision == null) throw new UserError("The registry could not be safely read. Repair it and select Reload Providers before saving.");
            registryRevision = Registry.Save(list, registryRevision);
            providers = list;
            ReloadProviders(updated == null ? Registry.Official : updated.Id);
            status.Text = "Provider registry saved.";
        }

        private void EditProvider(Provider provider)
        {
            Provider result = ProviderEditors.Edit(this, provider, provider == null, dark, providers.Select(p => p.Id));
            if (result != null) ChangeProvider(result);
        }
        private void DuplicateProvider()
        {
            Provider original = CustomProvider();
            string id = original.Id.Substring(0, Math.Min(29, original.Id.Length));
            int i = 1;
            while (providers.Any(p => p.Id == id + "-copy-" + i)) i++;
            Provider result = ProviderEditors.Edit(this, Registry.Duplicate(original, id + "-copy-" + i), true, dark, providers.Select(p => p.Id));
            if (result != null) ChangeProvider(result);
        }
        private void DeleteProvider()
        {
            Provider provider = CustomProvider();
            if (Ui.Confirm(this, "Delete " + provider.Name + " from the registry? The saved Codex configuration and stored keys remain available for restoration.",
                "Delete provider")) ChangeProvider(null, provider.Id);
        }
        private void RemoveKey()
        {
            Provider provider = CustomProvider();
            Registry.Validate(provider, true);
            if (Ui.Confirm(this, "Remove the key bound to " + provider.BaseUrl + "? This may stop currently saved provider requests.", "Remove API key"))
                CredentialStore.Remove(provider);
        }
        private void ExportTemplate()
        {
            Provider provider = CustomProvider();
            using (var dialog = new SaveFileDialog { Filter = "Provider template (*.json)|*.json", FileName = provider.Id + ".json" })
                if (dialog.ShowDialog(this) == DialogResult.OK)
                    AtomicFiles.Store(dialog.FileName, AtomicFiles.Utf8.GetBytes(Registry.Export(provider)));
        }
        private void ImportTemplate()
        {
            using (var dialog = new OpenFileDialog { Filter = "Provider template (*.json)|*.json" })
            {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (new FileInfo(dialog.FileName).Length > 2 * 1024 * 1024)
                    throw new UserError("The provider template is larger than 2 MiB.");
                Provider provider = Registry.Import(AtomicFiles.Text(File.ReadAllBytes(dialog.FileName)));
                Provider result = ProviderEditors.Edit(this, provider, true, dark, providers.Select(p => p.Id));
                if (result != null) ChangeProvider(result);
            }
        }
        private void EditModel(Model original)
        {
            Provider provider = Registry.Copy(CustomProvider());
            Model model = ProviderEditors.EditModel(this, original, provider, dark);
            if (model == null) return;
            if (original != null) provider.Models.RemoveAll(m => m.Id == original.Id);
            provider.Models.Add(model);
            ChangeProvider(provider);
        }
        private void DeleteModel()
        {
            Model model = SelectedListModel();
            Provider provider = Registry.Copy(CustomProvider());
            if (Ui.Confirm(this, "Delete " + model.Name + " from this provider?", "Delete model"))
            {
                provider.Models.RemoveAll(m => m.Id == model.Id);
                ChangeProvider(provider);
            }
        }
        private void OpenProviderDocs()
        {
            Provider provider = CustomProvider();
            Provider preset = Registry.Presets().FirstOrDefault(p => p.Id == provider.Id && p.Documentation == provider.Documentation);
            if (preset == null || string.IsNullOrEmpty(preset.Documentation)) throw new UserError("No documentation link is available for this provider.");
            Process.Start(new ProcessStartInfo(preset.Documentation) { UseShellExecute = true });
        }

        private async void BeginDiagnostics()
        {
            if (diagnosticCancellation != null) { diagnosticCancellation.Cancel(); return; }
            var provider = providerPicker.SelectedItem as Provider;
            if (provider == null || provider.Id == Registry.Official) return;
            Registry.Validate(provider, true);
            var model = modelPicker.SelectedItem as Model;
            if (!Ui.Confirm(this, "Run small test requests against\n" + provider.BaseUrl +
                "\n\nThe selected endpoint may charge for model requests. Test inputs are synthetic.", "Test Connection")) return;
            bool vision = testVision.Checked;
            diagnosticCancellation = new CancellationTokenSource();
            test.Text = "Cancel Test";
            ShowReport(new DiagnosticReport());
            diagnosticSelection.Text = "Testing: " + provider.Name + (model == null ? "" : " / " + model.Id);
            status.Text = "Testing the selected provider…";
            UpdateActivity();
            try
            {
                DiagnosticReport report = await new DirectConnectionProbe().Run(Registry.Copy(provider), model, vision, diagnosticCancellation.Token);
                if (!IsDisposed)
                {
                    lastDiagnosticProvider = provider.Id;
                    lastDiagnosticModel = model == null ? null : model.Id;
                    ShowReport(report);
                    diagnosticSelection.Text = "Results for: " + provider.Name + (model == null ? "" : " / " + model.Id);
                    status.Text = diagnosticCancellation.IsCancellationRequested ? "Diagnostics cancelled." : "Diagnostics completed for " + provider.Name + ".";
                }
            }
            catch (Exception ex) { if (!IsDisposed) status.Text = Ui.SafeError(ex); }
            finally
            {
                diagnosticCancellation.Dispose();
                diagnosticCancellation = null;
                if (!IsDisposed) { test.Text = "Test Connection"; UpdateSelection(); UpdateActivity(); }
            }
        }

        private void ShowReport(DiagnosticReport report)
        {
            results.Items.Clear();
            foreach (string name in DiagnosticReport.Checks)
            {
                var result = report.Results[name];
                var item = new ListViewItem(new[] { name, result.Item1 == CheckStatus.NotTested ? "Not Tested" : result.Item1.ToString(), result.Item2 });
                item.ToolTipText = result.Item2;
                results.Items.Add(item);
            }
            results.ShowItemToolTips = true;
            discovered.Items.Clear();
            discovered.Items.AddRange(report.ModelIds.ToArray());
        }
        private void AddDiscovered()
        {
            Provider provider = Registry.Copy(CustomProvider());
            string id = discovered.SelectedItem as string;
            if (id == null || provider.Id != lastDiagnosticProvider) throw new UserError("Select a model discovered for the current provider.");
            if (provider.Models.Any(m => m.Id == id)) throw new UserError("This model already exists.");
            provider.Models.Add(new Model { Id = id, Name = id.Length > 100 ? id.Substring(0, 100) : id });
            ChangeProvider(provider);
        }

        private void ToggleLaunch()
        {
            if (launchTimer.Enabled) StopLaunch("Launch cancelled.");
            else BeginLaunch();
        }
        private void BeginLaunch()
        {
            if (launchTimer.Enabled) return;
            launchPath = ChatGptDesktop.ConfiguredExecutable(settings.DesktopExecutable);
            launchGate = new ExitDelay();
            elapsed.Restart();
            launch.Text = "Cancel Launch";
            restore.Enabled = false;
            launchTimer.Start();
            UpdateSelection();
            UpdateActivity();
            LaunchTick();
        }
        private void LaunchTick()
        {
            try
            {
                bool open = ChatGptDesktop.IsRunning(launchPath);
                LaunchDecision state = launchGate.Poll(open, elapsed.Elapsed);
                if (state == LaunchDecision.TimedOut) { StopLaunch("Timed out. Exit ChatGPT using its tray menu and try again."); return; }
                if (state == LaunchDecision.Ready)
                {
                    ChatGptDesktop.Launch(launchPath);
                    StopLaunch("Launch requested. Running model is unknown.");
                    running.Text = "Running model: Unknown";
                    return;
                }
                status.Text = open ? "Waiting for you to exit ChatGPT from its system tray menu…" : "Confirming the previous process has exited…";
            }
            catch (Exception ex) { StopLaunch(Ui.SafeError(ex)); }
        }
        private void StopLaunch(string message)
        {
            launchTimer.Stop();
            elapsed.Stop();
            launch.Text = "Safe Launch";
            restore.Enabled = true;
            UpdateSelection();
            UpdateActivity();
            status.Text = message;
        }

        private void UpdateActivity()
        {
            bool busy = diagnosticCancellation != null || launchTimer.Enabled;
            activity.Style = busy ? ProgressBarStyle.Marquee : ProgressBarStyle.Blocks;
            activity.MarqueeAnimationSpeed = busy ? 36 : 0;
            activity.Visible = busy;
        }

        private void RefreshBackups()
        {
            backupList.Items.Clear();
            backupList.Items.AddRange(BackupHistory.List().Select(p => new FileInfo(p)).ToArray());
        }
        private void RestoreSelected()
        {
            var backup = backupList.SelectedItem as FileInfo;
            if (backup == null) throw new UserError("Select a backup first.");
            string expected = AtomicFiles.Hash(AtomicFiles.Read(AppPaths.Config));
            if (Ui.Confirm(this, "Restore the complete configuration from this backup? The current file will be backed up first.",
                "Restore configuration")) RememberChange(CodexConfiguration.Restore(backup.FullName, expected));
        }
        private void Undo()
        {
            if (lastBackup == null || !Ui.Confirm(this, "Undo the most recent configuration change?", "Undo change")) return;
            CodexConfiguration.Restore(lastBackup, savedHash);
            lastBackup = null;
            undo.Enabled = false;
            RefreshSaved(true);
            RefreshBackups();
            status.Text = "Change undone. Restart ChatGPT to reload the restored configuration.";
        }

        private void ApplyTheme()
        {
            dark = Theme.IsDark(settings.Theme);
            Theme.Apply(this, dark);
            status.ForeColor = ForeColor;
            tabs.Invalidate();
        }
        private void DrawTab(object sender, DrawItemEventArgs e)
        {
            bool active = e.Index == tabs.SelectedIndex;
            Color background = active ? Color.FromArgb(77, 56, 176) : dark ? Color.FromArgb(42, 40, 59) : Color.FromArgb(240, 236, 253);
            using (var brush = new SolidBrush(background)) e.Graphics.FillRectangle(brush, e.Bounds);
            TextRenderer.DrawText(e.Graphics, tabs.TabPages[e.Index].Text, Font, e.Bounds,
                active || dark ? Color.White : Color.FromArgb(32, 28, 55),
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }
        private void Try(Action action)
        {
            try { action(); }
            catch (Exception ex) { status.Text = Ui.SafeError(ex); }
        }
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Application.ThreadException += OnUiError;
            FormClosed += delegate { Application.ThreadException -= OnUiError; };
        }
        protected override void OnShown(EventArgs e)
        {
            Rectangle display = Screen.FromHandle(Handle).WorkingArea;
            MinimumSize = new Size(Math.Min(MinimumSize.Width, display.Width), Math.Min(MinimumSize.Height, display.Height));
            Size = new Size(Math.Min(Width, display.Width), Math.Min(Height, display.Height));
            base.OnShown(e);
        }
        protected override bool ProcessCmdKey(ref Message message, Keys key)
        {
            if (key == Keys.F1)
            {
                tabs.SelectedIndex = tabs.TabCount - 1;
                return true;
            }
            int tab = ((int)key & (int)Keys.KeyCode) - (int)Keys.D1;
            if ((key & Keys.Modifiers) == Keys.Alt && tab >= 0 && tab < tabs.TabCount)
            {
                tabs.SelectedIndex = tab;
                return true;
            }
            if (key == Keys.Escape && diagnosticCancellation != null)
            {
                diagnosticCancellation.Cancel();
                return true;
            }
            if (key == Keys.Escape && launchTimer.Enabled)
            {
                StopLaunch("Launch cancelled.");
                return true;
            }
            return base.ProcessCmdKey(ref message, key);
        }
        private void OnUiError(object sender, ThreadExceptionEventArgs args)
        {
            status.Text = Ui.SafeError(args.Exception);
        }
    }
}
