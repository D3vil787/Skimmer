using System.Text;

namespace Skimmer;

static class AtomicFile
{
    /// <summary>Writes *.tmp first and then replaces the target, so a half-written file is never left behind.</summary>
    public static void WriteAllText(string path, string text, Encoding encoding)
    {
        string dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        string tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                using (var writer = new StreamWriter(file, encoding, leaveOpen: true)) writer.Write(text);
                file.Flush(flushToDisk: true);
            }
            File.Move(tmp, path, overwrite: true);
        }
        finally
        {
            try { File.Delete(tmp); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
