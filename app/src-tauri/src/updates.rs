//! Signed in-app updates via `tauri-plugin-updater` (mirrors ShoutingIguana's Arrival model).

use std::sync::Mutex;

use serde::Serialize;
use tauri::utils::config::BundleType;
use tauri::{AppHandle, Emitter, Manager};
use tauri_plugin_updater::{Update, UpdaterExt};

use crate::window::MAIN_WINDOW;
use crate::ShellState;

pub const PROGRESS_EVENT: &str = "shell://update-progress";

#[derive(Default)]
pub struct Updates {
    found: Mutex<Option<Update>>,
}

#[derive(Clone, Copy, Debug, PartialEq, Eq, Serialize)]
#[serde(rename_all = "camelCase")]
pub enum Arrival {
    InApp,
    Download,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct AvailableUpdate {
    pub version: String,
    pub date: Option<String>,
    pub notes: Option<String>,
}

#[derive(Clone, Debug, Serialize)]
#[serde(rename_all = "camelCase")]
pub struct UpdateCheck {
    pub current_version: String,
    pub available: Option<AvailableUpdate>,
}

#[derive(Clone, Copy, Debug, Serialize)]
struct UpdateProgress {
    downloaded: u64,
    total: Option<u64>,
}

pub fn arrival() -> Arrival {
    let running_as_appimage = std::env::var_os("APPIMAGE").is_some_and(|p| !p.is_empty());
    if cfg!(target_os = "linux")
        && !(running_as_appimage && matches!(tauri::utils::platform::bundle_type(), Some(BundleType::AppImage)))
    {
        Arrival::Download
    } else {
        Arrival::InApp
    }
}

pub async fn check(app: &AppHandle) -> Result<UpdateCheck, String> {
    let current_version = app.package_info().version.to_string();
    let updater = app
        .updater_builder()
        .build()
        .map_err(|e| format!("Updater unavailable: {e}"))?;

    let found = updater
        .check()
        .await
        .map_err(|e| format!("Could not check for updates: {e}"))?;

    let available = found.as_ref().map(|u| AvailableUpdate {
        version: u.version.clone(),
        date: u
            .raw_json
            .get("pub_date")
            .and_then(|v| v.as_str())
            .map(str::to_owned),
        notes: u
            .body
            .clone()
            .map(|n| n.trim().to_owned())
            .filter(|n| !n.is_empty()),
    });

    if let Some(state) = app.try_state::<Updates>() {
        *state
            .found
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner) = found;
    }

    Ok(UpdateCheck {
        current_version,
        available,
    })
}

pub async fn install(app: &AppHandle, version: &str) -> Result<(), String> {
    if arrival() == Arrival::Download {
        return Err("This Linux package is managed by your package manager. Download the newest release from GitHub.".into());
    }

    let update = app
        .try_state::<Updates>()
        .and_then(|u| {
            u.found
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner)
                .clone()
        })
        .filter(|u| u.version == version)
        .ok_or("Check for updates again before installing.")?;

    let mut downloaded: u64 = 0;
    let emitter = app.clone();
    let bytes = update
        .download(
            move |chunk, total| {
                downloaded += chunk as u64;
                let _ = emitter.emit_to(
                    MAIN_WINDOW,
                    PROGRESS_EVENT,
                    UpdateProgress { downloaded, total },
                );
            },
            || {},
        )
        .await
        .map_err(|e| format!("Update download or signature check failed: {e}"))?;

    // Stop the sidecar cleanly before replacing files on disk.
    if let Some(shell) = app.try_state::<ShellState>() {
        shell.sidecar.stop();
    }

    update
        .install(bytes)
        .map_err(|e| format!("Update install failed: {e}"))?;

    app.restart();
}
