// Captures deterministic high-DPI Light & Dark screenshots of ImageResize Desktop for README.md.
// Runs against the real Vite production build (vite preview) + real .NET 11 ir-sidecar.
import { spawn } from 'node:child_process';
import fs from 'node:fs';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';
import { fileURLToPath } from 'node:url';
import { chromium } from '@playwright/test';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(__dirname, '..');
const repoRoot = path.resolve(appRoot, '..');
const outDir = path.join(repoRoot, 'docs', 'readme');
fs.mkdirSync(outDir, { recursive: true });

function findSidecarBinary() {
  const binDir = path.join(appRoot, 'src-tauri', 'binaries');
  const found = fs.readdirSync(binDir).find((f) => f.startsWith('ir-sidecar-') && !f.endsWith('.pdb'));
  if (!found) throw new Error(`Missing sidecar binary in ${binDir}`);
  return path.join(binDir, found);
}

const tempRoot = fs.mkdtempSync(path.join(os.tmpdir(), 'ir-shots-'));
const stateDir = path.join(tempRoot, 'state');
const photosDir = path.join(tempRoot, 'photos');
fs.mkdirSync(stateDir, { recursive: true });
fs.mkdirSync(photosDir, { recursive: true });

const inputSources = process.argv.slice(2).filter((p) => fs.existsSync(p));
const fallbackPhoto = path.join(
  repoRoot,
  'samples',
  'ImageResize.Example',
  'wwwroot',
  'images',
  'sample.jpg',
);
const fallbackIcon = path.join(repoRoot, 'assets', 'icon-1024.png');

const staged = [];
const labels = [
  'alpine-sunset-hero.jpg',
  'studio-lab-product.jpg',
  'editorial-roll.jpg',
  'app-icon-transparent.png',
];

for (let i = 0; i < labels.length; i++) {
  const src = i === 3 ? fallbackIcon : (inputSources[i] ?? inputSources[0] ?? fallbackPhoto);
  const dest = path.join(photosDir, labels[i]);
  fs.copyFileSync(src, dest);
  staged.push(dest);
}

const sidecar = spawn(findSidecarBinary(), ['--dev', '--stdin-lifeline', '--state-dir', stateDir], {
  stdio: ['pipe', 'pipe', 'pipe'],
});

const vite = spawn(
  process.platform === 'win32' ? 'cmd.exe' : 'npx',
  process.platform === 'win32'
    ? ['/c', 'npx', 'vite', 'preview', '--host', '127.0.0.1', '--port', '51875', '--strictPort']
    : ['vite', 'preview', '--host', '127.0.0.1', '--port', '51875', '--strictPort'],
  { cwd: appRoot, stdio: ['ignore', 'pipe', 'pipe'] },
);

async function waitForSidecar() {
  return new Promise((resolve, reject) => {
    const t = setTimeout(() => reject(new Error('Sidecar ready timeout')), 20_000);
    const rl = readline.createInterface({ input: sidecar.stdout });
    rl.on('line', (line) => {
      try {
        const parsed = JSON.parse(line.trim());
        if (parsed.event === 'ready' && parsed.port && parsed.token) {
          clearTimeout(t);
          rl.close();
          resolve(parsed);
        }
      } catch {
        // ignore
      }
    });
  });
}

async function waitForServer(url) {
  for (let i = 0; i < 40; i++) {
    try {
      const res = await fetch(url);
      if (res.ok) return;
    } catch {
      // retry
    }
    await new Promise((r) => setTimeout(r, 250));
  }
  throw new Error(`Vite preview did not respond at ${url}`);
}

try {
  const ready = await waitForSidecar();
  await waitForServer('http://127.0.0.1:51875');

  const browser = await chromium.launch();
  try {
    for (const theme of ['light', 'dark']) {
      const context = await browser.newContext({
        viewport: { width: 1280, height: 800 },
        deviceScaleFactor: 2,
      });
      const page = await context.newPage();

      const params = new URLSearchParams();
      params.set('sidecarPort', String(ready.port));
      params.set('sidecarToken', ready.token);
      params.set('theme', theme);
      for (const p of staged) params.append('open', p);

      await page.goto(`http://127.0.0.1:51875/?${params.toString()}`);
      await page.getByText('alpine-sunset-hero.jpg').first().waitFor({ state: 'visible', timeout: 15_000 });
      await page.waitForTimeout(450);

      // 1. Default clean List view + simple Percentage/Keep-Original/Lossless Resize panel
      await page.screenshot({
        path: path.join(outDir, `01-hero-preview-${theme}.png`),
      });

      // 2. Interactive Split Before/After Preview view
      await page.getByRole('button', { name: 'Preview view' }).click();
      await page.getByTestId('preview-savings-badge').waitFor({ state: 'visible', timeout: 15_000 });
      await page.waitForTimeout(400);
      await page.screenshot({
        path: path.join(outDir, `02-batch-queue-${theme}.png`),
      });

      // 3. Real batch execution -> Completion & Undo Dashboard
      await page.getByTestId('start-resize-button').click();
      await page.getByTestId('results-dashboard').waitFor({ state: 'visible', timeout: 15_000 });
      await page.waitForTimeout(300);
      await page.screenshot({
        path: path.join(outDir, `03-results-summary-${theme}.png`),
      });

      const undoBtn = page.getByTestId('undo-batch-button');
      if (await undoBtn.isVisible()) {
        await undoBtn.click();
        await page.waitForTimeout(300);
      }

      await context.close();
      console.log(`capture-readme-screenshots: captured ${theme} theme set`);
    }
  } finally {
    await browser.close();
  }
} finally {
  sidecar.stdin.end();
  sidecar.kill();
  vite.kill();
  await new Promise((r) => setTimeout(r, 300));
  try {
    fs.rmSync(tempRoot, { recursive: true, force: true });
  } catch {
    // ignore locked temp file on Windows exit
  }
}
process.exit(0);
