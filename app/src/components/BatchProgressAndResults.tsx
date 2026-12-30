import {
  CheckCircle2,
  Code2,
  Copy,
  FolderOpen,
  Pause,
  Play,
  RotateCcw,
  SkipForward,
  Square,
  Undo2,
  XCircle,
} from 'lucide-react';
import { buildResponsivePictureHtml, extensionForFormat, formatBytes, formatDuration } from '../lib/format';
import type { BatchFileOutcome, JobSnapshot, OutputFormat } from '../types';

interface BatchProgressAndResultsProps {
  job: JobSnapshot;
  responsiveWidths: number[] | null;
  outputFormat: OutputFormat;
  undoing: boolean;
  undoneMessage: string | null;
  onPause: () => void;
  onResume: () => void;
  onCancel: () => void;
  onUndo: () => void;
  onOpenFolder: (path: string) => void;
  onCopyOutputPaths: () => void;
  onCopySnippet: (html: string) => void;
  onRetryFailed: (failedPaths: string[]) => void;
  onResetForMore: () => void;
}

function fileNameFromPath(p: string): string {
  const parts = p.split(/[\\/]/);
  return parts[parts.length - 1] || p;
}

function dirFromPath(p: string): string {
  const idx = Math.max(p.lastIndexOf('\\'), p.lastIndexOf('/'));
  return idx > 0 ? p.slice(0, idx) : p;
}

