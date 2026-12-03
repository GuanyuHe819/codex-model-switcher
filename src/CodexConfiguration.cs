using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace CodexModelSwitcher
{
    internal sealed class ConfigPlan
    {
        internal string BeforeHash, Preview;
        internal byte[] After;
        internal Provider Provider;
        internal bool Changed { get { return BeforeHash != AtomicFiles.Hash(After); } }
    }

    public sealed class ConfigSnapshot
    {
        public string[] OriginalFields { get; set; }
        public string RootHash { get; set; }
        public string ProviderHash { get; set; }
    }

    internal static class CodexConfiguration
    {
        private static readonly string[] ManagedKeys = {
            "model", "model_provider", "model_reasoning_effort", "model_context_window", "model_catalog_json",
            "service_tier", "forced_login_method", "preferred_auth_method"
        };
        private static readonly string[] RootConflicts = { "model_providers" };
        private const string RootMarker = "cms-v1 settings";
        private const string ProviderMarker = "cms-v1 provider";
        private const string SnapshotPrefix = "# cms-v1 restore envelope ";
        private static readonly Regex Envelope = new Regex(@"(?m)^# cms-v1 restore envelope (?<data>[A-Za-z0-9+/=]+)\r?\n");
        private static readonly Regex ManagedId = new Regex(@"^cms_[a-z][a-z0-9_-]{0,39}$");

        internal static string Saved()
        {
            var document = new TomlDocument(AtomicFiles.Text(AtomicFiles.Read(AppPaths.Config)));
            string provider = document.Get("", "model_provider");
            string model = document.Get("", "model");
            return (provider ?? "OpenAI built-in") + " / " + (model ?? "Automatic model");
        }

        internal static ConfigPlan Plan(Provider provider, Model model)
        {
            byte[] before = AtomicFiles.Read(AppPaths.Config);
            string current = AtomicFiles.Text(before);
            var document = new TomlDocument(current);
            bool official = provider == null || provider.Id == Registry.Official;
            if (!official)
            {
                Registry.Validate(provider, true);
                if (!provider.Models.Contains(model)) throw new UserError("Select a model first.");
                if (provider.Protocol != Registry.Responses)
                    throw new UserError("Direct Mode requires Responses. This provider needs a compatible endpoint or a future gateway.");
            }

            string active = document.Get("", "model_provider");
            bool legacy = active == "deepseek" &&
                (document.Get("model_providers.deepseek", "base_url") ?? "").TrimEnd('/') == Registry.DeepSeekUrl;
            bool builtIn = active == null || active == "openai";
            string stripped = current;
            ConfigSnapshot snapshot = RemoveManaged(ref stripped);
            if (snapshot == null && !builtIn && !legacy)
                throw new UserError("The current custom configuration is unmanaged. Restore its official configuration before switching.");
            if (snapshot == null && builtIn && official)
                return NewPlan(before, before, "The saved configuration already uses the built-in OpenAI provider.", null);

            if (snapshot == null)
            {
                if (RootConflicts.Any(document.UsesDottedRoot) && !official)
                    throw new UserError("Use explicit [model_providers.*] tables before adding a managed provider.");
                var original = legacy ? LegacyBaseline() : document;
                snapshot = new ConfigSnapshot { OriginalFields = ManagedFields(original).Select(f => f.Raw).ToArray() };
                foreach (TomlDocument.Field field in ManagedFields(document).OrderByDescending(f => f.Start))
                    stripped = stripped.Remove(field.Start, field.End - field.Start);
                // A pre-manager inline DeepSeek secret must not remain in the new config.
                var clean = new TomlDocument(stripped);
                var token = clean.Find("model_providers.deepseek", "experimental_bearer_token");
                if (legacy && token != null) stripped = stripped.Remove(token.Start, token.End - token.Start);
            }

            string newline = current.Contains("\r\n") ? "\r\n" : "\n";
            if (official)
            {
                string restored = JoinLines(snapshot.OriginalFields, newline) + stripped;
                var verified = new TomlDocument(restored);
                string restoredProvider = verified.Get("", "model_provider");
                if (restoredProvider != null && restoredProvider != "openai")
                    throw new UserError("The recorded baseline is not an official OpenAI configuration.");
                return NewPlan(before, Encode(restored, before), "Restore the recorded OpenAI settings and keep unrelated current settings."
                    + Environment.NewLine + "Model: " + SafeModel(verified.Get("", "model")), null);
            }

            string id = "cms_" + provider.Id;
            var cleanConfig = new TomlDocument(stripped);
            if (cleanConfig.Fields.Any(f => f.Table == "model_providers\u001f" + id ||
                f.Table.StartsWith("model_providers\u001f" + id + "\u001f", StringComparison.Ordinal)))
                throw new UserError("A provider with the reserved manager ID already exists in the TOML file.");

            string roots = BuildRoots(provider, model, id, newline);
            string table = BuildProvider(provider, id, newline);
            snapshot.RootHash = HashText(roots);
            snapshot.ProviderHash = HashText(table);
            string seal = Convert.ToBase64String(CredentialStore.Seal(AtomicFiles.Utf8.GetBytes(LocalJson.Write(snapshot))));
            string result = SnapshotPrefix + seal + newline + Block(RootMarker, roots, newline) + stripped;
            if (!result.EndsWith("\n", StringComparison.Ordinal)) result += newline;
            result += Block(ProviderMarker, table, newline);
            var checkedConfig = new TomlDocument(result);
            if (checkedConfig.Get("", "model") != model.Id || checkedConfig.Get("", "model_provider") != id ||
                checkedConfig.Get("model_providers." + id, "base_url") != provider.BaseUrl)
                throw new UserError("The generated configuration did not pass validation.");
            string preview = "Provider: " + provider.Name + Environment.NewLine + "Model: " + model.Id +
                Environment.NewLine + "Base URL: " + provider.BaseUrl +
                Environment.NewLine + "Protocol: Responses" + Environment.NewLine + "Authentication: " + provider.Auth +
                Environment.NewLine + "Reasoning: " + (string.IsNullOrEmpty(model.OverridesReasoning) ?
                    string.IsNullOrEmpty(model.Reasoning) ? "Provider default" : model.Reasoning : model.OverridesReasoning) +
                Environment.NewLine + "Context window: " + (model.OverrideContextWindow > 0 ? model.OverrideContextWindow : model.ContextWindow) +
                Environment.NewLine + "Non-secret headers: " + (provider.Headers.Count == 0 ? "None" : string.Join(", ", provider.Headers.Keys)) +
                Environment.NewLine + "Managed TOML: model, model provider, model options and provider table";
            // DPAPI encryption is randomized. Detect a no-op using the unchanged managed contents.
            string previous = current;
            ConfigSnapshot old = RemoveManaged(ref previous);
            if (old != null && old.RootHash == snapshot.RootHash && old.ProviderHash == snapshot.ProviderHash)
                return NewPlan(before, before, preview, provider);
            return NewPlan(before, Encode(result, before), preview, provider);
        }

        internal static string Commit(ConfigPlan plan)
        {
            using (var mutex = new Mutex(false, @"Local\CodexProviderManager.Config." +
                HashText(AppPaths.Config.ToUpperInvariant()).Substring(0, 24)))
            {
                bool entered;
                try { entered = mutex.WaitOne(5000); }
                catch (AbandonedMutexException) { entered = true; }
                if (!entered) throw new UserError("Another configuration operation is in progress.");
                try
                {
                    byte[] current = AtomicFiles.Read(AppPaths.Config);
                    if (AtomicFiles.Hash(current) != plan.BeforeHash)
                        throw new UserError("The configuration changed after preview. Refresh and review it again.");
                    if (!plan.Changed) return null;
                    new TomlDocument(AtomicFiles.Text(plan.After));
                    if (plan.Provider != null && plan.Provider.Auth == Registry.Bearer)
                    {
                        CredentialStore.Migrate(plan.Provider);
                        if (string.IsNullOrEmpty(CredentialStore.Load(plan.Provider.CredentialRef, plan.Provider.BaseUrl)))
                            throw new UserError("The encrypted API key could not be read.");
                        byte[] executable = File.ReadAllBytes(Application.ExecutablePath);
                        if (AtomicFiles.Hash(AtomicFiles.Read(AppPaths.Helper)) != AtomicFiles.Hash(executable))
                            AtomicFiles.Store(AppPaths.Helper, executable);
                    }
                    string backup = BackupHistory.Write(current);
                    AtomicFiles.Store(AppPaths.Config, plan.After, plan.BeforeHash);
                    return backup;
                }
                finally { mutex.ReleaseMutex(); }
            }
        }

        internal static string Restore(string path, string expected)
        {
            byte[] old = BackupHistory.Read(path);
            var document = new TomlDocument(AtomicFiles.Text(old));
            if (document.Fields.Any(field => field.Key.Split('\u001f').Last() == "experimental_bearer_token"))
                throw new UserError("This backup contains an inline bearer token. Use Restore Official or a different backup.");
            // A first-run backup represents the previous absence of config.toml.
            return Commit(NewPlan(expected, old ?? new byte[0], "", null));
        }

        internal static string AuthKey(string reference, string endpoint, string providerId, string config)
        {
            if (!ManagedId.IsMatch(providerId) || !Path.IsPathRooted(config) || Path.GetFileName(config) != "config.toml")
                return null;
            string text = AtomicFiles.Text(AtomicFiles.Read(config));
            ConfigSnapshot snapshot = ReadEnvelope(text);
            if (snapshot == null) return null;
            RemoveBlock(text, ProviderMarker, snapshot.ProviderHash, false);
            var document = new TomlDocument(text);
            string table = "model_providers." + providerId;
            if (document.Get("", "model_provider") != providerId || document.Get(table, "wire_api") != "responses" ||
                document.Get(table, "base_url") != Registry.NormalEndpoint(endpoint))
                return null;
            return CredentialStore.Load(reference, endpoint);
        }

        private static ConfigPlan NewPlan(byte[] before, byte[] after, string preview, Provider provider)
        {
            return NewPlan(AtomicFiles.Hash(before), after, preview, provider);
        }

        private static ConfigPlan NewPlan(string before, byte[] after, string preview, Provider provider)
        {
            return new ConfigPlan { BeforeHash = before, After = after, Preview = preview, Provider = provider };
        }

        private static IEnumerable<TomlDocument.Field> ManagedFields(TomlDocument document)
        {
            return document.Fields.Where(f => f.Table == "" && ManagedKeys.Contains(f.Key));
        }

        private static TomlDocument LegacyBaseline()
        {
            foreach (string path in new[] {
                Path.Combine(AppPaths.CodexHome, "backups", "model-switcher", "codex-default-settings.toml"),
                Path.Combine(AppPaths.CodexHome, "backup-deepseek", "config.toml")
            })
            {
                if (!File.Exists(path)) continue;
                var document = new TomlDocument(AtomicFiles.Text(File.ReadAllBytes(path)));
                string provider = document.Get("", "model_provider");
                if (provider == null || provider == "openai") return document;
            }
            throw new UserError("The old DeepSeek setup has no known official backup. Restore the official settings in the old switcher first.");
        }

        private static string BuildRoots(Provider provider, Model model, string id, string newline)
        {
            var fields = new List<string> { "model = " + TomlDocument.Quote(model.Id), "model_provider = " + TomlDocument.Quote(id) };
            string effort = string.IsNullOrEmpty(model.OverridesReasoning) ? model.Reasoning : model.OverridesReasoning;
            if (!string.IsNullOrEmpty(effort)) fields.Add("model_reasoning_effort = " + TomlDocument.Quote(effort));
            int context = model.OverrideContextWindow > 0 ? model.OverrideContextWindow : model.ContextWindow;
            if (context > 0 && (!provider.DeepSeekOptions || model.OverrideContextWindow > 0))
                fields.Add("model_context_window = " + context);
            if (provider.DeepSeekOptions)
            {
                fields.Add("preferred_auth_method = \"apikey\"");
                fields.Add("forced_login_method = \"api\"");
                string catalog = Path.Combine(AppPaths.CodexHome, "models.json");
                if (File.Exists(catalog) && new FileInfo(catalog).Length <= 8 * 1024 * 1024 &&
                    Regex.IsMatch(File.ReadAllText(catalog), "\"slug\"\\s*:\\s*\"" + Regex.Escape(model.Id) + "\""))
                    fields.Add("model_catalog_json = " + TomlDocument.Quote(catalog.Replace('\\', '/')));
            }
            return string.Join(newline, fields) + newline;
        }

        private static string BuildProvider(Provider provider, string id, string newline)
        {
            var lines = new List<string> { "[model_providers." + id + "]",
                "name = " + TomlDocument.Quote(provider.Name),
                "base_url = " + TomlDocument.Quote(provider.BaseUrl),
                "wire_api = \"responses\"" };
            if (provider.DeepSeekOptions) lines.Add("supports_standalone_web_search = true");
            if (provider.StreamIdleMs > 0) lines.Add("stream_idle_timeout_ms = " + provider.StreamIdleMs);
            if (provider.RequestRetries > 0) lines.Add("request_max_retries = " + provider.RequestRetries);
            if (provider.Headers.Count > 0)
                lines.Add("http_headers = { " + string.Join(", ", provider.Headers.OrderBy(p => p.Key).Select(
                    p => TomlDocument.Quote(p.Key) + " = " + TomlDocument.Quote(p.Value))) + " }");
            if (provider.Auth == Registry.Bearer)
            {
                lines.Add("[model_providers." + id + ".auth]");
                lines.Add("command = " + TomlDocument.Quote(AppPaths.Helper.Replace('\\', '/')));
                lines.Add("args = [" + string.Join(", ", new[] { "--provider-key", provider.CredentialRef, provider.BaseUrl, id,
                    AppPaths.Config.Replace('\\', '/') }.Select(TomlDocument.Quote)) + "]");
                lines.Add("timeout_ms = 5000");
                lines.Add("refresh_interval_ms = 0");
            }
            return string.Join(newline, lines) + newline;
        }

        private static string Block(string name, string content, string newline)
        {
            return "# BEGIN " + name + newline + content + "# END " + name + newline;
        }

        private static ConfigSnapshot RemoveManaged(ref string text)
        {
            ConfigSnapshot saved = ReadEnvelope(text);
            if (saved == null) return null;
            text = text.Remove(0, Envelope.Match(text).Length);
            text = RemoveBlock(text, RootMarker, saved.RootHash, true);
            text = RemoveBlock(text, ProviderMarker, saved.ProviderHash, false);
            return saved;
        }

        private static ConfigSnapshot ReadEnvelope(string text)
        {
            MatchCollection matches = Envelope.Matches(text);
            if (matches.Count == 0)
            {
                if (text.Contains("# BEGIN " + RootMarker) || text.Contains("# BEGIN " + ProviderMarker))
                    throw new UserError("Managed configuration markers are incomplete. Use backup history to recover.");
                return null;
            }
            if (matches.Count != 1 || matches[0].Index != 0) throw new UserError("Managed configuration markers are ambiguous.");
            ConfigSnapshot saved;
            try
            {
                saved = LocalJson.Read<ConfigSnapshot>(AtomicFiles.Text(
                    CredentialStore.Unseal(Convert.FromBase64String(matches[0].Groups["data"].Value))));
            }
            catch { throw new UserError("The restore record could not be opened by this Windows user."); }
            if (saved == null || saved.OriginalFields == null) throw new UserError("The restore record is incomplete.");
            return saved;
        }

        private static string RemoveBlock(string text, string marker, string digest, bool atStart)
        {
            MatchCollection matches = Regex.Matches(text, @"(?ms)^# BEGIN " + Regex.Escape(marker) +
                @"\r?\n(?<body>.*?)^# END " + Regex.Escape(marker) + @"\r?\n");
            if (matches.Count != 1 || atStart && matches[0].Index != 0 ||
                HashText(matches[0].Groups["body"].Value) != digest)
                throw new UserError("Managed settings were edited outside the manager. Use backup history to recover.");
            if (!atStart && Regex.IsMatch(text.Substring(matches[0].Index + matches[0].Length),
                @"\A(?:[ \t]*(?:#[^\r\n]*)?\r?\n)*[ \t]*[^\s#\[]"))
                throw new UserError("External settings were appended inside the managed provider. Restore a backup or review the TOML first.");
            return text.Remove(matches[0].Index, matches[0].Length);
        }

        private static string HashText(string text)
        {
            return AtomicFiles.Hash(AtomicFiles.Utf8.GetBytes(text));
        }

        private static byte[] Encode(string value, byte[] before)
        {
            byte[] result = AtomicFiles.Utf8.GetBytes(value);
            return before != null && before.Length >= 3 && before[0] == 239 && before[1] == 187 && before[2] == 191
                ? new byte[] { 239, 187, 191 }.Concat(result).ToArray() : result;
        }

        private static string JoinLines(string[] lines, string newline)
        {
            return string.Concat(lines.Select(line => line.EndsWith("\n", StringComparison.Ordinal) ? line : line + newline));
        }

        private static string SafeModel(string model)
        {
            return model != null && Regex.IsMatch(model, @"^[a-zA-Z0-9._:/+-]{1,200}$") && !Registry.SecretLike(model)
                ? model : "Automatic or custom";
        }
    }

    internal static class BackupHistory
    {
        internal static string Write(byte[] previous)
        {
            string path = Path.Combine(AppPaths.Backups, DateTime.UtcNow.ToString("yyyyMMdd-HHmmss-fff") + "-" +
                Guid.NewGuid().ToString("N").Substring(0, 8) + ".dpapi");
            byte[] record = (previous == null ? new byte[] { 0 } : new byte[] { 1 }.Concat(previous).ToArray());
            AtomicFiles.Store(path, CredentialStore.Seal(record));
            return path;
        }

        internal static IEnumerable<string> List()
        {
            return Directory.Exists(AppPaths.Backups)
                ? Directory.GetFiles(AppPaths.Backups, "*.dpapi").OrderByDescending(p => Path.GetFileName(p))
                : Enumerable.Empty<string>();
        }

        internal static byte[] Read(string path)
        {
            if (!List().Contains(path, StringComparer.OrdinalIgnoreCase))
                throw new UserError("Select a backup from this configuration's history.");
            byte[] record = CredentialStore.Unseal(File.ReadAllBytes(path));
            if (record.Length == 0 || record[0] > 1) throw new UserError("The backup is invalid.");
            return record[0] == 0 ? null : record.Skip(1).ToArray();
        }
    }
}
