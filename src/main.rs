#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]
// 数据模型与协议解析保留完整字段/辅助方法（与原生宿主协议对齐），其中一部分当前界面尚未消费。
#![allow(dead_code)]

mod backend;
mod ui;

use backend::clipboard_sync::ClipboardSyncService;
use backend::elevated;
use backend::events::SessionEvent;
use backend::hotkey::HotkeyService;
use backend::inbox::FileTransferInbox;
use backend::log;
use backend::notifications::NotificationCenter;
use backend::platform;
use backend::session::InterconnectSession;
use backend::settings::AppSettings;
use backend::tray::TrayService;
use backend::util;
use gpui::prelude::*;
use gpui::{
    App, Bounds, QuitMode, TitlebarOptions, WindowBackgroundAppearance, WindowBounds, WindowOptions,
    px, size,
};
use std::borrow::Cow;
use std::path::PathBuf;
use std::sync::Arc;

fn main() {
    let arguments: Vec<String> = std::env::args().collect();

    // 1. 提权子命令（核心服务启停 / 防火墙规则 / 提权重启）在启动最前面直接执行后退出，不进入界面。
    if let Some(code) = elevated::try_run_from_command_line(&arguments) {
        std::process::exit(code);
    }

    // 2. 提权重启出来的新实例先等上一份进程退出，避免抢不到单实例锁。
    platform::wait_for_predecessor(&arguments);

    // 3. 设置了「默认以管理员权限运行」且当前未提权：以 runas 拉起自身后立刻退出。
    let boot_settings = AppSettings::load();
    if boot_settings.run_elevated
        && !platform::is_elevated()
        && !platform::is_restart_instance(&arguments)
    {
        match platform::relaunch_elevated(&arguments) {
            Ok(()) => return,
            Err(error) => log::warn(format!("以管理员权限重启失败：{error}")),
        }
    }

    if !platform::try_acquire_single_instance() {
        return;
    }

    let settings = AppSettings::load();
    let rt = match tokio::runtime::Builder::new_multi_thread()
        .enable_all()
        .thread_name("mihome-backend")
        .build()
    {
        Ok(runtime) => runtime,
        Err(error) => {
            log::error("启动异步运行时", error.to_string());
            return;
        }
    };

    let notifications = Arc::new(NotificationCenter::load());
    let (events_tx, events_rx) = async_channel::unbounded::<SessionEvent>();
    let session = Arc::new(InterconnectSession::new(events_tx));
    let clipboard_sync = Arc::new(ClipboardSyncService::new(session.clone(), &settings));
    let inbox = Arc::new(FileTransferInbox::new());

    let (hotkey, hotkey_pressed_rx) = HotkeyService::start();
    let (tray, tray_rx) = TrayService::start(ensure_tray_icon());

    log::info(format!(
        "小米互联启动：v{} · 管理员={} · 主题={}",
        env!("CARGO_PKG_VERSION"),
        if platform::is_elevated() { "是" } else { "否" },
        settings.theme
    ));

    let rt_handle = rt.handle().clone();
    gpui_platform::application()
        .with_assets(ui::assets::Assets)
        .with_quit_mode(QuitMode::LastWindowClosed)
        .run(move |cx: &mut App| {
            let fonts: Vec<Cow<'static, [u8]>> = vec![
                Cow::Borrowed(ui::assets::FONT_REGULAR),
                Cow::Borrowed(ui::assets::FONT_MEDIUM),
                Cow::Borrowed(ui::assets::FONT_DEMIBOLD),
            ];
            if let Err(error) = cx.text_system().add_fonts(fonts) {
                log::warn(format!("加载 MiSans 字体失败：{error}"));
            }

            let bounds = Bounds::centered(None, size(px(1160.), px(756.)), cx);
            let options = WindowOptions {
                window_bounds: Some(WindowBounds::Windowed(bounds)),
                titlebar: Some(TitlebarOptions {
                    title: Some("小米互联".into()),
                    appears_transparent: true,
                    ..Default::default()
                }),
                window_background: WindowBackgroundAppearance::Opaque,
                window_min_size: Some(size(px(900.), px(620.))),
                is_resizable: true,
                is_minimizable: true,
                focus: true,
                show: true,
                ..Default::default()
            };

            let task = cx.open_window(options, move |window, cx| {
                let main_window = window.window_handle();
                cx.new(|cx| {
                    ui::root::Root::new(
                        cx,
                        main_window,
                        settings,
                        session,
                        rt_handle,
                        notifications,
                        clipboard_sync,
                        inbox,
                        hotkey,
                        hotkey_pressed_rx,
                        tray,
                        tray_rx,
                        events_rx,
                    )
                })
            });

            cx.spawn(async move |cx| {
                if let Err(error) = task.await {
                    log::error("打开主窗口", error.to_string());
                    cx.update(|cx| cx.quit());
                }
            })
            .detach();

            cx.activate(true);
        });
}

/// 托盘图标落地到数据目录（`LoadImageW` 只接受文件路径；内嵌 ico 首次写入）。
fn ensure_tray_icon() -> PathBuf {
    let directory = util::data_directory();
    let path = directory.join("mihome.ico");
    if !path.exists() {
        let _ = std::fs::create_dir_all(&directory);
        if let Err(error) = std::fs::write(&path, ui::assets::APP_ICON) {
            log::warn(format!("写入托盘图标失败（{}）：{error}", path.display()));
        }
    }
    path
}
