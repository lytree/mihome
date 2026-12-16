using System.IO;
using System.Runtime.InteropServices;

namespace MiHome.Desktop.Services;

/// <summary>
/// 非打包应用的系统通知需要「带 AppUserModelID 的开始菜单快捷方式」，
/// 否则 <c>ToastNotificationManager</c> 拿不到可用的通知通道。
/// </summary>
/// <remarks>
/// 只写一条指向本程序 exe 的快捷方式（与小米电脑管家自己做的完全同类）；
/// 已存在就跳过，不碰任何系统设置、不改注册表、不做通用清理。
/// 失败不影响主流程：<see cref="NotificationService"/> 会退回托盘气泡。
/// </remarks>
internal static class ToastRegistration
{
    /// <summary>本应用的 AppUserModelID（与快捷方式里写入的一致）。</summary>
    public const string AppUserModelId = "MiHome.NET.Desktop";

    private const string ShortcutName = "小米互联.lnk";

    private static bool _done;
    private static bool _processIdSet;

    /// <summary>
    /// 把进程 AppUserModelID 固定为 <see cref="AppUserModelId"/>。
    /// AwAUI 的 Win32 通知服务按进程 AUMID 调用 <c>CreateToastNotifierWithId</c>；
    /// 不设的话它会退回 <c>AppDomain.FriendlyName</c>，与快捷方式里注册的 AUMID 对不上，原生 Toast 会失败。
    /// </summary>
    public static void EnsureProcessAppUserModelId()
    {
        if (_processIdSet)
        {
            return;
        }

        try
        {
            var hr = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);
            if (hr == 0)
            {
                _processIdSet = true;
                return;
            }

            AppLog.Warn($"设置进程 AppUserModelID 失败：0x{hr:X8}");
        }
        catch (Exception ex)
        {
            AppLog.Warn($"设置进程 AppUserModelID 失败：{ex.Message}");
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(
        [MarshalAs(UnmanagedType.LPWStr)] string appId);

    /// <summary>保证开始菜单里有带 AUMID 的快捷方式；返回是否可用。</summary>
    public static bool Ensure()
    {
        if (_done)
        {
            return true;
        }

        var exe = Environment.ProcessPath;
        if (string.IsNullOrEmpty(exe))
        {
            return false;
        }

        var directory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            @"Microsoft\Windows\Start Menu\Programs");
        var shortcut = Path.Combine(directory, ShortcutName);

        try
        {
            if (File.Exists(shortcut))
            {
                _done = true;
                return true;
            }

            Directory.CreateDirectory(directory);
            WriteShortcut(shortcut, exe);
            _done = true;
            AppLog.Write($"已创建通知用快捷方式：{shortcut}");
            return true;
        }
        catch (Exception ex)
        {
            AppLog.Warn($"创建通知快捷方式失败（系统通知退回托盘气泡）：{ex.Message}");
            return false;
        }
    }

    private static void WriteShortcut(string path, string exe)
    {
        var link = (IShellLinkW)(object)new ShellLink();
        link.SetPath(exe);
        link.SetArguments(string.Empty);
        link.SetDescription("小米互联");
        link.SetIconLocation(exe, 0);

        var store = (IPropertyStore)link;
        var key = PKEY_AppUserModel_ID;
        var value = new PropVariant { VariantType = 31 /* VT_LPWSTR */, PointerValue = Marshal.StringToCoTaskMemUni(AppUserModelId) };
        try
        {
            store.SetValue(ref key, ref value);
            store.Commit();
        }
        finally
        {
            Marshal.FreeCoTaskMem(value.PointerValue);
        }

        ((IPersistFile)link).Save(path, true);
    }

    private static readonly PropertyKey PKEY_AppUserModel_ID = new()
    {
        FormatId = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"),
        PropertyId = 5,
    };

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropVariant
    {
        public ushort VariantType;
        public ushort Reserved1;
        public ushort Reserved2;
        public ushort Reserved3;
        public nint PointerValue;
        public int PointerHigh;
    }

    [ComImport]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszFile, int cch, nint pfd, uint fFlags);
        void GetIDList(out nint ppidl);
        void SetIDList(nint pidl);
        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszName, int cch);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszDir, int cch);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszArgs, int cch);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
        void GetHotkey(out short pwHotkey);
        void SetHotkey(short wHotkey);
        void GetShowCmd(out int piShowCmd);
        void SetShowCmd(int iShowCmd);
        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] System.Text.StringBuilder pszIconPath, int cch, out int piIcon);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
        void Resolve(nint hwnd, uint fFlags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint cProps);
        void GetAt(uint iProp, out PropertyKey pkey);
        void GetValue(ref PropertyKey key, out PropVariant pv);
        void SetValue(ref PropertyKey key, ref PropVariant pv);
        void Commit();
    }

    [ComImport]
    [Guid("0000010b-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid pClassID);
        [PreserveSig]
        int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
        void Save([MarshalAs(UnmanagedType.LPWStr)] string? pszFileName, [MarshalAs(UnmanagedType.Bool)] bool fRemember);
        void SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
        void GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
    }

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private sealed class ShellLink
    {
    }
}
