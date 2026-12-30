import { useState } from 'react';
import * as Dialog from '@radix-ui/react-dialog';
import {
  AlertTriangle,
  CheckCircle2,
  Download,
  FolderOpen,
  Info,
  MonitorCog,
  Plus,
  RefreshCw,
  Sliders,
  Trash2,
  X,
  Zap,
} from 'lucide-react';
import { formatBytes } from '../lib/format';
import type {
  HealthInfo,
  OsIntegrationStatus,
  ResizePreset,
  ShellInfo,
  SidecarSettings,
  ThemePreference,
  UpdateCheck,
  UpdateProgress,
  WatchFolderRule,
} from '../types';

interface SettingsDialogProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  settings: SidecarSettings;
  presets: ResizePreset[];
  health: HealthInfo | null;
  shellInfo: ShellInfo | null;
  osIntegration: OsIntegrationStatus | null;
  updateCheck: UpdateCheck | null;
  updateProgress: UpdateProgress | null;
  checkingUpdates: boolean;
  installingUpdate: boolean;
  onSaveSettings: (next: SidecarSettings) => Promise<void>;
  onPickFolder: (title?: string) => Promise<string | null>;
  onOpenLogsFolder: () => void;
  onInstallIntegration: () => Promise<void>;
  onUninstallIntegration: () => Promise<void>;
  onCleanupLegacy: () => Promise<void>;
  onCheckUpdates: () => Promise<void>;
  onInstallUpdate: (version: string) => Promise<void>;
}

type SettingsTab = 'general' | 'watch' | 'integration' | 'updates' | 'about';

