using System.Threading;
using NAPS2.Update.OpenScan;

namespace OpenScan.Launcher;

/// <summary>
/// Applies a staged OpenScan update (updates/pending.txt + updates/staging) once the app has exited. Every replaced
/// or deleted file is moved to updates/backup first so any failure can be rolled back to the previous version.
/// Compiled into the net462 launcher and into NAPS2.Lib.Tests, so it must stay dependency-free.
/// </summary>
public static class UpdateApplier
{
    public enum ApplyResult
    {
        NoPendingUpdate,
        Applied,
        RolledBack
    }

    private const string LauncherName = "OpenScan.exe";
    private const string OldLauncherName = "OpenScan.exe.old";

    public static ApplyResult Apply(string root, TimeSpan lockRetry)
    {
        var pendingPath = Path.Combine(root, PendingUpdateFile.RelativePath);
        if (!File.Exists(pendingPath)) return ApplyResult.NoPendingUpdate;

        var stagingDir = Path.Combine(root, "updates", "staging");
        var backupDir = Path.Combine(root, "updates", "backup");
        var undo = new Stack<Action>();
        try
        {
            var pending = PendingUpdateFile.Read(pendingPath);
            foreach (var rel in pending.Replace)
            {
                var target = Path.Combine(root, rel);
                var staged = Path.Combine(stagingDir, rel);
                if (!File.Exists(staged)) throw new FileNotFoundException("Staged file missing", staged);

                if (string.Equals(rel, LauncherName, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
                {
                    // The running launcher can be renamed but not overwritten.
                    var old = Path.Combine(root, OldLauncherName);
                    if (File.Exists(old)) Retry(() => File.Delete(old), lockRetry);
                    Retry(() => File.Move(target, old), lockRetry);
                    undo.Push(() => File.Move(old, target));
                }
                else if (File.Exists(target))
                {
                    MoveToBackup(target, Path.Combine(backupDir, rel), undo, lockRetry);
                }

                EnsureParent(target);
                Retry(() => File.Move(staged, target), lockRetry);
                undo.Push(() => File.Delete(target));
            }

            foreach (var rel in pending.Delete)
            {
                var target = Path.Combine(root, rel);
                if (File.Exists(target))
                {
                    MoveToBackup(target, Path.Combine(backupDir, rel), undo, lockRetry);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Undo in reverse order: remove newly placed files, then restore what they replaced.
            while (undo.Count > 0)
            {
                var step = undo.Pop();
                try
                {
                    Retry(step, lockRetry);
                }
                catch (Exception undoEx) when (undoEx is IOException or UnauthorizedAccessException)
                {
                    // Best effort; keep restoring the remaining files.
                }
            }
            CleanUp(root);
            return ApplyResult.RolledBack;
        }

        CleanUp(root);
        return ApplyResult.Applied;
    }

    /// <summary>Deletes the previous launcher left behind by a self-update.</summary>
    public static void CleanupOld(string root)
    {
        try
        {
            var old = Path.Combine(root, OldLauncherName);
            if (File.Exists(old)) File.Delete(old);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still in use; try again next start.
        }
    }

    private static void MoveToBackup(string target, string backup, Stack<Action> undo, TimeSpan lockRetry)
    {
        EnsureParent(backup);
        if (File.Exists(backup)) File.Delete(backup);
        Retry(() => File.Move(target, backup), lockRetry);
        undo.Push(() =>
        {
            EnsureParent(target);
            File.Move(backup, target);
        });
    }

    private static void EnsureParent(string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
    }

    private static void Retry(Action action, TimeSpan timeout)
    {
        var stopwatch = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                action();
                return;
            }
            catch (Exception ex) when ((ex is IOException and not FileNotFoundException and not DirectoryNotFoundException
                                        or UnauthorizedAccessException) && stopwatch.Elapsed < timeout)
            {
                Thread.Sleep(100);
            }
        }
    }

    private static void CleanUp(string root)
    {
        foreach (var dir in new[] { "staging", "backup", "download" })
        {
            var path = Path.Combine(root, "updates", dir);
            try
            {
                if (Directory.Exists(path)) Directory.Delete(path, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Leftovers are harmless; the next staging run clears them.
            }
        }
        var pending = Path.Combine(root, PendingUpdateFile.RelativePath);
        if (File.Exists(pending)) File.Delete(pending);
    }
}
