using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using PCCare.Models;

namespace PCCare.Services;

public sealed class StorageAnalyzerService
{
    private const int TopFileLimit = 250;

    private static readonly string[] BlockedRoots = BuildBlockedRoots();

    private static readonly HashSet<string> BlockedFileNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "pagefile.sys",
        "hiberfil.sys",
        "swapfile.sys",
        "DumpStack.log",
        "DumpStack.log.tmp",
        "bootmgr",
        "BOOTNXT",
        "bootTel.dat"
    };

    public StorageScanResult Scan(
        string rootPath,
        IProgress<StorageScanProgress>? progress,
        CancellationToken cancellationToken)
    {
        var root = Normalize(rootPath);
        if (!Directory.Exists(root))
        {
            throw new DirectoryNotFoundException($"Folder not found: {root}");
        }

        var children = new List<FolderEntry>();
        var topFiles = new PriorityQueue<LargeFileEntry, long>();
        long scannedFiles = 0;
        long scannedBytes = 0;
        var lastReport = Stopwatch.StartNew();

        void Report(string currentPath, bool force = false)
        {
            if (progress is null || (!force && lastReport.ElapsedMilliseconds < 220))
            {
                return;
            }

            lastReport.Restart();
            progress.Report(new StorageScanProgress
            {
                FilesScanned = scannedFiles,
                BytesScanned = scannedBytes,
                CurrentPath = currentPath
            });
        }

        (long Size, long Files) ScanDirectory(string directory)
        {
            cancellationToken.ThrowIfCancellationRequested();

            long totalSize = 0;
            long totalFiles = 0;

            IEnumerable<string> entries;
            try
            {
                entries = Directory.EnumerateFileSystemEntries(directory, "*", new EnumerationOptions
                {
                    IgnoreInaccessible = true,
                    AttributesToSkip = FileAttributes.ReparsePoint,
                    RecurseSubdirectories = false,
                    ReturnSpecialDirectories = false
                });
            }
            catch
            {
                return (0, 0);
            }

            var isRoot = string.Equals(directory, root, StringComparison.OrdinalIgnoreCase);

            try
            {
                foreach (var entry in entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();

                    FileAttributes attributes;
                    try
                    {
                        attributes = File.GetAttributes(entry);
                    }
                    catch
                    {
                        continue;
                    }

                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                    {
                        continue;
                    }

                    if ((attributes & FileAttributes.Directory) != 0)
                    {
                        var child = ScanDirectory(entry);
                        totalSize += child.Size;
                        totalFiles += child.Files;

                        if (isRoot)
                        {
                            var name = Path.GetFileName(entry.TrimEnd(Path.DirectorySeparatorChar));
                            children.Add(new FolderEntry
                            {
                                Path = entry,
                                Name = string.IsNullOrWhiteSpace(name) ? entry : name,
                                SizeBytes = child.Size,
                                FileCount = child.Files
                            });
                        }

                        continue;
                    }

                    long length;
                    DateTime lastWrite;
                    try
                    {
                        var info = new FileInfo(entry);
                        if (!info.Exists)
                        {
                            continue;
                        }

                        length = info.Length;
                        lastWrite = info.LastWriteTime;
                    }
                    catch
                    {
                        continue;
                    }

                    totalSize += length;
                    totalFiles++;
                    scannedFiles++;
                    scannedBytes += length;

                    topFiles.Enqueue(new LargeFileEntry
                    {
                        Path = entry,
                        Name = Path.GetFileName(entry),
                        Folder = Path.GetDirectoryName(entry) ?? root,
                        SizeBytes = length,
                        LastWrite = lastWrite
                    }, length);

                    if (topFiles.Count > TopFileLimit)
                    {
                        topFiles.Dequeue();
                    }

                    Report(entry);
                }
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch
            {
                // One unreadable folder must not stop the whole scan.
            }

            return (totalSize, totalFiles);
        }

        var result = ScanDirectory(root);
        Report(root, force: true);

        var folders = children
            .Where(folder => folder.SizeBytes > 0)
            .OrderByDescending(folder => folder.SizeBytes)
            .ToList();

        foreach (var folder in folders)
        {
            folder.SharePercent = result.Size > 0 ? folder.SizeBytes * 100.0 / result.Size : 0;
        }

        var files = new List<LargeFileEntry>();
        while (topFiles.Count > 0)
        {
            files.Add(topFiles.Dequeue());
        }

        files = files
            .OrderByDescending(file => file.SizeBytes)
            .ToList();

        foreach (var file in files)
        {
            file.SharePercent = result.Size > 0 ? file.SizeBytes * 100.0 / result.Size : 0;
            file.IsProtected = IsProtectedPath(file.Path);
        }

        return new StorageScanResult
        {
            RootPath = root,
            Folders = folders,
            Files = files,
            TotalBytes = result.Size,
            FileCount = result.Files,
            CompletedAt = DateTime.Now
        };
    }

    public StorageDeleteResult MoveToRecycleBin(IReadOnlyList<string> paths, string scanRoot)
    {
        var eligible = FilterDeletable(paths, scanRoot, out var blocked);
        var lengths = SnapshotLengths(eligible);
        var error = (string?)null;

        if (eligible.Count > 0)
        {
            try
            {
                var operation = new SHFILEOPSTRUCT
                {
                    wFunc = FO_DELETE,
                    pFrom = string.Join('\0', eligible) + "\0\0",
                    fFlags = FOF_ALLOWUNDO | FOF_NOCONFIRMATION | FOF_SILENT | FOF_NOERRORUI
                };

                var code = SHFileOperation(ref operation);
                if (code != 0 || operation.fAnyOperationsAborted)
                {
                    error = "Windows could not move every file to the Recycle Bin.";
                }
            }
            catch (Exception ex)
            {
                error = ex.Message;
            }
        }

        return BuildResult(lengths, blocked, error);
    }

    public StorageDeleteResult DeletePermanently(IReadOnlyList<string> paths, string scanRoot)
    {
        var eligible = FilterDeletable(paths, scanRoot, out var blocked);
        var lengths = SnapshotLengths(eligible);
        var error = (string?)null;

        foreach (var path in eligible)
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex)
            {
                error ??= ex.Message;
            }
        }

        return BuildResult(lengths, blocked, error);
    }

    public static bool CanDelete(string path, string scanRoot)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);
            var root = Normalize(scanRoot);

            if (string.Equals(fullPath, root, StringComparison.OrdinalIgnoreCase) ||
                !IsWithin(fullPath, root))
            {
                return false;
            }

            if (IsProtectedPath(fullPath))
            {
                return false;
            }

            if (!File.Exists(fullPath))
            {
                return false;
            }

            var attributes = File.GetAttributes(fullPath);
            return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
        }
        catch
        {
            return false;
        }
    }

    public static bool IsProtectedPath(string path)
    {
        try
        {
            var fullPath = Path.GetFullPath(path);

            if (Path.GetFileName(fullPath) is { } name && BlockedFileNames.Contains(name))
            {
                return true;
            }

            if (fullPath.TrimEnd(Path.DirectorySeparatorChar).Length <= 2)
            {
                return true;
            }

            return BlockedRoots.Any(blocked => IsWithin(fullPath, blocked));
        }
        catch
        {
            return true;
        }
    }

    private static List<string> FilterDeletable(
        IReadOnlyList<string> paths,
        string scanRoot,
        out int blockedCount)
    {
        var eligible = new List<string>();
        blockedCount = 0;

        foreach (var path in paths)
        {
            if (CanDelete(path, scanRoot))
            {
                eligible.Add(Path.GetFullPath(path));
            }
            else
            {
                blockedCount++;
            }
        }

        return eligible;
    }

    private static Dictionary<string, long> SnapshotLengths(IEnumerable<string> paths)
    {
        var lengths = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

        foreach (var path in paths)
        {
            try
            {
                var info = new FileInfo(path);
                if (info.Exists)
                {
                    lengths[path] = info.Length;
                }
            }
            catch
            {
                // The file may disappear between confirmation and deletion.
            }
        }

        return lengths;
    }

    private static StorageDeleteResult BuildResult(
        Dictionary<string, long> lengths,
        int blockedCount,
        string? error)
    {
        long freed = 0;
        var deleted = 0;
        var failed = blockedCount;

        foreach (var (path, length) in lengths)
        {
            try
            {
                if (File.Exists(path))
                {
                    failed++;
                }
                else
                {
                    deleted++;
                    freed += length;
                }
            }
            catch
            {
                failed++;
            }
        }

        return new StorageDeleteResult
        {
            FreedBytes = freed,
            DeletedCount = deleted,
            FailedCount = failed,
            Error = error
        };
    }

    private static string Normalize(string path)
    {
        var full = Path.GetFullPath(path);
        var trimmed = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        // Keep the separator on drive roots: "C:" means the process working
        // directory on that drive, while "C:\" means the actual root.
        return trimmed.Length == 2 && trimmed[1] == ':'
            ? trimmed + Path.DirectorySeparatorChar
            : trimmed;
    }

    private static bool IsWithin(string path, string root)
    {
        var normalizedPath = Normalize(path);
        var normalizedRoot = Normalize(root);

        if (string.Equals(normalizedPath, normalizedRoot, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        return normalizedPath.StartsWith(
            normalizedRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
            StringComparison.OrdinalIgnoreCase);
    }

    private static string[] BuildBlockedRoots()
    {
        var roots = new List<string>();

        void Add(Environment.SpecialFolder folder)
        {
            var path = Environment.GetFolderPath(folder);
            if (!string.IsNullOrWhiteSpace(path))
            {
                roots.Add(Normalize(path));
            }
        }

        Add(Environment.SpecialFolder.Windows);
        Add(Environment.SpecialFolder.ProgramFiles);
        Add(Environment.SpecialFolder.ProgramFilesX86);
        Add(Environment.SpecialFolder.CommonApplicationData);
        Add(Environment.SpecialFolder.System);

        if (!string.IsNullOrWhiteSpace(AppContext.BaseDirectory))
        {
            roots.Add(Normalize(AppContext.BaseDirectory));
        }

        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady)
                {
                    continue;
                }

                var root = drive.RootDirectory.FullName;
                roots.Add(Normalize(Path.Combine(root, "System Volume Information")));
                roots.Add(Normalize(Path.Combine(root, "$Recycle.Bin")));
                roots.Add(Normalize(Path.Combine(root, "Recovery")));
                roots.Add(Normalize(Path.Combine(root, "$WinREAgent")));
                roots.Add(Normalize(Path.Combine(root, "Boot")));
                roots.Add(Normalize(Path.Combine(root, "EFI")));
            }
            catch
            {
                // A drive can disappear while roots are built.
            }
        }

        return roots.Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
    }

    private const uint FO_DELETE = 0x0003;
    private const ushort FOF_SILENT = 0x0004;
    private const ushort FOF_NOCONFIRMATION = 0x0010;
    private const ushort FOF_ALLOWUNDO = 0x0040;
    private const ushort FOF_NOERRORUI = 0x0400;

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SHFILEOPSTRUCT
    {
        public IntPtr hwnd;
        public uint wFunc;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string pFrom;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? pTo;
        public ushort fFlags;
        [MarshalAs(UnmanagedType.Bool)]
        public bool fAnyOperationsAborted;
        public IntPtr hNameMappings;
        [MarshalAs(UnmanagedType.LPWStr)]
        public string? lpszProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHFileOperation(ref SHFILEOPSTRUCT fileOp);
}