export function SettingsDialog({
  open,
  onOpenChange,
  settings,
  presets,
  health,
  shellInfo,
  osIntegration,
  updateCheck,
  updateProgress,
  checkingUpdates,
  installingUpdate,
  onSaveSettings,
  onPickFolder,
  onOpenLogsFolder,
  onInstallIntegration,
  onUninstallIntegration,
  onCleanupLegacy,
  onCheckUpdates,
  onInstallUpdate,
}: SettingsDialogProps) {
  const [tab, setTab] = useState<SettingsTab>('general');
  const [busyOs, setBusyOs] = useState(false);

  const updateSettings = (patch: Partial<SidecarSettings>) => {
    void onSaveSettings({ ...settings, ...patch });
  };

  const handleAddWatchFolder = async () => {
    const folder = await onPickFolder('Choose Watch Folder');
    if (!folder) return;
    const rule: WatchFolderRule = {
      id: `wf-${Date.now()}`,
      folderPath: folder,
      presetId: settings.defaultPresetId || presets[0]?.id || 'web-hero',
      outputFolder: null,
      enabled: true,
      includeSubfolders: false,
    };
    updateSettings({ watchFolders: [...settings.watchFolders, rule] });
  };

  const handleUpdateWatchRule = (id: string, patch: Partial<WatchFolderRule>) => {
    updateSettings({
      watchFolders: settings.watchFolders.map((r) => (r.id === id ? { ...r, ...patch } : r)),
    });
  };

  const handleDeleteWatchRule = (id: string) => {
    updateSettings({
      watchFolders: settings.watchFolders.filter((r) => r.id !== id),
    });
  };

  const runOsAction = async (fn: () => Promise<void>) => {
    setBusyOs(true);
    try {
      await fn();
    } finally {
      setBusyOs(false);
    }
  };

  const navItems: { id: SettingsTab; label: string; icon: typeof Sliders }[] = [
    { id: 'general', label: 'General', icon: Sliders },
    { id: 'watch', label: 'Watch Folders', icon: Zap },
    { id: 'integration', label: 'OS Integration', icon: MonitorCog },
    { id: 'updates', label: 'Updates', icon: Download },
    { id: 'about', label: 'About', icon: Info },
  ];

  return (
    <Dialog.Root open={open} onOpenChange={onOpenChange}>
      <Dialog.Portal>
        <Dialog.Overlay className="fixed inset-0 z-40 bg-slate-950/50 backdrop-blur-xs" />
        <Dialog.Content
          aria-describedby={undefined}
          className="fixed top-1/2 left-1/2 z-50 flex h-[560px] w-[min(92vw,760px)] -translate-x-1/2 -translate-y-1/2 overflow-hidden rounded-2xl border border-slate-200 bg-white shadow-2xl dark:border-slate-800 dark:bg-[#161922]"
        >
          {/* Left sidebar */}
          <div className="flex w-48 shrink-0 flex-col border-r border-slate-200 bg-slate-50/80 p-3 dark:border-slate-800 dark:bg-[#11141c]">
            <Dialog.Title className="px-2.5 py-2 text-sm font-semibold text-slate-900 dark:text-white">
              Settings
            </Dialog.Title>
            <nav className="mt-2 space-y-1" aria-label="Settings sections">
              {navItems.map(({ id, label, icon: Icon }) => (
                <button
                  key={id}
                  type="button"
                  onClick={() => setTab(id)}
                  className={`flex w-full items-center gap-2.5 rounded-lg px-2.5 py-2 text-left text-xs font-medium transition ${
                    tab === id
                      ? 'bg-blue-600 text-white shadow-2xs'
                      : 'text-slate-600 hover:bg-slate-200/70 dark:text-slate-400 dark:hover:bg-slate-800 dark:hover:text-slate-200'
                  }`}
                >
                  <Icon className="h-4 w-4 shrink-0" />
                  <span>{label}</span>
                  {id === 'integration' && osIntegration?.legacyDetected && (
                    <span className="ml-auto h-2 w-2 rounded-full bg-amber-400" />
                  )}
                </button>
              ))}
            </nav>
          </div>

          {/* Right content */}
          <div className="flex min-w-0 flex-1 flex-col">
            <div className="flex items-center justify-between border-b border-slate-200/80 px-5 py-3.5 dark:border-slate-800">
              <h3 className="text-sm font-semibold text-slate-900 dark:text-white">
                {navItems.find((n) => n.id === tab)?.label}
              </h3>
              <Dialog.Close asChild>
                <button
                  type="button"
                  aria-label="Close settings"
                  className="rounded-lg p-1 text-slate-400 hover:bg-slate-100 hover:text-slate-700 dark:hover:bg-slate-800 dark:hover:text-slate-200"
                >
                  <X className="h-4 w-4" />
                </button>
              </Dialog.Close>
            </div>

            <div className="flex-1 space-y-5 overflow-y-auto p-5 text-xs">
              {tab === 'general' && (
                <div className="space-y-4">
                  <div className="flex items-center justify-between">
                    <div>
                      <p className="font-medium text-slate-900 dark:text-slate-100">Appearance</p>
                      <p className="text-slate-500">Choose Light, Dark, or follow system theme.</p>
                    </div>
                    <select
                      aria-label="Theme preference"
                      value={settings.theme}
                      onChange={(e) => updateSettings({ theme: e.target.value as ThemePreference })}
                      className="rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 text-xs dark:border-slate-700 dark:bg-slate-900"
                    >
                      <option value="system">System</option>
                      <option value="light">Light</option>
                      <option value="dark">Dark</option>
                    </select>
                  </div>

                  <div className="flex items-center justify-between">
                    <div>
                      <p className="font-medium text-slate-900 dark:text-slate-100">Default Preset</p>
                      <p className="text-slate-500">Applied automatically when opening images.</p>
                    </div>
                    <select
                      aria-label="Default preset"
                      value={settings.defaultPresetId}
                      onChange={(e) => updateSettings({ defaultPresetId: e.target.value })}
                      className="rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 text-xs dark:border-slate-700 dark:bg-slate-900"
                    >
                      {presets.map((p) => (
                        <option key={p.id} value={p.id}>
                          {p.name}
                        </option>
                      ))}
                    </select>
                  </div>

                  <div className="space-y-1.5">
                    <div className="flex items-center justify-between">
                      <span className="font-medium text-slate-900 dark:text-slate-100">
                        Batch Worker Parallelism
                      </span>
                      <span className="font-mono font-semibold text-blue-600 dark:text-blue-400">
                        {settings.maxParallelism} threads
                      </span>
                    </div>
                    <input
                      type="range"
                      min={1}
                      max={16}
                      value={settings.maxParallelism}
                      onChange={(e) => updateSettings({ maxParallelism: Number(e.target.value) })}
                      className="w-full accent-blue-600"
                    />
                  </div>

                  <label className="flex cursor-pointer items-center justify-between">
                    <div>
                      <p className="font-medium text-slate-900 dark:text-slate-100">
                        Preserve file modified timestamps
                      </p>
                      <p className="text-slate-500">Keep source file LastWriteTime on resized outputs.</p>
                    </div>
                    <input
                      type="checkbox"
                      checked={settings.preserveTimestamps}
                      onChange={(e) => updateSettings({ preserveTimestamps: e.target.checked })}
                      className="h-4 w-4 accent-blue-600"
                    />
                  </label>

                  <label className="flex cursor-pointer items-center justify-between">
                    <div>
                      <p className="font-medium text-slate-900 dark:text-slate-100">
                        Check for updates automatically
                      </p>
                      <p className="text-slate-500">Verify signed GitHub releases on startup.</p>
                    </div>
                    <input
                      type="checkbox"
                      checked={settings.checkUpdatesAutomatically}
                      onChange={(e) => updateSettings({ checkUpdatesAutomatically: e.target.checked })}
                      className="h-4 w-4 accent-blue-600"
                    />
                  </label>
                </div>
              )}

              {tab === 'watch' && (
                <div className="space-y-4">
                  <div className="flex items-center justify-between">
                    <p className="text-slate-600 dark:text-slate-400">
                      Automatically resize new images dropped into watched folders using any preset.
                    </p>
                    <button
                      type="button"
                      onClick={handleAddWatchFolder}
                      className="inline-flex shrink-0 items-center gap-1.5 rounded-lg bg-blue-600 px-3 py-1.5 text-xs font-semibold text-white hover:bg-blue-700"
                    >
                      <Plus className="h-3.5 w-3.5" />
                      Add Folder
                    </button>
                  </div>

                  {settings.watchFolders.length === 0 ? (
                    <div className="rounded-xl border border-dashed border-slate-300 p-6 text-center text-slate-500 dark:border-slate-700">
                      No watch folders configured yet. Click <strong>Add Folder</strong> to automate a drop
                      inbox.
                    </div>
                  ) : (
                    <div className="space-y-2.5">
                      {settings.watchFolders.map((rule) => (
                        <div
                          key={rule.id}
                          className="space-y-2 rounded-xl border border-slate-200 bg-slate-50/70 p-3 dark:border-slate-800 dark:bg-slate-900/50"
                        >
                          <div className="flex items-center justify-between gap-2">
                            <span className="truncate font-mono text-[11px] font-medium text-slate-900 dark:text-slate-100">
                              {rule.folderPath}
                            </span>
                            <div className="flex items-center gap-2">
                              <input
                                type="checkbox"
                                aria-label="Enable watch folder"
                                checked={rule.enabled}
                                onChange={(e) =>
                                  handleUpdateWatchRule(rule.id, { enabled: e.target.checked })
                                }
                                className="h-4 w-4 accent-blue-600"
                              />
                              <button
                                type="button"
                                aria-label="Delete watch folder"
                                onClick={() => handleDeleteWatchRule(rule.id)}
                                className="text-slate-400 hover:text-red-500"
                              >
                                <Trash2 className="h-3.5 w-3.5" />
                              </button>
                            </div>
                          </div>
                          <div className="flex items-center gap-2">
                            <select
                              aria-label="Watch folder preset"
                              value={rule.presetId}
                              onChange={(e) => handleUpdateWatchRule(rule.id, { presetId: e.target.value })}
                              className="flex-1 rounded-lg border border-slate-200 bg-white px-2 py-1 text-xs dark:border-slate-700 dark:bg-slate-900"
                            >
                              {presets.map((p) => (
                                <option key={p.id} value={p.id}>
                                  {p.name}
                                </option>
                              ))}
                            </select>
                            <label className="inline-flex items-center gap-1.5 text-[11px] text-slate-600 dark:text-slate-400">
                              <input
                                type="checkbox"
                                checked={rule.includeSubfolders}
                                onChange={(e) =>
                                  handleUpdateWatchRule(rule.id, {
                                    includeSubfolders: e.target.checked,
                                  })
                                }
                                className="accent-blue-600"
                              />
                              Subfolders
                            </label>
                          </div>
                        </div>
                      ))}
                    </div>
                  )}
                </div>
              )}

              {tab === 'integration' && (
                <div className="space-y-4">
                  <p className="text-slate-600 dark:text-slate-400">
                    Manage native right-click menu integration for your file manager. No administrator rights
                    required on v4.0+.
                  </p>

                  {osIntegration?.legacyDetected && (
                    <div className="flex items-start justify-between gap-3 rounded-xl border border-amber-300 bg-amber-50 p-3 text-amber-900 dark:border-amber-800 dark:bg-amber-950/40 dark:text-amber-200">
                      <div className="flex items-start gap-2">
                        <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0 text-amber-600" />
                        <p>{osIntegration.legacyDetail}</p>
                      </div>
                      <button
                        type="button"
                        disabled={busyOs}
                        onClick={() => runOsAction(onCleanupLegacy)}
                        className="shrink-0 rounded-lg bg-amber-600 px-3 py-1.5 text-xs font-semibold text-white hover:bg-amber-700"
                      >
                        Clean Up Legacy
                      </button>
                    </div>
                  )}

                  <div className="space-y-2">
                    {(osIntegration?.items ?? []).map((item) => (
                      <div
                        key={item.id}
                        className="flex items-start justify-between gap-3 rounded-xl border border-slate-200 p-3 dark:border-slate-800"
                      >
                        <div>
                          <p className="font-medium text-slate-900 dark:text-slate-100">{item.label}</p>
                          <p className="mt-0.5 text-[11px] text-slate-500">{item.detail}</p>
                        </div>
                        <span
                          className={`inline-flex shrink-0 items-center gap-1 rounded-full px-2 py-0.5 text-[11px] font-medium ${
                            item.installed
                              ? 'bg-emerald-50 text-emerald-700 dark:bg-emerald-950/60 dark:text-emerald-300'
                              : 'bg-slate-100 text-slate-600 dark:bg-slate-800 dark:text-slate-400'
                          }`}
                        >
                          {item.installed ? (
                            <>
                              <CheckCircle2 className="h-3 w-3" /> Installed
                            </>
                          ) : (
                            'Not Installed'
                          )}
                        </span>
                      </div>
                    ))}
                  </div>

                  <div className="flex items-center gap-2">
                    <button
                      type="button"
                      disabled={busyOs}
                      onClick={() => runOsAction(onInstallIntegration)}
                      className="rounded-lg bg-blue-600 px-3.5 py-2 text-xs font-semibold text-white hover:bg-blue-700 disabled:opacity-50"
                    >
                      Install / Repair Integration
                    </button>
                    <button
                      type="button"
                      disabled={busyOs}
                      onClick={() => runOsAction(onUninstallIntegration)}
                      className="rounded-lg border border-slate-200 px-3.5 py-2 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-50 dark:border-slate-700 dark:text-slate-300 dark:hover:bg-slate-800"
                    >
                      Remove Integration
                    </button>
                  </div>
                </div>
              )}

              {tab === 'updates' && (
                <div className="space-y-4">
                  <div className="flex items-center justify-between rounded-xl border border-slate-200 p-4 dark:border-slate-800">
                    <div>
                      <p className="font-semibold text-slate-900 dark:text-white">
                        ImageResize v{shellInfo?.version ?? health?.version ?? '4.0.0'}
                      </p>
                      <p className="mt-0.5 text-slate-500">
                        {updateCheck?.available
                          ? `Update v${updateCheck.available.version} is available.`
                          : 'Updates are cryptographically signed via Minisign.'}
                      </p>
                    </div>
                    <button
                      type="button"
                      disabled={checkingUpdates}
                      onClick={onCheckUpdates}
                      className="inline-flex items-center gap-1.5 rounded-lg border border-slate-200 bg-white px-3 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 disabled:opacity-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200"
                    >
                      <RefreshCw className={`h-3.5 w-3.5 ${checkingUpdates ? 'animate-spin' : ''}`} />
                      Check Now
                    </button>
                  </div>

                  {updateCheck?.available && (
                    <div className="space-y-3 rounded-xl border border-blue-200 bg-blue-50/70 p-4 dark:border-blue-900/60 dark:bg-blue-950/30">
                      <p className="font-semibold text-blue-900 dark:text-blue-200">
                        Version {updateCheck.available.version} Available
                      </p>
                      {updateCheck.available.notes && (
                        <p className="whitespace-pre-wrap text-slate-700 dark:text-slate-300">
                          {updateCheck.available.notes}
                        </p>
                      )}
                      {updateProgress && (
                        <p className="font-mono text-[11px] text-blue-700 dark:text-blue-300">
                          Downloading: {formatBytes(updateProgress.downloaded)}
                          {updateProgress.total ? ` / ${formatBytes(updateProgress.total)}` : ''}
                        </p>
                      )}
                      {shellInfo?.updateArrival === 'download' ? (
                        <p className="text-slate-600 dark:text-slate-400">
                          This Linux package is managed by your package manager. Download the newest release
                          from GitHub Releases.
                        </p>
                      ) : (
                        <button
                          type="button"
                          disabled={installingUpdate}
                          onClick={() => onInstallUpdate(updateCheck.available!.version)}
                          className="rounded-lg bg-blue-600 px-3.5 py-2 text-xs font-semibold text-white hover:bg-blue-700 disabled:opacity-50"
                        >
                          {installingUpdate ? 'Installing…' : 'Download & Restart'}
                        </button>
                      )}
                    </div>
                  )}
                </div>
              )}

              {tab === 'about' && (
                <div className="space-y-4">
                  <div className="rounded-xl border border-slate-200 bg-slate-50/70 p-4 dark:border-slate-800 dark:bg-slate-900/50">
                    <dl className="grid grid-cols-2 gap-y-2.5 text-xs">
                      <dt className="text-slate-500">Desktop App</dt>
                      <dd className="font-mono font-medium text-slate-900 dark:text-slate-100">
                        v{shellInfo?.version ?? '4.0.0'} ({shellInfo?.platform}/{shellInfo?.arch})
                      </dd>
                      <dt className="text-slate-500">ImageResize.Core</dt>
                      <dd className="font-mono font-medium text-slate-900 dark:text-slate-100">
                        v{health?.coreVersion ?? '4.0.0'}
                      </dd>
                      <dt className="text-slate-500">Bundled Runtime</dt>
                      <dd className="font-mono font-medium text-slate-900 dark:text-slate-100">
                        {health?.runtime ?? '.NET 11 (Self-Contained)'}
                      </dd>
                      <dt className="text-slate-500">SkiaSharp Codec</dt>
                      <dd className="font-mono font-medium text-slate-900 dark:text-slate-100">
                        v{health?.skiaVersion ?? '4.159.0'}
                      </dd>
                      <dt className="text-slate-500">Magick.NET Codec</dt>
                      <dd className="font-mono font-medium text-slate-900 dark:text-slate-100">
                        v{health?.magickVersion ?? '15.1.2'}
                      </dd>
                      <dt className="text-slate-500">License</dt>
                      <dd className="font-medium text-slate-900 dark:text-slate-100">
                        MIT &amp; Apache 2.0 (100% Open Source)
                      </dd>
                    </dl>
                  </div>

                  <button
                    type="button"
                    onClick={onOpenLogsFolder}
                    className="inline-flex items-center gap-1.5 rounded-lg border border-slate-200 px-3.5 py-2 text-xs font-medium text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:text-slate-300 dark:hover:bg-slate-800"
                  >
                    <FolderOpen className="h-3.5 w-3.5" />
                    Open Logs Folder
                  </button>
                </div>
              )}
            </div>
          </div>
        </Dialog.Content>
      </Dialog.Portal>
    </Dialog.Root>
  );
}
