//! 内嵌资源：字体与图片直接从二进制里读（与 WPF 版的 `Assets/` 同内容）。

use gpui::{AssetSource, SharedString};
use std::borrow::Cow;

pub const APP_ICON: &[u8] = include_bytes!("../../assets/mihome.ico");

pub struct Assets;

impl AssetSource for Assets {
    fn load(&self, path: &str) -> anyhow::Result<Option<Cow<'static, [u8]>>> {
        let bytes: Option<&'static [u8]> = match path {
            "mihome.ico" => Some(APP_ICON),
            other => {
                // 图标资源较多：用 build 时生成的静态表按路径查找
                lookup_icon(other)
            }
        };
        Ok(bytes.map(Cow::Borrowed))
    }

    fn list(&self, _path: &str) -> anyhow::Result<Vec<SharedString>> {
        Ok(Vec::new())
    }
}

/// 把图标文件按相对路径登记（`icons/...`）。只登记界面实际引用到的图标，避免无用资源进二进制。
macro_rules! icons {
    ($($name:literal => $file:literal),* $(,)?) => {
        fn lookup_icon(path: &str) -> Option<&'static [u8]> {
            match path {
                $($name => Some(include_bytes!($file)),)*
                _ => None,
            }
        }
    };
}

icons! {
    "icons/btnicon/Light/general-arrow-left.svg" => "../../assets/icons/btnicon/Light/general-arrow-left.svg",
    "icons/btnicon/Dark/general-arrow-left.svg" => "../../assets/icons/btnicon/Dark/general-arrow-left.svg",
    "icons/btnicon/Light/Clipboard.svg" => "../../assets/icons/btnicon/Light/Clipboard.svg",
    "icons/btnicon/Light/Clipboard_Normal.svg" => "../../assets/icons/btnicon/Light/Clipboard_Normal.svg",
    "icons/btnicon/Dark/Clipboard.svg" => "../../assets/icons/btnicon/Dark/Clipboard.svg",
    "icons/btnicon/Dark/Clipboard_Normal.svg" => "../../assets/icons/btnicon/Dark/Clipboard_Normal.svg",
    "icons/btnicon/Light/MiDrop.svg" => "../../assets/icons/btnicon/Light/MiDrop.svg",
    "icons/btnicon/Dark/MiDrop.svg" => "../../assets/icons/btnicon/Dark/MiDrop.svg",
    "icons/btnicon/Light/SmartShareDesktop.svg" => "../../assets/icons/btnicon/Light/SmartShareDesktop.svg",
    "icons/btnicon/Light/SmartShareDesktop_Normal.svg" => "../../assets/icons/btnicon/Light/SmartShareDesktop_Normal.svg",
    "icons/btnicon/Dark/SmartShareDesktop.svg" => "../../assets/icons/btnicon/Dark/SmartShareDesktop.svg",
    "icons/btnicon/Dark/SmartShareDesktop_Normal.svg" => "../../assets/icons/btnicon/Dark/SmartShareDesktop_Normal.svg",
    "icons/btnicon/Light/midrop_normal.svg" => "../../assets/icons/btnicon/Light/midrop_normal.svg",
    "icons/btnicon/Dark/midrop_normal.svg" => "../../assets/icons/btnicon/Dark/midrop_normal.svg",
    "icons/btnicon/Light/head.svg" => "../../assets/icons/btnicon/Light/head.svg",
    "icons/btnicon/Dark/head.svg" => "../../assets/icons/btnicon/Dark/head.svg",
    "icons/btnicon/Light/Notebook.svg" => "../../assets/icons/btnicon/Light/Notebook.svg",
    "icons/btnicon/Dark/Notebook.svg" => "../../assets/icons/btnicon/Dark/Notebook.svg",
    "icons/btnicon/Light/general-more.svg" => "../../assets/icons/btnicon/Light/general-more.svg",
    "icons/btnicon/Dark/general-more.svg" => "../../assets/icons/btnicon/Dark/general-more.svg",
    "icons/btnicon/Light/Equipment-Edit.svg" => "../../assets/icons/btnicon/Light/Equipment-Edit.svg",
    "icons/btnicon/Dark/Equipment-Edit.svg" => "../../assets/icons/btnicon/Dark/Equipment-Edit.svg",
    "icons/btnicon/Light/TaskManager.svg" => "../../assets/icons/btnicon/Light/TaskManager.svg",
    "icons/btnicon/Dark/TaskManager.svg" => "../../assets/icons/btnicon/Dark/TaskManager.svg",
    "icons/midrop/midrop.svg" => "../../assets/icons/midrop/midrop.svg",
    "icons/device/ApplePhone.svg" => "../../assets/icons/device/ApplePhone.svg",
    "icons/device/ApplePad.svg" => "../../assets/icons/device/ApplePad.svg",
    "icons/device/ApplePC.svg" => "../../assets/icons/device/ApplePC.svg",
}
