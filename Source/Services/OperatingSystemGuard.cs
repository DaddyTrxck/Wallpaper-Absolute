using System;
using System.Runtime.InteropServices;

namespace WallpaperStudio.Services
{
    internal static class OperatingSystemGuard
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct OSVERSIONINFOEX
        {
            public uint dwOSVersionInfoSize;
            public uint dwMajorVersion;
            public uint dwMinorVersion;
            public uint dwBuildNumber;
            public uint dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
            public string szCSDVersion;
            public ushort wServicePackMajor;
            public ushort wServicePackMinor;
            public ushort wSuiteMask;
            public byte wProductType;
            public byte wReserved;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool GetVersionExW(ref OSVERSIONINFOEX versionInfo);

        public static bool IsSupported(out string reason)
        {
            reason = "Wallpaper Studio supports Windows 10 21H2/22H2 and Windows 11 desktop editions.";
            try
            {
                OSVERSIONINFOEX version = new OSVERSIONINFOEX();
                version.dwOSVersionInfoSize = (uint)Marshal.SizeOf(typeof(OSVERSIONINFOEX));
                version.szCSDVersion = string.Empty;
                bool versionRead = GetVersionExW(ref version);

                // VER_NT_WORKSTATION is 1. The application manifest identifies Windows 10/11 to the version API.
                bool supported = versionRead && version.dwMajorVersion == 10 && version.dwMinorVersion == 0 &&
                    version.wProductType == 1 && version.dwBuildNumber >= 19044 && version.dwBuildNumber < 30000;
                if (supported)
                {
                    reason = null;
                    return true;
                }
            }
            catch (Exception ex)
            {
                AppLogger.Error("Windows version detection failed.", ex);
            }
            return false;
        }
    }
}
