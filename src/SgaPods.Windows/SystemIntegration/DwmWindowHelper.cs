using System.Runtime.InteropServices;

namespace SgaPods.Windows.SystemIntegration;

public static class DwmWindowHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaWindowCornerPreference = 33;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmwcpRound = 2;
    private const int DwmsbtMainWindow = 2;

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int LeftWidth;
        public int RightWidth;
        public int TopHeight;
        public int BottomHeight;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins pMarInset);

    public static void ApplyWindowChrome(IntPtr hwnd, bool darkMode, bool roundedCorners = true)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        try
        {
            int dark = darkMode ? 1 : 0;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

            if (roundedCorners)
            {
                int round = DwmwcpRound;
                _ = DwmSetWindowAttribute(hwnd, DwmwaWindowCornerPreference, ref round, sizeof(int));
            }
        }
        catch
        {
            // Older Windows builds ignore newer DWM attributes gracefully
        }
    }

    public static bool TryEnableMica(IntPtr hwnd, bool darkMode)
    {
        if (hwnd == IntPtr.Zero || Environment.OSVersion.Version.Build < 22621)
        {
            return false;
        }

        try
        {
            ApplyWindowChrome(hwnd, darkMode, roundedCorners: true);

            var margins = new Margins
            {
                LeftWidth = -1,
                RightWidth = -1,
                TopHeight = -1,
                BottomHeight = -1
            };
            _ = DwmExtendFrameIntoClientArea(hwnd, ref margins);

            int backdrop = DwmsbtMainWindow;
            return DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int)) == 0;
        }
        catch
        {
            return false;
        }
    }

    public static void ApplyPopupBorder(IntPtr hwnd, bool darkMode)
    {
        if (hwnd == IntPtr.Zero || Environment.OSVersion.Version.Build < 22000)
        {
            return;
        }

        try
        {
            ApplyWindowChrome(hwnd, darkMode, roundedCorners: true);
            // COLORREF is 0x00BBGGRR
            int colorRef = darkMode ? 0x00473934 : 0x00ECE3DD;
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref colorRef, sizeof(int));
        }
        catch
        {
            // Ignore on unsupported builds
        }
    }
}
