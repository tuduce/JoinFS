#if !CONSOLE
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace JoinFS.Install
{
    /// <summary>
    /// Tells the installer that this variant is running: named mutexes it looks for (Inno Setup's AppMutex,
    /// docs/installer/installer-plan.md §4.1), held until the process ends. Both the session's own name and the Global\
    /// one, so a Setup in another session or elevated as another account sees it too. Anyone may wait on them (SYNCHRONIZE
    /// is all OpenMutex asks for); nobody else may change them. Every instance of the variant holds them, so they last
    /// until the last one exits.
    /// </summary>
    static class RunningMarker
    {
        /// <summary>The installer's AppMutex names for <paramref name="app"/> (the assembly name, e.g. "JoinFS-FS2024").</summary>
        public static string[] Names(string app) => [app + ".Running", @"Global\" + app + ".Running"];

        static readonly List<SafeWaitHandle> held = [];

        /// <summary>Creates or opens the mutexes; returns one line per name that failed, with its error (empty when all are held).</summary>
        public static List<string> Hold(string app)
        {
            List<string> failed = [];
            if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(EVERYONE_SYNCHRONIZE, SDDL_REVISION_1, out IntPtr descriptor, IntPtr.Zero))
            {
                int error = Marshal.GetLastPInvokeError();
                foreach (string name in Names(app)) failed.Add(name + " (error " + error + ")");
                return failed;
            }
            try
            {
                SECURITY_ATTRIBUTES attributes = new() { nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(), lpSecurityDescriptor = descriptor };
                foreach (string name in Names(app))
                {
                    // CreateMutexEx, not CreateMutex: opening one that another instance made asks only for SYNCHRONIZE,
                    // which the descriptor grants; CreateMutex would ask for full access and be refused
                    SafeWaitHandle handle = CreateMutexExW(ref attributes, name, 0, SYNCHRONIZE);
                    if (handle.IsInvalid) failed.Add(name + " (error " + Marshal.GetLastPInvokeError() + ")");
                    else lock (held) held.Add(handle);
                }
            }
            finally
            {
                LocalFree(descriptor);
            }
            return failed;
        }

        const string EVERYONE_SYNCHRONIZE = "D:(A;;0x00100000;;;WD)";
        const uint SDDL_REVISION_1 = 1;
        const uint SYNCHRONIZE = 0x00100000;

        [StructLayout(LayoutKind.Sequential)]
        struct SECURITY_ATTRIBUTES
        {
            public int nLength;
            public IntPtr lpSecurityDescriptor;
            public int bInheritHandle;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeWaitHandle CreateMutexExW(ref SECURITY_ATTRIBUTES attributes, string name, uint flags, uint desiredAccess);

        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(string sddl, uint revision, out IntPtr descriptor, IntPtr size);

        [DllImport("kernel32.dll")]
        static extern IntPtr LocalFree(IntPtr memory);
    }
}
#endif
