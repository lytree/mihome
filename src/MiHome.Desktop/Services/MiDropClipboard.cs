using System.Runtime.InteropServices;
using System.Text;
using MiHome.Interconnect.MiDrop;

namespace MiHome.Desktop.Services;

/// <summary>
/// 本机剪贴板与 MiDrop 数据面之间的桥：读本机剪贴板 → <see cref="MiDropClipData"/>，
/// 或把对端内容写回本机剪贴板。
/// </summary>
/// <remarks>
/// 只处理两种最常见的载荷：<c>CF_UNICODETEXT</c>（subtype <c>text</c>）与
/// <c>CF_DIB</c>（subtype <c>image</c>）。其余格式（HTML / 文件列表等）不转发，
/// 避免把不确定的二进制内容塞进 MiDrop 的 <c>clipdata</c>。
/// <para>
/// 必须在有消息循环的 UI 线程调用：<c>OpenClipboard</c> 失败时直接返回，不做重试循环。
/// </para>
/// </remarks>
public static class MiDropClipboard
{
    private const uint CfDib = 8;
    private const uint CfUnicodeText = 13;
    private const uint GmemMoveable = 0x0042;

    /// <summary>读取本机剪贴板：优先文本，其次位图；没有可用格式时返回 <c>null</c>。</summary>
    public static MiDropClipData? Read()
    {
        if (!OpenClipboard(IntPtr.Zero))
        {
            return null;
        }

        try
        {
            var text = ReadText();
            if (text is not null)
            {
                return new MiDropClipData(Encoding.UTF8.GetBytes(text), "text");
            }

            var dib = ReadBytes(CfDib);
            return dib is null ? null : new MiDropClipData(dib, "image");
        }
        finally
        {
            CloseClipboard();
        }
    }

    /// <summary>把内容写回本机剪贴板；格式不支持时返回 <c>false</c>。</summary>
    public static bool Write(MiDropClipData clip)
    {
        if (clip.Bytes.Length == 0)
        {
            return false;
        }

        if (!OpenClipboard(IntPtr.Zero))
        {
            return false;
        }

        try
        {
            if (!EmptyClipboard())
            {
                return false;
            }

            return string.Equals(clip.Subtype, "text", StringComparison.OrdinalIgnoreCase)
                ? WriteText(Encoding.UTF8.GetString(clip.Bytes))
                : WriteBytes(CfDib, clip.Bytes);
        }
        finally
        {
            CloseClipboard();
        }
    }

    private static string? ReadText()
    {
        var handle = GetClipboardData(CfUnicodeText);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var text = Marshal.PtrToStringUni(pointer);
            return string.IsNullOrEmpty(text) ? null : text;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static byte[]? ReadBytes(uint format)
    {
        var handle = GetClipboardData(format);
        if (handle == IntPtr.Zero)
        {
            return null;
        }

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var size = GlobalSize(handle);
            if (size == 0)
            {
                return null;
            }

            var bytes = new byte[(int)size];
            Marshal.Copy(pointer, bytes, 0, bytes.Length);
            return bytes;
        }
        finally
        {
            GlobalUnlock(handle);
        }
    }

    private static bool WriteText(string text)
    {
        var characters = text.ToCharArray();
        var handle = GlobalAlloc(GmemMoveable, (uint)((characters.Length + 1) * sizeof(char)));
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            GlobalFree(handle);
            return false;
        }

        try
        {
            Marshal.Copy(characters, 0, pointer, characters.Length);
        }
        finally
        {
            GlobalUnlock(handle);
        }

        return SetClipboardData(CfUnicodeText, handle) != IntPtr.Zero;
    }

    private static bool WriteBytes(uint format, byte[] bytes)
    {
        var handle = GlobalAlloc(GmemMoveable, (uint)bytes.Length);
        if (handle == IntPtr.Zero)
        {
            return false;
        }

        var pointer = GlobalLock(handle);
        if (pointer == IntPtr.Zero)
        {
            GlobalFree(handle);
            return false;
        }

        try
        {
            Marshal.Copy(bytes, 0, pointer, bytes.Length);
        }
        finally
        {
            GlobalUnlock(handle);
        }

        return SetClipboardData(format, handle) != IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool OpenClipboard(IntPtr owner);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool CloseClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool EmptyClipboard();

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr GetClipboardData(uint format);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetClipboardData(uint format, IntPtr data);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalAlloc(uint flags, uint bytes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalLock(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalUnlock(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GlobalFree(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern uint GlobalSize(IntPtr handle);
}
