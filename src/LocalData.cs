using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Web.Script.Serialization;

namespace CodexModelSwitcher
{
    internal sealed class UserError : Exception
    {
        internal UserError(string message) : base(message) { }
    }

    internal static class AppPaths
    {
        internal static string CodexHome
        {
            get
            {
                string configured = Environment.GetEnvironmentVariable("CODEX_HOME");
                return Path.GetFullPath(string.IsNullOrWhiteSpace(configured)
                    ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".codex") : configured);
            }
        }
        internal static string Config { get { return Path.Combine(CodexHome, "config.toml"); } }
        private static string LegacyDirectory
        {
            get
            {
                string directory = Environment.GetEnvironmentVariable("CODEX_SWITCHER_DATA_DIR");
                return string.IsNullOrWhiteSpace(directory) ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CodexModelSwitcher")
                    : Path.GetFullPath(directory);
            }
        }
        internal static string LegacyKey { get { return Path.Combine(LegacyDirectory, "deepseek-key.bin"); } }
        internal static string Data { get { return Path.Combine(LegacyDirectory, "Universal"); } }
        internal static string RegistryPath { get { return Path.Combine(Data, "providers.json"); } }
        internal static string Backups { get { return Path.Combine(CodexHome, "backups", "provider-manager-v1"); } }
        internal static string Helper { get { return Path.Combine(Data, "auth", "ProviderManager.Auth.exe"); } }
        internal static string Settings { get { return Path.Combine(Data, "settings.json"); } }
    }

    internal static class LocalJson
    {
        private static JavaScriptSerializer Serializer()
        {
            return new JavaScriptSerializer { MaxJsonLength = 8 * 1024 * 1024, RecursionLimit = 64 };
        }
        internal static T Read<T>(string data) { return Serializer().Deserialize<T>(data); }
        internal static string Write(object data) { return Serializer().Serialize(data); }
    }

    internal static class AtomicFiles
    {
        internal static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        internal static Action<string> BeforeReplaceForTests;
        internal static byte[] Read(string path) { return File.Exists(path) ? File.ReadAllBytes(path) : null; }

        internal static string Text(byte[] bytes)
        {
            return bytes == null ? "" : Utf8.GetString(bytes).TrimStart('\uFEFF');
        }

        internal static string Hash(byte[] bytes)
        {
            if (bytes == null) return "missing";
            using (SHA256 sha = SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        internal static void Store(string path, byte[] bytes, string expected = null)
        {
            string directory = Path.GetDirectoryName(path);
            Directory.CreateDirectory(directory);
            string stage = Path.Combine(directory, ".cms-" + Guid.NewGuid().ToString("N").Substring(0, 12) + ".tmp");
            try
            {
                using (var stream = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    stream.Write(bytes, 0, bytes.Length);
                    stream.Flush(true);
                }
                if (BeforeReplaceForTests != null) BeforeReplaceForTests(path);
                if (expected != null && Hash(Read(path)) != expected)
                    throw new UserError("The configuration changed after preview. Refresh and review it again.");
                if (File.Exists(path)) File.Replace(stage, path, null);
                else File.Move(stage, path);
            }
            finally { if (File.Exists(stage)) File.Delete(stage); }
        }
    }

    internal static class CredentialStore
    {
        private static readonly byte[] Entropy = AtomicFiles.Utf8.GetBytes("CodexModelSwitcher.ProviderManager.v1");
        private static readonly byte[] LegacyEntropy = AtomicFiles.Utf8.GetBytes("CodexModelSwitcher.DeepSeek.v1");

        internal static byte[] Seal(byte[] bytes)
        {
            return ProtectedData.Protect(bytes, Entropy, DataProtectionScope.CurrentUser);
        }
        internal static byte[] Unseal(byte[] bytes)
        {
            return ProtectedData.Unprotect(bytes, Entropy, DataProtectionScope.CurrentUser);
        }

        internal static void Save(Provider provider, string key)
        {
            Registry.Validate(provider, true);
            if (provider.Auth != Registry.Bearer) throw new UserError("Select encrypted API key authentication first.");
            key = (key ?? "").Trim();
            if (key.Length < 8 || key.Length > 2048 || key.Any(c => c <= 32 || c > 126))
                throw new UserError("Enter a valid API key without spaces or line breaks.");
            byte[] bytes = AtomicFiles.Utf8.GetBytes(key);
            string path = PathFor(provider.CredentialRef, provider.BaseUrl);
            try { AtomicFiles.Store(path, ProtectedData.Protect(bytes, Binding(path), DataProtectionScope.CurrentUser)); }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        internal static bool HasKey(Provider provider)
        {
            if (provider.Auth != Registry.Bearer || string.IsNullOrEmpty(provider.BaseUrl)) return false;
            return File.Exists(PathFor(provider.CredentialRef, provider.BaseUrl)) || CanMigrate(provider.CredentialRef, provider.BaseUrl);
        }

        internal static bool CanMigrate(string reference, string url)
        {
            return reference == Registry.DeepSeekReference && url == Registry.DeepSeekUrl && File.Exists(AppPaths.LegacyKey) &&
                !File.Exists(PathFor(reference, url) + ".disabled");
        }

        internal static string Load(string reference, string endpoint)
        {
            string url = Registry.NormalEndpoint(endpoint);
            string path = PathFor(reference, url);
            byte[] encrypted = AtomicFiles.Read(path);
            byte[] key = encrypted != null ? ProtectedData.Unprotect(encrypted, Binding(path), DataProtectionScope.CurrentUser) : CanMigrate(reference, url)
                ? ProtectedData.Unprotect(File.ReadAllBytes(AppPaths.LegacyKey), LegacyEntropy, DataProtectionScope.CurrentUser) : null;
            if (key == null) return null;
            try { return AtomicFiles.Utf8.GetString(key); }
            finally { Array.Clear(key, 0, key.Length); }
        }

        internal static void Migrate(Provider provider)
        {
            if (!CanMigrate(provider.CredentialRef, provider.BaseUrl) ||
                File.Exists(PathFor(provider.CredentialRef, provider.BaseUrl))) return;
            Save(provider, Load(provider.CredentialRef, provider.BaseUrl));
        }

        internal static void Remove(Provider provider)
        {
            string path = PathFor(provider.CredentialRef, provider.BaseUrl);
            if (CanMigrate(provider.CredentialRef, provider.BaseUrl))
                AtomicFiles.Store(path + ".disabled", new byte[] { 1 });
            File.Delete(path);
        }

        private static byte[] Binding(string credentialPath)
        {
            return Entropy.Concat(AtomicFiles.Utf8.GetBytes(Path.GetFileName(credentialPath))).ToArray();
        }

        private static string PathFor(string reference, string url)
        {
            Guid id;
            if (!Guid.TryParseExact(reference, "N", out id)) throw new UserError("Invalid credential reference.");
            byte[] scope = AtomicFiles.Utf8.GetBytes(Registry.NormalEndpoint(url));
            return Path.Combine(AppPaths.Data, "keys", id.ToString("N") + "-" + AtomicFiles.Hash(scope) + ".bin");
        }
    }
}
