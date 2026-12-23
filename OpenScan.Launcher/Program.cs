using System.Windows.Forms;

namespace OpenScan.Launcher;

internal static class Program
{
    [STAThread]
    private static void Main()
    {
        try
        {
            var root = AppDomain.CurrentDomain.BaseDirectory;
            var args = Environment.GetCommandLineArgs();
            var arguments = GetRawArguments();
            if (args.Length >= 3 && args[1] == "--apply-update")
            {
                ApplyUpdate(root, args[2]);
                arguments = "";
            }
            else
            {
                UpdateApplier.CleanupOld(root);
            }

            var target = File.ReadAllText(Path.Combine(root, ".openscan-launch-target")).Trim();
            var executable = Path.GetFullPath(Path.Combine(root, target));
            if (!File.Exists(executable))
            {
                throw new FileNotFoundException();
            }

            Process.Start(new ProcessStartInfo(executable, arguments)
            {
                UseShellExecute = false
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or
                                  ArgumentException or System.ComponentModel.Win32Exception)
        {
            MessageBox.Show("OpenScan could not start. Build the Windows app to refresh the launcher.",
                "OpenScan", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private static void ApplyUpdate(string root, string pidArg)
    {
        if (int.TryParse(pidArg, out var pid))
        {
            try
            {
                using var app = Process.GetProcessById(pid);
                app.WaitForExit(30_000);
            }
            catch (ArgumentException)
            {
                // Already exited.
            }
        }

        UpdateApplier.ApplyResult result;
        try
        {
            result = UpdateApplier.Apply(root, TimeSpan.FromSeconds(10));
        }
        catch (Exception)
        {
            result = UpdateApplier.ApplyResult.RolledBack;
        }
        if (result == UpdateApplier.ApplyResult.RolledBack)
        {
            MessageBox.Show("Update failed. OpenScan was restored to the previous version.",
                "OpenScan", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
        else if (result == UpdateApplier.ApplyResult.AppRunning)
        {
            MessageBox.Show("OpenScan couldn't update because another OpenScan window is still open. " +
                            "Close all OpenScan windows, then use Tools → Check for updates again.",
                "OpenScan", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }

    private static string GetRawArguments()
    {
        var commandLine = Environment.CommandLine;
        // Preserve the original quoting when passing file paths to the desktop app.
        int end = commandLine.StartsWith("\"", StringComparison.Ordinal)
            ? commandLine.IndexOf('"', 1)
            : commandLine.IndexOfAny([' ', '\t']);
        return end < 0 ? "" : commandLine.Substring(end + 1).TrimStart();
    }
}
