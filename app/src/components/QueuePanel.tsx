import { useEffect, useState } from 'react';
import {
  AlertTriangle,
  CheckSquare,
  Eye,
  FolderPlus,
  Grid2x2,
  Image as ImageIcon,
  ImagePlus,
  List,
  Square,
  Trash2,
  X,
} from 'lucide-react';
import type { SidecarClient } from '../lib/api';
import { computePredictedDimensions, formatBytes } from '../lib/format';
import type { EditorConfig, QueueItem } from '../types';

export type WorkspaceViewMode = 'list' | 'grid' | 'preview';

interface QueuePanelProps {
  client: SidecarClient;
  items: QueueItem[];
  activeId: string | null;
  viewMode: WorkspaceViewMode;
  config: EditorConfig;
  onViewModeChange: (mode: WorkspaceViewMode) => void;
  onSelectActive: (id: string) => void;
  onInspectPreview: (id: string) => void;
  onToggleSelected: (id: string) => void;
  onToggleAll: (selected: boolean) => void;
  onRemoveItem: (id: string) => void;
  onClearAll: () => void;
  onAddFiles: () => void;
  onAddFolder: () => void;
  previewNode?: React.ReactNode;
}

function AsyncThumbnail({
  client,
  path,
  alt,
  className,
}: {
  client: SidecarClient;
  path: string;
  alt: string;
  className: string;
}) {
  const [url, setUrl] = useState<string | null>(null);

  useEffect(() => {
    const controller = new AbortController();
    let created: string | null = null;
    client
      .fetchThumbnailBlobUrl(path, 220, controller.signal)
      .then((blobUrl) => {
        created = blobUrl;
        setUrl(blobUrl);
      })
      .catch(() => {
        // leave fallback icon
      });

    return () => {
      controller.abort();
      if (created) URL.revokeObjectURL(created);
    };
  }, [client, path]);

  if (!url) {
    return (
      <div
        className={`flex items-center justify-center bg-slate-100 text-slate-400 dark:bg-slate-800/80 ${className}`}
      >
        <ImageIcon className="h-4 w-4" />
      </div>
    );
  }

  return <img src={url} alt={alt} className={`object-cover ${className}`} loading="lazy" />;
}

