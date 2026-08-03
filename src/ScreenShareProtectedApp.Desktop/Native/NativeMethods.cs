using System.Runtime.InteropServices;

namespace ScreenShareProtectedApp.Desktop.Native;

internal static class NativeMethods
{
    internal const uint WDA_NONE = 0x00000000;
    internal const uint WDA_MONITOR = 0x00000001;
    internal const uint WDA_EXCLUDEFROMCAPTURE = 0x00000011;

    internal const uint GA_ROOT = 2;
    internal const int SM_REMOTESESSION = 0x1000;

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool SetWindowDisplayAffinity(nint hWnd, uint dwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool GetWindowDisplayAffinity(nint hWnd, out uint pdwAffinity);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindow(nint hWnd);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern nint GetAncestor(nint hWnd, uint gaFlags);

    [DllImport("kernel32.dll", SetLastError = true)]
    internal static extern uint GetLastError();

    [DllImport("user32.dll", SetLastError = false)]
    internal static extern int GetSystemMetrics(int nIndex);

    [DllImport("dwmapi.dll", SetLastError = false)]
    internal static extern int DwmIsCompositionEnabled([MarshalAs(UnmanagedType.Bool)] out bool enabled);

    [DllImport("ntdll.dll", SetLastError = false)]
    internal static extern int RtlGetVersion(ref RtlOsVersionInfoEx versionInfo);

    internal static bool TryGetRealVersion(out Version version)
    {
        var versionInfo = new RtlOsVersionInfoEx
        {
            dwOSVersionInfoSize = Marshal.SizeOf<RtlOsVersionInfoEx>()
        };

        var result = RtlGetVersion(ref versionInfo);
        if (result == 0)
        {
            version = new Version(
                (int)versionInfo.dwMajorVersion,
                (int)versionInfo.dwMinorVersion,
                (int)versionInfo.dwBuildNumber,
                0);
            return true;
        }

        version = Environment.OSVersion.Version;
        return false;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    internal struct RtlOsVersionInfoEx
    {
        public int dwOSVersionInfoSize;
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
}
