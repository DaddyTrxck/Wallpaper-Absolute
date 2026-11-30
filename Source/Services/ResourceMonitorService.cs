using System;
using System.Diagnostics;
using System.Runtime.InteropServices;

namespace WallpaperStudio.Services
{
    internal sealed class ResourceSnapshot
    {
        public long TotalPhysicalBytes { get; set; }
        public long AvailablePhysicalBytes { get; set; }
        public long ProcessWorkingSetBytes { get; set; }
        public long ManagedBytes { get; set; }
        public double MemoryUsedPercent { get { return TotalPhysicalBytes <= 0 ? 0 : 100.0 * (TotalPhysicalBytes - AvailablePhysicalBytes) / TotalPhysicalBytes; } }
        public string Summary
        {
            get
            {
                return "System memory " + MemoryUsedPercent.ToString("0") + "% used · App " + Format(ProcessWorkingSetBytes) +
                    " · Available " + Format(AvailablePhysicalBytes);
            }
        }
        private static string Format(long bytes) { return (bytes / 1048576.0).ToString("0") + " MB"; }
    }

    internal static class ResourceMonitorService
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
        private sealed class MemoryStatusEx
        {
            public uint Length = (uint)Marshal.SizeOf(typeof(MemoryStatusEx));
            public uint MemoryLoad;
            public ulong TotalPhys;
            public ulong AvailPhys;
            public ulong TotalPageFile;
            public ulong AvailPageFile;
            public ulong TotalVirtual;
            public ulong AvailVirtual;
            public ulong AvailExtendedVirtual;
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Auto)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GlobalMemoryStatusEx([In, Out] MemoryStatusEx buffer);

        public static ResourceSnapshot Capture()
        {
            MemoryStatusEx memory = new MemoryStatusEx();
            if (!GlobalMemoryStatusEx(memory)) throw new InvalidOperationException("Windows could not report physical memory status.");
            using (Process process = Process.GetCurrentProcess())
            {
                process.Refresh();
                return new ResourceSnapshot
                {
                    TotalPhysicalBytes = checked((long)memory.TotalPhys),
                    AvailablePhysicalBytes = checked((long)memory.AvailPhys),
                    ProcessWorkingSetBytes = process.WorkingSet64,
                    ManagedBytes = GC.GetTotalMemory(false)
                };
            }
        }

        public static int RecommendedThumbnailMargin(ResourceSnapshot snapshot)
        {
            if (snapshot == null) return 8;
            if (snapshot.AvailablePhysicalBytes < 1024L * 1024L * 1024L) return 5;
            if (snapshot.AvailablePhysicalBytes < 2L * 1024L * 1024L * 1024L) return 8;
            if (snapshot.AvailablePhysicalBytes < 4L * 1024L * 1024L * 1024L) return 12;
            return 18;
        }
    }
}
