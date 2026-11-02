#!/usr/bin/env python3
"""生成桌面端控件描边字典 `src/MiHome.Desktop/Themes/ControlBorders.xaml`。

为什么用生成器而不是手写：WinUI 3 里每个控件的外观都由一批主题资源键（如
`ButtonBorderBrushPointerOver`）决定，键名又多又长，手写必然漏键 —— 漏掉的键会继续
用系统默认的渐变描边，界面就变成「一半自定义、一半 Fluent 默认」。

这个脚本从 Windows App SDK 包里的 `generic.xaml`（系统全部默认模板）中把本项目用到的
控件族真正用到的边框 / 填充键抓出来，按「族 + 角色 + 状态」映射到项目自己的调色板，
再输出三套主题（浅色 / 深色 / 高对比）的字典。

用法（仓库根目录）：

    uv run --no-project python tools/gen-control-borders.py

新增控件族：在 `FAMILIES` 里加一行「前缀 + 外观类型」，键名不用手写。
"""

from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
OUT = ROOT / "src" / "MiHome.Desktop" / "Themes" / "ControlBorders.xaml"
WINUI_PACKAGE = "microsoft.windowsappsdk.winui"

# ---------------------------------------------------------------------------
# 调色板：一个令牌 = 浅色 / 深色 / 高对比 三档取值
#   - 十六进制：写死颜色；
#   - accent / accent-light / accent-dark：跟随系统强调色；
#   - system:XXX：高对比下取系统语义色。
# ---------------------------------------------------------------------------
PALETTE: dict[str, dict[str, str]] = {
    # 描边：控件四边那根 1px 线，越「近」的状态越深
    "border-rest": {"light": "#1A000000", "dark": "#26FFFFFF", "hc": "system:WindowText"},
    "border-hover": {"light": "#3D000000", "dark": "#47FFFFFF", "hc": "system:WindowText"},
    "border-pressed": {"light": "#5C000000", "dark": "#66FFFFFF", "hc": "system:Highlight"},
    "border-disabled": {"light": "#0D000000", "dark": "#14FFFFFF", "hc": "system:GrayText"},
    "border-subtle": {"light": "#14000000", "dark": "#1FFFFFFF", "hc": "system:WindowText"},
    "border-strong": {"light": "#73000000", "dark": "#8AFFFFFF", "hc": "system:WindowText"},
    "border-strong-hover": {"light": "#8F000000", "dark": "#A6FFFFFF", "hc": "system:WindowText"},
    "border-transparent": {"light": "#00000000", "dark": "#00000000", "hc": "#00000000"},
    # 填充：与描边配套的底面
    "surface-rest": {"light": "#B3FFFFFF", "dark": "#14FFFFFF", "hc": "system:Window"},
    "surface-hover": {"light": "#E6FFFFFF", "dark": "#1FFFFFFF", "hc": "system:Window"},
    "surface-pressed": {"light": "#CCEAEAEA", "dark": "#2EFFFFFF", "hc": "system:Window"},
    "surface-disabled": {"light": "#0A000000", "dark": "#0AFFFFFF", "hc": "system:Window"},
    "surface-subtle": {"light": "#0A000000", "dark": "#12FFFFFF", "hc": "system:Window"},
    "surface-transparent": {"light": "#00000000", "dark": "#00000000", "hc": "#00000000"},
    # 选中态：列表项、下拉项、导航项
    "selection-rest": {"light": "#14000000", "dark": "#1FFFFFFF", "hc": "system:Highlight"},
    "selection-hover": {"light": "#1F000000", "dark": "#29FFFFFF", "hc": "system:Highlight"},
    "selection-pressed": {"light": "#29000000", "dark": "#33FFFFFF", "hc": "system:Highlight"},
    # 强调色：主按钮、开关打开、滑块已选区、聚焦描边
    "accent-rest": {"light": "accent", "dark": "accent", "hc": "system:Highlight"},
    "accent-hover": {"light": "accent-light", "dark": "accent-light", "hc": "system:Highlight"},
    "accent-pressed": {"light": "accent-dark", "dark": "accent-dark", "hc": "system:Highlight"},
    "accent-disabled": {"light": "#33000000", "dark": "#33FFFFFF", "hc": "system:GrayText"},
    # 浮层：弹窗、下拉列表、工具提示
    "overlay-surface": {"light": "#FFFFFFFF", "dark": "#FF2C2C2C", "hc": "system:Window"},
    "overlay-stroke": {"light": "#1F000000", "dark": "#33FFFFFF", "hc": "system:WindowText"},
    # 轨道与滑块：滑块、开关、进度条
    "track-rest": {"light": "#33000000", "dark": "#47FFFFFF", "hc": "system:WindowText"},
    "thumb-rest": {"light": "#FFFFFFFF", "dark": "#FFFFFFFF", "hc": "system:Highlight"},
    "thumb-stroke": {"light": "#1A000000", "dark": "#00000000", "hc": "system:WindowText"},
    # 卡片
    "card-surface": {"light": "#B3FFFFFF", "dark": "#14FFFFFF", "hc": "system:Window"},
    "card-stroke": {"light": "#14000000", "dark": "#1FFFFFFF", "hc": "system:WindowText"},
}

