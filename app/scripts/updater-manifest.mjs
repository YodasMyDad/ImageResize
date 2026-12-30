// Generates Tauri v2 signed updater manifest (`latest.json`) from release assets.
// Usage: node scripts/updater-manifest.mjs --version 4.0.0 --tag app-v4.0.0 --repo YodasMyDad/ImageResize --dir <assetsDir> --out latest.json
import fs from 'node:fs';
import path from 'node:path';

function parseArgs(argv) {
  const out = {};
  for (let i = 0; i < argv.length; i += 2) {
    const k = argv[i]?.replace(/^--/, '');
    const v = argv[i + 1];
    if (k && v !== undefined) out[k] = v;
  }
  return out;
}

const args = parseArgs(process.argv.slice(2));
const version = args.version;
const tag = args.tag;
const repo = args.repo || 'YodasMyDad/ImageResize';
const dir = args.dir;
const outFile = args.out || 'latest.json';
const notes = args.notes || `ImageResize ${version}`;

if (!version || !tag || !dir) {
  console.error('Usage: updater-manifest.mjs --version <ver> --tag <tag> --dir <dir> [--out latest.json]');
  process.exit(1);
}

const files = fs.readdirSync(dir);
const baseUrl = `https://github.com/${repo}/releases/download/${tag}`;

function findPair(predicate) {
  const artifact = files.find((f) => !f.endsWith('.sig') && predicate(f));
  if (!artifact) return null;
  const sigFile = `${artifact}.sig`;
  if (!files.includes(sigFile)) {
    throw new Error(`Missing .sig file for updater artifact '${artifact}'.`);
  }
  return {
    signature: fs.readFileSync(path.join(dir, sigFile), 'utf8').trim(),
    url: `${baseUrl}/${encodeURIComponent(artifact)}`,
  };
}

const platforms = {};
const winX64 = findPair((f) => f.endsWith('-setup.exe') && f.includes('x64'));
if (winX64) platforms['windows-x86_64'] = winX64;

const macArm64 = findPair((f) => f.endsWith('.app.tar.gz') && f.includes('aarch64'));
if (macArm64) platforms['darwin-aarch64'] = macArm64;

const macX64 = findPair((f) => f.endsWith('.app.tar.gz') && f.includes('x64'));
if (macX64) platforms['darwin-x86_64'] = macX64;

const linuxAppImage = findPair(
  (f) => f.endsWith('.AppImage') && (f.includes('amd64') || f.includes('x86_64')),
);
if (linuxAppImage) platforms['linux-x86_64'] = linuxAppImage;

if (Object.keys(platforms).length === 0) {
  throw new Error(`No signed updater artifacts found in ${dir}.`);
}

const manifest = {
  version,
  notes,
  pub_date: new Date().toISOString(),
  platforms,
};

fs.writeFileSync(outFile, `${JSON.stringify(manifest, null, 2)}\n`, 'utf8');
console.log(`updater-manifest: wrote ${outFile} with platforms: ${Object.keys(platforms).join(', ')}`);
