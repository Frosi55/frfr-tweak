using System.IO;
using System.Security.Cryptography;
using FrFrTweak.Localization;

namespace FrFrTweak.Core;

public sealed class CleanStats
{
    public int Deleted;
    public int Skipped;
}

public static class FileOps
{
    private static readonly EnumerationOptions Recursive = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        AttributesToSkip = FileAttributes.ReparsePoint,
        ReturnSpecialDirectories = false
    };

    private static readonly EnumerationOptions Flat = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = true,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false
    };

    public static long Size(string path, DateTime? olderThan = null, CancellationToken token = default)
    {
        try
        {
            if (File.Exists(path))
            {
                var file = new FileInfo(path);
                return olderThan is null || file.LastWriteTime < olderThan ? file.Length : 0;
            }

            if (!Directory.Exists(path)) return 0;
            long total = 0;
            foreach (var file in new DirectoryInfo(path).EnumerateFiles("*", Recursive))
            {
                token.ThrowIfCancellationRequested();
                if (olderThan is null || file.LastWriteTime < olderThan) total += file.Length;
            }

            return total;
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            return 0;
        }
    }

    public static IEnumerable<FileInfo> Files(string path, bool recursive) =>
        Directory.Exists(path)
            ? new DirectoryInfo(path).EnumerateFiles("*", recursive ? Recursive : Flat)
            : [];

    public static void Clear(string path, DateTime? olderThan, CleanStats stats, CancellationToken token, bool removeRoot = false)
    {
        if (File.Exists(path))
        {
            DeleteFile(new FileInfo(path), olderThan, stats);
            return;
        }

        if (!Directory.Exists(path)) return;
        var root = new DirectoryInfo(path);
        if (root.Attributes.HasFlag(FileAttributes.ReparsePoint)) return;
        ClearDirectory(root, olderThan, stats, token);
        if (!removeRoot) return;
        try
        {
            if (!root.EnumerateFileSystemInfos().Any()) root.Delete();
        }
        catch
        {
        }
    }

    private static void ClearDirectory(DirectoryInfo directory, DateTime? olderThan, CleanStats stats, CancellationToken token)
    {
        List<FileSystemInfo> entries;
        try
        {
            entries = directory.EnumerateFileSystemInfos().ToList();
        }
        catch
        {
            stats.Skipped++;
            return;
        }

        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Attributes.HasFlag(FileAttributes.ReparsePoint)) continue;
            if (entry is DirectoryInfo child)
            {
                ClearDirectory(child, olderThan, stats, token);
                try
                {
                    if (!child.EnumerateFileSystemInfos().Any()) child.Delete();
                }
                catch
                {
                }
            }
            else if (entry is FileInfo file)
            {
                DeleteFile(file, olderThan, stats);
            }
        }
    }

    private static void DeleteFile(FileInfo file, DateTime? olderThan, CleanStats stats)
    {
        if (olderThan is not null && file.LastWriteTime >= olderThan) return;
        try
        {
            if (file.IsReadOnly) file.IsReadOnly = false;
            file.Delete();
            stats.Deleted++;
        }
        catch
        {
            stats.Skipped++;
        }
    }
}

public static class FileMover
{
    private const long HashLimit = 2L * 1024 * 1024 * 1024;

    public static void Move(string source, string destination, CancellationToken token)
    {
        var sourceInfo = new FileInfo(source);
        if (!sourceInfo.Exists) throw new FileNotFoundException(Loc.T("move.missing"), source);
        if (File.Exists(destination)) throw new IOException(Loc.F("move.exists", destination));
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);

        if (string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase))
        {
            File.Move(source, destination);
            return;
        }

        var partial = destination + ".frfrpart";
        try
        {
            using (var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20))
            using (var output = new FileStream(partial, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1 << 20))
            {
                input.CopyTo(output, 4 << 20);
            }

            File.SetLastWriteTime(partial, sourceInfo.LastWriteTime);
            token.ThrowIfCancellationRequested();
            File.Move(partial, destination);
        }
        catch
        {
            TryDelete(partial);
            throw;
        }

        var destinationInfo = new FileInfo(destination);
        var same = destinationInfo.Length == sourceInfo.Length &&
                   (sourceInfo.Length > HashLimit || Hash(source).SequenceEqual(Hash(destination)));
        if (!same)
        {
            TryDelete(destination);
            throw new IOException(Loc.T("move.mismatch"));
        }

        if (sourceInfo.IsReadOnly) sourceInfo.IsReadOnly = false;
        sourceInfo.Delete();
    }

    private static byte[] Hash(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 20);
        return SHA256.HashData(stream);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
        }
    }
}
