using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace CodexModelSwitcher
{
    internal enum LaunchDecision { Wait, Ready, TimedOut }

    // Retains the old quiet-period behavior, gated on process identity and a hard deadline.
    internal sealed class ExitDelay
    {
        private TimeSpan? quietSince;
        internal LaunchDecision Poll(bool running, TimeSpan elapsed)
        {
            if (elapsed >= TimeSpan.FromSeconds(45)) return LaunchDecision.TimedOut;
            if (running) { quietSince = null; return LaunchDecision.Wait; }
            if (!quietSince.HasValue) quietSince = elapsed;
            return elapsed - quietSince.Value >= TimeSpan.FromSeconds(3) ? LaunchDecision.Ready : LaunchDecision.Wait;
        }
    }

    public sealed class DesktopSettings
    {
        public string Theme { get; set; }
        public string DesktopExecutable { get; set; }
        internal static DesktopSettings Load()
        {
            return File.Exists(AppPaths.Settings) ? LocalJson.Read<DesktopSettings>(File.ReadAllText(AppPaths.Settings))
                : new DesktopSettings { Theme = "System", DesktopExecutable = "" };
        }
        internal void Save()
        {
            AtomicFiles.Store(AppPaths.Settings, AtomicFiles.Utf8.GetBytes(LocalJson.Write(this)));
        }
    }

    internal static class ChatGptDesktop
    {
        private const string Family = "OpenAI.Codex_2p2nqsd0c76g0";
        private const uint QueryLimitedInformation = 0x1000;

        internal static string ConfiguredExecutable(string custom)
        {
            if (!string.IsNullOrWhiteSpace(custom)) return Path.GetFullPath(custom);
            foreach (RegistryKey hive in new[] { Microsoft.Win32.Registry.CurrentUser, Microsoft.Win32.Registry.LocalMachine })
            using (RegistryKey key = hive.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\App Paths\ChatGPT.exe"))
            {
                string executable = key == null ? null : key.GetValue(null) as string;
                if (!string.IsNullOrEmpty(executable) && File.Exists(executable)) return executable;
            }
            return null;
        }

        internal static bool IsRunning(string executable)
        {
            string configuredName = executable == null ? "ChatGPT" : Path.GetFileNameWithoutExtension(executable);
            foreach (string name in configuredName.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase)
                ? new[] { "ChatGPT" } : new[] { "ChatGPT", configuredName })
            {
                Process[] processes = Process.GetProcessesByName(name);
                try
                {
                    foreach (Process process in processes)
                        if (Matches(process.Id, executable, name)) return true;
                }
                finally { foreach (Process process in processes) process.Dispose(); }
            }
            return false;
        }

        private static bool Matches(int pid, string executable, string name)
        {
            IntPtr handle = OpenProcess(QueryLimitedInformation, false, pid);
            if (handle == IntPtr.Zero) return Marshal.GetLastWin32Error() != 87;
            try
            {
                int length = 256;
                var family = new StringBuilder(length);
                if (GetPackageFamilyName(handle, ref length, family) == 0 &&
                    string.Equals(family.ToString(), Family, StringComparison.OrdinalIgnoreCase)) return true;
                uint capacity = 32768;
                var path = new StringBuilder((int)capacity);
                if (!QueryFullProcessImageName(handle, 0, path, ref capacity)) return true;
                string actual = path.ToString();
                if (executable != null) return string.Equals(actual, executable, StringComparison.OrdinalIgnoreCase);
                return name.Equals("ChatGPT", StringComparison.OrdinalIgnoreCase) &&
                    actual.IndexOf(@"\WindowsApps\OpenAI.Codex_", StringComparison.OrdinalIgnoreCase) >= 0;
            }
            finally { CloseHandle(handle); }
        }

        internal static void Launch(string executable)
        {
            if (IsRunning(executable)) throw new UserError("A desktop process appeared during launch. Wait and try again.");
            if (executable != null)
            {
                if (!File.Exists(executable)) throw new UserError("The selected desktop executable no longer exists.");
                Process.Start(new ProcessStartInfo(executable) { WorkingDirectory = Path.GetDirectoryName(executable), UseShellExecute = true });
                return;
            }
            var manager = (IApplicationActivationManager)new ApplicationActivationManager();
            try
            {
                uint pid;
                if (manager.ActivateApplication(Family + "!App", null, 0, out pid) < 0 || pid == 0)
                    throw new UserError("The Microsoft Store app could not be activated. Choose the desktop executable in Settings.");
            }
            finally { Marshal.ReleaseComObject(manager); }
        }

        [ComImport, Guid("45BA127D-10A8-46EA-8AB7-56EA9078943C")]
        private class ApplicationActivationManager { }
        [ComImport, Guid("2E941141-7F97-4756-BA1D-9DECDE894A3D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IApplicationActivationManager
        {
            [PreserveSig]
            int ActivateApplication([MarshalAs(UnmanagedType.LPWStr)] string appId,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments, uint options, out uint processId);
        }
        [DllImport("kernel32.dll", SetLastError = true)] private static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        private static extern int GetPackageFamilyName(IntPtr process, ref int length, StringBuilder family);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, EntryPoint = "QueryFullProcessImageNameW")]
        private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref uint length);
        [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
    }
}
