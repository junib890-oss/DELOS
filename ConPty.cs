using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Delos
{
    internal static class Native
    {
        public const int PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE = 0x00020016;
        public const uint EXTENDED_STARTUPINFO_PRESENT = 0x00080000;
        public const uint CREATE_UNICODE_ENVIRONMENT = 0x00000400;
        public const int HANDLE_FLAG_INHERIT = 0x1;
        public const int STARTF_USESTDHANDLES = 0x100;
        public const int SW_HIDE = 0;

        [StructLayout(LayoutKind.Sequential)]
        public struct COORD { public short X; public short Y; public COORD(short x, short y) { X = x; Y = y; } }

        [StructLayout(LayoutKind.Sequential)]
        public struct SECURITY_ATTRIBUTES { public int nLength; public IntPtr lpSecurityDescriptor; public int bInheritHandle; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFO
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow; public short cbReserved2; public IntPtr lpReserved2;
            public IntPtr hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        public struct STARTUPINFOEX
        {
            public STARTUPINFO StartupInfo;
            public IntPtr lpAttributeList;
        }

        [StructLayout(LayoutKind.Sequential)]
        public struct PROCESS_INFORMATION
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CreatePipe(out IntPtr hReadPipe, out IntPtr hWritePipe, ref SECURITY_ATTRIBUTES lpPipeAttributes, int nSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool SetHandleInformation(IntPtr hObject, int dwMask, int dwFlags);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern int CreatePseudoConsole(COORD size, IntPtr hInput, IntPtr hOutput, uint flags, out IntPtr phPC);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern int ResizePseudoConsole(IntPtr hPC, COORD size);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern void ClosePseudoConsole(IntPtr hPC);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool InitializeProcThreadAttributeList(IntPtr lpAttributeList, int dwAttributeCount, int dwFlags, ref IntPtr lpSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool UpdateProcThreadAttribute(IntPtr lpAttributeList, uint dwFlags, IntPtr attribute, IntPtr lpValue, IntPtr cbSize, IntPtr lpPreviousValue, IntPtr lpReturnSize);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern void DeleteProcThreadAttributeList(IntPtr lpAttributeList);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        public static extern bool CreateProcess(string lpApplicationName, StringBuilder lpCommandLine,
            IntPtr lpProcessAttributes, IntPtr lpThreadAttributes, bool bInheritHandles, uint dwCreationFlags,
            IntPtr lpEnvironment, string lpCurrentDirectory, ref STARTUPINFOEX lpStartupInfo,
            out PROCESS_INFORMATION lpProcessInformation);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern uint WaitForSingleObject(IntPtr hHandle, uint dwMilliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool TerminateProcess(IntPtr hProcess, uint uExitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool CloseHandle(IntPtr hObject);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern bool GetExitCodeProcess(IntPtr hProcess, out uint lpExitCode);

        [DllImport("user32.dll")]
        public static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        public static extern bool FlashWindowEx(ref FLASHWINFO pfwi);

        [DllImport("user32.dll")]
        public static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll")]
        public static extern bool ReleaseCapture();

        [StructLayout(LayoutKind.Sequential)]
        public struct FLASHWINFO { public int cbSize; public IntPtr hwnd; public int dwFlags; public int uCount; public int dwTimeout; }
    }

    /// <summary>Owns a real Windows pseudo console + shell process.</summary>
    public sealed class ConPtySession : IDisposable
    {
        IntPtr _hpc;
        IntPtr _hProcess;
        int _pid;
        SafeFileHandle _writeHandle;
        SafeFileHandle _readHandle;
        FileStream _input;
        FileStream _output;
        Thread _reader;
        volatile bool _disposed;
        readonly object _writeLock = new object();

        public event Action<byte[]> DataReceived;
        public event Action Exited;
        public int ProcessId { get { return _pid; } }
        public bool HasExited { get; private set; }

        public static ConPtySession Start(string commandline, string workingDirectory, int cols, int rows, string sessionId, string profileId)
        {
            ConPtySession s = new ConPtySession();
            s.StartInternal(commandline, workingDirectory, cols, rows, sessionId, profileId);
            return s;
        }

        void StartInternal(string commandline, string cwd, int cols, int rows, string sessionId, string profileId)
        {
            if (cols < 1) cols = 80;
            if (rows < 1) rows = 24;

            Native.SECURITY_ATTRIBUTES sa = new Native.SECURITY_ATTRIBUTES();
            sa.nLength = Marshal.SizeOf(typeof(Native.SECURITY_ATTRIBUTES));
            sa.bInheritHandle = 1;

            IntPtr inRead = IntPtr.Zero, inWrite = IntPtr.Zero, outRead = IntPtr.Zero, outWrite = IntPtr.Zero;
            if (!Native.CreatePipe(out inRead, out inWrite, ref sa, 0)) throw new IOException("CreatePipe failed: " + Marshal.GetLastWin32Error());
            if (!Native.CreatePipe(out outRead, out outWrite, ref sa, 0)) throw new IOException("CreatePipe failed: " + Marshal.GetLastWin32Error());
            Native.SetHandleInformation(inWrite, Native.HANDLE_FLAG_INHERIT, 0);
            Native.SetHandleInformation(outRead, Native.HANDLE_FLAG_INHERIT, 0);
            _writeHandle = new SafeFileHandle(inWrite, true);
            _readHandle = new SafeFileHandle(outRead, true);

            int hr = Native.CreatePseudoConsole(new Native.COORD((short)cols, (short)rows), inRead, outWrite, 0, out _hpc);
            if (hr != 0) throw new IOException("CreatePseudoConsole failed: 0x" + hr.ToString("X8"));

            IntPtr attrList = IntPtr.Zero, attrSize = IntPtr.Zero;
            Native.InitializeProcThreadAttributeList(IntPtr.Zero, 1, 0, ref attrSize);
            attrList = Marshal.AllocHGlobal(attrSize);
            if (!Native.InitializeProcThreadAttributeList(attrList, 1, 0, ref attrSize)) throw new IOException("AttributeList init failed");
            if (!Native.UpdateProcThreadAttribute(attrList, 0, (IntPtr)Native.PROC_THREAD_ATTRIBUTE_PSEUDOCONSOLE, _hpc, (IntPtr)IntPtr.Size, IntPtr.Zero, IntPtr.Zero))
                throw new IOException("UpdateProcThreadAttribute failed");

            Native.STARTUPINFOEX si = new Native.STARTUPINFOEX();
            si.StartupInfo.cb = Marshal.SizeOf(typeof(Native.STARTUPINFOEX));
            si.lpAttributeList = attrList;

            IntPtr env = BuildEnvironment(sessionId, profileId);
            Native.PROCESS_INFORMATION pi;
            StringBuilder cmd = new StringBuilder(commandline);
            bool ok = Native.CreateProcess(null, cmd, IntPtr.Zero, IntPtr.Zero, true,
                Native.EXTENDED_STARTUPINFO_PRESENT | Native.CREATE_UNICODE_ENVIRONMENT,
                env, string.IsNullOrEmpty(cwd) ? null : cwd, ref si, out pi);
            int err = Marshal.GetLastWin32Error();

            Marshal.FreeHGlobal(env);
            Native.DeleteProcThreadAttributeList(attrList);
            Marshal.FreeHGlobal(attrList);

            if (!ok)
            {
                Native.CloseHandle(inRead); Native.CloseHandle(outWrite);
                throw new IOException("CreateProcess failed: " + err);
            }

            _hProcess = pi.hProcess;
            _pid = pi.dwProcessId;
            Native.CloseHandle(pi.hThread);
            // conhost now owns these ends
            Native.CloseHandle(inRead);
            Native.CloseHandle(outWrite);

            _input = new FileStream(_writeHandle, FileAccess.Write, 8192);
            _output = new FileStream(_readHandle, FileAccess.Read, 16384);

            _reader = new Thread(ReadLoop);
            _reader.IsBackground = true;
            _reader.Name = "DELOS-ConPTY-" + _pid;
            _reader.Start();

            Thread waiter = new Thread(WaitLoop);
            waiter.IsBackground = true;
            waiter.Start();
        }

        void ReadLoop()
        {
            byte[] buf = new byte[16384];
            try
            {
                while (!_disposed)
                {
                    int n = _output.Read(buf, 0, buf.Length);
                    if (n <= 0) break;
                    byte[] chunk = new byte[n];
                    Buffer.BlockCopy(buf, 0, chunk, 0, n);
                    Action<byte[]> handler = DataReceived;
                    if (handler != null) { try { handler(chunk); } catch { } }
                }
            }
            catch { }
        }

        void WaitLoop()
        {
            try { Native.WaitForSingleObject(_hProcess, 0xFFFFFFFF); } catch { }
            HasExited = true;
            Action handler = Exited;
            if (handler != null) { try { handler(); } catch { } }
        }

        public void Write(byte[] data)
        {
            if (_disposed || _input == null || data == null || data.Length == 0) return;
            lock (_writeLock)
            {
                try { _input.Write(data, 0, data.Length); _input.Flush(); }
                catch { }
            }
        }

        public void Write(string text)
        {
            Write(Encoding.UTF8.GetBytes(text));
        }

        public void Resize(int cols, int rows)
        {
            if (_disposed || _hpc == IntPtr.Zero) return;
            if (cols < 1) cols = 1;
            if (rows < 1) rows = 1;
            try { Native.ResizePseudoConsole(_hpc, new Native.COORD((short)cols, (short)rows)); }
            catch { }
        }

        static IntPtr BuildEnvironment(string sessionId, string profileId)
        {
            Dictionary<string, string> env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (System.Collections.DictionaryEntry e in Environment.GetEnvironmentVariables())
                env[Convert.ToString(e.Key)] = Convert.ToString(e.Value);
            env["WT_SESSION"] = sessionId;
            env["WT_PROFILE_ID"] = profileId;
            env["TERM_PROGRAM"] = "DELOS";
            env["TERM_PROGRAM_VERSION"] = "1.0";
            env["COLORTERM"] = "truecolor";

            List<string> keys = new List<string>(env.Keys);
            keys.Sort(StringComparer.OrdinalIgnoreCase);
            StringBuilder sb = new StringBuilder();
            foreach (string k in keys) sb.Append(k).Append('=').Append(env[k]).Append('\0');
            sb.Append('\0');
            return Marshal.StringToHGlobalUni(sb.ToString());
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            try { if (_input != null) { _input.Flush(); _input.Dispose(); } } catch { }
            _input = null;
            try { if (_output != null) _output.Dispose(); } catch { }
            _output = null;
            try
            {
                if (_hpc != IntPtr.Zero) { Native.ClosePseudoConsole(_hpc); _hpc = IntPtr.Zero; }
            }
            catch { }
            try
            {
                if (_hProcess != IntPtr.Zero)
                {
                    uint code;
                    if (Native.GetExitCodeProcess(_hProcess, out code) && code == 259)
                        Native.TerminateProcess(_hProcess, 0);
                    Native.CloseHandle(_hProcess);
                    _hProcess = IntPtr.Zero;
                }
            }
            catch { }
            try { if (_writeHandle != null) _writeHandle.Dispose(); } catch { }
            try { if (_readHandle != null) _readHandle.Dispose(); } catch { }
            _writeHandle = null; _readHandle = null;
        }
    }
}
