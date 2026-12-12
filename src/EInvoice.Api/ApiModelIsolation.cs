using System.Globalization;

// Large model processing runs in the API, so it needs a real host memory boundary.
internal static class ApiModelIsolation
{
    internal static bool HasBoundedLinuxMemory()
    {
        if (!OperatingSystem.IsLinux()) return false;
        return HasFiniteMemoryLimit("/proc/self/cgroup", "/sys/fs/cgroup");
    }

    internal static bool HasFiniteMemoryLimit(string membershipFile, string cgroupRoot)
    {
        try
        {
            var membership = File.ReadLines(membershipFile).SingleOrDefault(line => line.StartsWith("0::", StringComparison.Ordinal));
            if (membership is null) return false;
            var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(cgroupRoot));
            var directory = Path.GetFullPath(Path.Combine(root, membership[3..].TrimStart('/')));
            if (directory != root && !directory.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)) return false;
            while (true)
            {
                var limitFile = Path.Combine(directory, "memory.max");
                if (File.Exists(limitFile) && ulong.TryParse(File.ReadAllText(limitFile).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var limit) && limit > 0)
                    return true;
                if (directory == root) return false;
                directory = Path.GetDirectoryName(directory) ?? root;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        { return false; }
    }
}
