using NAPS2.Update.OpenScan;
using OpenScan.Launcher;
using Xunit;

namespace NAPS2.Lib.Tests.Update.OpenScan;

public class UpdateApplierTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "openscan-apply-" + Path.GetRandomFileName());

    public UpdateApplierTests() => Directory.CreateDirectory(_root);

    public void Dispose() => Directory.Delete(_root, true);

    private string P(string rel) => Path.Combine(_root, rel);

    private void Put(string rel, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(P(rel))!);
        File.WriteAllText(P(rel), text);
    }

    private void Stage(string rel, string text) => Put("updates/staging/" + rel, text);

    private void Pending(string[] replace, string[]? delete = null) =>
        PendingUpdateFile.Write(P(PendingUpdateFile.RelativePath), replace, delete ?? []);

    private void AssertCleaned()
    {
        Assert.False(Directory.Exists(P("updates/backup")));
        Assert.False(Directory.Exists(P("updates/staging")));
        Assert.False(File.Exists(P(PendingUpdateFile.RelativePath)));
    }

    [Fact]
    public void Apply_ReplacesAndDeletes()
    {
        Put("app/a.dll", "old a");
        Put("app/old.dll", "old");
        Stage("app/a.dll", "new a");
        Pending(["app/a.dll"], ["app/old.dll"]);

        var result = UpdateApplier.Apply(_root, TimeSpan.FromSeconds(1));

        Assert.Equal(UpdateApplier.ApplyResult.Applied, result);
        Assert.Equal("new a", File.ReadAllText(P("app/a.dll")));
        Assert.False(File.Exists(P("app/old.dll")));
        AssertCleaned();
    }

    [Fact]
    public void Apply_AddsNewFileInNewFolder()
    {
        Stage("app/_win64/new.dll", "new");
        Pending(["app/_win64/new.dll"]);

        Assert.Equal(UpdateApplier.ApplyResult.Applied, UpdateApplier.Apply(_root, TimeSpan.FromSeconds(1)));
        Assert.Equal("new", File.ReadAllText(P("app/_win64/new.dll")));
    }

    [Fact]
    public void Apply_LockedFile_RollsBack()
    {
        Put("app/a.dll", "old a");
        Put("app/b.dll", "old b");
        Put("app/old.dll", "old");
        Stage("app/a.dll", "new a");
        Stage("app/b.dll", "new b");
        Pending(["app/a.dll", "app/b.dll"], ["app/old.dll"]);

        UpdateApplier.ApplyResult result;
        using (new FileStream(P("app/b.dll"), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            result = UpdateApplier.Apply(_root, TimeSpan.FromMilliseconds(200));
        }

        Assert.Equal(UpdateApplier.ApplyResult.RolledBack, result);
        Assert.Equal("old a", File.ReadAllText(P("app/a.dll")));
        Assert.Equal("old b", File.ReadAllText(P("app/b.dll")));
        Assert.Equal("old", File.ReadAllText(P("app/old.dll")));
        AssertCleaned();
    }

    [Fact]
    public void Apply_ReplacesRunningLauncher()
    {
        Put("OpenScan.exe", "old launcher");
        Stage("OpenScan.exe", "new launcher");
        Pending(["OpenScan.exe"]);

        Assert.Equal(UpdateApplier.ApplyResult.Applied, UpdateApplier.Apply(_root, TimeSpan.FromSeconds(1)));
        Assert.Equal("new launcher", File.ReadAllText(P("OpenScan.exe")));
        Assert.Equal("old launcher", File.ReadAllText(P("OpenScan.exe.old")));

        UpdateApplier.CleanupOld(_root);
        Assert.False(File.Exists(P("OpenScan.exe.old")));
    }

    [Fact]
    public void Apply_AppStillRunning_ChangesNothing()
    {
        Put("app/a.dll", "old a");
        Stage("app/a.dll", "new a");
        Pending(["app/a.dll"]);

        var result = UpdateApplier.Apply(_root, TimeSpan.FromMilliseconds(200), isAppRunning: () => true);

        Assert.Equal(UpdateApplier.ApplyResult.AppRunning, result);
        Assert.Equal("old a", File.ReadAllText(P("app/a.dll")));
        AssertCleaned();
    }

    [Fact]
    public void Apply_PendingNotDeletable_StillApplied()
    {
        Put("app/a.dll", "old a");
        Stage("app/a.dll", "new a");
        Pending(["app/a.dll"]);
        // Readable but not deletable while this handle is open.
        using (new FileStream(P(PendingUpdateFile.RelativePath), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(UpdateApplier.ApplyResult.Applied, UpdateApplier.Apply(_root, TimeSpan.FromMilliseconds(200)));
        }
        Assert.Equal("new a", File.ReadAllText(P("app/a.dll")));
    }

    [Fact]
    public void Apply_NoPending_ReturnsNoPendingUpdate()
    {
        Assert.Equal(UpdateApplier.ApplyResult.NoPendingUpdate, UpdateApplier.Apply(_root, TimeSpan.FromSeconds(1)));
    }
}
