using System;
using System.Runtime.InteropServices;
using JoinFS.Install;
using Xunit;

namespace JoinFS.Tests.Install
{
    /// <summary>
    /// RunningMarker: the installer sees a running JoinFS the way Inno Setup's AppMutex looks for it,
    /// OpenMutex(SYNCHRONIZE) on each name (docs/installer/installer-plan.md §4.1).
    /// </summary>
    public class RunningMarkerTests
    {
        static string NewApp() => "JoinFS-Test-" + Guid.NewGuid().ToString("N");

        [Fact]
        public void Both_names_are_seen_as_Setup_looks_for_them()
        {
            string app = NewApp();

            Assert.Empty(RunningMarker.Hold(app));
            Assert.Equal([app + ".Running", @"Global\" + app + ".Running"], RunningMarker.Names(app));
            foreach (string name in RunningMarker.Names(app)) Assert.True(IsOpenable(name), name);
        }

        [Fact]
        public void A_second_instance_of_the_variant_holds_them_too()
        {
            string app = NewApp();
            RunningMarker.Hold(app);

            // the second CreateMutexEx opens the existing mutexes, asking only for what their descriptor grants
            Assert.Empty(RunningMarker.Hold(app));
        }

        [Fact]
        public void Another_variant_is_not_seen()
        {
            Assert.False(IsOpenable(NewApp() + ".Running"));
        }

        static bool IsOpenable(string name)
        {
            IntPtr handle = OpenMutexW(SYNCHRONIZE, false, name);
            if (handle == IntPtr.Zero) return false;
            CloseHandle(handle);
            return true;
        }

        const uint SYNCHRONIZE = 0x00100000;

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr OpenMutexW(uint desiredAccess, bool inheritHandle, string name);

        [DllImport("kernel32.dll")]
        static extern bool CloseHandle(IntPtr handle);
    }
}
