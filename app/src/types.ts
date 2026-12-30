export type ResizeMode = 'fit' | 'fillCrop' | 'pad' | 'stretch';

export type ResizeAnchor =
  'center' | 'topLeft' | 'top' | 'topRight' | 'left' | 'right' | 'bottomLeft' | 'bottom' | 'bottomRight';

export type OutputFormat = 'keepOriginal' | 'jpeg' | 'png' | 'webp' | 'avif' | 'bmp' | 'gif' | 'tiff';

export type MetadataPolicy = 'stripPrivateKeepIcc' | 'preserveAll' | 'stripAll';

export type BatchOutputMode = 'sameFolder' | 'customFolder' | 'overwrite';

export type SizingKind = 'fit' | 'percent' | 'crop' | 'pad' | 'targetSize' | 'maxMp';

export type ThemePreference = 'light' | 'dark' | 'system';

export interface WatermarkOptions {
  text?: string | null;
  imagePath?: string | null;
  anchor: ResizeAnchor;
  opacity: number;
  fontSize?: number | null;
  colorHex: string;
  paddingPx: number;
}

export interface ResizeOptions {
  width?: number | null;
  height?: number | null;
  quality?: number | null;
  mode: ResizeMode;
  anchor: ResizeAnchor;
  outputFormat: OutputFormat;
  allowUpscale?: boolean | null;
  backgroundColor?: string | null;
  autoOrient: boolean;
  metadataPolicy: MetadataPolicy;
  convertToSrgb: boolean;
  lossless: boolean;
  pngCompressionLevel?: number | null;
  maxOutputBytes?: number | null;
  sharpenAmount: number;
  rotationDegrees: number;
  flipHorizontal: boolean;
  flipVertical: boolean;
  watermark?: WatermarkOptions | null;
}

export interface InspectedImage {
  id: string;
  path: string;
  fileName: string;
  directory: string;
  fileSize: number;
  width: number;
  height: number;
  rawWidth: number;
  rawHeight: number;
  exifOrientation: number;
  format: string;
  contentType: string;
  hasAlpha: boolean;
  frameCount: number;
  lastModifiedUtc: string;
  error?: string | null;
}

export interface QueueItem extends InspectedImage {
  selected: boolean;
}

export interface PreviewRequest {
  path: string;
  resize: ResizeOptions;
  scalePercent?: number | null;
  maxMegapixels?: number | null;
}

export interface PreviewResponse {
  dataUrl: string;
  contentType: string;
  format: string;
  originalWidth: number;
  originalHeight: number;
  outputWidth: number;
  outputHeight: number;
  originalBytes: number;
  outputBytes: number;
  savedBytes: number;
  savedPercent: number;
  elapsedMs: number;
}

export interface BatchResizeRequest {
  inputPaths: string[];
  includeSubfolders: boolean;
  resize: ResizeOptions;
  scalePercent?: number | null;
  maxMegapixels?: number | null;
  outputMode: BatchOutputMode;
  outputFolder?: string | null;
  mirrorFolderStructure: boolean;
  filenameTemplate: string;
  skipIfLarger: boolean;
  preserveTimestamps: boolean;
  maxParallelism: number;
  responsiveWidths?: number[] | null;
}

export interface BatchFileOutcome {
  sourcePath: string;
  outputPaths: string[];
  succeeded: boolean;
  skipped: boolean;
  error?: string | null;
  originalWidth: number;
  originalHeight: number;
  outputWidth: number;
  outputHeight: number;
  originalBytes: number;
  outputBytes: number;
  elapsedMs: number;
}

export interface BatchSummary {
  jobId: string;
  total: number;
  succeeded: number;
  failed: number;
  skipped: number;
  cancelled: boolean;
  originalBytesTotal: number;
  outputBytesTotal: number;
  savedBytes: number;
  savedPercent: number;
  elapsedMs: number;
  canUndo: boolean;
  undoManifestPath?: string | null;
  outcomes: BatchFileOutcome[];
}

export interface JobSnapshot {
  jobId: string;
  status: 'running' | 'paused' | 'completed' | 'cancelled' | 'failed';
  isPaused: boolean;
  completed: number;
  total: number;
  succeeded: number;
  failed: number;
  skipped: number;
  currentFile?: string | null;
  originalBytesTotal: number;
  outputBytesTotal: number;
  elapsedMs: number;
  etaMs: number;
  summary?: BatchSummary | null;
  error?: string | null;
}

