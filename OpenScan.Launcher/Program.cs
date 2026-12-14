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
            var target = File.ReadAllText(Path.Combine(root, ".openscan-launch-target")).Trim();
            var executable = Path.GetFullPath(Path.Combine(root, target));
            if (!File.Exists(executable))
            {
                throw new FileNotFoundException();
            }

            Process.Start(new ProcessStartInfo(executable, GetRawArguments())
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
