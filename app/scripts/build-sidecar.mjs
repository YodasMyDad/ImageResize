// Cross-platform launcher for building the self-contained .NET 11 sidecar (and Windows COM shell extension).
// Usage: npm run build:sidecar -- [--target <rust-triple>] [--configuration Release|Debug] [--no-ready-to-run]
import { spawnSync } from 'node:child_process';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const here = path.dirname(fileURLToPath(import.meta.url));
const valued = { configuration: 'Configuration', target: 'Target' };
const switches = { 'no-ready-to-run': 'NoReadyToRun' };

function fail(message) {
  console.error(`build-sidecar: ${message}`);
  process.exit(1);
}

const args = process.argv.slice(2);
const options = new Map();
for (let i = 0; i < args.length; i++) {
  const m = /^--?([A-Za-z][A-Za-z-]*)(?:=(.*))?$/s.exec(args[i]);
  if (!m) fail(`unexpected argument '${args[i]}'.`);
  const name = m[1].replace(/([a-z])([A-Z])/g, '$1-$2').toLowerCase();
  if (name in switches) {
    options.set(name, true);
    continue;
  }
  if (!(name in valued)) {
    fail(`unknown option '${args[i]}'. Use --configuration, --target, or --no-ready-to-run.`);
  }
  const value = m[2] ?? args[++i];
  if (value === undefined) fail(`${args[i - 1]} needs a value.`);
  options.set(name, value);
}

const windows = process.platform === 'win32';
const forwarded = [...options].flatMap(([name, value]) => {
  if (windows) return value === true ? [`-${switches[name]}`] : [`-${valued[name]}`, value];
  return value === true ? [`--${name}`] : [`--${name}`, value];
});

const [cmd, cmdArgs] = windows
  ? [
      'powershell',
      [
        '-NoProfile',
        '-ExecutionPolicy',
        'Bypass',
        '-File',
        path.join(here, 'build-sidecar.ps1'),
        ...forwarded,
      ],
    ]
  : ['bash', [path.join(here, 'build-sidecar.sh'), ...forwarded]];

const res = spawnSync(cmd, cmdArgs, { stdio: 'inherit' });
if (res.error) fail(`couldn't run ${cmd}: ${res.error.message}`);
process.exit(res.status ?? 1);
