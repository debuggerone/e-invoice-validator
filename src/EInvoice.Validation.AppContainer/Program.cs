// Starts a validation worker inside a Windows AppContainer.

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;

if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
if (args.Length < 4 || !args[0].StartsWith("S-1-15-2-", StringComparison.Ordinal) || !Path.IsPathFullyQualified(args[1]) || args[2] != "--" || !Path.IsPathFullyQualified(args[3]))
    throw new ArgumentException("Expected AppContainer SID, working directory, --, and absolute worker executable.");
// The parent assigns this supervisor to the Job Object before sending a byte.
// Its child therefore inherits the job before executing any worker code.
var input = Console.OpenStandardInput();
var first = input.ReadByte();
if (first < 0) throw new InvalidDataException("Missing worker request");
using var child = AppContainerProcess.Start(args[0], args[1], args[3], args.Skip(4).ToArray());
await using (var pipe = new FileStream(child.Input, FileAccess.Write, 4096, false))
{
    await pipe.WriteAsync(new byte[] { (byte)first });
    await input.CopyToAsync(pipe);
}
child.Wait();
return child.ExitCode;

internal sealed class AppContainerProcess : IDisposable
{
    const uint ExtendedStartup = 0x00080000, CreateNoWindow = 0x08000000, UnicodeEnvironment = 0x00000400, StartUseStdHandles = 0x100;
    const int StdOut = -11, StdErr = -12;
    const uint DuplicateSameAccess = 2;
    static readonly IntPtr SecurityCapabilitiesAttribute = (IntPtr)0x00020009;
    static readonly IntPtr HandleListAttribute = (IntPtr)0x00020002;
    [StructLayout(LayoutKind.Sequential)]
    struct SecurityAttributes
    {
        public int Length; public IntPtr SecurityDescriptor; [MarshalAs(UnmanagedType.Bool)] public bool InheritHandle;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct SecurityCapabilities
    {
        public IntPtr AppContainerSid, Capabilities; public uint CapabilityCount, Reserved;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct StartupInfo
    {
        public int Size; public string? Reserved, Desktop, Title; public uint X, Y, XSize, YSize, XCountChars, YCountChars, FillAttribute, Flags;
        public ushort ShowWindow, Reserved2; public IntPtr ReservedPtr, StdInput, StdOutput, StdError;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct StartupInfoEx
    {
        public StartupInfo Startup; public IntPtr Attributes;
    }
    [StructLayout(LayoutKind.Sequential)]
    struct ProcessInfo
    {
        public IntPtr Process, Thread; public uint ProcessId, ThreadId;
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool ConvertStringSidToSid(string sid, out IntPtr result);
    [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr ptr);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref IntPtr size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, IntPtr size, IntPtr previous, IntPtr returned);
    [DllImport("kernel32.dll")] static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CreatePipe(out IntPtr read, out IntPtr write, ref SecurityAttributes attributes, uint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool SetHandleInformation(IntPtr handle, uint mask, uint flags);
    [DllImport("kernel32.dll")] static extern IntPtr GetStdHandle(int handle);
    [DllImport("kernel32.dll")] static extern IntPtr GetCurrentProcess();
    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool DuplicateHandle(IntPtr sourceProcess, IntPtr source, IntPtr targetProcess, out IntPtr target, uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint options);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    static extern bool CreateProcess(string application, StringBuilder command, IntPtr processAttributes, IntPtr threadAttributes,
     [MarshalAs(UnmanagedType.Bool)] bool inherit, uint flags, IntPtr environment, string? directory, ref StartupInfoEx startup, out ProcessInfo process);
    [DllImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForSingleObject(IntPtr handle, uint milliseconds);
    [DllImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)] static extern bool GetExitCodeProcess(IntPtr process, out uint code);
    static void Require(bool ok, [System.Runtime.CompilerServices.CallerArgumentExpression("ok")] string? expression = null)
    {
        if (!ok)
        {
            var error = Marshal.GetLastWin32Error();
            var operation = expression?.Split('(')[0] ?? "unknown";
            throw new Win32Exception(error, "Native operation: " + operation);
        }
    }
    static string Quote(string value)
    {
        var result = new StringBuilder("\"");
        var slashes = 0;
        foreach (char c in value)
        {
            if (c == '\\')
            {
                slashes++;
                continue;
            }
            if (c == '\"')
            {
                result.Append('\\', slashes * 2 + 1).Append(c);
                slashes = 0;
                continue;
            }
            result.Append('\\', slashes).Append(c);
            slashes = 0;
        }
        return result.Append('\\', slashes * 2).Append('\"').ToString();
    }
    readonly IntPtr process;
    public Microsoft.Win32.SafeHandles.SafeFileHandle Input
    {
        get;
    }
    public int ExitCode
    {
        get; private set;
    }
    AppContainerProcess(IntPtr process, IntPtr write)
    {
        this.process = process;
        Input = new(write, true);
    }
    public static AppContainerProcess Start(string sidText, string workingDirectory, string executable, string[] arguments)
    {
        IntPtr sid = IntPtr.Zero, list = IntPtr.Zero, caps = IntPtr.Zero, handles = IntPtr.Zero, environment = IntPtr.Zero, read = IntPtr.Zero, write = IntPtr.Zero, stdout = IntPtr.Zero, stderr = IntPtr.Zero;
        bool initialized = false;
        try
        {
            Require(ConvertStringSidToSid(sidText, out sid));
            var attrs = new SecurityAttributes { Length = Marshal.SizeOf<SecurityAttributes>(), InheritHandle = true };
            Require(CreatePipe(out read, out write, ref attrs, 0));
            Require(SetHandleInformation(write, 1, 0));
            var current = GetCurrentProcess();
            Require(DuplicateHandle(current, GetStdHandle(StdOut), current, out stdout, 0, true, DuplicateSameAccess));
            Require(DuplicateHandle(current, GetStdHandle(StdErr), current, out stderr, 0, true, DuplicateSameAccess));
            IntPtr size = IntPtr.Zero;
            InitializeProcThreadAttributeList(IntPtr.Zero, 2, 0, ref size);
            if (size == IntPtr.Zero)
                throw new Win32Exception(Marshal.GetLastWin32Error());
            list = Marshal.AllocHGlobal(size);
            Require(InitializeProcThreadAttributeList(list, 2, 0, ref size));
            initialized = true;
            caps = Marshal.AllocHGlobal(Marshal.SizeOf<SecurityCapabilities>());
            Marshal.StructureToPtr(new SecurityCapabilities { AppContainerSid = sid }, caps, false);
            Require(UpdateProcThreadAttribute(list, 0, SecurityCapabilitiesAttribute, caps, (IntPtr)Marshal.SizeOf<SecurityCapabilities>(), IntPtr.Zero, IntPtr.Zero));
            handles = Marshal.AllocHGlobal(IntPtr.Size * 3);
            Marshal.WriteIntPtr(handles, 0, read);
            Marshal.WriteIntPtr(handles, IntPtr.Size, stdout);
            Marshal.WriteIntPtr(handles, IntPtr.Size * 2, stderr);
            Require(UpdateProcThreadAttribute(list, 0, HandleListAttribute, handles, (IntPtr)(IntPtr.Size * 3), IntPtr.Zero, IntPtr.Zero));
            var startup = new StartupInfoEx { Startup = new StartupInfo { Size = Marshal.SizeOf<StartupInfoEx>(), Flags = StartUseStdHandles, StdInput = read, StdOutput = stdout, StdError = stderr }, Attributes = list };
            var command = new StringBuilder(Quote(executable));
            foreach (var argument in arguments)
                command.Append(' ').Append(Quote(argument));
            // AppContainer creation may otherwise redirect TEMP/TMP to the shared profile.
            // Supply a sorted, explicit Unicode environment for the child, containing only
            // the paths and CLR cap that the trusted host supplied for this request.
            var names = new[] { "DOTNET_GCHeapHardLimit", "DOTNET_ROOT", "EINVOICE_WORKER_SCRATCH", "EINVOICE_PREWARM_RULES", "EINVOICE_WORKER_RULE_TRUST_REQUIRED", "EINVOICE_WORKER_RULE_PUBLIC_KEY", "EINVOICE_WORKER_RULE_SIGNATURE", "LOCALAPPDATA", "SystemRoot", "TEMP", "TMP" };
            var entries = names.Select(name => (Name: name, Value: Environment.GetEnvironmentVariable(name)))
             .Where(pair => pair.Value is not null).OrderBy(pair => pair.Name, StringComparer.OrdinalIgnoreCase)
             .Select(pair => pair.Name + "=" + pair.Value);
            environment = Marshal.StringToHGlobalUni(string.Join('\0', entries) + "\0\0");
            Require(CreateProcess(executable, command, IntPtr.Zero, IntPtr.Zero, true, ExtendedStartup | CreateNoWindow | UnicodeEnvironment, environment, workingDirectory, ref startup, out var child));
            CloseHandle(child.Thread);
            var result = new AppContainerProcess(child.Process, write);
            write = IntPtr.Zero;
            return result;
        }
        finally
        {
            if (read != IntPtr.Zero)
                CloseHandle(read);
            if (write != IntPtr.Zero)
                CloseHandle(write);
            if (stdout != IntPtr.Zero)
                CloseHandle(stdout);
            if (stderr != IntPtr.Zero)
                CloseHandle(stderr);
            if (initialized)
                DeleteProcThreadAttributeList(list);
            if (list != IntPtr.Zero)
                Marshal.FreeHGlobal(list);
            if (caps != IntPtr.Zero)
                Marshal.FreeHGlobal(caps);
            if (handles != IntPtr.Zero)
                Marshal.FreeHGlobal(handles);
            if (environment != IntPtr.Zero)
                Marshal.FreeHGlobal(environment);
            if (sid != IntPtr.Zero)
                LocalFree(sid);
        }
    }
    public void Wait()
    {
        if (WaitForSingleObject(process, uint.MaxValue) != 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        Require(GetExitCodeProcess(process, out var code));
        ExitCode = unchecked((int)code);
    }
    public void Dispose()
    {
        Input.Dispose();
        CloseHandle(process);
    }
}