export function QueuePanel({
  client,
  items,
  activeId,
  viewMode,
  config,
  onViewModeChange,
  onSelectActive,
  onInspectPreview,
  onToggleSelected,
  onToggleAll,
  onRemoveItem,
  onClearAll,
  onAddFiles,
  onAddFolder,
  previewNode,
}: QueuePanelProps) {
  const selectedCount = items.filter((i) => i.selected && !i.error).length;
  const allSelected = items.length > 0 && items.every((i) => i.selected);
  const totalBytes = items.reduce((sum, i) => sum + (i.selected ? i.fileSize : 0), 0);

  return (
    <section
      aria-label="Selected images"
      className="flex min-h-0 min-w-0 flex-1 flex-col bg-slate-50/60 dark:bg-[#0d1017]"
    >
      {/* Clean Workspace Toolbar */}
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-slate-200/80 bg-white px-4 py-2.5 dark:border-slate-800/80 dark:bg-[#13161f]">
        <div className="flex items-center gap-3">
          <button
            type="button"
            onClick={() => onToggleAll(!allSelected)}
            className="inline-flex items-center gap-2 text-xs font-medium text-slate-700 hover:text-slate-900 dark:text-slate-300 dark:hover:text-white"
          >
            {allSelected ? (
              <CheckSquare className="h-4 w-4 text-blue-600 dark:text-blue-400" />
            ) : (
              <Square className="h-4 w-4 text-slate-400" />
            )}
            <span className="font-semibold text-slate-900 tabular-nums dark:text-white">
              {selectedCount} {selectedCount === 1 ? 'image' : 'images'}
            </span>
            {selectedCount !== items.length && (
              <span className="text-slate-600 dark:text-slate-400">of {items.length}</span>
            )}
            <span className="font-mono text-slate-600 tabular-nums dark:text-slate-400">
              ({formatBytes(totalBytes)})
            </span>
          </button>
        </div>

        <div className="flex items-center gap-2">
          <div
            className="inline-flex rounded-lg border border-slate-200 bg-slate-100/80 p-0.5 dark:border-slate-800 dark:bg-slate-900"
            role="group"
            aria-label="Workspace view"
          >
            {(
              [
                { id: 'list', label: 'List', icon: List },
                { id: 'grid', label: 'Grid', icon: Grid2x2 },
                { id: 'preview', label: 'Preview', icon: Eye },
              ] as const
            ).map(({ id, label, icon: Icon }) => (
              <button
                key={id}
                type="button"
                aria-label={`${label} view`}
                aria-pressed={viewMode === id}
                onClick={() => onViewModeChange(id)}
                className={`inline-flex items-center gap-1.5 rounded-md px-2.5 py-1 text-xs font-medium transition ${
                  viewMode === id
                    ? 'bg-white text-slate-900 shadow-2xs dark:bg-slate-800 dark:text-white'
                    : 'text-slate-600 hover:text-slate-900 dark:text-slate-400 dark:hover:text-slate-200'
                }`}
              >
                <Icon className="h-3.5 w-3.5" />
                <span>{label}</span>
              </button>
            ))}
          </div>

          <div className="h-4 w-px bg-slate-200 dark:bg-slate-800" aria-hidden="true" />

          <button
            type="button"
            onClick={onAddFiles}
            className="inline-flex items-center gap-1.5 rounded-lg border border-slate-200 bg-white px-2.5 py-1 text-xs font-medium text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200 dark:hover:bg-slate-800"
            title="Add more images"
          >
            <ImagePlus className="h-3.5 w-3.5" />
            <span className="hidden sm:inline">Add</span>
          </button>

          <button
            type="button"
            onClick={onAddFolder}
            aria-label="Add folder"
            className="inline-flex items-center gap-1 rounded-lg border border-slate-200 bg-white p-1.5 text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200 dark:hover:bg-slate-800"
            title="Add folder of images"
          >
            <FolderPlus className="h-3.5 w-3.5" />
          </button>

          <button
            type="button"
            onClick={onClearAll}
            aria-label="Clear list"
            className="inline-flex items-center gap-1 rounded-lg p-1.5 text-slate-600 hover:bg-red-50 hover:text-red-600 dark:text-slate-400 dark:hover:bg-red-950/40 dark:hover:text-red-400"
            title="Clear all images"
          >
            <Trash2 className="h-3.5 w-3.5" />
          </button>
        </div>
      </div>

      {/* DEFAULT VIEW: Clean Scannable List */}
      {viewMode === 'list' && (
        <div className="flex-1 overflow-auto bg-white dark:bg-[#10131b]">
          <table className="w-full text-left text-xs">
            <thead className="sticky top-0 z-10 border-b border-slate-200/80 bg-slate-50/95 text-[11px] font-semibold tracking-wide text-slate-600 uppercase backdrop-blur-xs dark:border-slate-800 dark:bg-[#13161f]/95 dark:text-slate-400">
              <tr>
                <th className="w-10 px-4 py-2.5">
                  <span className="sr-only">Include</span>
                </th>
                <th className="px-2 py-2.5">Image</th>
                <th className="px-3 py-2.5">Dimensions</th>
                <th className="px-3 py-2.5">Original Size</th>
                <th className="px-3 py-2.5">Format</th>
                <th className="w-20 px-3 py-2.5 text-right">
                  <span className="sr-only">Actions</span>
                </th>
              </tr>
            </thead>
            <tbody className="divide-y divide-slate-100 dark:divide-slate-800/70">
              {items.map((item) => {
                const isActive = item.id === activeId;
                const pred = computePredictedDimensions(item.width, item.height, config);
                const changed = pred.width !== item.width || pred.height !== item.height;
                return (
                  <tr
                    key={item.id}
                    onClick={() => onSelectActive(item.id)}
                    className={`group cursor-pointer transition ${
                      isActive
                        ? 'bg-blue-50/60 dark:bg-blue-950/25'
                        : 'hover:bg-slate-50/80 dark:hover:bg-slate-900/50'
                    } ${!item.selected ? 'opacity-50' : ''}`}
                  >
                    <td className="px-4 py-2.5">
                      <input
                        type="checkbox"
                        aria-label={`Include ${item.fileName}`}
                        checked={item.selected}
                        onClick={(e) => e.stopPropagation()}
                        onChange={() => onToggleSelected(item.id)}
                        className="h-4 w-4 rounded accent-blue-600"
                      />
                    </td>
                    <td className="px-2 py-2.5">
                      <div className="flex items-center gap-3">
                        <div className="h-10 w-10 shrink-0 overflow-hidden rounded-lg border border-slate-200/80 bg-slate-100 dark:border-slate-700/80 dark:bg-slate-800">
                          {item.error ? (
                            <div className="flex h-full w-full items-center justify-center bg-red-50 text-red-500 dark:bg-red-950/40">
                              <AlertTriangle className="h-4 w-4" />
                            </div>
                          ) : (
                            <AsyncThumbnail
                              client={client}
                              path={item.path}
                              alt={item.fileName}
                              className="h-full w-full"
                            />
                          )}
                        </div>
                        <div className="min-w-0">
                          <p
                            className="max-w-xs truncate text-xs font-medium text-slate-900 sm:max-w-sm dark:text-slate-100"
                            title={item.path}
                          >
                            {item.fileName}
                          </p>
                          {item.error ? (
                            <p className="truncate text-[11px] text-red-600 dark:text-red-400">
                              {item.error}
                            </p>
                          ) : (
                            <p
                              className="max-w-xs truncate text-[11px] text-slate-600 dark:text-slate-400"
                              title={item.directory}
                            >
                              {item.directory}
                            </p>
                          )}
                        </div>
                      </div>
                    </td>
                    <td className="px-3 py-2.5 font-mono tabular-nums whitespace-nowrap">
                      {item.error ? (
                        <span className="text-slate-400">—</span>
                      ) : (
                        <div className="flex items-center gap-1.5">
                          <span className="text-slate-600 dark:text-slate-400">
                            {item.width}×{item.height}
                          </span>
                          <span className="text-slate-400" aria-hidden="true">
                            →
                          </span>
                          <span
                            className={
                              changed
                                ? 'font-semibold text-blue-700 dark:text-blue-400'
                                : 'text-slate-700 dark:text-slate-300'
                            }
                          >
                            {pred.width}×{pred.height}
                          </span>
                        </div>
                      )}
                    </td>
                    <td className="px-3 py-2.5 font-mono text-slate-700 tabular-nums whitespace-nowrap dark:text-slate-300">
                      {formatBytes(item.fileSize)}
                    </td>
                    <td className="px-3 py-2.5 whitespace-nowrap">
                      <span className="rounded-md bg-slate-100 px-2 py-0.5 font-mono text-[11px] font-medium text-slate-700 uppercase dark:bg-slate-800 dark:text-slate-300">
                        {item.format}
                      </span>
                    </td>
                    <td className="px-3 py-2.5 text-right whitespace-nowrap">
                      <div className="inline-flex items-center gap-1">
                        {!item.error && (
                          <button
                            type="button"
                            aria-label={`Preview ${item.fileName}`}
                            title="Inspect before/after preview"
                            onClick={(e) => {
                              e.stopPropagation();
                              onInspectPreview(item.id);
                            }}
                            className="rounded-md p-1.5 text-slate-500 transition hover:bg-blue-50 hover:text-blue-600 dark:text-slate-400 dark:hover:bg-blue-950/50 dark:hover:text-blue-400"
                          >
                            <Eye className="h-3.5 w-3.5" />
                          </button>
                        )}
                        <button
                          type="button"
                          aria-label={`Remove ${item.fileName}`}
                          title="Remove from list"
                          onClick={(e) => {
                            e.stopPropagation();
                            onRemoveItem(item.id);
                          }}
                          className="rounded-md p-1.5 text-slate-500 transition hover:bg-red-50 hover:text-red-600 dark:text-slate-400 dark:hover:bg-red-950/50 dark:hover:text-red-400"
                        >
                          <X className="h-3.5 w-3.5" />
                        </button>
                      </div>
                    </td>
                  </tr>
                );
              })}
            </tbody>
          </table>
        </div>
      )}

      {/* GRID VIEW: Clean Compact Cards */}
      {viewMode === 'grid' && (
        <div className="grid flex-1 auto-rows-max content-start grid-cols-2 gap-3 overflow-y-auto p-4 sm:grid-cols-3 md:grid-cols-4">
          {items.map((item) => {
            const isActive = item.id === activeId;
            const pred = computePredictedDimensions(item.width, item.height, config);
            return (
              <div
                key={item.id}
                onClick={() => onSelectActive(item.id)}
                className={`group relative flex cursor-pointer flex-col overflow-hidden rounded-xl border bg-white transition dark:bg-[#161922] ${
                  isActive
                    ? 'border-blue-500 ring-2 ring-blue-500/20'
                    : 'border-slate-200 hover:border-slate-300 dark:border-slate-800 dark:hover:border-slate-700'
                } ${!item.selected ? 'opacity-50' : ''}`}
              >
                <div className="checkerboard relative aspect-[4/3] w-full overflow-hidden">
                  <AsyncThumbnail
                    client={client}
                    path={item.path}
                    alt={item.fileName}
                    className="h-full w-full"
                  />
                  <input
                    type="checkbox"
                    aria-label={`Include ${item.fileName}`}
                    checked={item.selected}
                    onClick={(e) => e.stopPropagation()}
                    onChange={() => onToggleSelected(item.id)}
                    className="absolute top-2 left-2 h-4 w-4 rounded accent-blue-600"
                  />
                  <div className="absolute top-2 right-2 hidden items-center gap-1 group-hover:flex">
                    <button
                      type="button"
                      aria-label={`Preview ${item.fileName}`}
                      onClick={(e) => {
                        e.stopPropagation();
                        onInspectPreview(item.id);
                      }}
                      className="rounded-md bg-slate-900/80 p-1 text-white hover:bg-blue-600"
                    >
                      <Eye className="h-3 w-3" />
                    </button>
                    <button
                      type="button"
                      aria-label={`Remove ${item.fileName}`}
                      onClick={(e) => {
                        e.stopPropagation();
                        onRemoveItem(item.id);
                      }}
                      className="rounded-md bg-slate-900/80 p-1 text-white hover:bg-red-600"
                    >
                      <X className="h-3 w-3" />
                    </button>
                  </div>
                </div>
                <div className="p-2.5">
                  <p className="truncate text-xs font-medium text-slate-900 dark:text-slate-100">
                    {item.fileName}
                  </p>
                  <p className="mt-0.5 font-mono text-[11px] text-slate-600 tabular-nums dark:text-slate-400">
                    {item.width}×{item.height} → {pred.width}×{pred.height}
                  </p>
                </div>
              </div>
            );
          })}
        </div>
      )}

      {/* PREVIEW VIEW: Split Before/After Canvas + Compact Image Switcher */}
      {viewMode === 'preview' && (
        <div className="flex min-h-0 flex-1 flex-col overflow-hidden">
          {previewNode}

          {items.length > 1 && (
            <div className="flex h-20 shrink-0 items-center gap-2 overflow-x-auto border-t border-slate-200/80 bg-white px-4 py-2 dark:border-slate-800/80 dark:bg-[#13161f]">
              {items.map((item) => {
                const isActive = item.id === activeId;
                return (
                  <button
                    key={item.id}
                    type="button"
                    onClick={() => onSelectActive(item.id)}
                    className={`flex h-14 shrink-0 items-center gap-2 rounded-lg border px-2 text-left transition ${
                      isActive
                        ? 'border-blue-500 bg-blue-50/70 ring-1 ring-blue-500/30 dark:border-blue-500 dark:bg-blue-950/30'
                        : 'border-slate-200 bg-slate-50/70 hover:border-slate-300 dark:border-slate-800 dark:bg-slate-900/60'
                    }`}
                  >
                    <div className="h-10 w-10 shrink-0 overflow-hidden rounded-md">
                      <AsyncThumbnail
                        client={client}
                        path={item.path}
                        alt={item.fileName}
                        className="h-full w-full"
                      />
                    </div>
                    <div className="max-w-32 min-w-0">
                      <p className="truncate text-[11px] font-medium text-slate-900 dark:text-slate-100">
                        {item.fileName}
                      </p>
                      <p className="font-mono text-[10px] text-slate-600 tabular-nums dark:text-slate-400">
                        {item.width}×{item.height}
                      </p>
                    </div>
                  </button>
                );
              })}
            </div>
          )}
        </div>
      )}
    </section>
  );
}
