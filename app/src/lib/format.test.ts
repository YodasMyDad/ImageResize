import { describe, expect, it } from 'vitest';
import {
  buildResizePayload,
  buildResponsivePictureHtml,
  computePredictedDimensions,
  formatBytes,
  formatDuration,
  parseResponsiveWidths,
  previewFilenameTemplate,
} from './format';
import { DEFAULT_EDITOR_CONFIG } from '../types';

describe('format helpers', () => {
  it('formats bytes cleanly across units', () => {
    expect(formatBytes(512)).toBe('512 B');
    expect(formatBytes(1536)).toBe('1.5 KB');
    expect(formatBytes(2.5 * 1024 * 1024)).toBe('2.50 MB');
  });

  it('formats durations cleanly', () => {
    expect(formatDuration(85)).toBe('85 ms');
    expect(formatDuration(2400)).toBe('2.4s');
    expect(formatDuration(125_000)).toBe('2m 5s');
  });

  it('prevents upscaling by default in Fit mode', () => {
    const dim = computePredictedDimensions(800, 600, {
      ...DEFAULT_EDITOR_CONFIG,
      sizingKind: 'fit',
      resize: { ...DEFAULT_EDITOR_CONFIG.resize, width: 1920, height: null, allowUpscale: false },
    });
    expect(dim).toEqual({ width: 800, height: 600 });
  });

  it('computes downscale aspect ratio accurately in Fit mode', () => {
    const dim = computePredictedDimensions(4000, 2000, {
      ...DEFAULT_EDITOR_CONFIG,
      sizingKind: 'fit',
      resize: { ...DEFAULT_EDITOR_CONFIG.resize, width: 1000, height: null, allowUpscale: false },
    });
    expect(dim).toEqual({ width: 1000, height: 500 });
  });

  it('computes megapixel budget dimensions accurately', () => {
    const dim = computePredictedDimensions(4000, 3000, {
      ...DEFAULT_EDITOR_CONFIG,
      sizingKind: 'maxMp',
      maxMegapixels: 3.0,
    });
    expect(dim.width).toBe(2000);
    expect(dim.height).toBe(1500);
  });

  it('renders filename template previews and responsive srcset HTML', () => {
    const name = previewFilenameTemplate('{name}-{width}x{height}.{ext}', 'sunset.JPG', 1280, 720, 'webp');
    expect(name).toBe('sunset-1280x720.webp');

    const widths = parseResponsiveWidths('1600, 400; 800, 400');
    expect(widths).toEqual([400, 800, 1600]);

    const html = buildResponsivePictureHtml('hero.jpg', widths, 'webp');
    expect(html).toContain('hero-400w.webp 400w, hero-800w.webp 800w, hero-1600w.webp 1600w');
  });

  it('translates targetSize sizing kind to maxOutputBytes in payload', () => {
    const payload = buildResizePayload({
      ...DEFAULT_EDITOR_CONFIG,
      sizingKind: 'targetSize',
      targetSizeKb: 250,
    });
    expect(payload.resize.maxOutputBytes).toBe(250 * 1024);
    expect(payload.scalePercent).toBeNull();
  });
});
