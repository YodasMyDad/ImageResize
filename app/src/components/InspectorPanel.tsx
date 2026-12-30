import { useState } from 'react';
import {
  AlertTriangle,
  BookmarkPlus,
  ChevronDown,
  ChevronRight,
  FlipHorizontal2,
  FlipVertical2,
  FolderOpen,
  Layers,
  Link2,
  Link2Off,
  Play,
  RotateCw,
  SlidersHorizontal,
  Sparkles,
  Trash2,
} from 'lucide-react';
import { computePredictedDimensions, parseResponsiveWidths, previewFilenameTemplate } from '../lib/format';
import type {
  BatchOutputMode,
  EditorConfig,
  InspectedImage,
  MetadataPolicy,
  OutputFormat,
  QueueItem,
  ResizeAnchor,
  ResizePreset,
} from '../types';

interface InspectorPanelProps {
  config: EditorConfig;
  presets: ResizePreset[];
  queue: QueueItem[];
  activeImage: InspectedImage | null;
  selectedCount: number;
  disabled: boolean;
  onConfigChange: (updater: (prev: EditorConfig) => EditorConfig) => void;
  onApplyPreset: (preset: ResizePreset) => void;
  onSavePreset: (name: string, description: string) => Promise<void>;
  onDeletePreset: (id: string) => Promise<void>;
  onPickOutputFolder: () => Promise<void>;
  onPickWatermarkLogo: () => Promise<void>;
  onStartResize: () => void;
}

const ANCHOR_GRID: { value: ResizeAnchor; label: string }[] = [
  { value: 'topLeft', label: 'Top Left' },
  { value: 'top', label: 'Top Center' },
  { value: 'topRight', label: 'Top Right' },
  { value: 'left', label: 'Middle Left' },
  { value: 'center', label: 'Center' },
  { value: 'right', label: 'Middle Right' },
  { value: 'bottomLeft', label: 'Bottom Left' },
  { value: 'bottom', label: 'Bottom Center' },
  { value: 'bottomRight', label: 'Bottom Right' },
];

const FORMAT_OPTIONS: { value: OutputFormat; label: string }[] = [
  { value: 'keepOriginal', label: 'Keep original format' },
  { value: 'jpeg', label: 'JPEG (.jpg)' },
  { value: 'png', label: 'PNG (.png)' },
  { value: 'webp', label: 'WebP (.webp)' },
  { value: 'avif', label: 'AVIF (.avif)' },
  { value: 'tiff', label: 'TIFF (.tiff)' },
  { value: 'bmp', label: 'BMP (.bmp)' },
  { value: 'gif', label: 'GIF (.gif)' },
];

function summarizeQueueFormats(queue: QueueItem[]): string {
  const formats = Array.from(
    new Set(queue.filter((i) => i.selected && !i.error).map((i) => i.format.toUpperCase())),
  );
  if (formats.length === 0) return 'PNGs stay PNG, JPEGs stay JPEG.';
  if (formats.length === 1) return `All outputs will stay ${formats[0]}.`;
  if (formats.length === 2) return `Outputs stay ${formats[0]} or ${formats[1]} as selected.`;
  return `Each file stays in its original format (${formats.slice(0, 3).join(', ')}…).`;
}

