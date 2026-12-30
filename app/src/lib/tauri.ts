import { invoke } from '@tauri-apps/api/core';
import { listen, type UnlistenFn } from '@tauri-apps/api/event';
import { open as openDialog } from '@tauri-apps/plugin-dialog';
import { openPath, revealItemInDir } from '@tauri-apps/plugin-opener';
import type {
  DragDropEventPayload,
  OsIntegrationStatus,
  ShellInfo,
  SidecarStatePayload,
  UpdateCheck,
  UpdateProgress,
} from '../types';

declare global {
  interface Window {
    __TAURI_INTERNALS__?: unknown;
    __IR_DEV_SIDECAR__?: { port: number; token: string; version?: string };
  }
}

export function isTauriRuntime(): boolean {
  return typeof window !== 'undefined' && typeof window.__TAURI_INTERNALS__ !== 'undefined';
}

function readBrowserSidecarConfig(): SidecarStatePayload | null {
  if (typeof window === 'undefined') return null;
  if (window.__IR_DEV_SIDECAR__) {
    return {
      status: 'ready',
      port: window.__IR_DEV_SIDECAR__.port,
      token: window.__IR_DEV_SIDECAR__.token,
      version: window.__IR_DEV_SIDECAR__.version ?? '4.0.0',
      seq: 1,
    };
  }
  const params = new URLSearchParams(window.location.search);
  const port = Number.parseInt(params.get('sidecarPort') ?? '', 10);
  const token = params.get('sidecarToken') ?? '';
  if (Number.isFinite(port) && port > 0 && token.length >= 16) {
    return { status: 'ready', port, token, version: '4.0.0', seq: 1 };
  }
  return null;
}

export async function getSidecarState(): Promise<SidecarStatePayload> {
  if (!isTauriRuntime()) {
    return (
      readBrowserSidecarConfig() ?? {
        status: 'failed',
        message: 'Running outside desktop shell without sidecar connection parameters.',
        seq: 1,
      }
    );
  }
  return invoke<SidecarStatePayload>('sidecar_state');
}

export async function onSidecarState(handler: (payload: SidecarStatePayload) => void): Promise<UnlistenFn> {
  if (!isTauriRuntime()) return () => {};
  return listen<SidecarStatePayload>('sidecar://state', (e) => handler(e.payload));
}

export async function restartSidecar(): Promise<boolean> {
  if (!isTauriRuntime()) return false;
  return invoke<boolean>('restart_sidecar');
}

export async function takePendingOpenFiles(): Promise<string[]> {
  if (!isTauriRuntime()) {
    const params = new URLSearchParams(window.location.search);
    const initial = params.getAll('open');
    return initial.filter(Boolean);
  }
  return invoke<string[]>('take_pending_open_files');
}

export async function onOpenFiles(handler: () => void): Promise<UnlistenFn> {
  if (!isTauriRuntime()) return () => {};
  return listen('shell://open-files', () => handler());
}

export async function onDragDrop(handler: (payload: DragDropEventPayload) => void): Promise<UnlistenFn> {
  if (!isTauriRuntime()) return () => {};
  return listen<DragDropEventPayload>('shell://drag-drop', (e) => handler(e.payload));
}

export async function getShellInfo(): Promise<ShellInfo> {
  if (!isTauriRuntime()) {
    return {
      version: '4.0.0',
      platform: 'browser',
      arch: 'x86_64',
      updateArrival: 'inApp',
      logsDir: null,
    };
  }
  return invoke<ShellInfo>('shell_info');
}

export async function pickImageFiles(): Promise<string[]> {
  if (!isTauriRuntime()) return [];
  const selected = await openDialog({
    multiple: true,
    directory: false,
    title: 'Select Images to Resize',
    filters: [
      {
        name: 'Images',
        extensions: [
          'jpg',
          'jpeg',
          'png',
          'webp',
          'avif',
          'heic',
          'heif',
          'gif',
          'bmp',
          'tif',
          'tiff',
          'svg',
        ],
      },
    ],
  });
  if (!selected) return [];
  return Array.isArray(selected) ? selected : [selected];
}

export async function pickFolder(title = 'Select Folder'): Promise<string | null> {
  if (!isTauriRuntime()) return null;
  const selected = await openDialog({
    multiple: false,
    directory: true,
    title,
  });
  return typeof selected === 'string' ? selected : null;
}

export async function pickLogoFile(): Promise<string | null> {
  if (!isTauriRuntime()) return null;
  const selected = await openDialog({
    multiple: false,
    directory: false,
    title: 'Select Watermark Logo Image',
    filters: [{ name: 'Logo Images', extensions: ['png', 'webp', 'svg', 'jpg', 'jpeg'] }],
  });
  return typeof selected === 'string' ? selected : null;
}

export async function openFolderInOs(path: string): Promise<void> {
  if (!isTauriRuntime()) return;
  try {
    await openPath(path);
  } catch {
    await revealItemInDir(path);
  }
}

export async function revealFileInOs(path: string): Promise<void> {
  if (!isTauriRuntime()) return;
  await revealItemInDir(path);
}

export async function getOsIntegrationStatus(): Promise<OsIntegrationStatus> {
  if (!isTauriRuntime()) {
    return {
      platform: 'windows',
      items: [
        {
          id: 'explorer-images',
          label: 'Explorer right-click on images (COM IExplorerCommand)',
          installed: true,
          detail: 'Per-user HKCU registration supporting 1 to 10,000+ Desktop, OneDrive, and Explorer files.',
        },
        {
          id: 'explorer-folders',
          label: 'Explorer right-click on folders',
          installed: true,
          detail: 'Right-click any folder to batch-resize images inside it.',
        },
      ],
      legacyDetected: false,
      legacyDetail: null,
    };
  }
  return invoke<OsIntegrationStatus>('os_integration_status');
}

export async function installOsIntegration(): Promise<OsIntegrationStatus> {
  if (!isTauriRuntime()) return getOsIntegrationStatus();
  return invoke<OsIntegrationStatus>('os_integration_install');
}

export async function uninstallOsIntegration(): Promise<OsIntegrationStatus> {
  if (!isTauriRuntime()) return getOsIntegrationStatus();
  return invoke<OsIntegrationStatus>('os_integration_uninstall');
}

export async function cleanupLegacyIntegration(): Promise<OsIntegrationStatus> {
  if (!isTauriRuntime()) return getOsIntegrationStatus();
  return invoke<OsIntegrationStatus>('os_integration_cleanup_legacy');
}

export async function checkForUpdates(): Promise<UpdateCheck> {
  if (!isTauriRuntime()) {
    return { currentVersion: '4.0.0', available: null };
  }
  return invoke<UpdateCheck>('update_check');
}

export async function installUpdate(version: string): Promise<void> {
  if (!isTauriRuntime()) return;
  await invoke('update_install', { version });
}

export async function onUpdateProgress(handler: (progress: UpdateProgress) => void): Promise<UnlistenFn> {
  if (!isTauriRuntime()) return () => {};
  return listen<UpdateProgress>('shell://update-progress', (e) => handler(e.payload));
}
