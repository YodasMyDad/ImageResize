//! Main application window lifecycle: theme-matched pre-show background (no white flash in dark mode),
//! remembered window state, external links routed to browser, and native drag-drop forwarding.

use tauri::window::Color;
use tauri::{AppHandle, Manager, Theme, Url, WebviewUrl, WebviewWindowBuilder, Window, WindowEvent};
use tauri_plugin_opener::OpenerExt;
use tauri_plugin_window_state::StateFlags;

use crate::sidecar::WEBVIEW_ORIGIN;

pub const MAIN_WINDOW: &str = "main";

const LIGHT_BG: Color = Color(0xf8, 0xfa, 0xfc, 0xff);
const DARK_BG: Color = Color(0x0f, 0x11, 0x17, 0xff);

pub fn state_flags() -> StateFlags {
    StateFlags::SIZE | StateFlags::POSITION | StateFlags::MAXIMIZED
}

pub fn create(app: &AppHandle) -> tauri::Result<()> {
    let dev_server = if cfg!(debug_assertions) {
        app.config().build.dev_url.clone()
    } else {
        None
    };
    let opener = app.clone();

    let window = WebviewWindowBuilder::new(app, MAIN_WINDOW, WebviewUrl::default())
        .title("ImageResize")
        .inner_size(1240.0, 820.0)
        .min_inner_size(880.0, 600.0)
        .center()
        .visible(false)
        .on_navigation(move |url| should_allow_navigation(url, dev_server.as_ref(), &opener))
        .build()?;

    let dark = window.theme().is_ok_and(|t| t == Theme::Dark);
    let _ = window.set_background_color(Some(if dark { DARK_BG } else { LIGHT_BG }));

    window.show()?;
    let _ = window.set_focus();
    Ok(())
}

fn should_allow_navigation(url: &Url, dev_server: Option<&Url>, app: &AppHandle) -> bool {
    let app_origin = Url::parse(WEBVIEW_ORIGIN).ok();
    let is_app = app_origin
        .iter()
        .chain(dev_server)
        .any(|o| o.scheme() == url.scheme() && o.host_str() == url.host_str() && o.port_or_known_default() == url.port_or_known_default());
    if is_app || url.as_str() == "about:blank" {
        return true;
    }
    if matches!(url.scheme(), "http" | "https") {
        let _ = app.opener().open_url(url.as_str(), None::<&str>);
    }
    false
}

pub fn on_event(window: &Window, event: &WindowEvent) {
    if let WindowEvent::DragDrop(drag) = event {
        if window.label() == MAIN_WINDOW {
            crate::drop::forward(window.app_handle(), drag);
        }
    }
}

pub fn show(app: &AppHandle) {
    if let Some(window) = app.get_webview_window(MAIN_WINDOW) {
        let _ = window.show();
        let _ = window.unminimize();
        let _ = window.set_focus();
    }
}
