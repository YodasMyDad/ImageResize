import type { EditorConfig, OutputFormat } from '../types';

export function formatBytes(bytes: number): string {
  if (!Number.isFinite(bytes) || bytes < 0) return '0 B';
  if (bytes < 1024) return `${Math.round(bytes)} B`;
  const kb = bytes / 1024;
  if (kb < 1024) return `${kb.toFixed(kb >= 100 ? 0 : 1)} KB`;
  const mb = kb / 1024;
  if (mb < 1024) return `${mb.toFixed(mb >= 100 ? 1 : 2)} MB`;
  return `${(mb / 1024).toFixed(2)} GB`;
}

export function formatDuration(ms: number): string {
  if (!Number.isFinite(ms) || ms <= 0) return '0 ms';
  if (ms < 1000) return `${Math.round(ms)} ms`;
  const secs = ms / 1000;
  if (secs < 60) return `${secs.toFixed(1)}s`;
  const mins = Math.floor(secs / 60);
  const rem = Math.round(secs % 60);
  return `${mins}m ${rem}s`;
}

export function extensionForFormat(format: OutputFormat, sourceFileName: string): string {
  switch (format) {
    case 'jpeg':
      return 'jpg';
    case 'png':
      return 'png';
    case 'webp':
      return 'webp';
    case 'avif':
      return 'avif';
    case 'bmp':
      return 'bmp';
    case 'gif':
      return 'gif';
    case 'tiff':
      return 'tiff';
    case 'keepOriginal':
    default: {
      const dot = sourceFileName.lastIndexOf('.');
      return dot >= 0 ? sourceFileName.slice(dot + 1).toLowerCase() : 'jpg';
    }
  }
}

export function parseResponsiveWidths(text: string): number[] {
  return Array.from(
    new Set(
      text
        .split(/[\s,;]+/)
        .map((s) => Number.parseInt(s.trim(), 10))
        .filter((n) => Number.isFinite(n) && n >= 16 && n <= 16384),
    ),
  ).sort((a, b) => a - b);
}

export function computePredictedDimensions(
  srcWidth: number,
  srcHeight: number,
  config: EditorConfig,
): { width: number; height: number } {
  if (srcWidth <= 0 || srcHeight <= 0) return { width: 0, height: 0 };

  const rotated = config.resize.rotationDegrees === 90 || config.resize.rotationDegrees === 270;
  const effW = rotated ? srcHeight : srcWidth;
  const effH = rotated ? srcWidth : srcHeight;

  if (config.sizingKind === 'percent') {
    const scale = Math.max(1, config.scalePercent) / 100;
    const allow = Boolean(config.resize.allowUpscale) || config.scalePercent > 100;
    const clamped = allow ? scale : Math.min(1, scale);
    return {
      width: Math.max(1, Math.round(effW * clamped)),
      height: Math.max(1, Math.round(effH * clamped)),
    };
  }

  if (config.sizingKind === 'maxMp') {
    const budget = Math.max(0.1, config.maxMegapixels) * 1_000_000;
    const current = effW * effH;
    if (current <= budget) return { width: effW, height: effH };
    const ratio = Math.sqrt(budget / current);
    return {
      width: Math.max(1, Math.round(effW * ratio)),
      height: Math.max(1, Math.round(effH * ratio)),
    };
  }

  const reqW = config.resize.width ?? null;
  const reqH = config.resize.height ?? null;
  const allowUpscale = Boolean(config.resize.allowUpscale);

  if (!reqW && !reqH) return { width: effW, height: effH };

  if (config.sizingKind === 'crop' || config.sizingKind === 'pad' || config.resize.mode === 'stretch') {
    const w = reqW ?? Math.round((effW * (reqH ?? effH)) / effH);
    const h = reqH ?? Math.round((effH * (reqW ?? effW)) / effW);
    if (!allowUpscale && (w > effW || h > effH)) {
      const s = Math.min(effW / w, effH / h, 1);
      return { width: Math.max(1, Math.round(w * s)), height: Math.max(1, Math.round(h * s)) };
    }
    return { width: Math.max(1, w), height: Math.max(1, h) };
  }

  // Fit / targetSize
  const scaleW = reqW ? reqW / effW : Number.POSITIVE_INFINITY;
  const scaleH = reqH ? reqH / effH : Number.POSITIVE_INFINITY;
  let scale = Math.min(scaleW, scaleH);
  if (!Number.isFinite(scale)) scale = 1;
  if (!allowUpscale && scale > 1) scale = 1;
  return {
    width: Math.max(1, Math.round(effW * scale)),
    height: Math.max(1, Math.round(effH * scale)),
  };
}

