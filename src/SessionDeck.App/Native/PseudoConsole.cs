using System.Collections;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace SessionDeck.App.Native;

/// <summary>A console process attached to a pseudoconsole (ConPTY) that we read from and write to.</summary>
internal sealed class PseudoConsole
{
    private const uint ExtendedStartupInfo = 0x00080000;
    private const uint UnicodeEnvironment = 0x00000400;
    private const int UseStdHandles = 0x00000100;
    private static readonly IntPtr PseudoConsoleAttribute = 0x00020016;

    private readonly object _gate = new();
    private readonly SafeProcessHandle _process;
    private IntPtr _console;

    public FileStream Input { get; }
    public FileStream Output { get; }
    public int ProcessId { get; }
    public Task<int> Exited { get; }

    private PseudoConsole(IntPtr console, SafeFileHandle input, SafeFileHandle output, SafeProcessHandle process, int pid)
    {
        _console = console;
        _process = process;
        ProcessId = pid;
        Input = new FileStream(input, FileAccess.Write, 0);
        Output = new FileStream(output, FileAccess.Read, 0);
        Exited = WaitForExit();
    }

    public static PseudoConsole Start(string commandLine, string folder, Func<string, bool> dropVariable,
        IReadOnlyDictionary<string, string> extraVariables, int columns, int rows)
    {
        Check(CreatePipe(out var childInput, out var input, IntPtr.Zero, 0));
        Check(CreatePipe(out var output, out var childOutput, IntPtr.Zero, 0));
        IntPtr console;
        using (childInput)
        using (childOutput)
            Marshal.ThrowExceptionForHR(ConptyCreatePseudoConsole(new Coord(columns, rows), childInput, childOutput, 0, out console));

        var attributes = IntPtr.Zero;
        var environment = IntPtr.Zero;
        try
        {
            nint size = 0;
            InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref size);
            attributes = Marshal.AllocHGlobal(size);
            Check(InitializeProcThreadAttributeList(attributes, 1, 0, ref size));
            Check(UpdateProcThreadAttribute(attributes, 0, PseudoConsoleAttribute, console, IntPtr.Size, IntPtr.Zero, IntPtr.Zero));
            environment = Marshal.StringToHGlobalUni(EnvironmentBlock(dropVariable, extraVariables));

            // UseStdHandles with null handles keeps the child from inheriting those of whoever launched the application.
            var startup = new StartupInfoEx { Size = Marshal.SizeOf<StartupInfoEx>(), Flags = UseStdHandles, Attributes = attributes };
            Check(CreateProcess(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, false,
                ExtendedStartupInfo | UnicodeEnvironment, environment, folder, ref startup, out var info));
            CloseHandle(info.Thread);
            return new PseudoConsole(console, input, output, new SafeProcessHandle(info.Process, true), info.ProcessId);
        }
        catch
        {
            ConptyClosePseudoConsole(console);
            input.Dispose();
            output.Dispose();
            throw;
        }
        finally
        {
            if (attributes != IntPtr.Zero)
            {
                DeleteProcThreadAttributeList(attributes);
                Marshal.FreeHGlobal(attributes);
            }
            Marshal.FreeHGlobal(environment);
        }
    }

    public void Resize(int columns, int rows)
    {
        lock (_gate)
            if (_console != IntPtr.Zero) ConptyResizePseudoConsole(_console, new Coord(columns, rows));
    }

    /// <summary>Closes the console, like closing a terminal window: the process is told and ends.</summary>
    public void CloseConsole()
    {
        IntPtr console;
        lock (_gate) (console, _console) = (_console, IntPtr.Zero);
        if (console != IntPtr.Zero) ConptyClosePseudoConsole(console);
    }

    public void Kill() => TerminateProcess(_process, 1);

    private Task<int> WaitForExit()
    {
        var done = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var wait = new ManualResetEvent(false) { SafeWaitHandle = new SafeWaitHandle(_process.DangerousGetHandle(), false) };
        ThreadPool.RegisterWaitForSingleObject(wait, (_, _) =>
        {
            GetExitCodeProcess(_process, out var code);
            done.TrySetResult(unchecked((int)code));
            wait.Dispose();
        }, null, Timeout.Infinite, true);
        return done.Task;
    }

    private static string EnvironmentBlock(Func<string, bool> drop, IReadOnlyDictionary<string, string> extra)
    {
        var variables = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (DictionaryEntry e in Environment.GetEnvironmentVariables())
            if (!drop((string)e.Key)) variables[(string)e.Key] = (string?)e.Value ?? "";
        foreach (var (key, value) in extra) variables[key] = value;
        return string.Concat(variables.Select(v => $"{v.Key}={v.Value}\0")) + "\0";
    }

    private static void Check(bool ok)
    {
        if (!ok) throw new Win32Exception();
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct Coord(int x, int y)
    {
        private readonly short _x = (short)Math.Clamp(x, 2, short.MaxValue);
        private readonly short _y = (short)Math.Clamp(y, 2, short.MaxValue);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct StartupInfoEx
    {
        public int Size;
        private readonly IntPtr _reserved, _desktop, _title;
        private readonly int _x, _y, _xSize, _ySize, _xChars, _yChars, _fill;
        public int Flags;
        private readonly short _showWindow, _reservedSize;
        private readonly IntPtr _reservedData, _stdInput, _stdOutput, _stdError;
        public IntPtr Attributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ProcessInfo
    {
        public IntPtr Process, Thread;
        public int ProcessId, ThreadId;
    }

    [DllImport("conpty.dll")]
    private static extern int ConptyCreatePseudoConsole(Coord size, SafeFileHandle input, SafeFileHandle output, uint flags, out IntPtr console);
    [DllImport("conpty.dll")]
    private static extern int ConptyResizePseudoConsole(IntPtr console, Coord size);
    [DllImport("conpty.dll")]
    private static extern void ConptyClosePseudoConsole(IntPtr console);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CreatePipe(out SafeFileHandle read, out SafeFileHandle write, IntPtr security, int size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool InitializeProcThreadAttributeList(IntPtr list, int count, int flags, ref nint size);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool UpdateProcThreadAttribute(IntPtr list, uint flags, IntPtr attribute, IntPtr value, nint size, IntPtr previous, IntPtr returnSize);
    [DllImport("kernel32.dll")]
    private static extern void DeleteProcThreadAttributeList(IntPtr list);
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, EntryPoint = "CreateProcessW")]
    private static extern bool CreateProcess(string? application, StringBuilder commandLine, IntPtr processSecurity, IntPtr threadSecurity,
        bool inheritHandles, uint flags, IntPtr environment, string folder, ref StartupInfoEx startup, out ProcessInfo info);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll")]
    private static extern bool GetExitCodeProcess(SafeProcessHandle process, out uint code);
    [DllImport("kernel32.dll")]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint code);
}