SYSTEM_COLORS = {
    "WindowText": "SystemColorWindowTextColor",
    "Window": "SystemColorWindowColor",
    "Highlight": "SystemColorHighlightColor",
    "GrayText": "SystemColorGrayTextColor",
}

# ---------------------------------------------------------------------------
# 控件族：资源键前缀 -> 外观类型
#   surface  普通按钮 / 输入框：有底、有描边；聚焦时描边转强调色
#   accent   主按钮：强调色填充
#   subtle   文字按钮 / 链接：始终无底无描边
#   item     列表项 / 下拉项 / 导航项：静止无底，选中走选中色
#   strong   勾选类（复选、单选、开关）：静止无底靠粗描边，勾上走强调色
#   track    滑块 / 进度：轨道 + 强调色已选区
#   overlay  浮层容器：浮层底 + 浮层描边
#   card     卡片
# ---------------------------------------------------------------------------
FAMILIES: dict[str, str] = {
    "AccentButton": "accent",
    "SubtleButton": "subtle",
    "HyperlinkButton": "subtle",
    "Button": "surface",
    "RepeatButton": "surface",
    "ToggleButton": "surface",
    "TextControl": "surface",
    "ComboBoxItem": "item",
    "ComboBox": "surface",
    "ListViewItem": "item",
    "GridViewItem": "item",
    "ItemContainer": "item",
    "NavigationViewItem": "item",
    "MenuFlyoutItem": "item",
    "CheckBox": "strong",
    "RadioButton": "strong",
    "ToggleSwitch": "strong",
    "Slider": "track",
    "ProgressBar": "track",
    "Thumb": "track",
    "InfoBar": "surface",
    "Expander": "surface",
    "ContentDialog": "overlay",
    "MenuFlyoutPresenter": "overlay",
    "Flyout": "overlay",
    "ToolTip": "overlay",
    "TeachingTip": "overlay",
    "Card": "card",
    # 共享语义令牌：没被上面逐族覆盖到的控件也会落到这套中性色上
    "Control": "surface",
    "Surface": "overlay",
    "Divider": "surface",
    "Overlay": "overlay",
}

