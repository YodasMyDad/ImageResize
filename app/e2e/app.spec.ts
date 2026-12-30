import { spawn, type ChildProcess } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';
import { fileURLToPath } from 'node:url';
import AxeBuilder from '@axe-core/playwright';
import { expect, test } from '@playwright/test';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(__dirname, '..');
const repoRoot = path.resolve(appRoot, '..');

function findSidecarBinary(): { cmd: string; args: string[] } {
  const binDir = path.join(appRoot, 'src-tauri', 'binaries');
  if (fs.existsSync(binDir)) {
    const match = fs.readdirSync(binDir).find((f) => f.startsWith('ir-sidecar-') && !f.endsWith('.pdb'));
    if (match) {
      return { cmd: path.join(binDir, match), args: [] };
    }
  }
  return {
    cmd: 'dotnet',
    args: ['run', '--project', path.join(repoRoot, 'src', 'ImageResize.Sidecar'), '--'],
  };
}

function loadSamplePng(): Buffer {
  const candidate = path.join(repoRoot, 'assets', 'icon-1024.png');
  if (fs.existsSync(candidate)) {
    return fs.readFileSync(candidate);
  }
  throw new Error(`Expected sample PNG at ${candidate}`);
}

let sidecarProc: ChildProcess | null = null;
let sidecarPort = 0;
let sidecarToken = '';
let tempRoot = '';
let sampleImages: string[] = [];

test.beforeAll(async () => {
  tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'ir-e2e-'));
  const stateDir = path.join(tempRoot, 'state');
  const imagesDir = path.join(tempRoot, 'images');
  fs.mkdirSync(stateDir, { recursive: true });
  fs.mkdirSync(imagesDir, { recursive: true });

  const pngBytes = loadSamplePng();
  const imgA = path.join(imagesDir, 'hero-banner.png');
  const imgB = path.join(imagesDir, 'product-shot.png');
  fs.writeFileSync(imgA, pngBytes);
  fs.writeFileSync(imgB, pngBytes);
  sampleImages = [imgA, imgB];

  const { cmd, args } = findSidecarBinary();
  sidecarProc = spawn(cmd, [...args, '--dev', '--stdin-lifeline', '--state-dir', stateDir], {
    stdio: ['pipe', 'pipe', 'pipe'],
  });

  const ready = await new Promise<{ port: number; token: string }>((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error('Sidecar ready timeout')), 20_000);
    const rl = readline.createInterface({ input: sidecarProc!.stdout! });
    rl.on('line', (line) => {
      try {
        const parsed = JSON.parse(line.trim()) as {
          event?: string;
          port?: number;
          token?: string;
        };
        if (parsed.event === 'ready' && parsed.port && parsed.token) {
          clearTimeout(timer);
          rl.close();
          resolve({ port: parsed.port, token: parsed.token });
        }
      } catch {
        // ignore non-json output
      }
    });
    sidecarProc!.on('exit', (code) => {
      clearTimeout(timer);
      reject(new Error(`Sidecar exited prematurely with code ${code}`));
    });
  });

  sidecarPort = ready.port;
  sidecarToken = ready.token;
});

test.afterAll(async () => {
  if (sidecarProc) {
    sidecarProc.stdin?.write('shutdown\n');
    sidecarProc.stdin?.end();
    await new Promise((r) => setTimeout(r, 300));
    sidecarProc.kill();
  }
  if (tempRoot && fs.existsSync(tempRoot)) {
    try {
      fs.rmSync(tempRoot, { recursive: true, force: true });
    } catch {
      // ignore locked temp file
    }
  }
});

function appUrl(extra: Record<string, string | string[]> = {}): string {
  const params = new URLSearchParams();
  params.set('sidecarPort', String(sidecarPort));
  params.set('sidecarToken', sidecarToken);
  for (const [k, v] of Object.entries(extra)) {
    if (Array.isArray(v)) v.forEach((item) => params.append(k, item));
    else params.set(k, v);
  }
  return `/?${params.toString()}`;
}

test('default list-first workflow: 50% scale, keep PNG format, lossless ON, preview, resize, and undo', async ({
  page,
}) => {
  await page.goto(appUrl({ open: sampleImages, theme: 'light' }));

  // Opens directly in List view with both PNGs and 50% predicted dimensions (1024x1024 -> 512x512).
  await expect(page.getByRole('button', { name: 'List view' })).toHaveAttribute('aria-pressed', 'true');
  await expect(page.getByText('hero-banner.png').first()).toBeVisible();
  await expect(page.getByText('product-shot.png').first()).toBeVisible();
  await expect(page.getByText('512×512').first()).toBeVisible();
  await expect(page.getByLabel(/Lossless quality/i)).toBeChecked();
  await expect(page.getByLabel('Output Format')).toHaveValue('keepOriginal');

  // Switch to Preview view and verify split before/after preview renders cleanly.
  await page.getByRole('button', { name: 'Preview view' }).click();
  await expect(page.getByTestId('preview-savings-badge')).toBeVisible({ timeout: 15_000 });

  // Open Advanced options, save a custom preset, and verify it appears.
  await page.getByRole('button', { name: /Advanced options/i }).click();
  await page.getByRole('button', { name: 'Save Current' }).click();
  await page.getByPlaceholder(/Preset name/i).fill('E2E Half Lossless');
  await page.getByRole('button', { name: 'Save Preset' }).click();
  await expect(page.getByRole('button', { name: 'E2E Half Lossless', exact: true })).toBeVisible();

  // Execute batch resize and verify PNG outputs (kept original format!) exist on disk.
  await page.getByTestId('start-resize-button').click();
  await expect(page.getByTestId('results-dashboard')).toBeVisible({ timeout: 15_000 });
  await expect(page.getByText('Resize Complete')).toBeVisible();

  const imagesDir = path.dirname(sampleImages[0]);
  const generatedBeforeUndo = fs.readdirSync(imagesDir).filter((f) => f.endsWith('-resized.png'));
  expect(generatedBeforeUndo.length).toBe(2);

  // Trigger Undo Batch and verify generated files are cleanly removed.
  await page.getByTestId('undo-batch-button').click();
  await expect(page.getByText(/Batch undone/i)).toBeVisible({ timeout: 10_000 });
  const generatedAfterUndo = fs.readdirSync(imagesDir).filter((f) => f.endsWith('-resized.png'));
  expect(generatedAfterUndo.length).toBe(0);
});

test('passes axe accessibility checks in List and Preview views across Light and Dark themes', async ({
  page,
}) => {
  for (const theme of ['light', 'dark'] as const) {
    await page.goto(appUrl({ open: [sampleImages[0]], theme }));
    await expect(page.getByText('hero-banner.png').first()).toBeVisible({ timeout: 15_000 });

    const listResults = await new AxeBuilder({ page }).analyze();
    const listSevere = listResults.violations.filter(
      (v) => v.impact === 'critical' || v.impact === 'serious',
    );
    expect(listSevere, `Accessibility violations in ${theme} List view`).toEqual([]);

    await page.getByRole('button', { name: 'Preview view' }).click();
    await expect(page.getByTestId('preview-savings-badge')).toBeVisible({ timeout: 15_000 });

    const previewResults = await new AxeBuilder({ page }).analyze();
    const previewSevere = previewResults.violations.filter(
      (v) => v.impact === 'critical' || v.impact === 'serious',
    );
    expect(previewSevere, `Accessibility violations in ${theme} Preview view`).toEqual([]);
  }
});
