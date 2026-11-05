namespace MiHome.Interconnect.Hosting;

/// <summary>
/// 原生投屏进程（<c>MiScreenShare.exe</c>）的标识常量。
/// <para>
/// 画面由该进程的**独立窗口**（标题「跨屏协作」）渲染；本应用不再做 HWND 嵌入，
/// 因此这里只需要进程名，用于在宿主目录里定位可执行文件。
/// </para>
/// </summary>
public static class MirrorProcess
{
    /// <summary>原生投屏进程名（不带 .exe）。</summary>
    public const string Name = "MiScreenShare";
}