# 规则算不出来的键，单独钉死（键名 -> 令牌名）
KEY_OVERRIDES: dict[str, str] = {
    # 勾选/开关：静止态不要系统那层灰底，只留描边
    "ToggleSwitchFillOff": "surface-subtle",
    "ToggleSwitchFillOffPointerOver": "track-rest",
    "ToggleSwitchFillOffPressed": "track-rest",
    "ToggleSwitchKnobFillOff": "thumb-rest",
    "ToggleSwitchKnobFillOffPointerOver": "thumb-rest",
    "ToggleSwitchKnobFillOffPressed": "thumb-rest",
    "ToggleSwitchKnobFillOffDisabled": "surface-disabled",
    "ToggleSwitchKnobFillOn": "thumb-rest",
    "ToggleSwitchKnobFillOnPointerOver": "thumb-rest",
    "ToggleSwitchKnobFillOnPressed": "thumb-rest",
    "ToggleSwitchKnobFillOnDisabled": "surface-disabled",
    "ToggleSwitchKnobStrokeOn": "border-transparent",
    "CheckBoxCheckBackgroundFillUnchecked": "surface-transparent",
    "CheckBoxCheckBackgroundFillUncheckedPointerOver": "surface-hover",
    "CheckBoxCheckBackgroundFillUncheckedPressed": "surface-pressed",
    "RadioButtonOuterEllipseFill": "surface-transparent",
    "RadioButtonOuterEllipseFillPointerOver": "surface-hover",
    "RadioButtonOuterEllipseFillPressed": "surface-pressed",
    "RadioButtonCheckGlyphFill": "thumb-rest",
    "RadioButtonCheckGlyphFillPointerOver": "thumb-rest",
    "RadioButtonCheckGlyphFillPressed": "thumb-rest",
    "RadioButtonCheckGlyphFillDisabled": "surface-disabled",
    # 滑块：轨道 / 已选区 / 拇指
    "SliderTrackFill": "track-rest",
    "SliderTrackValueFill": "accent-rest",
    "ProgressBarBackground": "track-rest",
    "ProgressBarForeground": "accent-rest",
    "ProgressBarBorderBrush": "border-transparent",
    # 列表项与展开器
    "ListViewItemDragBackground": "surface-rest",
    "ListViewItemPlaceholderBackground": "surface-subtle",
    "ListViewItemFocusBorderBrush": "accent-rest",
    "ListViewItemFocusSecondaryBorderBrush": "accent-rest",
    "ExpanderContentBackground": "surface-transparent",
    "ExpanderContentBorderBrush": "border-subtle",
    "ExpanderHeaderBackground": "surface-rest",
    "ExpanderHeaderBorderBrush": "border-rest",
    # 浮层容器
    "ContentDialogBorderBrush": "overlay-stroke",
    "MenuFlyoutPresenterBorderBrush": "overlay-stroke",
    "FlyoutBorderThemeBrush": "overlay-stroke",
    "ToolTipBorderBrush": "overlay-stroke",
    "InfoBarBorderBrush": "border-rest",
    # 下拉列表本体：浮层底，不要半透明
    "ComboBoxDropDownBackground": "overlay-surface",
    "ComboBoxDropDownBorderBrush": "overlay-stroke",
    # 共享语义令牌：让没有逐族覆盖的控件也落到同一套中性色
    "ControlStrokeColorDefaultBrush": "border-rest",
    "ControlStrokeColorSecondaryBrush": "border-hover",
    "ControlStrongStrokeColorDefaultBrush": "border-strong",
    "ControlStrongFillColorDefaultBrush": "track-rest",
    "ControlFillColorDefaultBrush": "surface-rest",
    "ControlFillColorSecondaryBrush": "surface-hover",
    "ControlFillColorTertiaryBrush": "surface-pressed",
    "ControlFillColorQuarternaryBrush": "surface-disabled",
    "ControlAltFillColorSecondaryBrush": "surface-subtle",
    "ControlElevationBorderBrush": "border-rest",
    "TextControlElevationBorderBrush": "border-rest",
    "DividerStrokeColorDefaultBrush": "border-subtle",
    "SurfaceStrokeColorDefaultBrush": "overlay-stroke",
    "SurfaceStrokeColorFlyoutBrush": "overlay-stroke",
    "CardStrokeColorDefaultBrush": "card-stroke",
    "CardBackgroundFillColorDefaultBrush": "card-surface",
    "CardBackgroundFillColorSecondaryBrush": "card-surface",
    # 聚焦：整圈强调色描边，不要系统那双色焦点框
    "FocusStrokeColorOuterBrush": "accent-rest",
    "FocusStrokeColorInnerBrush": "surface-transparent",
}

