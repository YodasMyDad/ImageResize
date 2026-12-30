import { ClipboardPaste, FolderOpen, ImagePlus, ShieldCheck } from 'lucide-react';

interface WelcomeDropZoneProps {
  isDragging: boolean;
  onPickFiles: () => void;
  onPickFolder: () => void;
  onPasteClipboard: () => void;
}

export function WelcomeDropZone({
  isDragging,
  onPickFiles,
  onPickFolder,
  onPasteClipboard,
}: WelcomeDropZoneProps) {
  return (
    <div className="flex flex-1 flex-col items-center justify-center p-6">
      <div
        className={`w-full max-w-xl rounded-2xl border-2 border-dashed p-12 text-center transition-all ${
          isDragging
            ? 'scale-[1.01] border-blue-500 bg-blue-50/80 shadow-lg shadow-blue-500/10 dark:border-blue-400 dark:bg-blue-950/30'
            : 'border-slate-300 bg-white shadow-xs hover:border-blue-400/80 dark:border-slate-700/80 dark:bg-[#161922] dark:hover:border-blue-500/70'
        }`}
      >
        <div className="mx-auto mb-5 flex h-14 w-14 items-center justify-center rounded-2xl bg-gradient-to-br from-blue-600 to-sky-500 text-white shadow-md shadow-blue-600/20">
          <ImagePlus className="h-7 w-7" />
        </div>

        <h2 className="text-xl font-semibold tracking-tight text-slate-900 dark:text-slate-100">
          {isDragging ? 'Drop images or folders to add' : 'Drop images or folders to resize'}
        </h2>
        <p className="mx-auto mt-2 max-w-md text-sm text-slate-600 dark:text-slate-400">
          Resize one photo or hundreds at once. Keeps your original format and lossless quality by default.
        </p>

        <div className="mt-7 flex flex-wrap items-center justify-center gap-2.5">
          <button
            type="button"
            onClick={onPickFiles}
            className="inline-flex items-center gap-2 rounded-xl bg-blue-600 px-4 py-2.5 text-sm font-medium text-white shadow-xs transition hover:bg-blue-700 focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-blue-600 dark:bg-blue-600 dark:hover:bg-blue-500"
          >
            <ImagePlus className="h-4 w-4" />
            Browse Images
          </button>

          <button
            type="button"
            onClick={onPickFolder}
            className="inline-flex items-center gap-2 rounded-xl border border-slate-200 bg-white px-4 py-2.5 text-sm font-medium text-slate-700 shadow-2xs transition hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200 dark:hover:bg-slate-800"
          >
            <FolderOpen className="h-4 w-4" />
            Browse Folder
          </button>

          <button
            type="button"
            onClick={onPasteClipboard}
            className="inline-flex items-center gap-2 rounded-xl border border-slate-200 bg-white px-4 py-2.5 text-sm font-medium text-slate-700 shadow-2xs transition hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-200 dark:hover:bg-slate-800"
          >
            <ClipboardPaste className="h-4 w-4" />
            Paste
          </button>
        </div>

        <div className="mt-7 flex flex-wrap items-center justify-center gap-x-3 gap-y-1 text-xs text-slate-600 dark:text-slate-400">
          <span className="inline-flex items-center gap-1.5 font-medium text-emerald-700 dark:text-emerald-400">
            <ShieldCheck className="h-3.5 w-3.5" />
            100% offline &amp; local
          </span>
          <span aria-hidden="true">·</span>
          <span>PNG · JPEG · WebP · HEIC · AVIF · GIF · TIFF</span>
        </div>
      </div>
    </div>
  );
}
