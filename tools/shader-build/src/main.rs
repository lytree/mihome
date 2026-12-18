//! 用系统自带的 `d3dcompiler_47.dll` 编译 GPUI `gpui_renderer_d3d11` 的 HLSL 着色器。
//!
//! 用法：`shader-build <shaders.hlsl> <输出目录>`
//! 产物命名与 gpui_renderer_d3d11 的 `GPUI_SHADERS_DIR` 约定一致：
//! `<module>_vs.cso` / `<module>_ps.cso`（vs_4_1 / ps_4_1）。
//! 生成后由 `.cargo/config.toml` 的 `GPUI_SHADERS_DIR` 指向，构建时不再需要 fxc.exe / Windows SDK。

use std::env;
use std::fs;
use std::path::Path;

use windows::core::PCSTR;
use windows::Win32::Graphics::Direct3D::Fxc::D3DCompile;
use windows::Win32::Graphics::Direct3D::ID3DBlob;

const SHADER_MODULES: [&str; 8] = [
    "quad",
    "opaque_quad",
    "shadow",
    "path_tile",
    "underline",
    "monochrome_sprite",
    "subpixel_sprite",
    "polychrome_sprite",
];

// D3DCOMPILE_OPTIMIZATION_LEVEL3：对应 fxc 的 /O3。
const D3DCOMPILE_OPTIMIZATION_LEVEL3: u32 = 1 << 15;

fn cstr(text: &str) -> Vec<u8> {
    let mut bytes = text.as_bytes().to_vec();
    bytes.push(0);
    bytes
}

fn main() {
    let mut args = env::args().skip(1);
    let Some(hlsl_path) = args.next() else {
        eprintln!("用法：shader-build <shaders.hlsl> <输出目录>");
        std::process::exit(2);
    };
    let Some(out_dir) = args.next() else {
        eprintln!("用法：shader-build <shaders.hlsl> <输出目录>");
        std::process::exit(2);
    };
    let out_dir = Path::new(&out_dir);
    fs::create_dir_all(out_dir).expect("无法创建输出目录");
    let source = fs::read(&hlsl_path).expect("无法读取 HLSL 源文件");
    let source_name = cstr(&hlsl_path);

    let mut failures = 0usize;
    for module in SHADER_MODULES {
        for (stage_name, file_suffix) in [("vertex", "vs"), ("fragment", "ps")] {
            let entry = cstr(&format!("{module}_{stage_name}"));
            let target = cstr(if file_suffix == "vs" { "vs_4_1" } else { "ps_4_1" });

            let mut bytecode: Option<ID3DBlob> = None;
            let mut errors: Option<ID3DBlob> = None;
            let result = unsafe {
                D3DCompile(
                    source.as_ptr() as *const core::ffi::c_void,
                    source.len(),
                    PCSTR(source_name.as_ptr()),
                    None,
                    None,
                    PCSTR(entry.as_ptr()),
                    PCSTR(target.as_ptr()),
                    D3DCOMPILE_OPTIMIZATION_LEVEL3,
                    0,
                    &mut bytecode,
                    Some(&mut errors),
                )
            };

            match result {
                Ok(()) => {
                    let Some(blob) = bytecode else {
                        eprintln!("{module}_{stage_name}：编译成功但没有字节码输出");
                        failures += 1;
                        continue;
                    };
                    let bytes = unsafe {
                        std::slice::from_raw_parts(
                            blob.GetBufferPointer() as *const u8,
                            blob.GetBufferSize(),
                        )
                    };
                    let file_name = format!("{module}_{file_suffix}.cso");
                    let path = out_dir.join(&file_name);
                    fs::write(&path, bytes).expect("写 .cso 失败");
                    println!("{file_name}: {} 字节", bytes.len());
                }
                Err(error) => {
                    failures += 1;
                    eprintln!("{module}_{stage_name}：编译失败：{error}");
                    if let Some(blob) = errors {
                        let text = unsafe {
                            std::slice::from_raw_parts(
                                blob.GetBufferPointer() as *const u8,
                                blob.GetBufferSize(),
                            )
                        };
                        eprintln!("{}", String::from_utf8_lossy(text));
                    }
                }
            }
        }
    }

    if failures > 0 {
        eprintln!("{failures} 个着色器编译失败");
        std::process::exit(1);
    }
}