# 与主题无关的尺寸令牌（每种主题各写一份：ThemeResource 优先在主题字典里找）
METRICS: dict[str, tuple[str, str]] = {
    "ControlCornerRadius": ("CornerRadius", "6,6,6,6"),
    "OverlayCornerRadius": ("CornerRadius", "8,8,8,8"),
    "ListViewItemCornerRadius": ("CornerRadius", "6,6,6,6"),
    "ListViewItemCheckBoxCornerRadius": ("CornerRadius", "4,4,4,4"),
    "SliderThumbCornerRadius": ("CornerRadius", "9,9,9,9"),
    "SliderTrackCornerRadius": ("CornerRadius", "2,2,2,2"),
    "ButtonBorderThemeThickness": ("Thickness", "1"),
    "TextControlBorderThemeThickness": ("Thickness", "1"),
    # 聚焦不再用系统那根 2px 下划线，改成整圈 1px 强调色描边
    "TextControlBorderThemeThicknessFocused": ("Thickness", "1"),
    "ComboBoxBorderThemeThickness": ("Thickness", "1"),
    "ComboBoxDropdownBorderThickness": ("Thickness", "1"),
    "CheckBoxBorderThickness": ("Thickness", "1"),
    "CheckBoxBorderThemeThickness": ("Thickness", "1"),
    "RadioButtonBorderThemeThickness": ("Thickness", "1"),
    "SliderBorderThemeThickness": ("Thickness", "1"),
    "ExpanderBorderThickness": ("Thickness", "1"),
    "ExpanderHeaderBorderThickness": ("Thickness", "1"),
    "ExpanderContentDownBorderThickness": ("Thickness", "1"),
    "ExpanderContentUpBorderThickness": ("Thickness", "1"),
    "InfoBarBorderThickness": ("Thickness", "1"),
    "ToggleSwitchOuterBorderStrokeThickness": ("Thickness", "1"),
    "ToggleSwitchOnStrokeThickness": ("Thickness", "1"),
    "ContentDialogBorderWidth": ("Thickness", "1"),
}

STATE_RULES: list[tuple[str, str]] = [
    # 顺序敏感：先匹配复合状态，再落到基础状态
    ("CheckedPointerOver", "hover"),
    ("CheckedPressed", "pressed"),
    ("CheckedDisabled", "disabled"),
    ("CheckedUnfocused", "rest"),
    ("Checked", "rest"),
    ("SelectedPointerOver", "hover"),
    ("SelectedPressed", "pressed"),
    ("SelectedDisabled", "disabled"),
    ("SelectedUnfocused", "rest"),
    ("Selected", "rest"),
    ("IndeterminatePointerOver", "hover"),
    ("IndeterminatePressed", "pressed"),
    ("IndeterminateDisabled", "disabled"),
    ("Indeterminate", "rest"),
    ("PointerOver", "hover"),
    ("PointerPressed", "pressed"),
    ("Pressed", "pressed"),
    ("Disabled", "disabled"),
    ("FocusedPressed", "pressed"),
    ("Focused", "hover"),
    ("Unfocused", "rest"),
]

BRUSH_TAGS = {"SolidColorBrush", "LinearGradientBrush", "StaticResource", "ThemeResource"}
SKIP_WORDS = (
    "Foreground",
    "Glyph",
    "Placeholder",
    "SelectionIndicator",
    "RevealBorder",
    "Severity",
    "Chevron",
    "Container",
    "AA",
    "OnImage",
    "Smoke",
    "TickBar",
    "TickMark",
)
STROKE_WORDS = ("BorderBrush", "BorderThemeBrush", "Stroke", "Border")
FILL_WORDS = ("Background", "Fill")

HEADER = """<?xml version="1.0" encoding="utf-8"?>
<!--
  控件描边字典 —— 全项目控件的边框由这里定义，不再使用 WinUI 默认外观。

  背景：
  默认 Fluent 控件靠 `ControlElevationBorderBrush` / `TextControlElevationBorderBrush`
  这类「渐变描边」画出立体感（上浅下深 + 底部一圈暗影），观感上就是「系统默认边框」。
  本字典把项目用到的控件族逐键换成自绘的 1px 平描边 + 自绘填充，静止 / 悬停 / 按下 /
  禁用，以及选中、勾选、聚焦态全部落到统一调色板上；聚焦从系统的「2px 下划线」改为
  整圈强调色描边，控件圆角统一 6、浮层 8。

  规则：
  - 颜色只在本文件的 ThemeDictionaries 里定义，浅色 / 深色 / 高对比各一套；高对比一律
    落到系统语义色，不写死数值；
  - 页面里不要再写 `CardStrokeColorDefaultBrush` 之类的系统边框画刷，卡片走 ShellCardStyle；
  - 新控件族没覆盖到时，在生成器 `FAMILIES` 里加一行前缀后重新生成，不要手改本文件。

  重新生成（仓库根目录，只用到标准库）：
      uv run python tools/gen-control-borders.py
-->
"""


