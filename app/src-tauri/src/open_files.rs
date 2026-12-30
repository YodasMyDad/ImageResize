//! Collects file & folder paths from initial CLI args, Windows COM `--files-list <handoff_file>`,
//! secondary single-instance launches, and macOS `RunEvent::Opened` events.

use std::path::Path;

use tauri::{AppHandle, Emitter, Manager};

use crate::window::{self, MAIN_WINDOW};
use crate::ShellState;

pub const OPEN_FILES_EVENT: &str = "shell://open-files";
const FILES_LIST_FLAG: &str = "--files-list";

#[derive(Default)]
pub struct PendingFiles {
    paths: Vec<String>,
}

impl PendingFiles {
    pub fn new(initial: Vec<String>) -> Self {
        Self { paths: initial }
    }

    pub fn push_many(&mut self, incoming: Vec<String>) -> bool {
        let mut added = false;
        for p in incoming {
            if !self.paths.contains(&p) {
                self.paths.push(p);
                added = true;
            }
        }
        added
    }

    pub fn take(&mut self) -> Vec<String> {
        std::mem::take(&mut self.paths)
    }
}

/// Extracts files and directories from argv, expanding any `--files-list <handoff_file>` written by
/// `ir-shell-ext.dll` (and deleting the temporary handoff file after reading).
pub fn extract_paths(args: &[String], cwd: &Path) -> Vec<String> {
    let mut results: Vec<String> = Vec::new();
    let mut i = 1;
    while i < args.len() {
        let arg = &args[i];
        if arg == FILES_LIST_FLAG && i + 1 < args.len() {
            let list_path = Path::new(&args[i + 1]);
            if let Ok(content) = std::fs::read_to_string(list_path) {
                for line in content.lines() {
                    let trimmed = line.trim().trim_matches('"');
                    if !trimmed.is_empty() {
                        push_resolved(&mut results, trimmed, cwd);
                    }
                }
                let _ = std::fs::remove_file(list_path);
            }
            i += 2;
            continue;
        }

        if arg.starts_with('-') {
            i += 1;
            continue;
        }

        push_resolved(&mut results, arg, cwd);
        i += 1;
    }
    results
}

fn push_resolved(out: &mut Vec<String>, raw: &str, cwd: &Path) {
    let p = Path::new(raw);
    let candidate = if p.is_absolute() {
        p.to_path_buf()
    } else {
        cwd.join(p)
    };
    let full = std::path::absolute(&candidate)
        .unwrap_or(candidate)
        .to_string_lossy()
        .into_owned();
    if !out.contains(&full) {
        out.push(full);
    }
}

pub fn on_second_launch(app: &AppHandle, args: Vec<String>, cwd: String) {
    let paths = extract_paths(&args, Path::new(&cwd));
    window::show(app);
    forward(app, paths);
}

#[cfg(target_os = "macos")]
pub fn on_macos_opened(app: &AppHandle, urls: &[tauri::Url]) {
    let paths: Vec<String> = urls
        .iter()
        .filter_map(|u| u.to_file_path().ok())
        .map(|p| p.to_string_lossy().into_owned())
        .collect();
    window::show(app);
    forward(app, paths);
}

pub fn forward(app: &AppHandle, paths: Vec<String>) {
    if paths.is_empty() {
        return;
    }
    let Some(state) = app.try_state::<ShellState>() else {
        return;
    };
    let added = {
        let mut guard = state
            .pending_files
            .lock()
            .unwrap_or_else(std::sync::PoisonError::into_inner);
        guard.push_many(paths)
    };
    if added {
        let _ = app.emit_to(MAIN_WINDOW, OPEN_FILES_EVENT, ());
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn files_list_handoff_is_expanded_and_removed() {
        let tmp = std::env::temp_dir().join(format!("ir-handoff-test-{}.txt", std::process::id()));
        std::fs::write(&tmp, "C:\\a.jpg\nC:\\b.png\nC:\\a.jpg\n").unwrap();
        let args = vec![
            "imageresize".into(),
            FILES_LIST_FLAG.into(),
            tmp.to_string_lossy().into_owned(),
        ];
        let found = extract_paths(&args, &std::env::temp_dir());
        assert_eq!(found.len(), 2);
        assert!(!tmp.exists(), "temporary handoff file should be deleted after reading");
    }
}