export function BatchProgressAndResults({
  job,
  responsiveWidths,
  outputFormat,
  undoing,
  undoneMessage,
  onPause,
  onResume,
  onCancel,
  onUndo,
  onOpenFolder,
  onCopyOutputPaths,
  onCopySnippet,
  onRetryFailed,
  onResetForMore,
}: BatchProgressAndResultsProps) {
  const isActive = job.status === 'running' || job.status === 'paused';
  const pct = job.total > 0 ? Math.min(100, Math.round((job.completed / job.total) * 100)) : 0;
  const summary = job.summary ?? null;

  const firstOutputPath = summary?.outcomes.find((o) => o.outputPaths.length > 0)?.outputPaths[0];
  const firstOutputDir = firstOutputPath ? dirFromPath(firstOutputPath) : null;
  const failedOutcomes: BatchFileOutcome[] =
    summary?.outcomes.filter((o) => !o.succeeded && !o.skipped) ?? [];

  if (isActive) {
    const throughput = job.elapsedMs > 200 ? (job.completed / (job.elapsedMs / 1000)).toFixed(1) : '—';
    const liveSaved = Math.max(0, job.originalBytesTotal - job.outputBytesTotal);

    return (
      <div className="flex flex-1 flex-col items-center justify-center p-8">
        <div className="w-full max-w-xl rounded-2xl border border-slate-200 bg-white p-6 shadow-sm dark:border-slate-800 dark:bg-[#161922]">
          <div className="flex items-center justify-between">
            <div>
              <h2 className="text-lg font-semibold text-slate-900 dark:text-slate-100">
                {job.isPaused ? 'Batch Paused' : 'Resizing Images…'}
              </h2>
              <p className="mt-0.5 text-xs text-slate-500 dark:text-slate-400">
                {job.currentFile ? fileNameFromPath(job.currentFile) : 'Preparing workers…'}
              </p>
            </div>
            <span className="font-mono text-2xl font-bold text-blue-600 tabular-nums dark:text-blue-400">
              {pct}%
            </span>
          </div>

          <div
            className="mt-4 h-2.5 w-full overflow-hidden rounded-full bg-slate-100 dark:bg-slate-800"
            role="progressbar"
            aria-valuenow={pct}
            aria-valuemin={0}
            aria-valuemax={100}
          >
            <div
              className={`h-full rounded-full transition-all duration-200 ${
                job.isPaused ? 'bg-amber-500' : 'bg-gradient-to-r from-blue-600 to-sky-500'
              }`}
              style={{ width: `${pct}%` }}
            />
          </div>

          <div className="mt-5 grid grid-cols-2 gap-3 sm:grid-cols-4">
            <div className="rounded-xl bg-slate-50 p-3 dark:bg-slate-900/70">
              <p className="text-[11px] text-slate-500">Completed</p>
              <p className="mt-0.5 font-mono text-sm font-semibold text-slate-900 tabular-nums dark:text-white">
                {job.completed} / {job.total}
              </p>
            </div>
            <div className="rounded-xl bg-slate-50 p-3 dark:bg-slate-900/70">
              <p className="text-[11px] text-slate-500">Speed</p>
              <p className="mt-0.5 font-mono text-sm font-semibold text-slate-900 tabular-nums dark:text-white">
                {throughput} /s
              </p>
            </div>
            <div className="rounded-xl bg-slate-50 p-3 dark:bg-slate-900/70">
              <p className="text-[11px] text-slate-500">Saved So Far</p>
              <p className="mt-0.5 font-mono text-sm font-semibold text-emerald-600 tabular-nums dark:text-emerald-400">
                {formatBytes(liveSaved)}
              </p>
            </div>
            <div className="rounded-xl bg-slate-50 p-3 dark:bg-slate-900/70">
              <p className="text-[11px] text-slate-500">ETA</p>
              <p className="mt-0.5 font-mono text-sm font-semibold text-slate-900 tabular-nums dark:text-white">
                {job.etaMs > 0 ? formatDuration(job.etaMs) : '—'}
              </p>
            </div>
          </div>

          <div className="mt-6 flex items-center justify-end gap-2">
            {job.isPaused ? (
              <button
                type="button"
                onClick={onResume}
                className="inline-flex items-center gap-1.5 rounded-xl bg-blue-600 px-4 py-2 text-xs font-semibold text-white hover:bg-blue-700"
              >
                <Play className="h-3.5 w-3.5" />
                Resume
              </button>
            ) : (
              <button
                type="button"
                onClick={onPause}
                className="inline-flex items-center gap-1.5 rounded-xl border border-slate-200 bg-white px-4 py-2 text-xs font-semibold text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200"
              >
                <Pause className="h-3.5 w-3.5" />
                Pause
              </button>
            )}

            <button
              type="button"
              onClick={onCancel}
              className="inline-flex items-center gap-1.5 rounded-xl border border-red-200 bg-red-50 px-4 py-2 text-xs font-semibold text-red-700 hover:bg-red-100 dark:border-red-900/60 dark:bg-red-950/50 dark:text-red-300"
            >
              <Square className="h-3.5 w-3.5" />
              Cancel
            </button>
          </div>
        </div>
      </div>
    );
  }

  // Completion / Cancelled / Failed Dashboard
  const savedPositive = (summary?.savedBytes ?? 0) >= 0;
  const firstSucceeded = summary?.outcomes.find((o) => o.succeeded);
  const pictureHtml =
    responsiveWidths && responsiveWidths.length > 0 && firstSucceeded
      ? buildResponsivePictureHtml(
          fileNameFromPath(firstSucceeded.sourcePath),
          responsiveWidths,
          extensionForFormat(outputFormat, firstSucceeded.sourcePath),
        )
      : null;

  return (
    <div
      data-testid="results-dashboard"
      className="flex min-h-0 flex-1 flex-col overflow-hidden bg-slate-50/70 p-6 dark:bg-[#0d1017]"
    >
      <div className="mx-auto flex min-h-0 w-full max-w-5xl flex-1 flex-col gap-5">
        {/* Hero Summary Banner */}
        <div className="rounded-2xl border border-slate-200 bg-white p-5 shadow-xs dark:border-slate-800 dark:bg-[#161922]">
          <div className="flex flex-wrap items-start justify-between gap-4">
            <div className="flex items-start gap-3">
              <div
                className={`mt-0.5 flex h-10 w-10 shrink-0 items-center justify-center rounded-xl ${
                  job.status === 'cancelled'
                    ? 'bg-amber-100 text-amber-700 dark:bg-amber-950/60 dark:text-amber-300'
                    : failedOutcomes.length > 0
                      ? 'bg-amber-100 text-amber-700 dark:bg-amber-950/60 dark:text-amber-300'
                      : 'bg-emerald-100 text-emerald-700 dark:bg-emerald-950/60 dark:text-emerald-300'
                }`}
              >
                <CheckCircle2 className="h-5 w-5" />
              </div>
              <div>
                <h2 className="text-lg font-semibold text-slate-900 dark:text-white">
                  {job.status === 'cancelled'
                    ? 'Batch Cancelled'
                    : job.status === 'failed'
                      ? 'Batch Failed'
                      : 'Resize Complete'}
                </h2>
                <p className="mt-0.5 text-xs text-slate-600 dark:text-slate-400">
                  Processed {job.completed} of {job.total} images in{' '}
                  <span className="font-mono font-medium">
                    {formatDuration(summary?.elapsedMs ?? job.elapsedMs)}
                  </span>
                  {job.error ? ` · ${job.error}` : ''}
                </p>
              </div>
            </div>

            {/* Action toolbar */}
            <div className="flex flex-wrap items-center gap-2">
              {firstOutputDir && (
                <button
                  type="button"
                  onClick={() => onOpenFolder(firstOutputDir)}
                  className="inline-flex items-center gap-1.5 rounded-xl bg-blue-600 px-3.5 py-2 text-xs font-semibold text-white hover:bg-blue-700"
                >
                  <FolderOpen className="h-3.5 w-3.5" />
                  Open Output Folder
                </button>
              )}

              <button
                type="button"
                onClick={onCopyOutputPaths}
                className="inline-flex items-center gap-1.5 rounded-xl border border-slate-200 bg-white px-3 py-2 text-xs font-medium text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200"
              >
                <Copy className="h-3.5 w-3.5" />
                Copy Paths
              </button>

              {pictureHtml && (
                <button
                  type="button"
                  onClick={() => onCopySnippet(pictureHtml)}
                  className="inline-flex items-center gap-1.5 rounded-xl border border-sky-200 bg-sky-50 px-3 py-2 text-xs font-medium text-sky-700 hover:bg-sky-100 dark:border-sky-900/60 dark:bg-sky-950/40 dark:text-sky-300"
                >
                  <Code2 className="h-3.5 w-3.5" />
                  Copy &lt;picture&gt; HTML
                </button>
              )}

              {summary?.canUndo && !undoneMessage && (
                <button
                  type="button"
                  data-testid="undo-batch-button"
                  disabled={undoing}
                  onClick={onUndo}
                  className="inline-flex items-center gap-1.5 rounded-xl border border-amber-300 bg-amber-50 px-3 py-2 text-xs font-semibold text-amber-800 hover:bg-amber-100 disabled:opacity-50 dark:border-amber-800 dark:bg-amber-950/50 dark:text-amber-200"
                >
                  <Undo2 className="h-3.5 w-3.5" />
                  {undoing ? 'Undoing…' : 'Undo Batch'}
                </button>
              )}

              {failedOutcomes.length > 0 && (
                <button
                  type="button"
                  onClick={() => onRetryFailed(failedOutcomes.map((o) => o.sourcePath))}
                  className="inline-flex items-center gap-1.5 rounded-xl border border-red-200 bg-red-50 px-3 py-2 text-xs font-semibold text-red-700 hover:bg-red-100 dark:border-red-900/60 dark:bg-red-950/50 dark:text-red-300"
                >
                  <RotateCcw className="h-3.5 w-3.5" />
                  Retry Failed ({failedOutcomes.length})
                </button>
              )}

              <button
                type="button"
                onClick={onResetForMore}
                className="inline-flex items-center gap-1.5 rounded-xl border border-slate-200 bg-white px-3 py-2 text-xs font-semibold text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200"
              >
                Resize More
              </button>
            </div>
          </div>

          {undoneMessage && (
            <div className="mt-4 rounded-xl border border-emerald-200 bg-emerald-50 px-3.5 py-2 text-xs font-medium text-emerald-800 dark:border-emerald-900/60 dark:bg-emerald-950/40 dark:text-emerald-200">
              {undoneMessage}
            </div>
          )}

          {/* Metric cards */}
          <div className="mt-4 grid grid-cols-2 gap-3 sm:grid-cols-4">
            <div className="rounded-xl bg-slate-50 p-3 dark:bg-slate-900/70">
              <p className="text-[11px] font-medium text-slate-500">Succeeded</p>
              <p className="mt-1 font-mono text-lg font-bold text-emerald-600 tabular-nums dark:text-emerald-400">
                {summary?.succeeded ?? job.succeeded}
              </p>
            </div>
            <div className="rounded-xl bg-slate-50 p-3 dark:bg-slate-900/70">
              <p className="text-[11px] font-medium text-slate-500">Skipped / Failed</p>
              <p className="mt-1 font-mono text-lg font-bold text-slate-900 tabular-nums dark:text-white">
                {summary?.skipped ?? job.skipped} /{' '}
                <span className={failedOutcomes.length > 0 ? 'text-red-600 dark:text-red-400' : ''}>
                  {summary?.failed ?? job.failed}
                </span>
              </p>
            </div>
            <div className="rounded-xl bg-slate-50 p-3 dark:bg-slate-900/70">
              <p className="text-[11px] font-medium text-slate-500">Total Size Change</p>
              <p className="mt-1 font-mono text-sm font-semibold text-slate-900 tabular-nums dark:text-white">
                {formatBytes(summary?.originalBytesTotal ?? 0)} →{' '}
                {formatBytes(summary?.outputBytesTotal ?? 0)}
              </p>
            </div>
            <div className="rounded-xl bg-slate-50 p-3 dark:bg-slate-900/70">
              <p className="text-[11px] font-medium text-slate-500">Space Saved</p>
              <p
                className={`mt-1 font-mono text-lg font-bold tabular-nums ${
                  savedPositive
                    ? 'text-emerald-600 dark:text-emerald-400'
                    : 'text-amber-600 dark:text-amber-400'
                }`}
              >
                {savedPositive
                  ? `${formatBytes(summary?.savedBytes ?? 0)} (${(summary?.savedPercent ?? 0).toFixed(1)}%)`
                  : `+${formatBytes(Math.abs(summary?.savedBytes ?? 0))}`}
              </p>
            </div>
          </div>
        </div>

        {/* Per-file diff table */}
        <div className="flex min-h-0 flex-1 flex-col overflow-hidden rounded-2xl border border-slate-200 bg-white dark:border-slate-800 dark:bg-[#161922]">
          <div className="border-b border-slate-200/80 px-4 py-2.5 text-xs font-semibold text-slate-700 dark:border-slate-800 dark:text-slate-300">
            Processed Files ({summary?.outcomes.length ?? 0})
          </div>
          <div className="flex-1 overflow-auto">
            <table className="w-full text-left text-xs">
              <thead className="sticky top-0 bg-slate-50 text-[11px] font-semibold tracking-wide text-slate-500 uppercase dark:bg-slate-900 dark:text-slate-400">
                <tr>
                  <th className="px-4 py-2.5">Status</th>
                  <th className="px-3 py-2.5">File</th>
                  <th className="px-3 py-2.5">Dimensions</th>
                  <th className="px-3 py-2.5">Before → After</th>
                  <th className="px-3 py-2.5">Savings</th>
                  <th className="px-3 py-2.5">Time</th>
                </tr>
              </thead>
              <tbody className="divide-y divide-slate-100 dark:divide-slate-800/80">
                {(summary?.outcomes ?? []).map((o) => {
                  const diffPct =
                    o.originalBytes > 0 ? ((o.originalBytes - o.outputBytes) / o.originalBytes) * 100 : 0;
                  return (
                    <tr key={o.sourcePath} className="hover:bg-slate-50/70 dark:hover:bg-slate-900/40">
                      <td className="px-4 py-2.5">
                        {o.succeeded ? (
                          <span className="inline-flex items-center gap-1 text-emerald-600 dark:text-emerald-400">
                            <CheckCircle2 className="h-4 w-4" />
                            Done
                          </span>
                        ) : o.skipped ? (
                          <span className="inline-flex items-center gap-1 text-amber-600 dark:text-amber-400">
                            <SkipForward className="h-4 w-4" />
                            Skipped
                          </span>
                        ) : (
                          <span className="inline-flex items-center gap-1 text-red-600 dark:text-red-400">
                            <XCircle className="h-4 w-4" />
                            Failed
                          </span>
                        )}
                      </td>
                      <td className="max-w-xs px-3 py-2.5">
                        <p className="truncate font-medium text-slate-900 dark:text-slate-100">
                          {fileNameFromPath(o.sourcePath)}
                        </p>
                        {o.error ? (
                          <p className="truncate text-[11px] text-red-600 dark:text-red-400">{o.error}</p>
                        ) : o.outputPaths.length > 1 ? (
                          <p className="truncate text-[11px] text-sky-600 dark:text-sky-400">
                            {o.outputPaths.length} responsive files created
                          </p>
                        ) : o.outputPaths[0] ? (
                          <p className="truncate font-mono text-[10px] text-slate-400">
                            {fileNameFromPath(o.outputPaths[0])}
                          </p>
                        ) : null}
                      </td>
                      <td className="px-3 py-2.5 font-mono text-slate-600 tabular-nums dark:text-slate-400">
                        {o.originalWidth}×{o.originalHeight} → {o.outputWidth}×{o.outputHeight}
                      </td>
                      <td className="px-3 py-2.5 font-mono text-slate-700 tabular-nums dark:text-slate-300">
                        {formatBytes(o.originalBytes)} → {formatBytes(o.outputBytes)}
                      </td>
                      <td className="px-3 py-2.5 font-mono tabular-nums">
                        {o.succeeded ? (
                          <span
                            className={`rounded-full px-2 py-0.5 text-[11px] font-semibold ${
                              diffPct >= 0
                                ? 'bg-emerald-50 text-emerald-700 dark:bg-emerald-950/60 dark:text-emerald-300'
                                : 'bg-amber-50 text-amber-700 dark:bg-amber-950/60 dark:text-amber-300'
                            }`}
                          >
                            {diffPct >= 0 ? `-${diffPct.toFixed(1)}%` : `+${Math.abs(diffPct).toFixed(1)}%`}
                          </span>
                        ) : (
                          '—'
                        )}
                      </td>
                      <td className="px-3 py-2.5 font-mono text-slate-500 tabular-nums">
                        {formatDuration(o.elapsedMs)}
                      </td>
                    </tr>
                  );
                })}
              </tbody>
            </table>
          </div>
        </div>
      </div>
    </div>
  );
}
