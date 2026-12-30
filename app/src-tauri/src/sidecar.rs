//! Lifecycle manager for the self-contained .NET 11 `ir-sidecar` backend.
//! Mirrors ShoutingIguana's zero-orphan architecture: 64-char random bearer token, strict origin
//! allowlist, `--stdin-lifeline`, `IR_PARENT_PID`, Windows Job Object (`KILL_ON_JOB_CLOSE`),
//! and per-version `DOTNET_BUNDLE_EXTRACT_BASE_DIR` inside app local data (never `%TEMP%`).

use std::ffi::OsString;
use std::io::{BufRead, BufReader, Write};
use std::path::PathBuf;
use std::process::{Child, ChildStdin, Command, Stdio};
use std::sync::{Arc, Mutex};
use std::thread;
use std::time::Duration;

use serde::{Deserialize, Serialize};
use tauri::{AppHandle, Emitter, Manager};

use crate::window::MAIN_WINDOW;

pub const STATE_EVENT: &str = "sidecar://state";
const BINARY_NAME: &str = if cfg!(windows) { "ir-sidecar.exe" } else { "ir-sidecar" };
pub const WEBVIEW_ORIGIN: &str = if cfg!(windows) { "http://tauri.localhost" } else { "tauri://localhost" };

#[derive(Clone, Debug, Serialize)]
#[serde(tag = "status", rename_all = "camelCase")]
pub enum SidecarState {
    Starting,
    Ready {
        port: u16,
        token: String,
        version: String,
    },
    Failed {
        message: String,
    },
}

#[derive(Clone, Debug, Serialize)]
pub struct SidecarStatePayload {
    #[serde(flatten)]
    pub state: SidecarState,
    pub seq: u64,
}

#[derive(Deserialize)]
struct ReadyLine {
    event: String,
    port: u16,
    version: String,
}

struct RunningChild {
    child: Child,
    stdin: Option<ChildStdin>,
}

struct Inner {
    seq: u64,
    payload: SidecarStatePayload,
    running: Option<RunningChild>,
    quitting: bool,
}

pub struct Sidecar {
    app: AppHandle,
    inner: Mutex<Inner>,
}

impl Sidecar {
    pub fn new(app: AppHandle) -> Self {
        Self {
            app,
            inner: Mutex::new(Inner {
                seq: 0,
                payload: SidecarStatePayload {
                    state: SidecarState::Starting,
                    seq: 0,
                },
                running: None,
                quitting: false,
            }),
        }
    }

