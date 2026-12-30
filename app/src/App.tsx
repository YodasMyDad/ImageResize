import { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import { AlertCircle, Loader2, RefreshCw } from 'lucide-react';
import { Toaster, toast } from 'sonner';
import { BatchProgressAndResults } from './components/BatchProgressAndResults';
import { CommandPalette, type PaletteAction } from './components/CommandPalette';
import { HeaderBar } from './components/HeaderBar';
import { InspectorPanel } from './components/InspectorPanel';
import { QueuePanel, type WorkspaceViewMode } from './components/QueuePanel';
import { SettingsDialog } from './components/SettingsDialog';
import { SplitPreviewCanvas } from './components/SplitPreviewCanvas';
import { WelcomeDropZone } from './components/WelcomeDropZone';
import { SidecarClient } from './lib/api';
import { buildResizePayload } from './lib/format';
import {
  checkForUpdates,
  cleanupLegacyIntegration,
  getOsIntegrationStatus,
  getShellInfo,
  getSidecarState,
  installOsIntegration,
  installUpdate,
  onDragDrop,
  onOpenFiles,
  onSidecarState,
  onUpdateProgress,
  openFolderInOs,
  pickFolder,
  pickImageFiles,
  pickLogoFile,
  restartSidecar,
  takePendingOpenFiles,
  uninstallOsIntegration,
} from './lib/tauri';
import {
  DEFAULT_EDITOR_CONFIG,
  type EditorConfig,
  type HealthInfo,
  type JobSnapshot,
  type OsIntegrationStatus,
  type PreviewResponse,
  type QueueItem,
  type ResizePreset,
  type ShellInfo,
  type SidecarSettings,
  type SidecarStatePayload,
  type ThemePreference,
  type UpdateCheck,
  type UpdateProgress,
} from './types';

const DEFAULT_SETTINGS: SidecarSettings = {
  theme: 'system',
  defaultPresetId: 'half-size',
  autoCloseOnSuccess: false,
  checkUpdatesAutomatically: true,
  maxParallelism: 4,
  preserveTimestamps: true,
  keepInTrayForWatchFolders: true,
  watchFolders: [],
};

function presetToConfig(preset: ResizePreset, prev: EditorConfig): EditorConfig {
  return {
    ...prev,
    activePresetId: preset.id,
    sizingKind: preset.sizingKind,
    scalePercent: preset.scalePercent ?? prev.scalePercent,
    maxMegapixels: preset.maxMegapixels ?? prev.maxMegapixels,
    targetSizeKb: preset.resize.maxOutputBytes
      ? Math.round(preset.resize.maxOutputBytes / 1024)
      : prev.targetSizeKb,
    resize: { ...preset.resize },
    filenameTemplate: preset.filenameTemplate || prev.filenameTemplate,
    responsiveEnabled: Boolean(preset.responsiveWidths && preset.responsiveWidths.length > 0),
    responsiveWidthsText:
      preset.responsiveWidths && preset.responsiveWidths.length > 0
        ? preset.responsiveWidths.join(', ')
        : prev.responsiveWidthsText,
  };
}

function readUrlThemeOverride(): ThemePreference | null {
  if (typeof window === 'undefined') return null;
  const raw = new URLSearchParams(window.location.search).get('theme');
  if (raw === 'light' || raw === 'dark' || raw === 'system') return raw;
  return null;
}

export function App() {
  const [sidecarState, setSidecarState] = useState<SidecarStatePayload>({
    status: 'starting',
    seq: 0,
  });
  const [health, setHealth] = useState<HealthInfo | null>(null);
  const [shellInfo, setShellInfo] = useState<ShellInfo | null>(null);
  const [osIntegration, setOsIntegration] = useState<OsIntegrationStatus | null>(null);
  const [presets, setPresets] = useState<ResizePreset[]>([]);
  const [settings, setSettings] = useState<SidecarSettings>(() => ({
    ...DEFAULT_SETTINGS,
    theme: readUrlThemeOverride() ?? DEFAULT_SETTINGS.theme,
  }));

  const [queue, setQueue] = useState<QueueItem[]>([]);
  const [activeId, setActiveId] = useState<string | null>(null);
  const [queueView, setQueueView] = useState<WorkspaceViewMode>('list');
  const [config, setConfig] = useState<EditorConfig>(DEFAULT_EDITOR_CONFIG);

  const [preview, setPreview] = useState<PreviewResponse | null>(null);
  const [previewLoading, setPreviewLoading] = useState(false);
  const [previewError, setPreviewError] = useState<string | null>(null);

  const [activeJob, setActiveJob] = useState<JobSnapshot | null>(null);
  const [undoing, setUndoing] = useState(false);
  const [undoneMessage, setUndoneMessage] = useState<string | null>(null);
  const jobAbortRef = useRef<AbortController | null>(null);

  const [isDragging, setIsDragging] = useState(false);
  const [settingsOpen, setSettingsOpen] = useState(false);
  const [paletteOpen, setPaletteOpen] = useState(false);

  const [updateCheck, setUpdateCheck] = useState<UpdateCheck | null>(null);
  const [updateProgress, setUpdateProgress] = useState<UpdateProgress | null>(null);
  const [checkingUpdates, setCheckingUpdates] = useState(false);
  const [installingUpdate, setInstallingUpdate] = useState(false);

  const client = useMemo(() => {
    if (sidecarState.status !== 'ready') return null;
    return new SidecarClient(sidecarState.port, sidecarState.token);
  }, [sidecarState]);

  const activeImage = useMemo(
    () => queue.find((q) => q.id === activeId) ?? queue[0] ?? null,
    [queue, activeId],
  );

  const selectedItems = useMemo(() => queue.filter((i) => i.selected && !i.error), [queue]);

  const effectivePayload = useMemo(() => buildResizePayload(config), [config]);

  // Apply Light / Dark / System theme class to <html>
  useEffect(() => {
    const root = document.documentElement;
    const apply = (pref: ThemePreference) => {
      const dark =
        pref === 'dark' ||
        (pref === 'system' &&
          typeof window !== 'undefined' &&
          typeof window.matchMedia === 'function' &&
          window.matchMedia('(prefers-color-scheme: dark)').matches);
      root.classList.toggle('dark', dark);
    };
    apply(settings.theme);

    if (settings.theme === 'system' && typeof window.matchMedia === 'function') {
      const mq = window.matchMedia('(prefers-color-scheme: dark)');
      const onChange = () => apply('system');
      mq.addEventListener('change', onChange);
      return () => mq.removeEventListener('change', onChange);
    }
    return undefined;
  }, [settings.theme]);

  // Connect to sidecar lifecycle events
  useEffect(() => {
    let active = true;
    let unlisten: (() => void) | undefined;

    void getSidecarState().then((s) => {
      if (active) setSidecarState(s);
    });
    void getShellInfo().then((info) => {
      if (active) setShellInfo(info);
    });
    void getOsIntegrationStatus().then((st) => {
      if (active) setOsIntegration(st);
    });

    void onSidecarState((next) => {
      if (active) {
        setSidecarState((prev) => (next.seq >= prev.seq ? next : prev));
      }
    }).then((fn) => {
      unlisten = fn;
    });

    let unlistenUpdate: (() => void) | undefined;
    void onUpdateProgress((p) => {
      if (active) setUpdateProgress(p);
    }).then((fn) => {
      unlistenUpdate = fn;
    });

    return () => {
      active = false;
      unlisten?.();
      unlistenUpdate?.();
    };
  }, []);

  // Helper to ingest files/folders into the queue
  const addPathsToQueue = useCallback(
    async (paths: string[]) => {
      if (!client || paths.length === 0) return;
      try {
        const inspected = await client.inspectFiles(paths, true);
        if (inspected.length === 0) {
          toast.info('No supported images found in selection.');
          return;
        }
        setActiveJob(null);
        setUndoneMessage(null);
        setQueue((prev) => {
          const existing = new Set(prev.map((i) => i.id));
          const fresh: QueueItem[] = inspected
            .filter((item) => !existing.has(item.id))
            .map((item) => ({ ...item, selected: !item.error }));
          return [...prev, ...fresh];
        });
        setActiveId((prev) => prev ?? inspected[0]?.id ?? null);
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Failed to inspect selected images.');
      }
    },
    [client],
  );

  // Hydrate initial presets, settings, health, and pending right-click files once sidecar is ready
  useEffect(() => {
    if (!client) return;
    let cancelled = false;

    void Promise.all([client.getHealth(), client.getPresets(), client.getSettings(), takePendingOpenFiles()])
      .then(async ([h, p, s, pending]) => {
        if (cancelled) return;
        setHealth(h);
        setPresets(p);
        const urlTheme = readUrlThemeOverride();
        setSettings(urlTheme ? { ...s, theme: urlTheme } : s);

        const defaultPreset = p.find((x) => x.id === s.defaultPresetId) ?? p[0];
        if (defaultPreset) {
          setConfig((prev) => ({
            ...presetToConfig(defaultPreset, prev),
            preserveTimestamps: s.preserveTimestamps,
          }));
        }

        if (pending.length > 0) {
          await addPathsToQueue(pending);
        }
      })
      .catch((err) => {
        if (!cancelled) {
          toast.error(err instanceof Error ? err.message : 'Could not initialize image engine.');
        }
      });

    return () => {
      cancelled = true;
    };
  }, [client, addPathsToQueue]);

  // Listen for OS file-open handoffs (right-click while app already open) and native drag-drop
  useEffect(() => {
    if (!client) return;
    let unlistenOpen: (() => void) | undefined;
    let unlistenDrop: (() => void) | undefined;

    void onOpenFiles(() => {
      void takePendingOpenFiles().then((paths) => addPathsToQueue(paths));
    }).then((fn) => {
      unlistenOpen = fn;
    });

    void onDragDrop((payload) => {
      if (payload.type === 'enter') setIsDragging(true);
      else if (payload.type === 'leave') setIsDragging(false);
      else if (payload.type === 'drop') {
        setIsDragging(false);
        void addPathsToQueue(payload.paths);
      }
    }).then((fn) => {
      unlistenDrop = fn;
    });

    return () => {
      unlistenOpen?.();
      unlistenDrop?.();
    };
  }, [client, addPathsToQueue]);

  // Debounced live before/after preview only when user opens Preview view (keeps List/Grid snappy!)
  const activeImagePath = activeImage?.path ?? null;
  const activeImageHasError = Boolean(activeImage?.error);

  useEffect(() => {
    if (!client || queueView !== 'preview' || !activeImagePath || activeImageHasError || activeJob) {
      return;
    }

    const controller = new AbortController();
    const timer = window.setTimeout(() => {
      setPreviewLoading(true);
      setPreviewError(null);
      client
        .renderPreview(
          {
            path: activeImagePath,
            resize: effectivePayload.resize,
            scalePercent: effectivePayload.scalePercent,
            maxMegapixels: effectivePayload.maxMegapixels,
          },
          controller.signal,
        )
        .then((res) => {
          if (!controller.signal.aborted) {
            setPreview(res);
            setPreviewLoading(false);
          }
        })
        .catch((err) => {
          if (!controller.signal.aborted) {
            setPreviewLoading(false);
            setPreviewError(err instanceof Error ? err.message : 'Preview render failed.');
          }
        });
    }, 150);

    return () => {
      window.clearTimeout(timer);
      controller.abort();
    };
  }, [client, queueView, activeImagePath, activeImageHasError, activeJob, effectivePayload]);

  // Clipboard image paste (Ctrl+V)
  const handlePasteImageFile = useCallback(
    async (file: File) => {
      if (!client) return;
      const reader = new FileReader();
      reader.onload = async () => {
        if (typeof reader.result !== 'string') return;
        try {
          const inspected = await client.pasteClipboardImage(reader.result, file.name || undefined);
          setActiveJob(null);
          setQueue((prev) => [...prev, { ...inspected, selected: true }]);
          setActiveId(inspected.id);
          toast.success(`Pasted ${inspected.fileName}`);
        } catch (err) {
          toast.error(err instanceof Error ? err.message : 'Could not paste clipboard image.');
        }
      };
      reader.readAsDataURL(file);
    },
    [client],
  );

  const handlePasteFromClipboardButton = useCallback(async () => {
    if (!navigator.clipboard || typeof navigator.clipboard.read !== 'function') {
      toast.info('Press Ctrl+V to paste a copied screenshot directly into ImageResize.');
      return;
    }
    try {
      const items = await navigator.clipboard.read();
      for (const item of items) {
        const imgType = item.types.find((t) => t.startsWith('image/'));
        if (imgType) {
          const blob = await item.getType(imgType);
          const ext = imgType.split('/')[1] || 'png';
          await handlePasteImageFile(new File([blob], `clipboard.${ext}`, { type: imgType }));
          return;
        }
      }
      toast.info('No image found on the clipboard.');
    } catch {
      toast.info('Press Ctrl+V to paste a copied image from your clipboard.');
    }
  }, [handlePasteImageFile]);

  // Start batch job
  const startBatchForPaths = useCallback(
    async (paths: string[]) => {
      if (!client || paths.length === 0) return;
      if (config.outputMode === 'customFolder' && !config.outputFolder.trim()) {
        toast.error('Choose an output folder first, or switch to Same Folder.');
        return;
      }

      jobAbortRef.current?.abort();
      const abort = new AbortController();
      jobAbortRef.current = abort;
      setUndoneMessage(null);

      try {
        const initial = await client.startJob({
          inputPaths: paths,
          includeSubfolders: true,
          resize: effectivePayload.resize,
          scalePercent: effectivePayload.scalePercent,
          maxMegapixels: effectivePayload.maxMegapixels,
          outputMode: config.outputMode,
          outputFolder: config.outputMode === 'customFolder' ? config.outputFolder : null,
          mirrorFolderStructure: config.mirrorFolderStructure,
          filenameTemplate: config.filenameTemplate,
          skipIfLarger: config.skipIfLarger,
          preserveTimestamps: config.preserveTimestamps,
          maxParallelism: settings.maxParallelism,
          responsiveWidths: effectivePayload.responsiveWidths,
        });
        setActiveJob(initial);

        await client.subscribeJobEvents(initial.jobId, (snap) => setActiveJob(snap), abort.signal);
      } catch (err) {
        if (!abort.signal.aborted) {
          toast.error(err instanceof Error ? err.message : 'Batch resize failed.');
        }
      }
    },
    [client, config, effectivePayload, settings.maxParallelism],
  );

  const handleStartResize = useCallback(() => {
    void startBatchForPaths(selectedItems.map((i) => i.path));
  }, [selectedItems, startBatchForPaths]);

  const handlePickFiles = useCallback(async () => {
    const picked = await pickImageFiles();
    if (picked.length > 0) await addPathsToQueue(picked);
  }, [addPathsToQueue]);

  const handlePickFolder = useCallback(async () => {
    const folder = await pickFolder('Select Folder of Images');
    if (folder) await addPathsToQueue([folder]);
  }, [addPathsToQueue]);

  const handleSaveSettings = useCallback(
    async (next: SidecarSettings) => {
      setSettings(next);
      if (!client) return;
      try {
        const saved = await client.saveSettings(next);
        setSettings(saved);
      } catch (err) {
        toast.error(err instanceof Error ? err.message : 'Failed to save settings.');
      }
    },
    [client],
  );

  const handleThemeChange = useCallback(
    (theme: ThemePreference) => {
      void handleSaveSettings({ ...settings, theme });
    },
    [handleSaveSettings, settings],
  );

  // Global keyboard shortcuts & paste listener
  useEffect(() => {
    const onKeyDown = (e: KeyboardEvent) => {
      const mod = e.ctrlKey || e.metaKey;
      const target = e.target as HTMLElement | null;
      const inInput =
        target &&
        (target.tagName === 'INPUT' ||
          target.tagName === 'TEXTAREA' ||
          target.tagName === 'SELECT' ||
          target.isContentEditable);

      if (mod && e.key.toLowerCase() === 'k') {
        e.preventDefault();
        setPaletteOpen((v) => !v);
      } else if (mod && e.key.toLowerCase() === 'o') {
        e.preventDefault();
        void handlePickFiles();
      } else if (
        e.key === 'Enter' &&
        !inInput &&
        !settingsOpen &&
        !paletteOpen &&
        !activeJob &&
        selectedItems.length > 0
      ) {
        e.preventDefault();
        handleStartResize();
      }
    };

    const onPaste = (e: ClipboardEvent) => {
      const items = e.clipboardData?.items;
      if (!items) return;
      for (const item of items) {
        if (item.type.startsWith('image/')) {
          const file = item.getAsFile();
          if (file) {
            e.preventDefault();
            void handlePasteImageFile(file);
            return;
          }
        }
      }
    };

    window.addEventListener('keydown', onKeyDown);
    window.addEventListener('paste', onPaste);
    return () => {
      window.removeEventListener('keydown', onKeyDown);
      window.removeEventListener('paste', onPaste);
    };
  }, [
    activeJob,
    handlePasteImageFile,
    handlePickFiles,
    handleStartResize,
    paletteOpen,
    selectedItems.length,
    settingsOpen,
  ]);

  const paletteActions: PaletteAction[] = useMemo(() => {
    const base: PaletteAction[] = [
      {
        id: 'pick-files',
        label: 'Browse Images…',
        group: 'Files',
        shortcut: 'Ctrl+O',
        onRun: () => void handlePickFiles(),
      },
      {
        id: 'pick-folder',
        label: 'Browse Folder…',
        group: 'Files',
        onRun: () => void handlePickFolder(),
      },
      {
        id: 'paste-clipboard',
        label: 'Paste Screenshot from Clipboard',
        group: 'Files',
        shortcut: 'Ctrl+V',
        onRun: () => void handlePasteFromClipboardButton(),
      },
      {
        id: 'open-settings',
        label: 'Open Settings & OS Integration',
        group: 'App',
        onRun: () => setSettingsOpen(true),
      },
      {
        id: 'theme-light',
        label: 'Switch to Light Theme',
        group: 'Theme',
        onRun: () => handleThemeChange('light'),
      },
      {
        id: 'theme-dark',
        label: 'Switch to Dark Theme',
        group: 'Theme',
        onRun: () => handleThemeChange('dark'),
      },
    ];

    const presetItems: PaletteAction[] = presets.map((p) => ({
      id: `preset-${p.id}`,
      label: `Apply Preset: ${p.name}`,
      group: 'Preset',
      onRun: () => {
        setConfig((prev) => presetToConfig(p, prev));
        toast.success(`Applied preset "${p.name}"`);
      },
    }));

    return [...base, ...presetItems];
  }, [handlePasteFromClipboardButton, handlePickFiles, handlePickFolder, handleThemeChange, presets]);

  // Startup / Failure views
  if (sidecarState.status === 'starting') {
    return (
      <div className="flex h-full flex-col items-center justify-center gap-3 bg-slate-50 text-slate-700 dark:bg-[#0f1117] dark:text-slate-200">
        <Loader2 className="h-8 w-8 animate-spin text-blue-600 dark:text-blue-400" />
        <p className="text-sm font-medium">Starting ImageResize Engine…</p>
      </div>
    );
  }

  if (sidecarState.status === 'failed' || !client) {
    return (
      <div className="flex h-full flex-col items-center justify-center gap-4 bg-slate-50 p-6 text-center dark:bg-[#0f1117]">
        <div className="flex h-12 w-12 items-center justify-center rounded-2xl bg-red-100 text-red-600 dark:bg-red-950/60 dark:text-red-400">
          <AlertCircle className="h-6 w-6" />
        </div>
        <div className="max-w-md space-y-1">
          <h1 className="text-base font-semibold text-slate-900 dark:text-white">Image Engine Unavailable</h1>
          <p className="text-xs text-slate-600 dark:text-slate-400">
            {sidecarState.status === 'failed' ? sidecarState.message : 'Engine connection lost.'}
          </p>
        </div>
        <button
          type="button"
          onClick={() => void restartSidecar()}
          className="inline-flex items-center gap-2 rounded-xl bg-blue-600 px-4 py-2 text-xs font-semibold text-white hover:bg-blue-700"
        >
          <RefreshCw className="h-3.5 w-3.5" />
          Retry Engine
        </button>
      </div>
    );
  }

  const activeWatchCount = settings.watchFolders.filter((w) => w.enabled).length;
  const hasAttentionBadge = Boolean(osIntegration?.legacyDetected || updateCheck?.available);

  return (
    <div className="relative flex h-full flex-col overflow-hidden bg-slate-50 text-slate-900 dark:bg-[#0f1117] dark:text-slate-100">
      <Toaster position="bottom-left" richColors />

      <HeaderBar
        version={shellInfo?.version ?? health?.version ?? '4.0.0'}
        theme={settings.theme}
        onThemeChange={handleThemeChange}
        onOpenSettings={() => setSettingsOpen(true)}
        activeWatchCount={activeWatchCount}
        hasAttentionBadge={hasAttentionBadge}
      />

      {/* Main workspace */}
      <main className="flex min-h-0 flex-1 overflow-hidden">
        {activeJob ? (
          <BatchProgressAndResults
            job={activeJob}
            responsiveWidths={effectivePayload.responsiveWidths}
            outputFormat={config.resize.outputFormat}
            undoing={undoing}
            undoneMessage={undoneMessage}
            onPause={() => void client.pauseJob(activeJob.jobId).then(setActiveJob)}
            onResume={() => void client.resumeJob(activeJob.jobId).then(setActiveJob)}
            onCancel={() => void client.cancelJob(activeJob.jobId)}
            onUndo={async () => {
              setUndoing(true);
              try {
                const res = await client.undoJob(activeJob.jobId);
                setUndoneMessage(
                  `Batch undone: restored ${res.restoredFiles} original file(s) and removed ${res.deletedFiles} generated output(s).`,
                );
                toast.success('Batch changes undone.');
              } catch (err) {
                toast.error(err instanceof Error ? err.message : 'Undo failed.');
              } finally {
                setUndoing(false);
              }
            }}
            onOpenFolder={(dir) => void openFolderInOs(dir)}
            onCopyOutputPaths={() => {
              const allPaths = (activeJob.summary?.outcomes ?? []).flatMap((o) => o.outputPaths).join('\n');
              if (allPaths) {
                void navigator.clipboard.writeText(allPaths);
                toast.success('Copied output file paths to clipboard.');
              }
            }}
            onCopySnippet={(html) => {
              void navigator.clipboard.writeText(html);
              toast.success('Copied responsive <picture> HTML to clipboard.');
            }}
            onRetryFailed={(failedPaths) => void startBatchForPaths(failedPaths)}
            onResetForMore={() => {
              setActiveJob(null);
              setUndoneMessage(null);
            }}
          />
        ) : queue.length === 0 ? (
          <WelcomeDropZone
            isDragging={isDragging}
            onPickFiles={() => void handlePickFiles()}
            onPickFolder={() => void handlePickFolder()}
            onPasteClipboard={() => void handlePasteFromClipboardButton()}
          />
        ) : (
          <div className="flex min-h-0 flex-1 flex-col overflow-hidden lg:flex-row">
            {/* Left workspace: List (default), Grid, or Split Preview */}
            <QueuePanel
              client={client}
              items={queue}
              activeId={activeImage?.id ?? null}
              viewMode={queueView}
              config={config}
              onViewModeChange={setQueueView}
              onSelectActive={(id) => setActiveId(id)}
              onInspectPreview={(id) => {
                setActiveId(id);
                setQueueView('preview');
              }}
              onToggleSelected={(id) =>
                setQueue((prev) =>
                  prev.map((item) => (item.id === id ? { ...item, selected: !item.selected } : item)),
                )
              }
              onToggleAll={(selected) => setQueue((prev) => prev.map((item) => ({ ...item, selected })))}
              onRemoveItem={(id) => {
                setQueue((prev) => {
                  const next = prev.filter((i) => i.id !== id);
                  if (activeId === id) setActiveId(next[0]?.id ?? null);
                  return next;
                });
              }}
              onClearAll={() => {
                setQueue([]);
                setActiveId(null);
                setPreview(null);
              }}
              onAddFiles={() => void handlePickFiles()}
              onAddFolder={() => void handlePickFolder()}
              previewNode={
                <SplitPreviewCanvas
                  client={client}
                  image={activeImage}
                  preview={preview}
                  loading={previewLoading}
                  error={previewError}
                  responsiveWidths={effectivePayload.responsiveWidths}
                />
              }
            />

            {/* Right Resize Panel */}
            <InspectorPanel
              config={config}
              presets={presets}
              queue={queue}
              activeImage={activeImage}
              selectedCount={selectedItems.length}
              disabled={false}
              onConfigChange={setConfig}
              onApplyPreset={(preset) => {
                setConfig((prev) => presetToConfig(preset, prev));
              }}
              onSavePreset={async (name, description) => {
                const slug =
                  name
                    .toLowerCase()
                    .replace(/[^a-z0-9]+/g, '-')
                    .replace(/^-|-$/g, '') || `custom-${Date.now()}`;
                const saved = await client.savePreset({
                  id: slug,
                  name,
                  description,
                  builtIn: false,
                  sizingKind: config.sizingKind,
                  resize: effectivePayload.resize,
                  scalePercent: effectivePayload.scalePercent,
                  maxMegapixels: effectivePayload.maxMegapixels,
                  filenameTemplate: config.filenameTemplate,
                  responsiveWidths: effectivePayload.responsiveWidths,
                });
                const updated = await client.getPresets();
                setPresets(updated);
                setConfig((prev) => ({ ...prev, activePresetId: saved.id }));
                toast.success(`Saved preset "${saved.name}"`);
              }}
              onDeletePreset={async (id) => {
                await client.deletePreset(id);
                const updated = await client.getPresets();
                setPresets(updated);
                setConfig((prev) => (prev.activePresetId === id ? { ...prev, activePresetId: null } : prev));
                toast.success('Preset deleted.');
              }}
              onPickOutputFolder={async () => {
                const folder = await pickFolder('Select Output Destination Folder');
                if (folder) setConfig((prev) => ({ ...prev, outputFolder: folder }));
              }}
              onPickWatermarkLogo={async () => {
                const logo = await pickLogoFile();
                if (logo) {
                  setConfig((prev) => ({
                    ...prev,
                    resize: {
                      ...prev.resize,
                      watermark: {
                        text: null,
                        imagePath: logo,
                        anchor: prev.resize.watermark?.anchor ?? 'bottomRight',
                        opacity: prev.resize.watermark?.opacity ?? 0.65,
                        colorHex: '#FFFFFF',
                        paddingPx: prev.resize.watermark?.paddingPx ?? 24,
                      },
                    },
                  }));
                }
              }}
              onStartResize={handleStartResize}
            />
          </div>
        )}
      </main>

      {/* Drag-over overlay when queue already has items */}
      {isDragging && queue.length > 0 && (
        <div className="pointer-events-none fixed inset-0 z-30 flex items-center justify-center bg-blue-600/15 backdrop-blur-xs">
          <div className="rounded-2xl border-2 border-dashed border-blue-500 bg-white/95 px-8 py-6 text-center shadow-xl dark:bg-slate-900/95">
            <p className="text-base font-semibold text-blue-600 dark:text-blue-400">
              Drop to add images or folders to queue
            </p>
          </div>
        </div>
      )}

      <SettingsDialog
        open={settingsOpen}
        onOpenChange={setSettingsOpen}
        settings={settings}
        presets={presets}
        health={health}
        shellInfo={shellInfo}
        osIntegration={osIntegration}
        updateCheck={updateCheck}
        updateProgress={updateProgress}
        checkingUpdates={checkingUpdates}
        installingUpdate={installingUpdate}
        onSaveSettings={handleSaveSettings}
        onPickFolder={pickFolder}
        onOpenLogsFolder={() => {
          const dir = shellInfo?.logsDir ?? (health ? `${health.stateDir}/logs` : null);
          if (dir) void openFolderInOs(dir);
        }}
        onInstallIntegration={async () => {
          const next = await installOsIntegration();
          setOsIntegration(next);
          toast.success('OS right-click integration installed.');
        }}
        onUninstallIntegration={async () => {
          const next = await uninstallOsIntegration();
          setOsIntegration(next);
          toast.success('OS right-click integration removed.');
        }}
        onCleanupLegacy={async () => {
          const next = await cleanupLegacyIntegration();
          setOsIntegration(next);
          toast.success('Legacy cleanup complete.');
        }}
        onCheckUpdates={async () => {
          setCheckingUpdates(true);
          try {
            const res = await checkForUpdates();
            setUpdateCheck(res);
            if (!res.available) toast.info('You are running the latest version.');
          } catch (err) {
            toast.error(err instanceof Error ? err.message : 'Update check failed.');
          } finally {
            setCheckingUpdates(false);
          }
        }}
        onInstallUpdate={async (version) => {
          setInstallingUpdate(true);
          try {
            await installUpdate(version);
          } catch (err) {
            toast.error(err instanceof Error ? err.message : 'Update install failed.');
            setInstallingUpdate(false);
          }
        }}
      />

      <CommandPalette open={paletteOpen} onOpenChange={setPaletteOpen} actions={paletteActions} />
    </div>
  );
}

export default App;
