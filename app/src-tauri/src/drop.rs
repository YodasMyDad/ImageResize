//! Native window drag-and-drop bridge forwarding files and folders to the React UI.

use serde::Serialize;
use tauri::{AppHandle, DragDropEvent, Emitter};

use crate::window::MAIN_WINDOW;

pub const DRAG_DROP_EVENT: &str = "shell://drag-drop";

#[derive(Clone, Debug, Serialize)]
#[serde(tag = "type", rename_all = "camelCase")]
pub enum DragDropPayload {
    Enter { paths: Vec<String> },
    Drop { paths: Vec<String> },
    Leave,
}

pub fn forward(app: &AppHandle, event: &DragDropEvent) {
    let payload = match event {
        DragDropEvent::Enter { paths, .. } => DragDropPayload::Enter {
            paths: paths.iter().map(|p| p.to_string_lossy().into_owned()).collect(),
        },
        DragDropEvent::Drop { paths, .. } => DragDropPayload::Drop {
            paths: paths.iter().map(|p| p.to_string_lossy().into_owned()).collect(),
        },
        DragDropEvent::Leave => DragDropPayload::Leave,
        _ => return,
    };

    let _ = app.emit_to(MAIN_WINDOW, DRAG_DROP_EVENT, &payload);
}
