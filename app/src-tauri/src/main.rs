//! ImageResize desktop shell (Tauri 2).
//! Runs the self-contained .NET 11 `ir-sidecar` behind a token-protected loopback API,
//! coordinates single-instance file handoffs (Windows COM `--files-list`, macOS `Opened`,
//! Linux `%F`, native drag-and-drop), manages OS file-manager integrations, and handles signed updates.

#![cfg_attr(not(debug_assertions), windows_subsystem = "windows")]

mod drop;
mod open_files;
mod os_integration;
mod sidecar;
mod updates;
mod window;

use std::sync::{Arc, Mutex};
use tauri::{AppHandle, Manager, RunEvent, State};

use open_files::PendingFiles;
use os_integration::OsIntegrationStatus;
use sidecar::{Sidecar, SidecarStatePayload};
use updates::{Arrival, UpdateCheck, Updates};

struct ShellState {
    sidecar: Arc<Sidecar>,
    pending_files: Mutex<PendingFiles>,
}

#[tauri::command]
fn sidecar_state(state: State<'_, ShellState>) -> SidecarStatePayload {
    state.sidecar.state()
}

#[tauri::command]
fn restart_sidecar(state: State<'_, ShellState>) -> bool {
    state.sidecar.retry()
}

#[tauri::command]
fn take_pending_open_files(state: State<'_, ShellState>) -> Vec<String> {
    let mut guard = state
        .pending_files
        .lock()
        .unwrap_or_else(std::sync::PoisonError::into_inner);
    guard.take()
}

#[tauri::command]
fn shell_info(app: AppHandle) -> serde_json::Value {
    let pkg = app.package_info();
    serde_json::json!({
        "version": pkg.version.to_string(),
        "platform": std::env::consts::OS,
        "arch": std::env::consts::ARCH,
        "updateArrival": updates::arrival(),
        "logsDir": app.path().app_log_dir().ok().map(|p| p.to_string_lossy().into_owned()),
    })
}

#[tauri::command]
fn os_integration_status() -> OsIntegrationStatus {
    os_integration::status()
}

#[tauri::command]
fn os_integration_install() -> Result<OsIntegrationStatus, String> {
    os_integration::install()
}

#[tauri::command]
fn os_integration_uninstall() -> Result<OsIntegrationStatus, String> {
    os_integration::uninstall()
}

#[tauri::command]
fn os_integration_cleanup_legacy() -> Result<OsIntegrationStatus, String> {
    os_integration::cleanup_legacy()
}

#[tauri::command]
async fn update_check(app: AppHandle) -> Result<UpdateCheck, String> {
    updates::check(&app).await
}

#[tauri::command]
async fn update_install(app: AppHandle, version: String) -> Result<(), String> {
    updates::install(&app, &version).await
}

#[tauri::command]
fn update_arrival() -> Arrival {
    updates::arrival()
}

fn main() {
    let raw_args: Vec<String> = std::env::args_os()
        .map(|a| a.to_string_lossy().into_owned())
        .collect();

    let context = tauri::generate_context!();
    let mut builder = tauri::Builder::default();

    // Register single-instance first so secondary launches immediately forward files and exit.
    if std::env::var_os("IR_TEST_PROFILE").is_none() {
        builder = builder.plugin(tauri_plugin_single_instance::init(
            open_files::on_second_launch,
        ));
    }

    let app = builder
        .plugin(
            tauri_plugin_log::Builder::new()
                .level(log::LevelFilter::Info)
                .build(),
        )
        .plugin(
            tauri_plugin_window_state::Builder::new()
                .with_state_flags(window::state_flags())
                .build(),
        )
        .plugin(tauri_plugin_dialog::init())
        .plugin(tauri_plugin_notification::init())
        .plugin(tauri_plugin_opener::init())
        .plugin(tauri_plugin_updater::Builder::new().build())
        .plugin(tauri_plugin_store::Builder::new().build())
        .manage(Updates::default())
        .invoke_handler(tauri::generate_handler![
            sidecar_state,
            restart_sidecar,
            take_pending_open_files,
            shell_info,
            os_integration_status,
            os_integration_install,
            os_integration_uninstall,
            os_integration_cleanup_legacy,
            update_check,
            update_install,
            update_arrival,
        ])
        .on_window_event(window::on_event)
        .setup(move |app| {
            let handle = app.handle();
            let cwd = std::env::current_dir().unwrap_or_default();
            let initial_paths = open_files::extract_paths(&raw_args, &cwd);

            let sidecar = Arc::new(Sidecar::new(handle.clone()));
            let state = ShellState {
                sidecar: Arc::clone(&sidecar),
                pending_files: Mutex::new(PendingFiles::new(initial_paths)),
            };
            app.manage(state);

            // Auto-migrate legacy macOS Quick Action on first launch if detected.
            #[cfg(target_os = "macos")]
            os_integration::auto_migrate_macos_workflow();

            // Start the .NET 11 sidecar on a background thread while the window paints.
            sidecar.start();
            log::info!("ImageResize {} started", handle.package_info().version);

            window::create(handle)?;
            Ok(())
        })
        .build(context)
        .expect("Failed to build ImageResize Tauri application");

    app.run(on_run_event);
}

fn on_run_event(app: &AppHandle, event: RunEvent) {
    match event {
        RunEvent::Exit => {
            if let Some(state) = app.try_state::<ShellState>() {
                state.sidecar.stop();
            }
        }
        #[cfg(target_os = "macos")]
        RunEvent::Reopen { .. } => window::show(app),
        #[cfg(target_os = "macos")]
        RunEvent::Opened { urls } => open_files::on_macos_opened(app, &urls),
        _ => {}
    }
}
