using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("Codex Model Switcher")]
[assembly: AssemblyProduct("Codex Model Switcher — Universal Provider Manager")]
[assembly: AssemblyVersion("3.0.0.1")]
[assembly: AssemblyFileVersion("3.0.0.1")]
[assembly: AssemblyInformationalVersion("1.0.0-rc.1")]

namespace CodexModelSwitcher
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--provider-key")
            {
                if (args.Length != 5) return 2;
                try
                {
                    string token = CodexConfiguration.AuthKey(args[1], args[2], args[3], args[4]);
                    if (string.IsNullOrEmpty(token) || token.IndexOfAny(new[] { '\r', '\n' }) >= 0) return 2;
                    byte[] bytes = AtomicFiles.Utf8.GetBytes(token);
                    try
                    {
                        using (Stream output = Console.OpenStandardOutput())
                            output.Write(bytes, 0, bytes.Length);
                    }
                    finally { Array.Clear(bytes, 0, bytes.Length); }
                    return 0;
                }
                catch { return 3; }
            }
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 1 && args[0] == "--self-test") return AcceptanceTests.Run();
            bool first;
            using (var instance = new Mutex(true, @"Local\CodexProviderManager.UI.v1", out first))
            {
                if (!first)
                {
                    MessageBox.Show("The provider manager is already open.", "Codex Model Switcher");
                    return 0;
                }
                Application.Run(new MainWindow());
            }
            return 0;
        }
    }
}