export interface UndoResult {
  restoredFiles: number;
  deletedFiles: number;
  warnings: string[];
}

export interface ResizePreset {
  id: string;
  name: string;
  description: string;
  builtIn: boolean;
  sizingKind: SizingKind;
  resize: ResizeOptions;
  scalePercent?: number | null;
  maxMegapixels?: number | null;
  filenameTemplate: string;
  responsiveWidths?: number[] | null;
}

export interface WatchFolderRule {
  id: string;
  folderPath: string;
  presetId: string;
  outputFolder?: string | null;
  enabled: boolean;
  includeSubfolders: boolean;
}

export interface SidecarSettings {
  theme: ThemePreference;
  defaultPresetId: string;
  autoCloseOnSuccess: boolean;
  checkUpdatesAutomatically: boolean;
  maxParallelism: number;
  preserveTimestamps: boolean;
  keepInTrayForWatchFolders: boolean;
  watchFolders: WatchFolderRule[];
}

export interface HealthInfo {
  version: string;
  coreVersion: string;
  skiaVersion: string;
  magickVersion: string;
  runtime: string;
  pid: number;
  stateDir: string;
}

export type SidecarStatePayload =
  | { status: 'starting'; seq: number }
  | { status: 'ready'; port: number; token: string; version: string; seq: number }
  | { status: 'failed'; message: string; seq: number };

export interface IntegrationItem {
  id: string;
  label: string;
  installed: boolean;
  detail: string;
}

export interface OsIntegrationStatus {
  platform: string;
  items: IntegrationItem[];
  legacyDetected: boolean;
  legacyDetail?: string | null;
}

export interface AvailableUpdate {
  version: string;
  date?: string | null;
  notes?: string | null;
}

export interface UpdateCheck {
  currentVersion: string;
  available?: AvailableUpdate | null;
}

export interface UpdateProgress {
  downloaded: number;
  total?: number | null;
}

export interface ShellInfo {
  version: string;
  platform: string;
  arch: string;
  updateArrival: 'inApp' | 'download';
  logsDir?: string | null;
}

export type DragDropEventPayload =
  { type: 'enter'; paths: string[] } | { type: 'drop'; paths: string[] } | { type: 'leave' };

export interface EditorConfig {
  activePresetId: string | null;
  sizingKind: SizingKind;
  lockAspect: boolean;
  scalePercent: number;
  maxMegapixels: number;
  targetSizeKb: number;
  resize: ResizeOptions;
  outputMode: BatchOutputMode;
  outputFolder: string;
  mirrorFolderStructure: boolean;
  filenameTemplate: string;
  skipIfLarger: boolean;
  preserveTimestamps: boolean;
  responsiveEnabled: boolean;
  responsiveWidthsText: string;
}

export const DEFAULT_RESIZE_OPTIONS: ResizeOptions = {
  width: null,
  height: null,
  quality: 90,
  mode: 'fit',
  anchor: 'center',
  outputFormat: 'keepOriginal',
  allowUpscale: false,
  backgroundColor: '#FFFFFF',
  autoOrient: true,
  metadataPolicy: 'stripPrivateKeepIcc',
  convertToSrgb: true,
  lossless: true,
  pngCompressionLevel: 6,
  maxOutputBytes: null,
  sharpenAmount: 0,
  rotationDegrees: 0,
  flipHorizontal: false,
  flipVertical: false,
  watermark: null,
};

export const DEFAULT_EDITOR_CONFIG: EditorConfig = {
  activePresetId: 'half-size',
  sizingKind: 'percent',
  lockAspect: true,
  scalePercent: 50,
  maxMegapixels: 2.0,
  targetSizeKb: 500,
  resize: DEFAULT_RESIZE_OPTIONS,
  outputMode: 'sameFolder',
  outputFolder: '',
  mirrorFolderStructure: true,
  filenameTemplate: '{name}-resized.{ext}',
  skipIfLarger: false,
  preserveTimestamps: true,
  responsiveEnabled: false,
  responsiveWidthsText: '400, 800, 1600',
};
