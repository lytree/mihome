#!/usr/bin/env python3
"""计算 MiSmartShare 宿主所需的本地文件闭包（PE import 递归）。

用途：发布桌面端时要把「小米互传 / 设备互联」的原生宿主（MiSmartShareHost.exe）
连同它的本地依赖一起直接复制进产物。这个脚本负责算出那份最小清单：

  1. 解析入口 PE 的 import 表（含 delay-load），取到它直接依赖的 DLL 名；
  2. 凡是能在源目录（含 handoff/ 子目录）里按文件名找到的，都收进闭包并继续递归；
  3. 系统 DLL / API Set（如 kernel32.dll、api-ms-win-core-*.dll）不在闭包内。

只依赖标准库（不装 pefile），因为构建机不保证有第三方包。

用法：
  python tools/collect-smartshare-files.py \
      --source _re/XiaomiPCManager/6.0.0.39/MiSmartShare \
      --entry MiSmartShareHost.exe \
      --asset Assets/handoff/ \
      --format proj \
      > build/smartshare-assets.proj

  --entry   入口文件（相对源目录，可重复）
  --asset   额外资源（文件或目录），可重复；目录会展开成逐文件
  --format  proj（MSBuild 清单，默认）/ txt（纯路径列表）
  --print   把闭包明细打到 stderr
"""

from __future__ import annotations

import argparse
import os
import sys
from dataclasses import dataclass, field

DIRECTORY = "DIRECTORY"
IMAGE_IMPORT_DESCRIPTOR = 20
IMAGE_DELAYLOAD_DESCRIPTOR = 32


@dataclass
class Section:
    name: str
    virtual_address: int
    virtual_size: int
    raw_pointer: int
    raw_size: int


@dataclass
class PeFile:
    path: str
    data: bytes
    sections: list[Section] = field(default_factory=list)
    image_base: int = 0

    def rva_to_offset(self, rva: int) -> int | None:
        for section in self.sections:
            span = max(section.virtual_size, section.raw_size)
            if section.virtual_address <= rva < section.virtual_address + span:
                return section.raw_pointer + (rva - section.virtual_address)
        return None

    def read_cstring(self, offset: int) -> str:
        end = self.data.find(b"\0", offset)
        if end < 0:
            end = len(self.data)
        return self.data[offset:end].decode("ascii", "replace")


def parse_pe(path: str) -> PeFile | None:
    """解析 PE 头；不是有效 PE（或不是 x86/x64）时返回 None。"""
    try:
        with open(path, "rb") as handle:
            data = handle.read()
    except OSError:
        return None

    if len(data) < 0x40 or data[:2] != b"MZ":
        return None

    pe_offset = int.from_bytes(data[0x3C:0x40], "little")
    if pe_offset <= 0 or pe_offset + 24 > len(data):
        return None
    if data[pe_offset:pe_offset + 4] != b"PE\0\0":
        return None

    coff = pe_offset + 4
    section_count = int.from_bytes(data[coff + 2:coff + 4], "little")
    optional_size = int.from_bytes(data[coff + 16:coff + 18], "little")
    optional = coff + 20
    if optional + optional_size > len(data):
        return None

    magic = int.from_bytes(data[optional:optional + 2], "little")
    if magic == 0x10B:  # PE32
        directory_offset = optional + 96
        image_base = int.from_bytes(data[optional + 28:optional + 32], "little")
    elif magic == 0x20B:  # PE32+
        directory_offset = optional + 112
        image_base = int.from_bytes(data[optional + 24:optional + 32], "little")
    else:
        return None

    directory_count = int.from_bytes(data[directory_offset - 4:directory_offset], "little")

    def directory(index: int) -> tuple[int, int]:
        if index >= directory_count:
            return 0, 0
        base = directory_offset + index * 8
        rva = int.from_bytes(data[base:base + 4], "little")
        size = int.from_bytes(data[base + 4:base + 8], "little")
        return rva, size

    section_table = optional + optional_size
    sections: list[Section] = []
    for index in range(section_count):
        entry = section_table + index * 40
        if entry + 40 > len(data):
            break
        sections.append(
            Section(
                name=data[entry:entry + 8].rstrip(b"\0").decode("ascii", "replace"),
                virtual_address=int.from_bytes(data[entry + 12:entry + 16], "little"),
                virtual_size=int.from_bytes(data[entry + 8:entry + 12], "little"),
                raw_pointer=int.from_bytes(data[entry + 20:entry + 24], "little"),
                raw_size=int.from_bytes(data[entry + 16:entry + 20], "little"),
            )
        )

    pe = PeFile(path=path, data=data, sections=sections, image_base=image_base)

    import_rva, _ = directory(1)
    delay_rva, _ = directory(13)
    pe.imports = read_import_names(pe, import_rva, delay_rva)
    return pe