    pub fn state(&self) -> SidecarStatePayload {
        self.inner
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner)
            .payload
            .clone()
    }

    pub fn start(self: &Arc<Self>) {
        self.publish(SidecarState::Starting);
        let this = Arc::clone(self);
        let _ = thread::Builder::new()
            .name("ir-sidecar-spawn".into())
            .spawn(move || this.spawn_process());
    }

    pub fn retry(self: &Arc<Self>) -> bool {
        {
            let inner = self
                .inner
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            if inner.quitting || inner.running.is_some() {
                return false;
            }
        }
        self.start();
        true
    }

    pub fn stop(&self) {
        let running = {
            let mut inner = self
                .inner
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            inner.quitting = true;
            inner.running.take()
        };

        if let Some(mut proc) = running {
            if let Some(mut stdin) = proc.stdin.take() {
                let _ = stdin.write_all(b"shutdown\n");
                let _ = stdin.flush();
            }
            for _ in 0..40 {
                if proc.child.try_wait().ok().flatten().is_some() {
                    return;
                }
                thread::sleep(Duration::from_millis(50));
            }
            let _ = proc.child.kill();
            let _ = proc.child.wait();
        }
    }

    fn spawn_process(self: &Arc<Self>) {
        let Some(binary) = resolve_sidecar_binary() else {
            self.publish(SidecarState::Failed {
                message: format!("Engine binary ({BINARY_NAME}) not found next to the application."),
            });
            return;
        };

        let token = match generate_token() {
            Ok(t) => t,
            Err(e) => {
                self.publish(SidecarState::Failed {
                    message: format!("Failed to generate sidecar security token: {e}"),
                });
                return;
            }
        };

        let state_dir = self.resolve_state_dir();
        let _ = std::fs::create_dir_all(&state_dir);

        let mut origins = WEBVIEW_ORIGIN.to_owned();
        if cfg!(debug_assertions) {
            if let Some(dev_url) = self.app.config().build.dev_url.as_ref() {
                let dev_origin = dev_url.origin().ascii_serialization();
                if dev_origin != WEBVIEW_ORIGIN {
                    origins.push(',');
                    origins.push_str(&dev_origin);
                }
            }
        }

        let mut cmd = Command::new(&binary);
        cmd.arg("--stdin-lifeline")
            .arg("--state-dir")
            .arg(&state_dir)
            .env("IR_SIDECAR_TOKEN", &token)
            .env("IR_SIDECAR_ORIGINS", &origins)
            .env("IR_PARENT_PID", std::process::id().to_string())
            .stdin(Stdio::piped())
            .stdout(Stdio::piped())
            .stderr(Stdio::piped());

        if let Some(extract_dir) = self.prepare_extraction_dir() {
            cmd.env("DOTNET_BUNDLE_EXTRACT_BASE_DIR", extract_dir);
        }

        #[cfg(windows)]
        {
            use std::os::windows::process::CommandExt;
            cmd.creation_flags(windows_sys::Win32::System::Threading::CREATE_NO_WINDOW);
        }

        let mut child = match cmd.spawn() {
            Ok(c) => c,
            Err(e) => {
                self.publish(SidecarState::Failed {
                    message: format!("Could not start image engine: {e}"),
                });
                return;
            }
        };

        #[cfg(windows)]
        if let Err(e) = assign_kill_on_close_job(&child) {
            log::warn!("Could not assign sidecar to Windows Job Object: {e}");
        }

        let Some(stdout) = child.stdout.take() else {
            let _ = child.kill();
            self.publish(SidecarState::Failed {
                message: "Engine stdout was not captured.".into(),
            });
            return;
        };
        let stderr = child.stderr.take();
        let stdin = child.stdin.take();

        {
            let mut inner = self
                .inner
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            if inner.quitting {
                let _ = child.kill();
                return;
            }
            inner.running = Some(RunningChild { child, stdin });
        }

        if let Some(stderr) = stderr {
            let _ = thread::Builder::new()
                .name("ir-sidecar-stderr".into())
                .spawn(move || {
                    let reader = BufReader::new(stderr);
                    for line in reader.lines().map_while(Result::ok) {
                        if !line.trim().is_empty() {
                            log::warn!("[sidecar] {line}");
                        }
                    }
                });
        }

        let this = Arc::clone(self);
        let token_clone = token.clone();
        let _ = thread::Builder::new()
            .name("ir-sidecar-stdout".into())
            .spawn(move || {
                let reader = BufReader::new(stdout);
                let mut became_ready = false;
                for line in reader.lines().map_while(Result::ok) {
                    if let Ok(ready) = serde_json::from_str::<ReadyLine>(line.trim()) {
                        if ready.event == "ready" && ready.port > 0 {
                            became_ready = true;
                            log::info!(
                                "ImageResize engine ready on 127.0.0.1:{} (v{})",
                                ready.port,
                                ready.version
                            );
                            this.publish(SidecarState::Ready {
                                port: ready.port,
                                token: token_clone.clone(),
                                version: ready.version,
                            });
                            break;
                        }
                    }
                }
                if !became_ready {
                    let quitting = this
                        .inner
                        .lock()
                        .unwrap_or_else(std::sync::PoisonError::into_inner)
                        .quitting;
                    if !quitting {
                        this.publish(SidecarState::Failed {
                            message: "Image engine exited before reporting ready.".into(),
                        });
                    }
                }
            });
    }

    fn resolve_state_dir(&self) -> PathBuf {
        if let Some(override_dir) = std::env::var_os("IR_APP_STATE_DIR").filter(|v| !v.is_empty()) {
            return PathBuf::from(override_dir);
        }
        self.app
            .path()
            .app_local_data_dir()
            .unwrap_or_else(|_| std::env::temp_dir().join("ImageResize"))
            .join("state")
    }

    fn prepare_extraction_dir(&self) -> Option<OsString> {
        let root = self.app.path().app_local_data_dir().ok()?.join("engine");
        let version = self.app.package_info().version.to_string();
        let target = root.join(&version);
        if std::fs::create_dir_all(&target).is_err() {
            return None;
        }
        // Clean up unpacked extraction directories from previous versions automatically.
        if let Ok(entries) = std::fs::read_dir(&root) {
            for entry in entries.flatten() {
                if entry.file_name().to_string_lossy() != version
                    && entry.file_type().is_ok_and(|t| t.is_dir())
                {
                    let _ = std::fs::remove_dir_all(entry.path());
                }
            }
        }
        Some(target.into_os_string())
    }

    fn publish(&self, state: SidecarState) {
        let payload = {
            let mut inner = self
                .inner
                .lock()
                .unwrap_or_else(std::sync::PoisonError::into_inner);
            inner.seq += 1;
            inner.payload = SidecarStatePayload {
                state,
                seq: inner.seq,
            };
            inner.payload.clone()
        };
        let _ = self.app.emit_to(MAIN_WINDOW, STATE_EVENT, &payload);
    }
}

