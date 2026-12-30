import { useCallback, useEffect, useRef, useState } from 'react';
import { AlertCircle, Columns2, Eye, Film, Loader2, MoveHorizontal, RotateCw, ZoomIn } from 'lucide-react';
import type { SidecarClient } from '../lib/api';
import { exifOrientationLabel, formatBytes, formatDuration } from '../lib/format';
import type { InspectedImage, PreviewResponse } from '../types';

interface SplitPreviewCanvasProps {
  client: SidecarClient;
  image: InspectedImage | null;
  preview: PreviewResponse | null;
  loading: boolean;
  error: string | null;
  responsiveWidths: number[] | null;
}

type ZoomMode = 'fit' | '100' | '200';
type ViewMode = 'split' | 'after';

export function SplitPreviewCanvas({
  client,
  image,
  preview,
  loading,
  error,
  responsiveWidths,
}: SplitPreviewCanvasProps) {
  const [splitPct, setSplitPct] = useState(50);
  const [zoom, setZoom] = useState<ZoomMode>('fit');
  const [viewMode, setViewMode] = useState<ViewMode>('split');
  const [originalUrl, setOriginalUrl] = useState<string | null>(null);
  const stageRef = useRef<HTMLDivElement | null>(null);
  const draggingRef = useRef(false);

  const imagePath = image?.path ?? null;

  useEffect(() => {
    if (!imagePath) {
      return;
    }
    const controller = new AbortController();
    let createdUrl: string | null = null;

    client
      .fetchOriginalDisplayBlobUrl(imagePath, 1400, controller.signal)
      .then((url) => {
        createdUrl = url;
        setOriginalUrl(url);
      })
      .catch(() => {
        if (!controller.signal.aborted) setOriginalUrl(null);
      });

    return () => {
      controller.abort();
      if (createdUrl) URL.revokeObjectURL(createdUrl);
    };
  }, [client, imagePath]);

  const updateSplitFromClientX = useCallback((clientX: number) => {
    const rect = stageRef.current?.getBoundingClientRect();
    if (!rect || rect.width <= 0) return;
    const pct = ((clientX - rect.left) / rect.width) * 100;
    setSplitPct(Math.max(4, Math.min(96, pct)));
  }, []);

  const handlePointerDown = (e: React.PointerEvent) => {
    draggingRef.current = true;
    (e.currentTarget as HTMLElement).setPointerCapture(e.pointerId);
    updateSplitFromClientX(e.clientX);
  };

  const handlePointerMove = (e: React.PointerEvent) => {
    if (!draggingRef.current) return;
    updateSplitFromClientX(e.clientX);
  };

  const handlePointerUp = () => {
    draggingRef.current = false;
  };

  if (!image) {
    return (
      <div className="flex flex-1 items-center justify-center text-sm text-slate-500 dark:text-slate-400">
        Select an image from the queue to inspect live before/after quality.
      </div>
    );
  }

  const exifBadge = exifOrientationLabel(image.exifOrientation);
  const savedPct = preview?.savedPercent ?? 0;
  const savedPositive = savedPct >= 0;

  const imageScaleClass =
    zoom === 'fit'
      ? 'h-full w-full object-contain'
      : zoom === '100'
        ? 'h-auto w-auto max-w-none'
        : 'h-auto w-auto max-w-none scale-200 origin-center';

  return (
    <section
      className="flex min-h-0 flex-1 flex-col bg-slate-100/70 dark:bg-[#0d1017]"
      aria-label="Live image preview"
    >
      {/* Top toolbar */}
      <div className="flex flex-wrap items-center justify-between gap-2 border-b border-slate-200/80 bg-white/90 px-4 py-2 dark:border-slate-800/80 dark:bg-[#13161f]/90">
        <div className="flex min-w-0 items-center gap-2">
          <span
            className="truncate text-xs font-semibold text-slate-800 dark:text-slate-200"
            title={image.path}
          >
            {image.fileName}
          </span>
          {exifBadge && (
            <span className="inline-flex items-center gap-1 rounded-full bg-indigo-50 px-2 py-0.5 text-[11px] font-medium text-indigo-700 dark:bg-indigo-950/60 dark:text-indigo-300">
              <RotateCw className="h-3 w-3" />
              {exifBadge}
            </span>
          )}
          {image.frameCount > 1 && (
            <span className="inline-flex items-center gap-1 rounded-full bg-purple-50 px-2 py-0.5 text-[11px] font-medium text-purple-700 dark:bg-purple-950/60 dark:text-purple-300">
              <Film className="h-3 w-3" />
              Animated · {image.frameCount} frames
            </span>
          )}
          {responsiveWidths && responsiveWidths.length > 0 && (
            <span className="rounded-full bg-sky-50 px-2 py-0.5 font-mono text-[11px] font-medium text-sky-700 dark:bg-sky-950/60 dark:text-sky-300">
              srcset: {responsiveWidths.map((w) => `${w}w`).join(' / ')}
            </span>
          )}
        </div>

        <div className="flex items-center gap-2">
          <div
            className="inline-flex rounded-lg border border-slate-200 bg-slate-100/80 p-0.5 dark:border-slate-800 dark:bg-slate-900"
            role="group"
            aria-label="Preview view mode"
          >
            <button
              type="button"
              onClick={() => setViewMode('split')}
              aria-pressed={viewMode === 'split'}
              className={`inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium transition ${
                viewMode === 'split'
                  ? 'bg-white text-slate-900 shadow-2xs dark:bg-slate-800 dark:text-white'
                  : 'text-slate-600 hover:text-slate-900 dark:text-slate-400'
              }`}
            >
              <Columns2 className="h-3.5 w-3.5" />
              Split
            </button>
            <button
              type="button"
              onClick={() => setViewMode('after')}
              aria-pressed={viewMode === 'after'}
              className={`inline-flex items-center gap-1 rounded-md px-2 py-1 text-xs font-medium transition ${
                viewMode === 'after'
                  ? 'bg-white text-slate-900 shadow-2xs dark:bg-slate-800 dark:text-white'
                  : 'text-slate-600 hover:text-slate-900 dark:text-slate-400'
              }`}
            >
              <Eye className="h-3.5 w-3.5" />
              Output
            </button>
          </div>

          <div
            className="inline-flex items-center rounded-lg border border-slate-200 bg-slate-100/80 p-0.5 dark:border-slate-800 dark:bg-slate-900"
            role="group"
            aria-label="Preview zoom"
          >
            <ZoomIn className="mx-1.5 h-3.5 w-3.5 text-slate-400" aria-hidden="true" />
            {(['fit', '100', '200'] as const).map((z) => (
              <button
                key={z}
                type="button"
                onClick={() => setZoom(z)}
                aria-pressed={zoom === z}
                className={`rounded-md px-2 py-1 font-mono text-[11px] font-medium transition ${
                  zoom === z
                    ? 'bg-white text-blue-600 shadow-2xs dark:bg-slate-800 dark:text-blue-400'
                    : 'text-slate-600 hover:text-slate-900 dark:text-slate-400'
                }`}
              >
                {z === 'fit' ? 'Fit' : `${z}%`}
              </button>
            ))}
          </div>
        </div>
      </div>

      {/* Main visual canvas */}
      <div className="relative flex min-h-0 flex-1 items-center justify-center overflow-auto p-5">
        {error ? (
          <div className="flex max-w-md flex-col items-center gap-2 rounded-xl border border-red-200 bg-red-50/90 p-5 text-center dark:border-red-900/60 dark:bg-red-950/40">
            <AlertCircle className="h-6 w-6 text-red-500" />
            <p className="text-sm font-semibold text-red-800 dark:text-red-200">Preview failed</p>
            <p className="text-xs text-red-700 dark:text-red-300">{error}</p>
          </div>
        ) : (
          <div
            ref={stageRef}
            className="checkerboard relative flex h-full w-full items-center justify-center overflow-hidden rounded-xl border border-slate-200/90 shadow-inner dark:border-slate-800"
          >
            {/* Resized ("After") layer */}
            {preview?.dataUrl ? (
              <img
                src={preview.dataUrl}
                alt={`Resized preview of ${image.fileName}`}
                className={`select-none ${imageScaleClass}`}
                draggable={false}
              />
            ) : originalUrl ? (
              <img
                src={originalUrl}
                alt={`Original ${image.fileName}`}
                className={`select-none ${imageScaleClass}`}
                draggable={false}
              />
            ) : null}

            {/* Original ("Before") clipped layer in Split mode */}
            {viewMode === 'split' && originalUrl && preview?.dataUrl && (
              <div
                className="pointer-events-none absolute inset-0 flex items-center justify-center"
                style={{ clipPath: `inset(0 ${100 - splitPct}% 0 0)` }}
              >
                <img
                  src={originalUrl}
                  alt={`Original ${image.fileName}`}
                  className={`select-none ${imageScaleClass}`}
                  draggable={false}
                />
              </div>
            )}

            {/* Split badges */}
            {viewMode === 'split' && preview?.dataUrl && (
              <>
                <span className="pointer-events-none absolute top-3 left-3 rounded-md bg-slate-900/75 px-2 py-0.5 text-[11px] font-medium text-white backdrop-blur-xs">
                  Original
                </span>
                <span className="pointer-events-none absolute top-3 right-3 rounded-md bg-blue-600/85 px-2 py-0.5 text-[11px] font-medium text-white backdrop-blur-xs">
                  Resized
                </span>

                {/* Draggable split divider */}
                <div
                  role="slider"
                  tabIndex={0}
                  aria-label="Before and after comparison divider"
                  aria-valuemin={4}
                  aria-valuemax={96}
                  aria-valuenow={Math.round(splitPct)}
                  onPointerDown={handlePointerDown}
                  onPointerMove={handlePointerMove}
                  onPointerUp={handlePointerUp}
                  onKeyDown={(e) => {
                    if (e.key === 'ArrowLeft') setSplitPct((p) => Math.max(4, p - 4));
                    if (e.key === 'ArrowRight') setSplitPct((p) => Math.min(96, p + 4));
                  }}
                  style={{ left: `${splitPct}%` }}
                  className="absolute inset-y-0 z-10 w-6 -translate-x-1/2 cursor-ew-resize focus-visible:outline-none"
                >
                  <div className="mx-auto h-full w-0.5 bg-white shadow-[0_0_6px_rgba(0,0,0,0.65)]" />
                  <div className="absolute top-1/2 left-1/2 flex h-8 w-8 -translate-x-1/2 -translate-y-1/2 items-center justify-center rounded-full border border-white/80 bg-slate-900/85 text-white shadow-md backdrop-blur-xs">
                    <MoveHorizontal className="h-4 w-4" />
                  </div>
                </div>
              </>
            )}

            {/* Loading indicator */}
            {loading && (
              <div className="pointer-events-none absolute right-3 bottom-3 inline-flex items-center gap-1.5 rounded-full bg-slate-900/80 px-3 py-1 text-xs font-medium text-white backdrop-blur-xs">
                <Loader2 className="h-3.5 w-3.5 animate-spin" />
                Rendering preview…
              </div>
            )}
          </div>
        )}
      </div>

      {/* Bottom Live Comparison HUD */}
      <div className="flex flex-wrap items-center justify-between gap-3 border-t border-slate-200/80 bg-white/95 px-4 py-2.5 text-xs dark:border-slate-800/80 dark:bg-[#13161f]/95">
        <div className="flex flex-wrap items-center gap-x-4 gap-y-1">
          <div className="flex items-center gap-1.5 text-slate-600 dark:text-slate-400">
            <span className="font-medium text-slate-600 dark:text-slate-400">Original</span>
            <span className="font-mono font-medium text-slate-900 tabular-nums dark:text-slate-200">
              {image.width} × {image.height}
            </span>
            <span>·</span>
            <span className="font-mono tabular-nums">{formatBytes(image.fileSize)}</span>
            <span className="rounded bg-slate-100 px-1.5 py-0.5 font-mono text-[10px] uppercase dark:bg-slate-800">
              {image.format}
            </span>
          </div>

          <span className="text-slate-400" aria-hidden="true">
            →
          </span>

          <div className="flex items-center gap-1.5">
            <span className="font-medium text-blue-600 dark:text-blue-400">Estimated Output</span>
            {preview ? (
              <>
                <span className="font-mono font-semibold text-slate-900 tabular-nums dark:text-white">
                  {preview.outputWidth} × {preview.outputHeight}
                </span>
                <span className="text-slate-400">·</span>
                <span className="font-mono font-semibold text-slate-900 tabular-nums dark:text-white">
                  {formatBytes(preview.outputBytes)}
                </span>
                <span className="rounded bg-blue-50 px-1.5 py-0.5 font-mono text-[10px] font-medium text-blue-700 uppercase dark:bg-blue-950/60 dark:text-blue-300">
                  {preview.format}
                </span>
                <span
                  data-testid="preview-savings-badge"
                  className={`rounded-full px-2 py-0.5 font-mono text-[11px] font-semibold tabular-nums ${
                    savedPositive
                      ? 'bg-emerald-50 text-emerald-700 dark:bg-emerald-950/60 dark:text-emerald-300'
                      : 'bg-amber-50 text-amber-700 dark:bg-amber-950/60 dark:text-amber-300'
                  }`}
                >
                  {savedPositive ? `-${savedPct.toFixed(1)}%` : `+${Math.abs(savedPct).toFixed(1)}%`}
                </span>
              </>
            ) : (
              <span className="text-slate-400">Calculating…</span>
            )}
          </div>
        </div>

        {preview && (
          <span className="font-mono text-[11px] text-slate-500 tabular-nums dark:text-slate-400">
            Rendered in {formatDuration(preview.elapsedMs)}
          </span>
        )}
      </div>
    </section>
  );
}
