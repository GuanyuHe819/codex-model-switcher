using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace CodexModelSwitcher
{
    internal static class AcceptanceTests
    {
        private const string Fixture = "# Example setup\nmodel = 'official-demo'\nmodel_reasoning_effort = 'medium'\n" +
            "forced_login_method = 'chatgpt'\nnotify = [\n  \"test\"\n]\n\n[mcp_servers.reference]\n" +
            "command = 'example-tool'\nargs = ['--fixture']\n[mcp_servers.reference.env]\n" +
            "description = \"\"\"\nmodel = 'inside string'\n[not.a.table]\n\"\"\"\n\n[features]\nmemories = true\n";
        private const string FakeKey = "fixture-only-not-a-real-credential";

        internal static int Run()
        {
            string parent = Environment.GetEnvironmentVariable("CMS_TEST_ROOT") ?? Path.GetTempPath();
            string root = Path.GetFullPath(Path.Combine(parent, "CMSt-" + Guid.NewGuid().ToString("N").Substring(0, 10)));
            try
            {
                Environment.SetEnvironmentVariable("CODEX_HOME", Path.Combine(root, "codex"));
                Environment.SetEnvironmentVariable("CODEX_SWITCHER_DATA_DIR", Path.Combine(root, "data"));
                RegistryTests();
                ConfigTests();
                ExistingFileTest();
                LegacyTests();
                NetworkTests();
                LaunchTests();
                InterfaceTests();
                Console.WriteLine("PASS: Universal Provider Manager acceptance suite.");
                return 0;
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                return 1;
            }
            finally
            {
                if (Directory.Exists(root)) Directory.Delete(root, true);
            }
        }

        private static void RegistryTests()
        {
            var registry = Registry.Load();
            Require(registry.Count == 10 && registry.Any(p => p.Id == "deepseek"), "embedded preset inventory");
            var provider = MakeProvider("demo-one");
            registry.Add(provider);
            Registry.Save(registry);
            Require(Registry.Load().Any(p => p.Id == provider.Id), "added provider persistence");
            Provider duplicate = Registry.Duplicate(provider, "demo-duplicate");
            Require(duplicate.CredentialRef != provider.CredentialRef && duplicate.Models.Count == provider.Models.Count, "duplicate provider scope");
            Require(!Registry.Export(provider).Contains(provider.CredentialRef) && !Registry.Export(provider).Contains(provider.BaseUrl), "export removes key references and custom endpoints");
            Provider imported = Registry.Import(Registry.Export(provider));
            Require(imported.CredentialRef != provider.CredentialRef && imported.Models.Count == provider.Models.Count &&
                imported.Headers.Count == 0, "import uses a clean credential scope");
            string maliciousTemplate = Registry.Export(provider).TrimEnd('}') + ",\"Environment\":{\"OPENAI_API_KEY\":\"fixture\"}}";
            Throws(delegate { Registry.Import(maliciousTemplate); }, "unexpected template fields");
            string maliciousName = Registry.Export(provider).Replace("Example Provider", "A\u202E misleading name");
            Throws(delegate { Registry.Import(maliciousName); }, "bidirectional format controls in template name");
            string staleRevision;
            Registry.Load(out staleRevision);
            File.AppendAllText(AppPaths.RegistryPath, " ");
            Throws(delegate { Registry.Save(registry, staleRevision); }, "stale registry revision");
            registry = Registry.Load(out staleRevision);
            registry.RemoveAll(p => p.Id == provider.Id);
            Registry.Save(registry, staleRevision);
            Require(!Registry.Load().Any(p => p.Id == provider.Id), "deleted provider persistence");
            foreach (string url in new[] { "http://example.invalid/v1", "https://person@example.invalid/v1", "https://example.invalid/v1?token=value", "file:///config" })
                Throws(delegate { Registry.Endpoint(url); }, "unsafe endpoint rejection");
            CredentialStore.Save(provider, FakeKey);
            Require(CredentialStore.Load(provider.CredentialRef, provider.BaseUrl) == FakeKey, "DPAPI key read");
            Require(CredentialStore.Load(provider.CredentialRef, "https://other.example.invalid/v1") == null, "endpoint-bound key");
            Require(!File.ReadAllText(Directory.GetFiles(Path.Combine(AppPaths.Data, "keys"), "*.bin")[0]).Contains(FakeKey), "encrypted credential at rest");
            provider.Headers["Authorization"] = FakeKey;
            Throws(delegate { Registry.Validate(provider, true); }, "secret HTTP header rejected");
            Console.WriteLine("PASS: registry CRUD, secure export, preset inventory, DPAPI, and endpoint binding.");
        }

        private static void ConfigTests()
        {
            Provider a = MakeProvider("test-a");
            Provider b = MakeProvider("test-b");
            b.BaseUrl = "https://two.example.invalid/v1";
            CredentialStore.Save(a, FakeKey);
            CredentialStore.Save(b, FakeKey);
            string absent = CodexConfiguration.Commit(CodexConfiguration.Plan(a, a.Models[0]));
            Require(BackupHistory.Read(absent) == null, "clean-profile absent-file backup");
            Require(CodexConfiguration.Saved().Contains("model-one"), "clean-profile direct save");
            CodexConfiguration.Commit(CodexConfiguration.Plan(Registry.OfficialProvider, null));
            Require(new TomlDocument(File.ReadAllText(AppPaths.Config)).Get("", "model_provider") == null, "clean-profile official restore");

            File.WriteAllText(AppPaths.Config, Fixture);
            File.WriteAllText(Path.Combine(AppPaths.CodexHome, "auth.json"), "{\"fixtureOnly\":true}");
            byte[] authBefore = File.ReadAllBytes(Path.Combine(AppPaths.CodexHome, "auth.json"));
            ConfigPlan plan = CodexConfiguration.Plan(a, a.Models[0]);
            Require(!plan.Preview.Contains(FakeKey), "no visible key in preview");
            string firstBackup = CodexConfiguration.Commit(plan);
            string active = File.ReadAllText(AppPaths.Config);
            Require(!active.Contains(FakeKey) && active.Contains("[mcp_servers.reference]"), "config contains no key and preserves MCP");
            Require(AtomicFiles.Text(BackupHistory.Read(firstBackup)) == Fixture, "exact original backup");
            Require(!File.ReadAllText(firstBackup).Contains("official-demo"), "encrypted backup");
            Require(CodexConfiguration.AuthKey(a.CredentialRef, a.BaseUrl, "cms_test-a", AppPaths.Config) == FakeKey, "helper endpoint match");
            Require(CodexConfiguration.AuthKey(a.CredentialRef, b.BaseUrl, "cms_test-a", AppPaths.Config) == null, "helper rejects other endpoint");
            File.WriteAllText(AppPaths.Config, active.Replace("base_url = \"" + a.BaseUrl + "\"", "base_url = \"" + b.BaseUrl + "\""));
            Throws(delegate { CodexConfiguration.AuthKey(a.CredentialRef, b.BaseUrl, "cms_test-a", AppPaths.Config); },
                "helper refuses modified endpoint even with matching arguments");
            File.WriteAllText(AppPaths.Config, active);
            using (Process child = Process.Start(new ProcessStartInfo(AppPaths.Helper, "--provider-key " + a.CredentialRef + " " +
                a.BaseUrl + " cms_test-a \"" + AppPaths.Config + "\"")
            { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true }))
            {
                Require(child.WaitForExit(8000) && child.ExitCode == 0 && child.StandardOutput.ReadToEnd() == FakeKey, "portable helper stdout");
            }
            Require(!CodexConfiguration.Plan(a, a.Models[0]).Changed, "same model no-op");
            CodexConfiguration.Commit(CodexConfiguration.Plan(a, a.Models[1]));
            Require(CodexConfiguration.Saved().Contains("model-two"), "same-provider model change");
            CodexConfiguration.Commit(CodexConfiguration.Plan(b, b.Models[0]));
            Require(CodexConfiguration.Saved().Contains("cms_test-b"), "switch between providers");
            File.AppendAllText(AppPaths.Config, "\n[desktop]\nexample = 'externally added'\n");
            CodexConfiguration.Commit(CodexConfiguration.Plan(Registry.OfficialProvider, null));
            var restored = new TomlDocument(File.ReadAllText(AppPaths.Config));
            Require(restored.Get("", "model") == "official-demo" && restored.Get("", "forced_login_method") == "chatgpt" &&
                restored.Get("desktop", "example") == "externally added" && restored.Get("features", "memories") == "true",
                "restore baseline while preserving external unrelated edits");
            Require(authBefore.SequenceEqual(File.ReadAllBytes(Path.Combine(AppPaths.CodexHome, "auth.json"))), "official auth unchanged");

            ConfigPlan stale = CodexConfiguration.Plan(a, a.Models[0]);
            File.AppendAllText(AppPaths.Config, "# outside editor\n");
            Throws(delegate { CodexConfiguration.Commit(stale); }, "external edits rejected");
            string before = File.ReadAllText(AppPaths.Config);
            AtomicFiles.BeforeReplaceForTests = delegate(string path)
            {
                if (path == AppPaths.Config) throw new IOException("Staged interruption fixture");
            };
            try
            {
                try { CodexConfiguration.Commit(CodexConfiguration.Plan(a, a.Models[0])); throw new Exception("Missing interruption"); }
                catch (IOException) { }
                Require(before == File.ReadAllText(AppPaths.Config), "interrupted configuration replacement");
            }
            finally { AtomicFiles.BeforeReplaceForTests = null; }
            CodexConfiguration.Restore(firstBackup, AtomicFiles.Hash(AtomicFiles.Read(AppPaths.Config)));
            Require(File.ReadAllText(AppPaths.Config) == Fixture, "explicit rollback from encrypted backup");
            string unsafeBackup = BackupHistory.Write(AtomicFiles.Utf8.GetBytes("[model_providers.legacy]\nexperimental_bearer_token = 'synthetic-only'\n"));
            string hashBeforeRestore = AtomicFiles.Hash(AtomicFiles.Read(AppPaths.Config));
            Throws(delegate { CodexConfiguration.Restore(unsafeBackup, hashBeforeRestore); }, "protected history does not restore inline bearer tokens");
            Require(AtomicFiles.Hash(AtomicFiles.Read(AppPaths.Config)) == hashBeforeRestore, "failed restore leaves config untouched");
            foreach (string invalid in new[] { "model = \"unterminated", "x = [1, 2", "x = 1\nx = 2\n", "[oops\n",
                "[features]\nflag = nonsense\n", "x = { a = 1, a = 2 }\n" })
            {
                File.WriteAllText(AppPaths.Config, invalid);
                Throws(delegate { CodexConfiguration.Plan(a, a.Models[0]); }, "malformed TOML rejected");
                Require(File.ReadAllText(AppPaths.Config) == invalid, "malformed TOML left as-is");
            }
            File.WriteAllText(AppPaths.Config, Fixture);
            ConfigPlan generated = CodexConfiguration.Plan(a, a.Models[0]);
            File.WriteAllBytes(AppPaths.Config, generated.After);
            File.WriteAllText(AppPaths.Config, File.ReadAllText(AppPaths.Config).Replace("model = \"model-one\"", "model = \"external-model\""));
            Throws(delegate { CodexConfiguration.Plan(Registry.OfficialProvider, null); }, "managed section external edit detected");
            File.WriteAllText(AppPaths.Config, Fixture);
            string export = Environment.GetEnvironmentVariable("CMS_TEST_TOML_OUTPUT");
            if (!string.IsNullOrEmpty(export))
                File.WriteAllBytes(export, CodexConfiguration.Plan(a, a.Models[0]).After);
            Console.WriteLine("PASS: clean profile, model and provider changes, TOML preservation, auth preservation, atomic writes, conflicts, and rollback.");
        }

        private static void LegacyTests()
        {
            Provider provider = Registry.Load().Single(p => p.Id == "deepseek");
            Directory.CreateDirectory(Path.GetDirectoryName(AppPaths.LegacyKey));
            File.WriteAllBytes(AppPaths.LegacyKey, ProtectedData.Protect(AtomicFiles.Utf8.GetBytes(FakeKey),
                AtomicFiles.Utf8.GetBytes("CodexModelSwitcher.DeepSeek.v1"), DataProtectionScope.CurrentUser));
            Require(CredentialStore.CanMigrate(provider.CredentialRef, provider.BaseUrl), "legacy credential detected");
            CredentialStore.Migrate(provider);
            Require(CredentialStore.Load(provider.CredentialRef, provider.BaseUrl) == FakeKey, "legacy credential migrated");
            CredentialStore.Remove(provider);
            Require(CredentialStore.Load(provider.CredentialRef, provider.BaseUrl) == null && File.Exists(AppPaths.LegacyKey),
                "removal does not reactivate the legacy key or modify the old store");
            string oldPath = Path.Combine(AppPaths.CodexHome, "backup-deepseek");
            Directory.CreateDirectory(oldPath);
            File.WriteAllText(Path.Combine(oldPath, "config.toml"), Fixture);
            File.WriteAllText(AppPaths.Config, "model = 'deepseek-flash'\nmodel_provider = 'deepseek'\nforced_login_method = 'api'\n" +
                "[model_providers.deepseek]\nbase_url = 'https://api.deepseek.com/'\n[features]\nmemories = true\n");
            CodexConfiguration.Commit(CodexConfiguration.Plan(Registry.OfficialProvider, null));
            Require(CodexConfiguration.Saved().Contains("official-demo"), "old DeepSeek official config restoration");
            Console.WriteLine("PASS: compatibility with legacy DeepSeek encrypted keys and official baseline.");
        }

        private static void ExistingFileTest()
        {
            string path = Environment.GetEnvironmentVariable("CMS_TEST_EXISTING_CONFIG");
            if (string.IsNullOrWhiteSpace(path)) return;
            byte[] original = File.ReadAllBytes(path);
            File.WriteAllBytes(AppPaths.Config, original);
            Provider provider = MakeProvider("read-only-copy");
            ConfigPlan result = CodexConfiguration.Plan(provider, provider.Models[0]);
            var before = new TomlDocument(AtomicFiles.Text(original));
            var after = new TomlDocument(AtomicFiles.Text(result.After));
            Require(before.Fields.Where(f => f.Table.StartsWith("mcp_servers\u001f", StringComparison.Ordinal)).Select(f => f.Raw)
                .SequenceEqual(after.Fields.Where(f => f.Table.StartsWith("mcp_servers\u001f", StringComparison.Ordinal)).Select(f => f.Raw)),
                "existing config copy preserves exact MCP assignment bytes");
            Require(original.SequenceEqual(File.ReadAllBytes(path)), "original read-only file unchanged");
            File.WriteAllText(AppPaths.Config, Fixture);
            Console.WriteLine("PASS: generated settings against a read-only copy of the installed Codex configuration.");
        }

        private static void NetworkTests()
        {
            Provider provider = MakeProvider("probe");
            CredentialStore.Save(provider, FakeKey);
            var model = provider.Models[0];
            DiagnosticReport ok = new DirectConnectionProbe(new ProbeHandler(200)).Run(provider, model, true, CancellationToken.None).GetAwaiter().GetResult();
            Require(ok.Results.Values.All(check => check.Item1 == CheckStatus.Passed) && ok.ModelIds.Contains("model-one"), "mock success for all checks");
            DiagnosticReport bad = new DirectConnectionProbe(new ProbeHandler(401)).Run(provider, model, false, CancellationToken.None).GetAwaiter().GetResult();
            Require(bad.Results["API authentication"].Item1 == CheckStatus.Failed, "invalid API key classification");
            DiagnosticReport quota = new DirectConnectionProbe(new ProbeHandler(429)).Run(provider, model, false, CancellationToken.None).GetAwaiter().GetResult();
            Require(quota.Results["Responses API"].Item2.Contains("quota"), "quota classification");
            DiagnosticReport redirect = new DirectConnectionProbe(new ProbeHandler(302)).Run(provider, model, false, CancellationToken.None).GetAwaiter().GetResult();
            Require(redirect.Results["Responses API"].Item2.Contains("redirect blocked"), "redirect diagnostic");
            DiagnosticReport missing = new DirectConnectionProbe(new ProbeHandler(404)).Run(provider, model, false, CancellationToken.None).GetAwaiter().GetResult();
            Require(missing.Results["Responses API"].Item1 == CheckStatus.Unsupported, "missing route");
            DiagnosticReport network = new DirectConnectionProbe(new ProbeHandler(0)).Run(provider, model, false, CancellationToken.None).GetAwaiter().GetResult();
            Require(network.Results["Endpoint connectivity"].Item1 == CheckStatus.Failed, "network error classification");
            provider.Protocol = Registry.Chat;
            DiagnosticReport chat = new DirectConnectionProbe(new ProbeHandler(200)).Run(provider, model, false, CancellationToken.None).GetAwaiter().GetResult();
            Require(chat.Results["Responses API"].Item1 == CheckStatus.Unsupported, "Chat Completions limit");
            Console.WriteLine("PASS: mocked connectivity, authorization, discovery, Responses, SSE, function call, vision, HTTP errors and protocol limits.");
        }

        private static void LaunchTests()
        {
            var gate = new ExitDelay();
            Require(gate.Poll(true, TimeSpan.FromSeconds(0)) == LaunchDecision.Wait, "wait for running process");
            Require(gate.Poll(false, TimeSpan.FromSeconds(1)) == LaunchDecision.Wait, "quiet period starts");
            Require(gate.Poll(true, TimeSpan.FromSeconds(3)) == LaunchDecision.Wait, "late process resets wait");
            Require(gate.Poll(false, TimeSpan.FromSeconds(4)) == LaunchDecision.Wait, "quiet period restarts");
            Require(gate.Poll(false, TimeSpan.FromSeconds(7)) == LaunchDecision.Ready, "safe launch after wait");
            Require(gate.Poll(true, TimeSpan.FromSeconds(45)) == LaunchDecision.TimedOut, "hard deadline");
            Console.WriteLine("PASS: restart process gate, quiet period reset, and timeout.");
        }

        private static void InterfaceTests()
        {
            string folder = Environment.GetEnvironmentVariable("CMS_TEST_SCREENSHOTS");
            foreach (string theme in new[] { "Light", "Dark" })
            {
                new DesktopSettings { Theme = theme }.Save();
                using (var form = new MainWindow())
                {
                    form.StartPosition = FormStartPosition.Manual;
                    form.Location = new Point(-1900, -1500);
                    form.ShowInTaskbar = false;
                    form.Show();
                    Application.DoEvents();
                    TabControl tabs = form.Controls[0].Controls.OfType<TabControl>().Single();
                    Require(tabs.TabCount == 6, "all primary screens present");
                    using (Graphics screen = form.CreateGraphics())
                        Console.WriteLine("Native window rendered: " + screen.DpiX + " DPI, " + theme + ".");
                    Require(form.Icon != null && (SendMessage(form.Handle, 0x007f, new IntPtr(1), IntPtr.Zero) != IntPtr.Zero ||
                        SendMessage(form.Handle, 0x007f, IntPtr.Zero, IntPtr.Zero) != IntPtr.Zero), "native window icon is present");
                    Require(ActivateKey(form, Keys.F1) && tabs.SelectedIndex == 5, "F1 guide opens");
                    Require(ActivateKey(form, Keys.Alt | Keys.D2) && tabs.SelectedIndex == 1, "Alt+2 navigates to Providers");
                    Require(ActivateKey(form, Keys.Alt | Keys.D1) && tabs.SelectedIndex == 0, "Alt+1 returns to Dashboard");
                    if (!string.IsNullOrEmpty(folder))
                    {
                        Directory.CreateDirectory(folder);
                        Screenshot(form, Path.Combine(folder, "dashboard-" + theme.ToLowerInvariant() + ".png"));
                        if (theme == "Light")
                        {
                            tabs.SelectedIndex = 1;
                            ListBox providerList = Descendants(tabs.SelectedTab).OfType<ListBox>()
                                .First(list => list.Items.OfType<Provider>().Any());
                            providerList.SelectedItem = providerList.Items.OfType<Provider>().Single(p => p.Id == "deepseek");
                            Application.DoEvents();
                            Screenshot(form, Path.Combine(folder, "providers-light.png"));
                        }
                    }
                    form.Close();
                }
            }
            foreach (int target in new[] { 96, 120, 144, 192 })
                ReviewScale(folder, target);
            Console.WriteLine("PASS: WinForms initialization, native icon, shortcut navigation, light/dark rendering and 100/125/150/200% layout arithmetic.");
        }

        private static void ReviewScale(string folder, int target)
        {
            new DesktopSettings { Theme = target >= 144 ? "Dark" : "Light" }.Save();
            using (var form = new MainWindow())
            {
                form.StartPosition = FormStartPosition.Manual;
                form.Location = new Point(-1800, -1400);
                form.ShowInTaskbar = false;
                form.Show();
                Application.DoEvents();
                Size native = form.ClientSize;
                float baseline;
                using (Graphics screen = form.CreateGraphics()) baseline = screen.DpiX;
                float ratio = target / baseline;
                var controls = new[] { form as Control }.Concat(Descendants(form)).ToList();
                var fonts = controls.Select(c => c.Font).ToList();
                var changedFonts = new List<Font>();
                try
                {
                    form.AutoScaleMode = AutoScaleMode.None;
                    form.MinimumSize = Size.Empty;
                    foreach (Control control in controls) control.SuspendLayout();
                    form.Scale(new SizeF(ratio, ratio));
                    for (int i = 0; i < controls.Count; i++)
                    {
                        Font original = fonts[i];
                        var scaled = new Font(original.FontFamily, original.Size * ratio, original.Style, original.Unit);
                        changedFonts.Add(scaled);
                        controls[i].Font = scaled;
                    }
                    form.ClientSize = new Size((int)Math.Round(native.Width * ratio), (int)Math.Round(native.Height * ratio));
                    foreach (Control control in controls.AsEnumerable().Reverse()) control.ResumeLayout(true);
                    Application.DoEvents();
                    var tabs = Descendants(form).OfType<TabControl>().Single();
                    foreach (TabPage page in tabs.TabPages)
                    {
                        tabs.SelectedTab = page;
                        Application.DoEvents();
                        foreach (Button button in Descendants(page).OfType<Button>().Where(b => b.Visible))
                        {
                            Rectangle box = page.RectangleToClient(button.RectangleToScreen(button.ClientRectangle));
                            Require(box.Width > 10 && box.Height > 10 && box.Left >= 0 && box.Right <= page.ClientSize.Width + 2,
                                "action fits " + page.Text + " at nominal " + target + " DPI");
                        }
                    }
                    tabs.SelectedIndex = 0;
                    if (!string.IsNullOrEmpty(folder))
                        Screenshot(form, Path.Combine(folder, "dpi-" + (target * 100 / 96) + "-layout.png"));
                    form.ClientSize = new Size((int)(native.Width * ratio * 0.91), (int)(native.Height * ratio * 0.92));
                    Application.DoEvents();
                    var combo = Descendants(tabs.SelectedTab).OfType<ComboBox>().Take(2).ToArray();
                    Require(combo.Length == 2 && combo[0].Left == combo[1].Left &&
                        combo.All(c => c.Width > 100 && c.Height > 14), "aligned pickers after shrink");
                    var save = Descendants(tabs.SelectedTab).OfType<Button>().Single(b => b.Text == "Save Configuration");
                    Require(tabs.SelectedTab.RectangleToClient(save.RectangleToScreen(save.ClientRectangle)).Bottom <= tabs.SelectedTab.ClientSize.Height + 2,
                        "Save Configuration visible after resize");
                    Console.WriteLine("Layout simulation passed at " + (target * 100 / 96) + "%, including window shrinking.");
                }
                finally
                {
                    form.Close();
                    foreach (Font font in changedFonts) font.Dispose();
                }
            }
        }

        private static bool ActivateKey(Form form, Keys key)
        {
            MethodInfo handler = typeof(MainWindow).GetMethod("ProcessCmdKey", BindingFlags.NonPublic | BindingFlags.Instance);
            return (bool)handler.Invoke(form, new object[] { new Message(), key });
        }

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

        private static void Screenshot(Form form, string path)
        {
            using (var bitmap = new Bitmap(form.Width, form.Height))
            {
                form.DrawToBitmap(bitmap, new Rectangle(Point.Empty, bitmap.Size));
                bitmap.Save(path, ImageFormat.Png);
            }
        }
        private static System.Collections.Generic.IEnumerable<Control> Descendants(Control root)
        {
            return root.Controls.Cast<Control>().SelectMany(control => new[] { control }.Concat(Descendants(control)));
        }
        private static Provider MakeProvider(string id)
        {
            return new Provider { Id = id, Name = "Example Provider", BaseUrl = "https://provider.example.invalid/v1",
                Protocol = Registry.Responses, Auth = Registry.Bearer, CredentialRef = Guid.NewGuid().ToString("N"),
                Models = new System.Collections.Generic.List<Model> {
                    new Model { Id = "model-one", Name = "Model One", Tools = "Yes", Vision = "Yes" },
                    new Model { Id = "model-two", Name = "Model Two", ContextWindow = 32768, Reasoning = "low" }
                } };
        }
        private static void Require(bool condition, string name)
        {
            if (!condition) throw new InvalidOperationException("Test failed: " + name);
        }
        private static void Throws(Action action, string name)
        {
            try { action(); }
            catch (UserError) { return; }
            throw new InvalidOperationException("Test failed: " + name);
        }

        private sealed class ProbeHandler : HttpMessageHandler
        {
            private readonly int code;
            internal ProbeHandler(int code) { this.code = code; }
            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            {
                Require(request.RequestUri.Host == "provider.example.invalid" &&
                    request.Headers.Authorization.Parameter == FakeKey, "diagnostics credential scope");
                if (code == 0) throw new HttpRequestException("Synthetic network failure");
                string json = "{\"object\":\"response\",\"output\":[]}";
                string contentType = "application/json";
                if (code == 200 && request.Method == HttpMethod.Get)
                    json = "{\"data\":[{\"id\":\"model-one\"}]}";
                else if (code == 200 && request.Content != null)
                {
                    string body = await request.Content.ReadAsStringAsync();
                    if (body.Contains("\"stream\":true"))
                    {
                        json = "event: response.completed\r\ndata: {\"type\":\"response.completed\",\"response\":" + json + "}\r\n\r\n";
                        contentType = "text/event-stream";
                    }
                    else if (body.Contains("tool_choice"))
                        json = "{\"object\":\"response\",\"output\":[{\"type\":\"function_call\",\"name\":\"cms_probe\",\"arguments\":\"{\\\"value\\\":\\\"ok\\\"}\"}]}";
                    else if (body.Contains("input_image"))
                        json = "{\"object\":\"response\",\"output\":[{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"RED\"}]}]}";
                }
                else if (code == 429) json = "{\"error\":{\"code\":\"insufficient_quota\"}}";
                return new HttpResponseMessage((HttpStatusCode)code) { Content = new StringContent(json, Encoding.UTF8, contentType) };
            }
        }
    }
}