def read_import_names(pe: PeFile, import_rva: int, delay_rva: int) -> list[str]:
    names: list[str] = []

    offset = pe.rva_to_offset(import_rva) if import_rva else None
    if offset is not None:
        while offset + IMAGE_IMPORT_DESCRIPTOR <= len(pe.data):
            name_rva = int.from_bytes(pe.data[offset + 12:offset + 16], "little")
            original_thunk = int.from_bytes(pe.data[offset:offset + 4], "little")
            first_thunk = int.from_bytes(pe.data[offset + 16:offset + 20], "little")
            if name_rva == 0 and original_thunk == 0 and first_thunk == 0:
                break
            if name_rva:
                name_offset = pe.rva_to_offset(name_rva)
                if name_offset is not None:
                    names.append(pe.read_cstring(name_offset))
            offset += IMAGE_IMPORT_DESCRIPTOR

    offset = pe.rva_to_offset(delay_rva) if delay_rva else None
    if offset is not None:
        while offset + IMAGE_DELAYLOAD_DESCRIPTOR <= len(pe.data):
            attributes = int.from_bytes(pe.data[offset:offset + 4], "little")
            name_rva = int.from_bytes(pe.data[offset + 4:offset + 8], "little")
            import_name_table = int.from_bytes(pe.data[offset + 16:offset + 20], "little")
            if name_rva == 0 and import_name_table == 0:
                break
            # 属性位 0 置位时表项是 VA 而不是 RVA
            if attributes & 1:
                name_rva = name_rva - pe.image_base
            name_offset = pe.rva_to_offset(name_rva) if name_rva else None
            if name_offset is not None:
                names.append(pe.read_cstring(name_offset))
            offset += IMAGE_DELAYLOAD_DESCRIPTOR

    return names


def build_index(source: str) -> dict[str, str]:
    """文件名（小写）→ 相对源目录的路径；子目录里的文件也收进来。"""
    index: dict[str, str] = {}
    for root, _dirs, files in os.walk(source):
        for name in files:
            relative = os.path.relpath(os.path.join(root, name), source).replace("\\", "/")
            index.setdefault(name.lower(), relative)
    return index


def collect(source: str, entries: list[str]) -> tuple[list[str], list[str]]:
    """返回（闭包内相对路径，闭包外的系统依赖名）。"""
    index = build_index(source)
    closure: set[str] = set()
    external: set[str] = set()
    queue: list[str] = list(entries)

    while queue:
        relative = queue.pop()
        if relative in closure:
            continue
        closure.add(relative)

        pe = parse_pe(os.path.join(source, relative))
        if pe is None:
            continue

        for imported in getattr(pe, "imports", []):
            local = index.get(imported.lower())
            if local is None:
                external.add(imported)
                continue
            if local not in closure:
                queue.append(local)

    return sorted(closure), sorted(external)


def main() -> int:
    parser = argparse.ArgumentParser(description="计算 MiSmartShare 宿主的本地依赖闭包")
    parser.add_argument("--source", required=True, help="MiSmartShare 源目录")
    parser.add_argument("--entry", action="append", default=[], help="入口文件（相对源目录，可重复）")
    parser.add_argument("--asset", action="append", default=[], help="额外资源（文件或目录），可重复")
    parser.add_argument("--format", choices=["proj", "txt"], default="proj", help="输出格式")
    parser.add_argument("--print", action="store_true", help="把明细打到 stderr")
    args = parser.parse_args()

    source = args.source
    if not os.path.isdir(source):
        print(f"源目录不存在：{source}", file=sys.stderr)
        return 2

    entries = args.entry or ["MiSmartShareHost.exe"]
    closure, external = collect(source, entries)

    files: list[str] = list(closure)

    for asset in args.asset:
        target = os.path.join(source, asset.rstrip("/"))
        if not os.path.isdir(target):
            if os.path.exists(target):
                files.append(asset.replace("\\", "/"))
            else:
                print(f"资源不存在，跳过：{asset}", file=sys.stderr)
            continue
        # 目录：展开成逐文件清单（清单保持「一行一个路径」，构建脚本与 MSBuild 才好统一消费）
        for root, _dirs, names in os.walk(target):
            for name in sorted(names):
                relative = os.path.relpath(os.path.join(root, name), source).replace("\\", "/")
                files.append(relative)

    files.sort()

    if args.format == "proj":
        print("<!--")
        print("  MiSmartShare 运行时文件清单（发布桌面端时直接复制进产物）")
        print("")
        print("  用途：小米互传 / 设备互联的原生宿主（MiSmartShareHost.exe，Thrift 服务端")
        print("  xpm2_mi_smart_share_host_thrift_v1）与它的本地依赖。装了小米电脑管家时用系统的，")
        print("  没装时用随包的，互联能力照样能跑。")
        print("")
        print("  清单是生成物：由本脚本按 PE import 闭包算出，勿手改。")
        print("  重新生成的命令见 docs/PROJECT-SUMMARY.md「MiSmartShare 随包文件」一节。")
        print("")
        print("  说明：")
        print("  - Include 的路径相对 MiSmartShare 源目录，复制到产物的 smartshare/ 子目录下。")
        print("  - 刻意不收 Assets/earphone/（87 MB 设备图）与 Assets/font/（23 MB）：")
        print("    宿主只按方法名引用耳机域，不读这两处的图片资源。")
        print("  - 源目录默认 <仓库>/_re/XiaomiPCManager/6.0.0.39/MiSmartShare（本地逆向资料，不入库），")
        print("    可用 MSBuild 属性 MiHomeSmartShareSourceDir 覆盖；目录不存在时整段跳过。")
        print("-->")
        print("<Project>")
        print("  <ItemGroup>")
        for relative in files:
            print(f'    <SmartShareAsset Include="{relative}" />')
        print("  </ItemGroup>")
        print("</Project>")
    else:
        for relative in files:
            print(relative)

    if args.print:
        total = 0
        for relative in closure:
            size = os.path.getsize(os.path.join(source, relative))
            total += size
            print(f"  {relative}  ({size / 1024:.0f} KB)", file=sys.stderr)
        print(f"闭包 {len(closure)} 个文件，合计 {total / 1024 / 1024:.1f} MB", file=sys.stderr)
        print(f"系统依赖 {len(external)} 个（不入包）", file=sys.stderr)

    return 0


if __name__ == "__main__":
    raise SystemExit(main())
