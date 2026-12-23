using System.Text;

namespace NAPS2.Update.OpenScan;

/// <summary>
/// The list of staged changes the launcher applies after the app exits (updates/pending.txt).
/// One entry per line: "R\t&lt;path&gt;" replaces/adds a file from updates/staging, "D\t&lt;path&gt;" deletes one.
/// This file is also compiled into OpenScan.Launcher (net462), so it must stay dependency-free.
/// </summary>
public static class PendingUpdateFile
{
    public const string RelativePath = "updates/pending.txt";

    public static void Write(string path, IEnumerable<string> replace, IEnumerable<string> delete)
    {
        var lines = replace.Select(p => "R\t" + p).Concat(delete.Select(p => "D\t" + p));
        File.WriteAllLines(path, lines.ToArray(), new UTF8Encoding(false));
    }

    public static PendingUpdate Read(string path)
    {
        var result = new PendingUpdate();
        foreach (var line in File.ReadAllLines(path, Encoding.UTF8))
        {
            if (line.Length < 3 || line[1] != '\t') continue;
            var entryPath = line.Substring(2);
            if (line[0] == 'R') result.Replace.Add(entryPath);
            else if (line[0] == 'D') result.Delete.Add(entryPath);
        }
        return result;
    }
}

public class PendingUpdate
{
    public List<string> Replace { get; } = new List<string>();

    public List<string> Delete { get; } = new List<string>();

    public void Deconstruct(out List<string> replace, out List<string> delete)
    {
        replace = Replace;
        delete = Delete;
    }
}
