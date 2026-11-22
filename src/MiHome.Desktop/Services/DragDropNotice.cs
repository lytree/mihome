namespace MiHome.Desktop.Services;

/// <summary>
/// 拖放可用性判定：管理员权限下 Windows 的 UIPI 会把「资源管理器 → 提权进程」的拖放整片拦掉，
/// 连 <c>DragEnter</c> 都不会送到窗口，界面上表现就是「拖过去没反应」。
/// </summary>
/// <remarks>
/// 这个拦截是 Windows 的安全设计，没有可靠的绕过手段（放开 <c>WM_DROPFILES</c> 也拿不到 OLE 数据对象），
/// 所以只能在界面上把原因说清楚，让用户改用普通权限启动或点按钮选文件；
/// 文案与判定收在一处，概览卡片和互传页才不会各说一套。
/// </remarks>
internal static class DragDropNotice
{
    /// <summary>提权导致拖放不可用时给用户的说明（一句话，能直接放在卡片里）。</summary>
    public const string Blocked = "当前以管理员权限运行，系统会拦截拖拽；请用普通权限启动，或点下面的按钮选文件。";

    /// <summary>拖放区在被拦截时显示的占位文案。</summary>
    public const string BlockedPlaceholder = "拖拽不可用（管理员权限）";

    /// <summary>当前进程是否因为提权而收不到资源管理器的拖放。</summary>
    public static bool IsBlocked => ElevatedServiceRunner.IsElevated();
}