def winui_generic_xaml() -> Path:
    """从 NuGet 缓存里找 Windows App SDK 的 generic.xaml（键名的权威来源）。"""
    base = Path.home() / ".nuget" / "packages"
    candidates = sorted(base.glob(f"{WINUI_PACKAGE}/*/lib/net*/Microsoft.WinUI/Themes/generic.xaml"))
    if not candidates:
        # 全局包目录被改到别处时（本机是 E:\\dotnet\\NugetPackage），退回同名目录搜一遍
        for drive in "CDEFGH":
            root = Path(f"{drive}:/dotnet/NugetPackage")
            candidates = sorted(root.glob(f"{WINUI_PACKAGE}/*/lib/net*/Microsoft.WinUI/Themes/generic.xaml"))
            if candidates:
                break
    if not candidates:
        raise SystemExit(f"找不到 {WINUI_PACKAGE} 的 generic.xaml（NuGet 缓存里没有）")
    return candidates[-1]


def role_of(name: str) -> str | None:
    if any(word in name for word in SKIP_WORDS):
        return None
    if any(word in name for word in STROKE_WORDS):
        return "stroke"
    if any(word in name for word in FILL_WORDS):
        return "fill"
    return None


def state_of(name: str) -> str:
    for word, state in STATE_RULES:
        if word in name:
            return state
    return "rest"


def family_of(name: str) -> str | None:
    for prefix in sorted(FAMILIES, key=len, reverse=True):
        if name.startswith(prefix):
            return prefix
    return None


def is_on(name: str) -> bool:
    return any(word in name for word in ("Checked", "Selected", "Indeterminate", "FillOn", "StrokeOn", "ValueFill"))


ACCENT_BY_STATE = {
    "rest": "accent-rest",
    "hover": "accent-hover",
    "pressed": "accent-pressed",
    "disabled": "accent-disabled",
}
BORDER_BY_STATE = {
    "rest": "border-rest",
    "hover": "border-hover",
    "pressed": "border-pressed",
    "disabled": "border-disabled",
}
SURFACE_BY_STATE = {
    "rest": "surface-rest",
    "hover": "surface-hover",
    "pressed": "surface-pressed",
    "disabled": "surface-disabled",
}
ITEM_FILL_BY_STATE = {
    "rest": "surface-transparent",
    "hover": "selection-hover",
    "pressed": "selection-pressed",
    "disabled": "surface-transparent",
}
STRONG_STROKE_BY_STATE = {
    "rest": "border-strong",
    "hover": "border-strong-hover",
    "pressed": "border-strong-hover",
    "disabled": "border-disabled",
}


def token_for(name: str) -> str | None:
    """把一个主题资源键映射到调色板令牌。"""
    if name in KEY_OVERRIDES:
        return KEY_OVERRIDES[name]

    role = role_of(name)
    if role is None:
        return None
    family = family_of(name)
    if family is None:
        return None

    kind = FAMILIES[family]
    state = state_of(name)

    # 拇指（滑块、开关的圆点）不属于轨道，单独给色
    if "Thumb" in name:
        return "thumb-rest" if role == "fill" else "thumb-stroke"

    # 聚焦一律整圈强调色，不做「下划线 + 底色变化」
    if role == "stroke" and name.endswith("Focused"):
        return "accent-rest"

    if kind == "subtle":
        return "border-transparent" if role == "stroke" else "surface-transparent"

    if kind == "accent":
        return ACCENT_BY_STATE[state]

    if family == "ToggleButton" or kind in ("strong", "track"):
        if is_on(name):
            return ACCENT_BY_STATE[state]
        if role == "stroke":
            return STRONG_STROKE_BY_STATE[state] if kind == "strong" else "border-transparent"
        if kind == "track":
            return "track-rest"
        # 勾选类的整行背景保持透明，外观只由那个方块 / 圆环自己承担
        if "CheckBackground" not in name and "OuterEllipse" not in name and "CheckGlyph" not in name:
            return "surface-transparent"
        return SURFACE_BY_STATE[state]

    if kind == "item":
        if role == "stroke":
            return "border-transparent"
        if state == "hover":
            return "selection-hover"
        if state == "pressed":
            return "selection-pressed"
        if state == "rest" and is_on(name):
            return "selection-rest"
        return "surface-transparent"

    if kind == "overlay":
        return "overlay-stroke" if role == "stroke" else "overlay-surface"

    if kind == "card":
        return "card-stroke" if role == "stroke" else "card-surface"

    # surface
    return BORDER_BY_STATE[state] if role == "stroke" else SURFACE_BY_STATE[state]