fn resolve_sidecar_binary() -> Option<PathBuf> {
    let exe = std::env::current_exe().ok()?;
    let dir = exe.parent()?;
    let direct = dir.join(BINARY_NAME);
    if direct.is_file() {
        return Some(direct);
    }
    // Dev fallback: Tauri dev keeps triple-suffixed binary inside binaries/.
    if let Ok(entries) = std::fs::read_dir(dir.join("binaries")) {
        for entry in entries.flatten() {
            let name = entry.file_name().to_string_lossy().to_string();
            if name.starts_with("ir-sidecar") && entry.path().is_file() {
                return Some(entry.path());
            }
        }
    }
    None
}

fn generate_token() -> Result<String, getrandom::Error> {
    const HEX: &[u8; 16] = b"0123456789abcdef";
    let mut bytes = [0u8; 32];
    getrandom::fill(&mut bytes)?;
    Ok(bytes
        .iter()
        .flat_map(|b| [HEX[(b >> 4) as usize], HEX[(b & 0x0f) as usize]])
        .map(char::from)
        .collect())
}

#[cfg(windows)]
fn assign_kill_on_close_job(child: &Child) -> std::io::Result<()> {
    use std::io;
    use std::os::windows::io::AsRawHandle;
    use std::sync::OnceLock;
    use windows_sys::Win32::Foundation::CloseHandle;
    use windows_sys::Win32::System::JobObjects::{
        AssignProcessToJobObject, CreateJobObjectW, JobObjectExtendedLimitInformation,
        SetInformationJobObject, JOBOBJECT_EXTENDED_LIMIT_INFORMATION,
        JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION, JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE,
    };

    static JOB: OnceLock<Result<usize, i32>> = OnceLock::new();
    let job = *JOB.get_or_init(|| unsafe {
        let handle = CreateJobObjectW(std::ptr::null(), std::ptr::null());
        if handle.is_null() {
            return Err(io::Error::last_os_error().raw_os_error().unwrap_or_default());
        }
        let mut limits: JOBOBJECT_EXTENDED_LIMIT_INFORMATION = std::mem::zeroed();
        limits.BasicLimitInformation.LimitFlags =
            JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE | JOB_OBJECT_LIMIT_DIE_ON_UNHANDLED_EXCEPTION;
        if SetInformationJobObject(
            handle,
            JobObjectExtendedLimitInformation,
            std::ptr::from_ref(&limits).cast(),
            std::mem::size_of::<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>() as u32,
        ) == 0
        {
            let err = io::Error::last_os_error().raw_os_error().unwrap_or_default();
            CloseHandle(handle);
            return Err(err);
        }
        Ok(handle as usize)
    });

    let handle = job.map_err(io::Error::from_raw_os_error)?;
    if unsafe { AssignProcessToJobObject(handle as _, child.as_raw_handle()) } == 0 {
        return Err(io::Error::last_os_error());
    }
    Ok(())
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn tokens_are_64_lowercase_hex_and_unique() {
        let a = generate_token().unwrap();
        let b = generate_token().unwrap();
        assert_eq!(a.len(), 64);
        assert!(a.bytes().all(|c| c.is_ascii_hexdigit() && !c.is_ascii_uppercase()));
        assert_ne!(a, b);
    }
}
