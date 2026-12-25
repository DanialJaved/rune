namespace Rune.Engine;

/// <summary>Publish only complete files. Stage on the destination volume so publication is a rename.</summary>
public static class StagedFile
{
    internal static string Create(string destination, Action<Stream> write)
    {
        string directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        string path = Path.Combine(directory, $"Rune-recovery-{Guid.NewGuid():N}.pdf");
        var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        try
        {
            using (stream)
            {
                write(stream);
                stream.Flush(flushToDisk: true);
            }
            return path;
        }
        catch
        {
            Discard(path);
            throw;
        }
    }

    public static void Write(string destination, Action<Stream> write)
    {
        string staged = Create(destination, write);
        try { File.Move(staged, destination, overwrite: true); }
        catch
        {
            Discard(staged);
            throw;
        }
    }

    internal static void Discard(string path)
    {
        try { File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