export function InspectorPanel({
  config,
  presets,
  queue,
  activeImage,
  selectedCount,
  disabled,
  onConfigChange,
  onApplyPreset,
  onSavePreset,
  onDeletePreset,
  onPickOutputFolder,
  onPickWatermarkLogo,
  onStartResize,
}: InspectorPanelProps) {
  const [advancedOpen, setAdvancedOpen] = useState(false);
  const [savingPreset, setSavingPreset] = useState(false);
  const [newPresetName, setNewPresetName] = useState('');
  const [newPresetDesc, setNewPresetDesc] = useState('');

  const predicted = activeImage
    ? computePredictedDimensions(activeImage.width, activeImage.height, config)
    : { width: config.resize.width ?? 1920, height: config.resize.height ?? 1080 };

  const sampleFilename = previewFilenameTemplate(
    config.filenameTemplate,
    activeImage?.fileName ?? 'photo.png',
    predicted.width,
    predicted.height,
    config.resize.outputFormat,
    config.sizingKind === 'percent' ? config.scalePercent : null,
  );

  const aspectRatio = activeImage && activeImage.height > 0 ? activeImage.width / activeImage.height : null;

  const updateResize = (patch: Partial<EditorConfig['resize']>) => {
    onConfigChange((prev) => ({
      ...prev,
      activePresetId: null,
      resize: { ...prev.resize, ...patch },
    }));
  };

  const handleWidthChange = (raw: string) => {
    const parsed = raw.trim() === '' ? null : Math.max(1, Number.parseInt(raw, 10) || 1);
    onConfigChange((prev) => {
      const nextHeight =
        parsed !== null && prev.lockAspect && aspectRatio && prev.resize.height !== null
          ? Math.max(1, Math.round(parsed / aspectRatio))
          : prev.resize.height;
      return {
        ...prev,
        activePresetId: null,
        resize: { ...prev.resize, width: parsed, height: nextHeight },
      };
    });
  };

  const handleHeightChange = (raw: string) => {
    const parsed = raw.trim() === '' ? null : Math.max(1, Number.parseInt(raw, 10) || 1);
    onConfigChange((prev) => {
      const nextWidth =
        parsed !== null && prev.lockAspect && aspectRatio && prev.resize.width !== null
          ? Math.max(1, Math.round(parsed * aspectRatio))
          : prev.resize.width;
      return {
        ...prev,
        activePresetId: null,
        resize: { ...prev.resize, width: nextWidth, height: parsed },
      };
    });
  };

  const handleSavePresetSubmit = async (e: React.FormEvent) => {
    e.preventDefault();
    if (!newPresetName.trim()) return;
    await onSavePreset(
      newPresetName.trim(),
      newPresetDesc.trim() || `${config.sizingKind} · ${config.resize.outputFormat}`,
    );
    setNewPresetName('');
    setNewPresetDesc('');
    setSavingPreset(false);
  };

  const isPixelMode =
    config.sizingKind === 'fit' || config.sizingKind === 'crop' || config.sizingKind === 'pad';
  const isSpecialMode = config.sizingKind === 'targetSize' || config.sizingKind === 'maxMp';

  const watermarkMode = config.resize.watermark?.imagePath
    ? 'logo'
    : config.resize.watermark?.text !== undefined && config.resize.watermark?.text !== null
      ? 'text'
      : 'none';

  const responsiveCount = config.responsiveEnabled
    ? parseResponsiveWidths(config.responsiveWidthsText).length
    : 0;

  // Count non-default advanced tweaks so user sees a subtle cue when advanced features are active
  const activeAdvancedCount =
    (config.sizingKind === 'targetSize' || config.sizingKind === 'maxMp' ? 1 : 0) +
    (config.resize.rotationDegrees !== 0 || config.resize.flipHorizontal || config.resize.flipVertical
      ? 1
      : 0) +
    (config.resize.sharpenAmount > 0 ? 1 : 0) +
    (config.resize.watermark ? 1 : 0) +
    (config.responsiveEnabled ? 1 : 0) +
    (config.skipIfLarger ? 1 : 0) +
    (config.resize.allowUpscale ? 1 : 0);

  return (
    <aside
      aria-label="Resize settings"
      className="flex h-full w-full shrink-0 flex-col border-l border-slate-200/90 bg-white lg:w-[344px] dark:border-slate-800/90 dark:bg-[#13161f]"
    >
      <div className="flex-1 space-y-6 overflow-y-auto px-5 py-5">
        {/* 1. SIZE */}
        <section aria-labelledby="size-heading" className="space-y-3.5">
          <div className="flex items-center justify-between">
            <h2
              id="size-heading"
              className="text-xs font-semibold tracking-wider text-slate-600 uppercase dark:text-slate-400"
            >
              Size
            </h2>
            {isSpecialMode && (
              <button
                type="button"
                onClick={() =>
                  onConfigChange((prev) => ({
                    ...prev,
                    activePresetId: null,
                    sizingKind: 'percent',
                  }))
                }
                className="text-[11px] font-medium text-blue-600 hover:underline dark:text-blue-400"
              >
                Back to %
              </button>
            )}
          </div>

          {/* Simple 2-way primary toggle: Percentage (default) vs Pixels */}
          <div
            className="grid grid-cols-2 gap-1 rounded-xl border border-slate-200 bg-slate-100/80 p-1 dark:border-slate-800 dark:bg-slate-900"
            role="tablist"
            aria-label="Resize by"
          >
            <button
              type="button"
              role="tab"
              aria-selected={config.sizingKind === 'percent'}
              onClick={() =>
                onConfigChange((prev) => ({
                  ...prev,
                  activePresetId: null,
                  sizingKind: 'percent',
                }))
              }
              className={`rounded-lg px-3 py-1.5 text-xs font-medium transition ${
                config.sizingKind === 'percent'
                  ? 'bg-white text-slate-900 shadow-2xs dark:bg-slate-800 dark:text-white'
                  : 'text-slate-600 hover:text-slate-900 dark:text-slate-400 dark:hover:text-slate-200'
              }`}
            >
              Percentage
            </button>
            <button
              type="button"
              role="tab"
              aria-selected={isPixelMode}
              onClick={() =>
                onConfigChange((prev) => ({
                  ...prev,
                  activePresetId: null,
                  sizingKind: isPixelMode ? prev.sizingKind : 'fit',
                  resize: {
                    ...prev.resize,
                    width: prev.resize.width ?? 1920,
                  },
                }))
              }
              className={`rounded-lg px-3 py-1.5 text-xs font-medium transition ${
                isPixelMode
                  ? 'bg-white text-slate-900 shadow-2xs dark:bg-slate-800 dark:text-white'
                  : 'text-slate-600 hover:text-slate-900 dark:text-slate-400 dark:hover:text-slate-200'
              }`}
            >
              Pixels
            </button>
          </div>

          {/* DEFAULT: Percentage controls */}
          {config.sizingKind === 'percent' && (
            <div className="space-y-3">
              <div className="grid grid-cols-4 gap-1.5">
                {[25, 50, 75, 100].map((pct) => {
                  const active = config.scalePercent === pct;
                  return (
                    <button
                      key={pct}
                      type="button"
                      onClick={() =>
                        onConfigChange((prev) => ({
                          ...prev,
                          activePresetId: null,
                          scalePercent: pct,
                        }))
                      }
                      className={`rounded-lg border py-1.5 font-mono text-xs font-semibold transition ${
                        active
                          ? 'border-blue-600 bg-blue-600 text-white shadow-2xs'
                          : 'border-slate-200 bg-white text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-300 dark:hover:bg-slate-800'
                      }`}
                    >
                      {pct}%
                    </button>
                  );
                })}
              </div>

              <div className="flex items-center gap-3">
                <input
                  id="scale-percent-slider"
                  aria-label="Scale percentage"
                  type="range"
                  min={10}
                  max={200}
                  step={5}
                  value={config.scalePercent}
                  onChange={(e) =>
                    onConfigChange((prev) => ({
                      ...prev,
                      activePresetId: null,
                      scalePercent: Number(e.target.value),
                    }))
                  }
                  className="flex-1 accent-blue-600"
                />
                <div className="flex items-center rounded-lg border border-slate-200 bg-white px-2 py-1 dark:border-slate-700 dark:bg-slate-900">
                  <input
                    aria-label="Scale percentage value"
                    type="number"
                    min={5}
                    max={400}
                    value={config.scalePercent}
                    onChange={(e) =>
                      onConfigChange((prev) => ({
                        ...prev,
                        activePresetId: null,
                        scalePercent: Math.max(5, Math.min(400, Number(e.target.value) || 50)),
                      }))
                    }
                    className="w-11 bg-transparent text-right font-mono text-xs font-semibold text-slate-900 outline-none dark:text-white"
                  />
                  <span className="ml-0.5 text-xs text-slate-500">%</span>
                </div>
              </div>
            </div>
          )}

          {/* Pixels controls */}
          {isPixelMode && (
            <div className="space-y-3">
              <div className="grid grid-cols-[1fr_auto_1fr] items-end gap-2">
                <div>
                  <label
                    htmlFor="width-px"
                    className="mb-1 block text-[11px] font-medium text-slate-600 dark:text-slate-400"
                  >
                    Width (px)
                  </label>
                  <input
                    id="width-px"
                    type="number"
                    min={1}
                    max={32768}
                    placeholder="Auto"
                    value={config.resize.width ?? ''}
                    onChange={(e) => handleWidthChange(e.target.value)}
                    className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 font-mono text-xs text-slate-900 outline-none focus:border-blue-500 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                  />
                </div>

                <button
                  type="button"
                  aria-label={config.lockAspect ? 'Unlock aspect ratio' : 'Lock aspect ratio'}
                  aria-pressed={config.lockAspect}
                  onClick={() => onConfigChange((prev) => ({ ...prev, lockAspect: !prev.lockAspect }))}
                  title={config.lockAspect ? 'Keep proportions' : 'Free proportions'}
                  className={`mb-0.5 flex h-8 w-8 items-center justify-center rounded-lg border transition ${
                    config.lockAspect
                      ? 'border-blue-200 bg-blue-50 text-blue-600 dark:border-blue-800 dark:bg-blue-950/50 dark:text-blue-400'
                      : 'border-slate-200 bg-white text-slate-500 hover:text-slate-800 dark:border-slate-700 dark:bg-slate-900'
                  }`}
                >
                  {config.lockAspect ? (
                    <Link2 className="h-3.5 w-3.5" />
                  ) : (
                    <Link2Off className="h-3.5 w-3.5" />
                  )}
                </button>

                <div>
                  <label
                    htmlFor="height-px"
                    className="mb-1 block text-[11px] font-medium text-slate-600 dark:text-slate-400"
                  >
                    Height (px)
                  </label>
                  <input
                    id="height-px"
                    type="number"
                    min={1}
                    max={32768}
                    placeholder="Auto"
                    value={config.resize.height ?? ''}
                    onChange={(e) => handleHeightChange(e.target.value)}
                    className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 font-mono text-xs text-slate-900 outline-none focus:border-blue-500 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                  />
                </div>
              </div>

              <div>
                <label
                  htmlFor="pixel-fit-mode"
                  className="mb-1 block text-[11px] font-medium text-slate-600 dark:text-slate-400"
                >
                  Fit Behavior
                </label>
                <select
                  id="pixel-fit-mode"
                  value={config.sizingKind}
                  onChange={(e) => {
                    const next = e.target.value as 'fit' | 'crop' | 'pad';
                    onConfigChange((prev) => ({
                      ...prev,
                      activePresetId: null,
                      sizingKind: next,
                      resize: {
                        ...prev.resize,
                        mode: next === 'crop' ? 'fillCrop' : next === 'pad' ? 'pad' : 'fit',
                        width:
                          (next === 'crop' || next === 'pad') && !prev.resize.width
                            ? 1080
                            : prev.resize.width,
                        height:
                          (next === 'crop' || next === 'pad') && !prev.resize.height
                            ? 1080
                            : prev.resize.height,
                      },
                    }));
                  }}
                  className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 text-xs text-slate-900 outline-none focus:border-blue-500 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                >
                  <option value="fit">Fit inside box (keep proportions)</option>
                  <option value="crop">Crop to exact dimensions</option>
                  <option value="pad">Pad to exact dimensions</option>
                </select>
              </div>

              {(config.sizingKind === 'crop' || config.sizingKind === 'pad') && (
                <div className="flex items-start justify-between gap-3 rounded-xl border border-slate-200/80 bg-slate-50/70 p-2.5 dark:border-slate-800 dark:bg-slate-900/50">
                  <div>
                    <p className="text-xs font-medium text-slate-700 dark:text-slate-300">
                      {config.sizingKind === 'crop' ? 'Crop focal point' : 'Pad alignment'}
                    </p>
                    {config.sizingKind === 'pad' && (
                      <div className="mt-2 flex items-center gap-2">
                        <label
                          htmlFor="matte-color"
                          className="text-[11px] text-slate-600 dark:text-slate-400"
                        >
                          Background
                        </label>
                        <input
                          id="matte-color"
                          type="color"
                          value={config.resize.backgroundColor || '#FFFFFF'}
                          onChange={(e) => updateResize({ backgroundColor: e.target.value })}
                          className="h-6 w-8 cursor-pointer rounded border border-slate-300 bg-transparent p-0.5 dark:border-slate-700"
                        />
                      </div>
                    )}
                  </div>
                  <div
                    className="grid shrink-0 grid-cols-3 gap-1"
                    role="radiogroup"
                    aria-label="Anchor position"
                  >
                    {ANCHOR_GRID.map((pt) => {
                      const active = config.resize.anchor === pt.value;
                      return (
                        <button
                          key={pt.value}
                          type="button"
                          role="radio"
                          aria-checked={active}
                          aria-label={pt.label}
                          title={pt.label}
                          onClick={() => updateResize({ anchor: pt.value })}
                          className={`h-5 w-5 rounded transition ${
                            active
                              ? 'bg-blue-600 ring-2 ring-blue-500/30'
                              : 'bg-slate-200 hover:bg-slate-300 dark:bg-slate-700 dark:hover:bg-slate-600'
                          }`}
                        />
                      );
                    })}
                  </div>
                </div>
              )}
            </div>
          )}

          {/* Special Advanced Sizing Modes (shown cleanly when active) */}
          {config.sizingKind === 'targetSize' && (
            <div className="space-y-1.5 rounded-xl border border-blue-200 bg-blue-50/50 p-3 dark:border-blue-900/60 dark:bg-blue-950/20">
              <label
                htmlFor="target-kb-input"
                className="block text-xs font-medium text-slate-800 dark:text-slate-200"
              >
                Target max file size (KB)
              </label>
              <div className="flex items-center gap-2">
                <input
                  id="target-kb-input"
                  type="number"
                  min={15}
                  max={50000}
                  step={25}
                  value={config.targetSizeKb}
                  onChange={(e) =>
                    onConfigChange((prev) => ({
                      ...prev,
                      activePresetId: null,
                      targetSizeKb: Math.max(15, Number(e.target.value) || 100),
                    }))
                  }
                  className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 font-mono text-xs text-slate-900 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                />
                <span className="text-xs font-medium text-slate-600 dark:text-slate-400">KB</span>
              </div>
            </div>
          )}

          {config.sizingKind === 'maxMp' && (
            <div className="space-y-1.5 rounded-xl border border-blue-200 bg-blue-50/50 p-3 dark:border-blue-900/60 dark:bg-blue-950/20">
              <label
                htmlFor="max-mp-input"
                className="block text-xs font-medium text-slate-800 dark:text-slate-200"
              >
                Maximum megapixels
              </label>
              <input
                id="max-mp-input"
                type="number"
                min={0.1}
                max={100}
                step={0.5}
                value={config.maxMegapixels}
                onChange={(e) =>
                  onConfigChange((prev) => ({
                    ...prev,
                    activePresetId: null,
                    maxMegapixels: Math.max(0.1, Number(e.target.value) || 0.1),
                  }))
                }
                className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 font-mono text-xs text-slate-900 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
              />
            </div>
          )}
        </section>

        {/* 2. FORMAT & QUALITY */}
        <section
          aria-labelledby="format-heading"
          className="space-y-3 border-t border-slate-200/80 pt-5 dark:border-slate-800/80"
        >
          <h2
            id="format-heading"
            className="text-xs font-semibold tracking-wider text-slate-600 uppercase dark:text-slate-400"
          >
            Format
          </h2>

          <div className="space-y-1.5">
            <label htmlFor="output-format" className="sr-only">
              Output Format
            </label>
            <select
              id="output-format"
              value={config.resize.outputFormat}
              onChange={(e) => updateResize({ outputFormat: e.target.value as OutputFormat })}
              className="w-full rounded-lg border border-slate-200 bg-white px-3 py-2 text-xs font-medium text-slate-900 outline-none focus:border-blue-500 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
            >
              {FORMAT_OPTIONS.map((opt) => (
                <option key={opt.value} value={opt.value}>
                  {opt.label}
                </option>
              ))}
            </select>
            {config.resize.outputFormat === 'keepOriginal' && (
              <p className="text-[11px] text-slate-600 dark:text-slate-400">{summarizeQueueFormats(queue)}</p>
            )}
          </div>

          <label className="flex cursor-pointer items-center justify-between rounded-xl border border-slate-200/80 bg-slate-50/70 px-3 py-2.5 text-xs dark:border-slate-800 dark:bg-slate-900/50">
            <div>
              <span className="font-medium text-slate-800 dark:text-slate-200">Lossless quality</span>
              <p className="text-[11px] text-slate-600 dark:text-slate-400">
                Preserves crisp detail (PNG / WebP lossless, JPEG max quality)
              </p>
            </div>
            <input
              type="checkbox"
              checked={config.resize.lossless}
              onChange={(e) => updateResize({ lossless: e.target.checked })}
              className="ml-3 h-4 w-4 shrink-0 rounded accent-blue-600"
            />
          </label>

          {!config.resize.lossless &&
            config.resize.outputFormat !== 'png' &&
            config.resize.outputFormat !== 'bmp' && (
              <div className="space-y-1.5 pt-1">
                <div className="flex items-center justify-between text-xs">
                  <label htmlFor="quality-slider" className="font-medium text-slate-700 dark:text-slate-300">
                    Compression Quality
                  </label>
                  <span className="font-mono font-semibold text-blue-600 tabular-nums dark:text-blue-400">
                    {config.resize.quality ?? 85}%
                  </span>
                </div>
                <input
                  id="quality-slider"
                  type="range"
                  min={10}
                  max={100}
                  step={1}
                  value={config.resize.quality ?? 85}
                  onChange={(e) => updateResize({ quality: Number(e.target.value) })}
                  className="w-full accent-blue-600"
                />
              </div>
            )}
        </section>

        {/* 3. SAVE TO */}
        <section
          aria-labelledby="output-heading"
          className="space-y-3 border-t border-slate-200/80 pt-5 dark:border-slate-800/80"
        >
          <h2
            id="output-heading"
            className="text-xs font-semibold tracking-wider text-slate-600 uppercase dark:text-slate-400"
          >
            Save To
          </h2>

          <div
            className="grid grid-cols-3 gap-1 rounded-xl border border-slate-200 bg-slate-100/80 p-1 dark:border-slate-800 dark:bg-slate-900"
            role="radiogroup"
            aria-label="Output destination"
          >
            {(
              [
                { value: 'sameFolder', label: 'Same folder' },
                { value: 'customFolder', label: 'Folder…' },
                { value: 'overwrite', label: 'Overwrite' },
              ] as { value: BatchOutputMode; label: string }[]
            ).map((opt) => {
              const active = config.outputMode === opt.value;
              return (
                <button
                  key={opt.value}
                  type="button"
                  role="radio"
                  aria-checked={active}
                  onClick={() => onConfigChange((prev) => ({ ...prev, outputMode: opt.value }))}
                  className={`rounded-lg px-2 py-1.5 text-xs font-medium transition ${
                    active
                      ? opt.value === 'overwrite'
                        ? 'bg-amber-600 text-white shadow-2xs'
                        : 'bg-white text-slate-900 shadow-2xs dark:bg-slate-800 dark:text-white'
                      : 'text-slate-600 hover:text-slate-900 dark:text-slate-400'
                  }`}
                >
                  {opt.label}
                </button>
              );
            })}
          </div>

          {config.outputMode === 'sameFolder' && (
            <p className="truncate text-[11px] text-slate-600 dark:text-slate-400">
              Saves alongside originals as{' '}
              <span className="font-mono text-slate-900 dark:text-slate-200">{sampleFilename}</span>
            </p>
          )}

          {config.outputMode === 'customFolder' && (
            <div className="space-y-2">
              <div className="flex items-center gap-1.5">
                <input
                  type="text"
                  value={config.outputFolder}
                  onChange={(e) => onConfigChange((prev) => ({ ...prev, outputFolder: e.target.value }))}
                  placeholder="Choose destination folder…"
                  className="min-w-0 flex-1 rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 text-xs text-slate-900 outline-none focus:border-blue-500 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                />
                <button
                  type="button"
                  onClick={onPickOutputFolder}
                  className="inline-flex items-center gap-1 rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 text-xs font-medium text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-200"
                >
                  <FolderOpen className="h-3.5 w-3.5" />
                  Browse
                </button>
              </div>
              <label className="flex cursor-pointer items-center justify-between text-xs text-slate-700 dark:text-slate-300">
                <span>Keep subfolder layout</span>
                <input
                  type="checkbox"
                  checked={config.mirrorFolderStructure}
                  onChange={(e) =>
                    onConfigChange((prev) => ({
                      ...prev,
                      mirrorFolderStructure: e.target.checked,
                    }))
                  }
                  className="h-4 w-4 rounded accent-blue-600"
                />
              </label>
            </div>
          )}

          {config.outputMode === 'overwrite' && (
            <div className="flex items-start gap-2 rounded-xl border border-amber-200 bg-amber-50/90 p-2.5 text-[11px] text-amber-900 dark:border-amber-900/60 dark:bg-amber-950/40 dark:text-amber-200">
              <AlertTriangle className="mt-0.5 h-4 w-4 shrink-0 text-amber-600 dark:text-amber-400" />
              <p className="leading-relaxed">
                Replaces original files. Automatic backups stay ready for one-click{' '}
                <strong>Undo Batch</strong> right after completion.
              </p>
            </div>
          )}
        </section>

        {/* 4. ADVANCED OPTIONS (collapsed by default!) */}
        <section className="border-t border-slate-200/80 pt-4 dark:border-slate-800/80">
          <button
            type="button"
            aria-expanded={advancedOpen}
            onClick={() => setAdvancedOpen((v) => !v)}
            className="flex w-full items-center justify-between rounded-lg py-1 text-xs font-semibold text-slate-700 hover:text-slate-900 dark:text-slate-300 dark:hover:text-white"
          >
            <span className="inline-flex items-center gap-2">
              <SlidersHorizontal className="h-3.5 w-3.5 text-slate-500" />
              Advanced options
              {activeAdvancedCount > 0 && (
                <span className="rounded-full bg-blue-100 px-1.5 py-0.2 font-mono text-[10px] font-semibold text-blue-700 dark:bg-blue-950 dark:text-blue-300">
                  {activeAdvancedCount}
                </span>
              )}
            </span>
            {advancedOpen ? (
              <ChevronDown className="h-4 w-4 text-slate-500" />
            ) : (
              <ChevronRight className="h-4 w-4 text-slate-500" />
            )}
          </button>

          {advancedOpen && (
            <div className="mt-4 space-y-5 border-l-2 border-slate-200/80 pl-3.5 dark:border-slate-800">
              {/* Presets */}
              <div className="space-y-2">
                <div className="flex items-center justify-between">
                  <span className="inline-flex items-center gap-1 text-[11px] font-semibold tracking-wide text-slate-600 uppercase dark:text-slate-400">
                    <Sparkles className="h-3 w-3 text-blue-500" />
                    Presets
                  </span>
                  <button
                    type="button"
                    onClick={() => setSavingPreset((v) => !v)}
                    className="inline-flex items-center gap-1 text-[11px] font-medium text-blue-600 hover:underline dark:text-blue-400"
                  >
                    <BookmarkPlus className="h-3 w-3" />
                    Save Current
                  </button>
                </div>

                {savingPreset && (
                  <form
                    onSubmit={handleSavePresetSubmit}
                    className="space-y-2 rounded-xl border border-blue-200 bg-blue-50/50 p-2.5 dark:border-blue-900/60 dark:bg-blue-950/20"
                  >
                    <input
                      type="text"
                      placeholder="Preset name (e.g. Blog Banner)"
                      value={newPresetName}
                      onChange={(e) => setNewPresetName(e.target.value)}
                      required
                      className="w-full rounded-lg border border-slate-300 bg-white px-2.5 py-1.5 text-xs text-slate-900 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                    />
                    <input
                      type="text"
                      placeholder="Short description (optional)"
                      value={newPresetDesc}
                      onChange={(e) => setNewPresetDesc(e.target.value)}
                      className="w-full rounded-lg border border-slate-300 bg-white px-2.5 py-1.5 text-xs text-slate-900 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                    />
                    <div className="flex justify-end gap-1.5">
                      <button
                        type="button"
                        onClick={() => setSavingPreset(false)}
                        className="rounded-lg px-2.5 py-1 text-xs text-slate-600 hover:bg-slate-200/70 dark:text-slate-300"
                      >
                        Cancel
                      </button>
                      <button
                        type="submit"
                        className="rounded-lg bg-blue-600 px-3 py-1 text-xs font-medium text-white hover:bg-blue-700"
                      >
                        Save Preset
                      </button>
                    </div>
                  </form>
                )}

                <div className="flex flex-wrap gap-1.5">
                  {presets.map((preset) => {
                    const active = config.activePresetId === preset.id;
                    return (
                      <div
                        key={preset.id}
                        className={`inline-flex items-center rounded-lg border text-xs transition ${
                          active
                            ? 'border-blue-600 bg-blue-600 text-white'
                            : 'border-slate-200 bg-slate-50 text-slate-700 hover:bg-slate-100 dark:border-slate-800 dark:bg-slate-900 dark:text-slate-300'
                        }`}
                      >
                        <button
                          type="button"
                          onClick={() => onApplyPreset(preset)}
                          title={preset.description}
                          className="px-2 py-1 text-[11px] font-medium"
                        >
                          {preset.name}
                        </button>
                        {!preset.builtIn && (
                          <button
                            type="button"
                            aria-label={`Delete preset ${preset.name}`}
                            onClick={() => onDeletePreset(preset.id)}
                            className={`pr-1.5 ${
                              active ? 'text-blue-200 hover:text-white' : 'text-slate-400 hover:text-red-500'
                            }`}
                          >
                            <Trash2 className="h-3 w-3" />
                          </button>
                        )}
                      </div>
                    );
                  })}
                </div>
              </div>

              {/* Extra Sizing Modes */}
              <div className="space-y-2">
                <p className="text-[11px] font-semibold tracking-wide text-slate-600 uppercase dark:text-slate-400">
                  Special Sizing
                </p>
                <div className="grid grid-cols-2 gap-1.5">
                  <button
                    type="button"
                    onClick={() =>
                      onConfigChange((prev) => ({
                        ...prev,
                        activePresetId: null,
                        sizingKind: 'targetSize',
                        resize: { ...prev.resize, lossless: false },
                      }))
                    }
                    className={`rounded-lg border px-2 py-1.5 text-[11px] font-medium transition ${
                      config.sizingKind === 'targetSize'
                        ? 'border-blue-600 bg-blue-50 text-blue-700 dark:bg-blue-950/60 dark:text-blue-300'
                        : 'border-slate-200 text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:text-slate-300'
                    }`}
                  >
                    Target Max KB
                  </button>
                  <button
                    type="button"
                    onClick={() =>
                      onConfigChange((prev) => ({
                        ...prev,
                        activePresetId: null,
                        sizingKind: 'maxMp',
                      }))
                    }
                    className={`rounded-lg border px-2 py-1.5 text-[11px] font-medium transition ${
                      config.sizingKind === 'maxMp'
                        ? 'border-blue-600 bg-blue-50 text-blue-700 dark:bg-blue-950/60 dark:text-blue-300'
                        : 'border-slate-200 text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:text-slate-300'
                    }`}
                  >
                    Max Megapixels
                  </button>
                </div>
                <label className="flex cursor-pointer items-center justify-between text-xs text-slate-700 dark:text-slate-300">
                  <span>Allow upscaling smaller images</span>
                  <input
                    type="checkbox"
                    checked={Boolean(config.resize.allowUpscale)}
                    onChange={(e) => updateResize({ allowUpscale: e.target.checked })}
                    className="h-4 w-4 rounded accent-blue-600"
                  />
                </label>
              </div>

              {/* Naming & Responsive */}
              <div className="space-y-2.5">
                <p className="text-[11px] font-semibold tracking-wide text-slate-600 uppercase dark:text-slate-400">
                  Naming &amp; Web Export
                </p>
                {config.outputMode !== 'overwrite' && (
                  <div className="space-y-1">
                    <label
                      htmlFor="filename-template"
                      className="block text-[11px] text-slate-600 dark:text-slate-400"
                    >
                      Filename template
                    </label>
                    <input
                      id="filename-template"
                      type="text"
                      value={config.filenameTemplate}
                      onChange={(e) =>
                        onConfigChange((prev) => ({ ...prev, filenameTemplate: e.target.value }))
                      }
                      className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 font-mono text-xs text-slate-900 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                    />
                  </div>
                )}

                <label className="flex cursor-pointer items-center justify-between text-xs text-slate-700 dark:text-slate-300">
                  <span>Skip if output is larger</span>
                  <input
                    type="checkbox"
                    checked={config.skipIfLarger}
                    onChange={(e) => onConfigChange((prev) => ({ ...prev, skipIfLarger: e.target.checked }))}
                    className="h-4 w-4 rounded accent-blue-600"
                  />
                </label>

                <div className="space-y-1.5 rounded-xl border border-slate-200/80 bg-slate-50/70 p-2.5 dark:border-slate-800 dark:bg-slate-900/50">
                  <label className="flex cursor-pointer items-center justify-between text-xs font-medium text-slate-700 dark:text-slate-300">
                    <span className="inline-flex items-center gap-1.5">
                      <Layers className="h-3.5 w-3.5 text-sky-500" />
                      Responsive srcset widths
                    </span>
                    <input
                      type="checkbox"
                      checked={config.responsiveEnabled}
                      onChange={(e) =>
                        onConfigChange((prev) => ({
                          ...prev,
                          responsiveEnabled: e.target.checked,
                        }))
                      }
                      className="h-4 w-4 rounded accent-blue-600"
                    />
                  </label>
                  {config.responsiveEnabled && (
                    <>
                      <input
                        type="text"
                        aria-label="Responsive widths in pixels"
                        value={config.responsiveWidthsText}
                        onChange={(e) =>
                          onConfigChange((prev) => ({
                            ...prev,
                            responsiveWidthsText: e.target.value,
                          }))
                        }
                        placeholder="400, 800, 1600"
                        className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1 font-mono text-xs text-slate-900 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                      />
                      <p className="text-[11px] text-slate-600 dark:text-slate-400">
                        Exports {responsiveCount} sizes per image + copyable <code>&lt;picture&gt;</code>{' '}
                        HTML.
                      </p>
                    </>
                  )}
                </div>
              </div>

              {/* Transforms & Watermark */}
              <div className="space-y-2.5">
                <p className="text-[11px] font-semibold tracking-wide text-slate-600 uppercase dark:text-slate-400">
                  Transforms &amp; Watermark
                </p>

                <div className="flex items-center justify-between">
                  <span className="text-xs text-slate-700 dark:text-slate-300">Rotate &amp; Flip</span>
                  <div className="flex items-center gap-1">
                    <button
                      type="button"
                      onClick={() =>
                        updateResize({
                          rotationDegrees: (config.resize.rotationDegrees + 90) % 360,
                        })
                      }
                      className="inline-flex items-center gap-1 rounded-lg border border-slate-200 px-2 py-1 font-mono text-xs text-slate-700 hover:bg-slate-50 dark:border-slate-700 dark:text-slate-300"
                    >
                      <RotateCw className="h-3.5 w-3.5" />
                      {config.resize.rotationDegrees}°
                    </button>
                    <button
                      type="button"
                      aria-label="Flip horizontally"
                      aria-pressed={config.resize.flipHorizontal}
                      onClick={() => updateResize({ flipHorizontal: !config.resize.flipHorizontal })}
                      className={`rounded-lg border p-1.5 ${
                        config.resize.flipHorizontal
                          ? 'border-blue-500 bg-blue-50 text-blue-600 dark:bg-blue-950/60 dark:text-blue-400'
                          : 'border-slate-200 text-slate-600 dark:border-slate-700 dark:text-slate-400'
                      }`}
                    >
                      <FlipHorizontal2 className="h-3.5 w-3.5" />
                    </button>
                    <button
                      type="button"
                      aria-label="Flip vertically"
                      aria-pressed={config.resize.flipVertical}
                      onClick={() => updateResize({ flipVertical: !config.resize.flipVertical })}
                      className={`rounded-lg border p-1.5 ${
                        config.resize.flipVertical
                          ? 'border-blue-500 bg-blue-50 text-blue-600 dark:bg-blue-950/60 dark:text-blue-400'
                          : 'border-slate-200 text-slate-600 dark:border-slate-700 dark:text-slate-400'
                      }`}
                    >
                      <FlipVertical2 className="h-3.5 w-3.5" />
                    </button>
                  </div>
                </div>

                <div className="space-y-1">
                  <div className="flex items-center justify-between text-xs">
                    <label htmlFor="sharpen-slider" className="text-slate-700 dark:text-slate-300">
                      Sharpen after downscale
                    </label>
                    <span className="font-mono text-slate-600 tabular-nums dark:text-slate-400">
                      {Math.round(config.resize.sharpenAmount * 100)}%
                    </span>
                  </div>
                  <input
                    id="sharpen-slider"
                    type="range"
                    min={0}
                    max={100}
                    step={5}
                    value={Math.round(config.resize.sharpenAmount * 100)}
                    onChange={(e) => updateResize({ sharpenAmount: Number(e.target.value) / 100 })}
                    className="w-full accent-blue-600"
                  />
                </div>

                <div className="space-y-2 rounded-xl border border-slate-200/80 bg-slate-50/70 p-2.5 dark:border-slate-800 dark:bg-slate-900/50">
                  <div className="flex items-center justify-between">
                    <span className="text-xs font-medium text-slate-700 dark:text-slate-300">Watermark</span>
                    <div className="inline-flex rounded-md border border-slate-200 bg-white p-0.5 text-[11px] dark:border-slate-700 dark:bg-slate-800">
                      {(['none', 'text', 'logo'] as const).map((m) => (
                        <button
                          key={m}
                          type="button"
                          onClick={() => {
                            if (m === 'none') updateResize({ watermark: null });
                            else if (m === 'text')
                              updateResize({
                                watermark: {
                                  text: config.resize.watermark?.text || '© ImageResize',
                                  imagePath: null,
                                  anchor: config.resize.watermark?.anchor ?? 'bottomRight',
                                  opacity: config.resize.watermark?.opacity ?? 0.45,
                                  colorHex: config.resize.watermark?.colorHex ?? '#FFFFFF',
                                  paddingPx: config.resize.watermark?.paddingPx ?? 24,
                                },
                              });
                            else
                              updateResize({
                                watermark: {
                                  text: null,
                                  imagePath: config.resize.watermark?.imagePath ?? '',
                                  anchor: config.resize.watermark?.anchor ?? 'bottomRight',
                                  opacity: config.resize.watermark?.opacity ?? 0.65,
                                  colorHex: '#FFFFFF',
                                  paddingPx: config.resize.watermark?.paddingPx ?? 24,
                                },
                              });
                          }}
                          className={`rounded px-2 py-0.5 font-medium capitalize ${
                            watermarkMode === m
                              ? 'bg-blue-600 text-white'
                              : 'text-slate-600 dark:text-slate-300'
                          }`}
                        >
                          {m}
                        </button>
                      ))}
                    </div>
                  </div>

                  {watermarkMode === 'text' && config.resize.watermark && (
                    <div className="space-y-2">
                      <input
                        type="text"
                        value={config.resize.watermark.text ?? ''}
                        onChange={(e) =>
                          updateResize({
                            watermark: { ...config.resize.watermark!, text: e.target.value },
                          })
                        }
                        placeholder="Watermark text…"
                        className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 text-xs text-slate-900 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                      />
                      <div className="flex items-center gap-2">
                        <input
                          type="color"
                          aria-label="Watermark color"
                          value={config.resize.watermark.colorHex}
                          onChange={(e) =>
                            updateResize({
                              watermark: { ...config.resize.watermark!, colorHex: e.target.value },
                            })
                          }
                          className="h-6 w-8 rounded border border-slate-300 p-0.5"
                        />
                        <input
                          type="range"
                          aria-label="Watermark opacity"
                          min={10}
                          max={100}
                          value={Math.round(config.resize.watermark.opacity * 100)}
                          onChange={(e) =>
                            updateResize({
                              watermark: {
                                ...config.resize.watermark!,
                                opacity: Number(e.target.value) / 100,
                              },
                            })
                          }
                          className="flex-1 accent-blue-600"
                        />
                      </div>
                    </div>
                  )}

                  {watermarkMode === 'logo' && config.resize.watermark && (
                    <div className="flex items-center gap-1.5">
                      <input
                        type="text"
                        readOnly
                        value={config.resize.watermark.imagePath ?? ''}
                        placeholder="Choose PNG/WebP logo…"
                        className="min-w-0 flex-1 rounded-lg border border-slate-200 bg-white px-2 py-1 text-xs text-slate-600 dark:border-slate-700 dark:bg-slate-900 dark:text-slate-300"
                      />
                      <button
                        type="button"
                        onClick={onPickWatermarkLogo}
                        className="rounded-lg border border-slate-200 bg-white px-2.5 py-1 text-xs font-medium text-slate-700 dark:border-slate-700 dark:bg-slate-800 dark:text-slate-200"
                      >
                        Browse
                      </button>
                    </div>
                  )}
                </div>
              </div>

              {/* Metadata & Color */}
              <div className="space-y-2.5">
                <p className="text-[11px] font-semibold tracking-wide text-slate-600 uppercase dark:text-slate-400">
                  Metadata &amp; Color
                </p>

                <div>
                  <label
                    htmlFor="metadata-policy"
                    className="mb-1 block text-[11px] text-slate-600 dark:text-slate-400"
                  >
                    EXIF / ICC Metadata
                  </label>
                  <select
                    id="metadata-policy"
                    value={config.resize.metadataPolicy}
                    onChange={(e) => updateResize({ metadataPolicy: e.target.value as MetadataPolicy })}
                    className="w-full rounded-lg border border-slate-200 bg-white px-2.5 py-1.5 text-xs text-slate-900 dark:border-slate-700 dark:bg-slate-900 dark:text-white"
                  >
                    <option value="stripPrivateKeepIcc">Strip GPS/Camera EXIF, keep ICC</option>
                    <option value="preserveAll">Preserve all EXIF &amp; ICC metadata</option>
                    <option value="stripAll">Strip all metadata</option>
                  </select>
                </div>

                <label className="flex cursor-pointer items-center justify-between text-xs text-slate-700 dark:text-slate-300">
                  <span>Auto-orient EXIF rotation</span>
                  <input
                    type="checkbox"
                    checked={config.resize.autoOrient}
                    onChange={(e) => updateResize({ autoOrient: e.target.checked })}
                    className="h-4 w-4 rounded accent-blue-600"
                  />
                </label>

                <label className="flex cursor-pointer items-center justify-between text-xs text-slate-700 dark:text-slate-300">
                  <span>Convert CMYK / P3 to sRGB</span>
                  <input
                    type="checkbox"
                    checked={config.resize.convertToSrgb}
                    onChange={(e) => updateResize({ convertToSrgb: e.target.checked })}
                    className="h-4 w-4 rounded accent-blue-600"
                  />
                </label>

                <label className="flex cursor-pointer items-center justify-between text-xs text-slate-700 dark:text-slate-300">
                  <span>Preserve file timestamps</span>
                  <input
                    type="checkbox"
                    checked={config.preserveTimestamps}
                    onChange={(e) =>
                      onConfigChange((prev) => ({ ...prev, preserveTimestamps: e.target.checked }))
                    }
                    className="h-4 w-4 rounded accent-blue-600"
                  />
                </label>

                <div className="space-y-1">
                  <div className="flex items-center justify-between text-xs">
                    <label htmlFor="png-level" className="text-slate-700 dark:text-slate-300">
                      PNG compression effort
                    </label>
                    <span className="font-mono text-slate-600 dark:text-slate-400">
                      {config.resize.pngCompressionLevel ?? 6}
                    </span>
                  </div>
                  <input
                    id="png-level"
                    type="range"
                    min={0}
                    max={9}
                    step={1}
                    value={config.resize.pngCompressionLevel ?? 6}
                    onChange={(e) => updateResize({ pngCompressionLevel: Number(e.target.value) })}
                    className="w-full accent-blue-600"
                  />
                </div>
              </div>
            </div>
          )}
        </section>
      </div>

      {/* Sticky Primary CTA Footer */}
      <div className="shrink-0 border-t border-slate-200/90 bg-white p-4 dark:border-slate-800/90 dark:bg-[#13161f]">
        <button
          type="button"
          data-testid="start-resize-button"
          disabled={disabled || selectedCount === 0}
          onClick={onStartResize}
          className="flex w-full items-center justify-center gap-2 rounded-xl bg-blue-600 px-4 py-3 text-sm font-semibold text-white shadow-sm shadow-blue-600/20 transition hover:bg-blue-700 disabled:cursor-not-allowed disabled:opacity-50 dark:bg-blue-600 dark:hover:bg-blue-500"
        >
          <Play className="h-4 w-4 fill-current" />
          {selectedCount === 0
            ? 'Select Images to Resize'
            : `Resize ${selectedCount} ${selectedCount === 1 ? 'Image' : 'Images'}`}
        </button>
      </div>
    </aside>
  );
}
