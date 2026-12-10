// Opens rule assets securely relative to a trusted directory.

using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace EInvoice.Validation;

// Resolve every component relative to an already opened directory. Checking attributes
// before File.OpenRead is insufficient: a directory can be replaced between calls.
internal static class SecureRuleFile
{

    [DllImport("libc", SetLastError = true, EntryPoint = "openat")]
    private static extern int OpenAt(int directory, [MarshalAs(UnmanagedType.LPUTF8Str)] string path, int flags);

    internal static FileStream Open(string root, string relativePath)
    {
        if (OperatingSystem.IsWindows())
            return OpenWindows(root, relativePath);
        if (!OperatingSystem.IsLinux() && !OperatingSystem.IsMacOS())
            throw new PlatformNotSupportedException("Secure rule package capture requires Linux, macOS or Windows.");
        var mac = OperatingSystem.IsMacOS();
        var directoryFlag = mac ? 0x100000 : 0x10000;
        var noFollow = mac ? 0x100 : 0x20000;
        var closeOnExec = mac ? 0x1000000 : 0x80000;
        var nonBlock = mac ? 4 : 0x800;
        var fullRoot = Path.GetFullPath(root);
        var rootSegments = fullRoot.Split('/', StringSplitOptions.RemoveEmptyEntries);
        var segments = relativePath.Split('/');
        if (Path.IsPathRooted(relativePath) || segments.Any(s => s is "" or "." or ".." || s.Contains('\\') || s.Contains(':') || s.Contains('\0')))
            throw new InvalidDataException("Invalid rule asset path");
        SafeFileHandle? directory = null;
        try
        {
            directory = OpenHandle(mac ? -2 : -100, "/", directoryFlag, noFollow, closeOnExec);
            foreach (var segment in rootSegments.Concat(segments.SkipLast(1)))
            {
                var next = OpenHandle(directory.DangerousGetHandle().ToInt32(), segment, directoryFlag, noFollow, closeOnExec);
                directory.Dispose();
                directory = next;
            }
            var file = OpenHandle(directory.DangerousGetHandle().ToInt32(), segments[^1], nonBlock, noFollow, closeOnExec);
            try
            {
                return new FileStream(file, FileAccess.Read);
            }
            catch { file.Dispose(); throw; }
        }
        finally { directory?.Dispose(); }
    }

    private static SafeFileHandle OpenHandle(int directory, string path, int flags, int noFollow, int closeOnExec)
    {
        var descriptor = OpenAt(directory, path, flags | noFollow | closeOnExec);
        if (descriptor < 0)
            throw new InvalidDataException("Cannot securely open rule package path", new Win32Exception(Marshal.GetLastPInvokeError()));
        return new SafeFileHandle((IntPtr)descriptor, ownsHandle: true);
    }
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateFileW(string path, uint access, uint share, IntPtr security,
     uint creation, uint flags, IntPtr template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GetFileType(SafeFileHandle file);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetFileInformationByHandleEx(SafeFileHandle file, int infoClass,
     out AttributeTagInfo info, uint size);
    [StructLayout(LayoutKind.Sequential)]
    private struct AttributeTagInfo
    {
        public uint Attributes; public uint ReparseTag;
    }

    private static FileStream OpenWindows(string root, string relativePath)
    {
        var parts = relativePath.Split('/');
        if (Path.IsPathRooted(relativePath) || parts.Any(s => s is "" or "." or ".." || s.EndsWith('.') || s.EndsWith(' ') || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
            throw new InvalidDataException("Invalid rule asset path");
        var fullRoot = Path.GetFullPath(root);
        // Win32 device/extended paths bypass ordinary normalization and can name
        // device objects rather than files. Limit capture to drive and UNC paths.
        if (fullRoot.StartsWith(@"\\?\", StringComparison.Ordinal) || fullRoot.StartsWith(@"\\.\", StringComparison.Ordinal))
            throw new InvalidDataException("Device paths are not supported for rule packages");
        var volume = Path.GetPathRoot(fullRoot) ?? throw new InvalidDataException("Invalid rule package root");
        var rootParts = fullRoot[volume.Length..].Split(Path.DirectorySeparatorChar, StringSplitOptions.RemoveEmptyEntries);
        var held = new List<SafeFileHandle>();
        try
        {
            var path = volume;
            held.Add(OpenWindowsHandle(path, false));
            foreach (var part in rootParts.Concat(parts.SkipLast(1)))
            {
                path = Path.Combine(path, part);
                held.Add(OpenWindowsHandle(path, false));
            }
            var file = OpenWindowsHandle(Path.Combine(path, parts[^1]), true);
            try
            {
                return new FileStream(file, FileAccess.Read);
            }
            catch { file.Dispose(); throw; }
        }
        finally { foreach (var handle in held) handle.Dispose(); }
    }

    private static SafeFileHandle OpenWindowsHandle(string path, bool file)
    {
        // Omitting FILE_SHARE_DELETE pins each directory name until its child is open.
        const uint shareReadWrite = 3, openExisting = 3, openReparsePoint = 0x00200000, backupSemantics = 0x02000000;
        var handle = CreateFileW(path, file ? 0x80000000u : 0x80u, shareReadWrite, IntPtr.Zero,
         openExisting, openReparsePoint | backupSemantics, IntPtr.Zero);
        if (handle.IsInvalid)
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new InvalidDataException("Cannot securely open rule package path", new Win32Exception(error));
        }
        if (!GetFileInformationByHandleEx(handle, 9, out var info, 8))
        {
            var error = Marshal.GetLastPInvokeError();
            handle.Dispose();
            throw new InvalidDataException("Cannot inspect rule package handle", new Win32Exception(error));
        }
        if ((info.Attributes & 0x400) != 0 || ((info.Attributes & 0x10) != 0) == file || (file && GetFileType(handle) != 1))
        {
            handle.Dispose();
            throw new InvalidDataException("Linked or invalid rule package path");
        }
        return handle;
    }

}