def color_for(token: str, theme: str) -> str:
    value = PALETTE[token][theme]
    if value == "accent":
        return "{ThemeResource SystemAccentColor}"
    if value == "accent-light":
        return "{ThemeResource SystemAccentColorLight1}"
    if value == "accent-dark":
        return "{ThemeResource SystemAccentColorDark1}"
    if value.startswith("system:"):
        return "{ThemeResource %s}" % SYSTEM_COLORS[value.split(":", 1)[1]]
    return value


def key_types(source: str) -> dict[str, str]:
    """键名 -> 定义标签（用于只挑画刷类键，别把 Thickness / CornerRadius 当画刷）。"""
    found: dict[str, str] = {}
    for match in re.finditer(r'<(\w+)\b[^>]*?x:Key="([A-Za-z][A-Za-z0-9_]*)"', source, re.S):
        tag, key = match.group(1), match.group(2)
        found.setdefault(key, tag)
    return found


def collect_keys() -> dict[str, str]:
    """从 generic.xaml 抓出本项目控件族用到的键，返回 键 -> 令牌。

    只保留「模板里真的用 {ThemeResource} 引到过」的键：Fluent 里还留着一批 Windows 8/10
    时代的 Legacy 键（`*ThemeBrush`、`*Reveal*`），模板已经不用了，写进字典只是噪音。
    """
    source = winui_generic_xaml().read_text(encoding="utf-8")
    types = key_types(source)
    referenced = set(re.findall(r"\{ThemeResource (\w+)\}", source)) | set(KEY_OVERRIDES)
    mapping: dict[str, str] = {}
    for key, tag in sorted(types.items()):
        if tag not in BRUSH_TAGS or key not in referenced:
            continue
        if family_of(key) is None and key not in KEY_OVERRIDES:
            continue
        token = token_for(key)
        if token:
            mapping[key] = token
    return mapping


def main() -> int:
    mapping = collect_keys()
    if not mapping:
        print("没有抓到任何键，检查 generic.xaml 路径", file=sys.stderr)
        return 1

    lines: list[str] = [
        HEADER,
        "<ResourceDictionary",
        '    xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"',
        '    xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml">',
        "",
        "    <ResourceDictionary.ThemeDictionaries>",
    ]

    for theme_key, theme in (("Light", "light"), ("Dark", "dark"), ("HighContrast", "hc")):
        lines.append(f'        <ResourceDictionary x:Key="{theme_key}">')
        current = None
        for key, token in mapping.items():
            family = family_of(key) or "共享语义令牌"
            if family != current:
                lines.append(f"            <!-- {family} -->")
                current = family
            lines.append(f'            <SolidColorBrush x:Key="{key}" Color="{color_for(token, theme)}" />')
        lines.append("")
        lines.append("            <!-- 尺寸令牌（与主题无关，但 ThemeResource 只在主题字典里找得到） -->")
        for key, (kind, value) in METRICS.items():
            lines.append(f'            <{kind} x:Key="{key}">{value}</{kind}>')
        lines.append("        </ResourceDictionary>")
        lines.append("")

    lines.append("    </ResourceDictionary.ThemeDictionaries>")
    lines.append("</ResourceDictionary>")
    lines.append("")

    OUT.parent.mkdir(parents=True, exist_ok=True)
    # 与仓库其它 .xaml 一致：CRLF 行尾（HEADER 内部是 \n，统一在这里换掉）
    OUT.write_text("\n".join(lines).replace("\n", "\r\n"), encoding="utf-8", newline="")
    print(f"已生成 {OUT.relative_to(ROOT)}：{len(mapping)} 个键 × 3 套主题，{len(METRICS)} 个尺寸令牌")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