export function previewFilenameTemplate(
  template: string,
  sampleFileName: string,
  outputWidth: number,
  outputHeight: number,
  outputFormat: OutputFormat,
  scalePercent?: number | null,
): string {
  const dot = sampleFileName.lastIndexOf('.');
  const base = dot > 0 ? sampleFileName.slice(0, dot) : sampleFileName || 'photo';
  const ext = extensionForFormat(outputFormat, sampleFileName || 'photo.jpg');
  const today = new Date().toISOString().slice(0, 10);
  const raw = (template.trim() || '{name}-resized.{ext}')
    .replaceAll('{name}', base)
    .replaceAll('{width}', String(outputWidth || 1920))
    .replaceAll('{height}', String(outputHeight || 1080))
    .replaceAll('{scale}', String(scalePercent ?? 100))
    .replaceAll('{ext}', ext)
    .replaceAll('{index}', '001')
    .replaceAll('{date}', today);
  return raw;
}

export function exifOrientationLabel(orientation: number): string | null {
  switch (orientation) {
    case 2:
      return 'Mirrored H (EXIF 2)';
    case 3:
      return 'Rotated 180° (EXIF 3)';
    case 4:
      return 'Mirrored V (EXIF 4)';
    case 5:
      return 'Transposed (EXIF 5)';
    case 6:
      return 'Rotated 90° CW (EXIF 6)';
    case 7:
      return 'Transverse (EXIF 7)';
    case 8:
      return 'Rotated 90° CCW (EXIF 8)';
    default:
      return null;
  }
}

export function buildResponsivePictureHtml(baseName: string, widths: number[], ext: string): string {
  const cleanBase = baseName.replace(/\.[^.]+$/, '');
  const srcset = widths.map((w) => `${cleanBase}-${w}w.${ext} ${w}w`).join(', ');
  const fallback = `${cleanBase}-${widths[widths.length - 1] ?? 1600}w.${ext}`;
  return `<picture>\n  <source type="image/${ext === 'jpg' ? 'jpeg' : ext}" srcset="${srcset}" sizes="(max-width: 800px) 100vw, 800px" />\n  <img src="${fallback}" alt="${cleanBase}" loading="lazy" decoding="async" />\n</picture>`;
}

export function buildResizePayload(config: EditorConfig) {
  const resize = { ...config.resize };
  if (config.sizingKind === 'crop') {
    resize.mode = 'fillCrop';
  } else if (config.sizingKind === 'pad') {
    resize.mode = 'pad';
  } else if (config.sizingKind !== 'fit') {
    resize.mode = 'fit';
  }

  if (config.sizingKind === 'targetSize') {
    resize.maxOutputBytes = Math.max(10, config.targetSizeKb) * 1024;
  } else {
    resize.maxOutputBytes = null;
  }

  const scalePercent = config.sizingKind === 'percent' ? config.scalePercent : null;
  const maxMegapixels = config.sizingKind === 'maxMp' ? config.maxMegapixels : null;
  const responsiveWidths = config.responsiveEnabled
    ? parseResponsiveWidths(config.responsiveWidthsText)
    : null;

  return {
    resize,
    scalePercent,
    maxMegapixels,
    responsiveWidths: responsiveWidths && responsiveWidths.length > 0 ? responsiveWidths : null,
  };
}
