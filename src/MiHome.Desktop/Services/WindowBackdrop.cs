using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MiHome.Desktop.Services;

/// <summary>
/// 给无边框窗口铺系统亚克力底板（控制中心浮层用）。
/// </summary>
/// <remarks>
/// WPF 自己做不出「毛玻璃」：<c>AllowsTransparency</c> 的分层窗口拿不到 DWM 底板，
/// 半透明色叠上去只会把桌面原样透出来。这里改成普通窗口 + 透明背景，
/// 让 DWM 在窗口后面画底板：Win11 22H2+ 用系统底板（亚克力），
/// 更早的系统退回 <c>SetWindowCompositionAttribute</c> 的 AccentPolicy 模糊。
/// 两者都不可用时保持透明背景，半透明叠层仍是一块深色玻璃，不影响可读性。
/// </remarks>
internal static class WindowBackdrop
{
    private const int DwmUseImmersiveDarkMode = 20;
    private const int DwmWindowCornerPreference = 33;
    private const int DwmSystemBackdropType = 38;
    private const int DwmCornerRound = 2;
    private const int DwmBackdropTransient = 3;
    private const int WcaAccentPolicy = 19;
    private const int AccentEnableAcrylicBlurBehind = 4;

    /// <summary>套一层亚克力底板；<paramref name="dark"/> 决定底板与圆角的明暗。</summary>
    public static void Apply(Window window, bool dark)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (handle == IntPtr.Zero)
        {
            return;
        }

        var useDark = dark ? 1 : 0;
        _ = DwmSetWindowAttribute(handle, DwmUseImmersiveDarkMode, ref useDark, sizeof(int));

        // 直角裁切交给 DWM：内容自己的圆角 12 仍是主视觉，DWM 只去掉窗口外框的直角
        var corner = DwmCornerRound;
        _ = DwmSetWindowAttribute(handle, DwmWindowCornerPreference, ref corner, sizeof(int));

        var backdrop = DwmBackdropTransient;
        if (DwmSetWindowAttribute(handle, DwmSystemBackdropType, ref backdrop, sizeof(int)) == 0)
        {
            return;
        }

        // Win10 1803+：AccentPolicy 亚克力模糊（GradientColor 是 0xAABBGGRR）
        var accent = new AccentPolicy
        {
            AccentState = AccentEnableAcrylicBlurBehind,
            AccentFlags = 2,
            GradientColor = dark ? unchecked((int)0x99000000) : unchecked((int)0xB3FFFFFF),
        };

        var size = Marshal.SizeOf<AccentPolicy>();
        var buffer = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(accent, buffer, false);
            var data = new WindowCompositionAttributeData
            {
                Attribute = WcaAccentPolicy,
                Data = buffer,
                SizeOfData = size,
            };
            _ = SetWindowCompositionAttribute(handle, ref data);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public int GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowCompositionAttributeData
    {
        public int Attribute;
        public IntPtr Data;
        public int SizeOfData;
    }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("user32.dll")]
    private static extern int SetWindowCompositionAttribute(IntPtr hwnd, ref WindowCompositionAttributeData data);
}
