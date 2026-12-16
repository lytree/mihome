using AwAUI.Svg;

namespace MiHome.Desktop.Services;

/// <summary>
/// 自绘线性图标（24×24，<c>currentColor</c> 描边）：随文字 / 菜单项颜色变化，
/// 不依赖外部字体或图片，深浅色主题共用一套。
/// </summary>
public static class LineIcons
{
    private static SvgDocument Make(string inner)
        => SvgDocument.Parse(
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"24\" height=\"24\" viewBox=\"0 0 24 24\" fill=\"none\" "
            + "stroke=\"currentColor\" stroke-width=\"1.5\" stroke-linecap=\"round\" stroke-linejoin=\"round\">"
            + inner + "</svg>");

    private static SvgDocument? _home;
    private static SvgDocument? _transfer;
    private static SvgDocument? _screen;
    private static SvgDocument? _clipboard;
    private static SvgDocument? _environment;
    private static SvgDocument? _bell;
    private static SvgDocument? _log;
    private static SvgDocument? _settings;
    private static SvgDocument? _copy;
    private static SvgDocument? _external;
    private static SvgDocument? _logout;
    private static SvgDocument? _chevronRight;
    private static SvgDocument? _chevronDown;
    private static SvgDocument? _refresh;
    private static SvgDocument? _plus;
    private static SvgDocument? _check;
    private static SvgDocument? _close;
    private static SvgDocument? _minimize;
    private static SvgDocument? _maximize;
    private static SvgDocument? _restore;
    private static SvgDocument? _trash;
    private static SvgDocument? _folder;
    private static SvgDocument? _edit;
    private static SvgDocument? _arrowLeft;
    private static SvgDocument? _info;
    private static SvgDocument? _warning;
    private static SvgDocument? _search;
    private static SvgDocument? _send;
    private static SvgDocument? _device;
    private static SvgDocument? _file;
    private static SvgDocument? _image;
    private static SvgDocument? _stop;

    public static SvgDocument Home => _home ??= Make(
        "<path d=\"M3 10.5 12 3l9 7.5\"/><path d=\"M5 9.5V20h14V9.5\"/><path d=\"M9.5 20v-6h5v6\"/>");

    public static SvgDocument Transfer => _transfer ??= Make(
        "<path d=\"M7 4 3 8l4 4\"/><path d=\"M3 8h14\"/><path d=\"M17 12l4 4-4 4\"/><path d=\"M21 16H7\"/>");

    public static SvgDocument Screen => _screen ??= Make(
        "<rect x=\"2.5\" y=\"4\" width=\"19\" height=\"13\" rx=\"2\"/><path d=\"M8 21h8\"/><path d=\"M12 17v4\"/>");

    public static SvgDocument Clipboard => _clipboard ??= Make(
        "<rect x=\"5\" y=\"4\" width=\"14\" height=\"17\" rx=\"2\"/><path d=\"M9 4.5V3h6v1.5\"/><path d=\"M9 10h6\"/><path d=\"M9 14h6\"/><path d=\"M9 18h4\"/>");

    public static SvgDocument Environment => _environment ??= Make(
        "<rect x=\"5\" y=\"5\" width=\"14\" height=\"14\" rx=\"2\"/><rect x=\"9\" y=\"9\" width=\"6\" height=\"6\" rx=\"1\"/>"
        + "<path d=\"M9 2v3\"/><path d=\"M15 2v3\"/><path d=\"M9 19v3\"/><path d=\"M15 19v3\"/><path d=\"M2 9h3\"/><path d=\"M2 15h3\"/><path d=\"M19 9h3\"/><path d=\"M19 15h3\"/>");

    public static SvgDocument Bell => _bell ??= Make(
        "<path d=\"M6 9a6 6 0 0 1 12 0c0 5 2 6 2 6H4s2-1 2-6Z\"/><path d=\"M10 19a2 2 0 0 0 4 0\"/>");

    public static SvgDocument Log => _log ??= Make(
        "<path d=\"M6 3h9l4 4v14H6z\"/><path d=\"M14 3v5h5\"/><path d=\"M9 12h6\"/><path d=\"M9 16h6\"/><path d=\"M9 8h2\"/>");

    public static SvgDocument Settings => _settings ??= Make(
        "<circle cx=\"12\" cy=\"12\" r=\"3\"/><path d=\"M12 2.8v2.4\"/><path d=\"M12 18.8v2.4\"/>"
        + "<path d=\"M4.5 6.2l2 1.4\"/><path d=\"M17.5 16.4l2 1.4\"/><path d=\"M2.8 12h2.4\"/>"
        + "<path d=\"M18.8 12h2.4\"/><path d=\"M4.5 17.8l2-1.4\"/><path d=\"M17.5 7.6l2-1.4\"/>"
        + "<circle cx=\"12\" cy=\"12\" r=\"7\"/>");

