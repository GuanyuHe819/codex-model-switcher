using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;

namespace CodexModelSwitcher
{
    public sealed class Model
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Reasoning { get; set; }
        public int ContextWindow { get; set; }
        public string Tools { get; set; }
        public string Vision { get; set; }
        public string OverridesReasoning { get; set; }
        public int OverrideContextWindow { get; set; }
        public override string ToString() { return Name + "  (" + Id + ")"; }
    }

    public sealed class Provider
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string BaseUrl { get; set; }
        public string Protocol { get; set; }
        public string Auth { get; set; }
        public string CredentialRef { get; set; }
        public List<Model> Models { get; set; }
        public Dictionary<string, string> Headers { get; set; }
        public int StreamIdleMs { get; set; }
        public int RequestRetries { get; set; }
        public string Documentation { get; set; }
        public bool DeepSeekOptions { get; set; }
        public override string ToString() { return Name; }
    }

    internal static class Registry
    {
        internal const string Official = "official";
        internal const string Responses = "Responses";
        internal const string Chat = "Chat Completions";
        internal const string Bearer = "Encrypted API key";
        internal const string None = "None";
        internal const string DeepSeekUrl = "https://api.deepseek.com";
        internal const string DeepSeekReference = "473de909b4574eb98f58810c1b7e6bfa";
        private static readonly Regex Id = new Regex(@"^[a-z][a-z0-9_-]{0,39}$");
        private static readonly Regex ModelId = new Regex(@"^[A-Za-z0-9][A-Za-z0-9._:/@+-]{0,199}$");
        private static readonly Regex Header = new Regex(@"^[A-Za-z][A-Za-z0-9-]{0,63}$");
        private static readonly string[] AllowedHeaders = {
            "HTTP-Referer", "X-Title", "OpenRouter-Title", "OpenRouter-Categories",
            "User-Agent", "OpenAI-Organization", "OpenAI-Project"
        };
        private static readonly string[] Efforts = { "", "none", "minimal", "low", "medium", "high", "xhigh", "ultra", "max" };
        private static readonly string[] Supports = { "Unknown", "Yes", "No" };
        internal static readonly Provider OfficialProvider = new Provider { Id = Official, Name = "OpenAI Official / ChatGPT", Auth = "ChatGPT", Protocol = "Built-in" };
        internal static readonly string[] ReasoningOptions = Efforts;

        internal static List<Provider> Presets()
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("provider-presets.json"))
            using (var reader = new StreamReader(stream))
                return LocalJson.Read<List<Provider>>(reader.ReadToEnd());
        }

        internal static List<Provider> Load()
        {
            string ignored;
            return Load(out ignored);
        }

        internal static List<Provider> Load(out string revision)
        {
            byte[] source = AtomicFiles.Read(AppPaths.RegistryPath);
            List<Provider> providers = source != null ? LocalJson.Read<List<Provider>>(AtomicFiles.Text(source))
                : Presets().Where(p => p.Id != "custom").ToList();
            ValidateList(providers);
            revision = AtomicFiles.Hash(source);
            return providers;
        }

        internal static string Save(List<Provider> providers, string revision = null)
        {
            ValidateList(providers);
            byte[] bytes = AtomicFiles.Utf8.GetBytes(LocalJson.Write(providers));
            AtomicFiles.Store(AppPaths.RegistryPath, bytes, revision);
            return AtomicFiles.Hash(bytes);
        }

        internal static Provider Copy(Provider provider)
        {
            return LocalJson.Read<Provider>(LocalJson.Write(provider));
        }

        internal static Provider Duplicate(Provider provider, string id)
        {
            Provider copy = Copy(provider);
            copy.Id = id;
            copy.Name += " (copy)";
            copy.CredentialRef = Guid.NewGuid().ToString("N");
            copy.DeepSeekOptions = false;
            copy.Headers = new Dictionary<string, string>();
            return copy;
        }

        internal static string Export(Provider provider)
        {
            Provider copy = Copy(provider);
            Provider preset = Presets().FirstOrDefault(p => p.Id == provider.Id);
            copy.BaseUrl = preset != null && preset.BaseUrl == provider.BaseUrl ? preset.BaseUrl : "";
            copy.CredentialRef = null;
            copy.Headers = null;
            copy.Documentation = preset == null ? null : preset.Documentation;
            return LocalJson.Write(copy);
        }

        internal static Provider Import(string text)
        {
            var fields = LocalJson.Read<Dictionary<string, object>>(text);
            if (fields == null || fields.Keys.Any(key => !ProviderTemplateFields.Contains(key)))
                throw new UserError("This file contains unsupported provider template fields.");
            object models;
            if (fields.TryGetValue("Models", out models) && models != null)
            {
                var entries = models as System.Collections.IList;
                if (entries == null || entries.Count > 2000)
                    throw new UserError("A provider template must contain a list of no more than 2,000 models.");
                foreach (object entry in entries)
                {
                    var model = entry as Dictionary<string, object>;
                    if (model == null || model.Keys.Any(key => !ModelTemplateFields.Contains(key)))
                        throw new UserError("This file contains unsupported model template fields.");
                }
            }
            // Drop local-only fields before typed deserialization, even if a template supplies them.
            foreach (string key in new[] { "CredentialRef", "Headers", "DeepSeekOptions", "Documentation" })
                fields.Remove(key);
            Provider provider = LocalJson.Read<Provider>(LocalJson.Write(fields));
            if (provider == null) throw new UserError("The template did not contain a provider.");
            provider.CredentialRef = Guid.NewGuid().ToString("N");
            provider.Headers = null;
            provider.DeepSeekOptions = false;
            provider.Documentation = null;
            Validate(provider, false);
            return provider;
        }

        private static readonly string[] ProviderTemplateFields = { "Id", "Name", "BaseUrl", "Protocol", "Auth",
            "CredentialRef", "Models", "Headers", "StreamIdleMs", "RequestRetries", "Documentation", "DeepSeekOptions" };
        private static readonly string[] ModelTemplateFields = { "Id", "Name", "Reasoning", "ContextWindow", "Tools",
            "Vision", "OverridesReasoning", "OverrideContextWindow" };

        internal static Uri Endpoint(string input)
        {
            Uri uri;
            if (string.IsNullOrWhiteSpace(input) || input.Any(c => c > 126 || c <= 32) || input.Contains("\\") ||
                !Uri.TryCreate(input, UriKind.Absolute, out uri) ||
                (uri.Scheme != Uri.UriSchemeHttps && (uri.Scheme != Uri.UriSchemeHttp || !uri.IsLoopback)) ||
                uri.UserInfo.Length != 0 || uri.Query.Length != 0 || uri.Fragment.Length != 0 ||
                SecretLike(Uri.UnescapeDataString(uri.AbsolutePath)) || uri.AbsolutePath.Contains("%"))
                throw new UserError("Enter an HTTPS API base URL, or HTTP on localhost, with no credentials, query or fragment.");
            return new Uri(uri.GetLeftPart(UriPartial.Path).TrimEnd('/') + "/");
        }

        internal static string NormalEndpoint(string input)
        {
            return Endpoint(input).AbsoluteUri.TrimEnd('/');
        }

        internal static bool SecretLike(string input)
        {
            return Regex.IsMatch(input ?? "", @"(?i)(?:\bbearer\s+\S+|\bsk-[a-z0-9_-]{12,}|\b(?:ghp_|github_pat_|xox[baprs]-)[a-z0-9_-]{10,}|\beyJ[a-z0-9_-]{15,}\.)");
        }

        internal static void Validate(Provider p, bool usable)
        {
            if (p == null || !Id.IsMatch(p.Id ?? "") || p.Id == Official)
                throw new UserError("Use a unique provider ID starting with a lowercase letter (letters, digits, hyphens or underscores).");
            ValidateText(p.Name, "Provider name");
            if (!string.IsNullOrEmpty(p.BaseUrl)) p.BaseUrl = NormalEndpoint(p.BaseUrl);
            else if (usable) throw new UserError("Set the provider's API base URL first.");
            if (p.Protocol != Responses && p.Protocol != Chat)
                throw new UserError("Select a supported protocol type.");
            if (p.Auth != Bearer && p.Auth != None)
                throw new UserError("Select encrypted API key or no authentication.");
            Guid guid;
            if (!Guid.TryParseExact(p.CredentialRef, "N", out guid))
                throw new UserError("The provider credential reference is invalid.");
            if (p.StreamIdleMs < 0 || p.StreamIdleMs > 1800000 || p.RequestRetries < 0 || p.RequestRetries > 10)
                throw new UserError("Use a stream idle timeout of 0–1,800,000 ms and 0–10 retries.");
            if (p.DeepSeekOptions && (p.Id != "deepseek" || p.BaseUrl != DeepSeekUrl || p.CredentialRef != DeepSeekReference))
                throw new UserError("Legacy DeepSeek options are scoped to the original DeepSeek preset.");
            p.Models = p.Models ?? new List<Model>();
            if (p.Models.Count > 2000 || p.Models.Any(m => m == null || !ModelId.IsMatch(m.Id ?? "") || SecretLike(m.Id)))
                throw new UserError("Model IDs must be valid API model identifiers.");
            if (p.Models.Select(m => m.Id).Distinct(StringComparer.Ordinal).Count() != p.Models.Count)
                throw new UserError("Model IDs within a provider must be unique.");
            foreach (Model m in p.Models)
            {
                ValidateText(m.Name, "Model name");
                m.Tools = m.Tools ?? "Unknown";
                m.Vision = m.Vision ?? "Unknown";
                if (!Efforts.Contains(m.Reasoning ?? "") || !Efforts.Contains(m.OverridesReasoning ?? "") ||
                    !Supports.Contains(m.Tools) || !Supports.Contains(m.Vision) ||
                    m.ContextWindow < 0 || m.OverrideContextWindow < 0)
                    throw new UserError("Check the model capability and override values.");
            }
            p.Headers = p.Headers ?? new Dictionary<string, string>();
            if (p.Headers.Keys.Distinct(StringComparer.OrdinalIgnoreCase).Count() != p.Headers.Count)
                throw new UserError("HTTP header names must be unique.");
            foreach (var pair in p.Headers)
            {
                if (!Header.IsMatch(pair.Key) || !AllowedHeaders.Contains(pair.Key, StringComparer.OrdinalIgnoreCase) ||
                    string.IsNullOrEmpty(pair.Value) || pair.Value.Length > 512 || pair.Value.Any(c => c < 32 || c > 126) ||
                    SecretLike(pair.Value))
                    throw new UserError("Only non-secret routing or identification headers are allowed (HTTP-Referer, X-Title, OpenRouter-Title, OpenRouter-Categories, User-Agent, OpenAI-Organization, OpenAI-Project).");
            }
        }

        private static void ValidateList(List<Provider> providers)
        {
            if (providers == null || providers.Count > 1000) throw new UserError("The provider registry is invalid.");
            foreach (Provider provider in providers) Validate(provider, false);
            if (providers.Select(p => p.Id).Distinct().Count() != providers.Count ||
                providers.Select(p => p.CredentialRef).Distinct(StringComparer.OrdinalIgnoreCase).Count() != providers.Count)
                throw new UserError("Providers must have unique IDs and credential references.");
        }

        private static void ValidateText(string input, string label)
        {
            if (string.IsNullOrWhiteSpace(input) || input.Length > 100 ||
                input.Any(c => char.IsControl(c) || char.GetUnicodeCategory(c) == UnicodeCategory.Format) || SecretLike(input))
                throw new UserError(label + " must contain 1–100 characters without credentials or control characters.");
        }
    }
}