    public static SvgDocument Copy => _copy ??= Make(
        "<rect x=\"9\" y=\"9\" width=\"11\" height=\"11\" rx=\"2\"/><path d=\"M5 15H4a1 1 0 0 1-1-1V5a2 2 0 0 1 2-2h9a1 1 0 0 1 1 1v1\"/>");

    public static SvgDocument External => _external ??= Make(
        "<path d=\"M14 4h6v6\"/><path d=\"M20 4 11 13\"/><path d=\"M18 14v4a2 2 0 0 1-2 2H6a2 2 0 0 1-2-2V8a2 2 0 0 1 2-2h4\"/>");

    public static SvgDocument Logout => _logout ??= Make(
        "<path d=\"M10 4H6a2 2 0 0 0-2 2v12a2 2 0 0 0 2 2h4\"/><path d=\"M15 8l4 4-4 4\"/><path d=\"M19 12H9\"/>");

    public static SvgDocument ChevronRight => _chevronRight ??= Make("<path d=\"m9 5 7 7-7 7\"/>");

    public static SvgDocument ChevronDown => _chevronDown ??= Make("<path d=\"m5 9 7 7 7-7\"/>");

    public static SvgDocument Refresh => _refresh ??= Make(
        "<path d=\"M20 11a8 8 0 0 0-14.3-4.9L4 8\"/><path d=\"M4 4v4h4\"/><path d=\"M4 13a8 8 0 0 0 14.3 4.9L20 16\"/><path d=\"M20 20v-4h-4\"/>");

    public static SvgDocument Plus => _plus ??= Make("<path d=\"M12 5v14\"/><path d=\"M5 12h14\"/>");

    public static SvgDocument Check => _check ??= Make("<path d=\"m5 12.5 4.5 4.5L19 7.5\"/>");

    public static SvgDocument Close => _close ??= Make("<path d=\"M6 6l12 12\"/><path d=\"M18 6 6 18\"/>");

    public static SvgDocument Minimize => _minimize ??= Make("<path d=\"M5 12h14\"/>");

    public static SvgDocument Maximize => _maximize ??= Make("<rect x=\"5\" y=\"5\" width=\"14\" height=\"14\" rx=\"1\"/>");

    public static SvgDocument Restore => _restore ??= Make(
        "<rect x=\"4\" y=\"8\" width=\"12\" height=\"12\" rx=\"1\"/><path d=\"M8 8V4h12v12h-4\"/>");

    public static SvgDocument Trash => _trash ??= Make(
        "<path d=\"M4 7h16\"/><path d=\"M9 7V4h6v3\"/><path d=\"M6 7l1 13h10l1-13\"/><path d=\"M10 11v5\"/><path d=\"M14 11v5\"/>");

    public static SvgDocument Folder => _folder ??= Make(
        "<path d=\"M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2Z\"/>");

    public static SvgDocument Edit => _edit ??= Make(
        "<path d=\"M4 20h4L19 9l-4-4L4 16v4Z\"/><path d=\"m13.5 6.5 4 4\"/>");

    public static SvgDocument ArrowLeft => _arrowLeft ??= Make(
        "<path d=\"M19 12H5\"/><path d=\"m11 6-6 6 6 6\"/>");

    public static SvgDocument Info => _info ??= Make(
        "<circle cx=\"12\" cy=\"12\" r=\"9\"/><path d=\"M12 11v6\"/><path d=\"M12 7.5h.01\"/>");

    public static SvgDocument Warning => _warning ??= Make(
        "<path d=\"M12 3 2.5 20h19Z\"/><path d=\"M12 9v5\"/><path d=\"M12 17h.01\"/>");

    public static SvgDocument Search => _search ??= Make(
        "<circle cx=\"11\" cy=\"11\" r=\"7\"/><path d=\"m20 20-3.5-3.5\"/>");

    public static SvgDocument Send => _send ??= Make(
        "<path d=\"M21 3 3 10.5l7 2.5 2.5 7Z\"/><path d=\"m10 13 11-10\"/>");

    public static SvgDocument Device => _device ??= Make(
        "<rect x=\"3\" y=\"4\" width=\"13\" height=\"16\" rx=\"2\"/><rect x=\"16\" y=\"8\" width=\"5\" height=\"12\" rx=\"1.5\"/><path d=\"M7 16h5\"/>");

    public static SvgDocument File => _file ??= Make(
        "<path d=\"M6 3h8l4 4v14H6z\"/><path d=\"M14 3v5h5\"/>");

    public static SvgDocument Image => _image ??= Make(
        "<rect x=\"3\" y=\"4\" width=\"18\" height=\"16\" rx=\"2\"/><circle cx=\"8.5\" cy=\"9.5\" r=\"1.5\"/><path d=\"m4 18 5-5 4 4 3-3 4 4\"/>");

    public static SvgDocument Stop => _stop ??= Make("<rect x=\"6\" y=\"6\" width=\"12\" height=\"12\" rx=\"2\"/>");
}
