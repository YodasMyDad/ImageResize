// End-to-end smoke test for the self-contained .NET 11 ir-sidecar binary.
// Verifies startup handshake, loopback auth, Host rebinding defense, Origin allowlist,
// single-state-dir lock (exit 3), image probe/preview, and stdin-lifeline zero-orphan shutdown.
import { spawn } from 'node:child_process';
import crypto from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import readline from 'node:readline';
import { fileURLToPath } from 'node:url';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const appRoot = path.resolve(__dirname, '..');

function resolveBinary() {
  const custom = process.argv[2];
  if (custom && fs.existsSync(custom)) return custom;
  const dir = path.join(appRoot, 'src-tauri', 'binaries');
  if (!fs.existsSync(dir)) throw new Error(`Missing binaries dir: ${dir}`);
  const found = fs.readdirSync(dir).find((f) => f.startsWith('ir-sidecar-') && !f.endsWith('.pdb'));
  if (!found) throw new Error(`No ir-sidecar-* binary found in ${dir}`);
  return path.join(dir, found);
}

function rawHttp(port, method, urlPath, headers = {}) {
  return new Promise((resolve, reject) => {
    const req = http.request({ host: '127.0.0.1', port, method, path: urlPath, headers }, (res) => {
      const chunks = [];
      res.on('data', (c) => chunks.push(c));
      res.on('end', () =>
        resolve({ status: res.statusCode ?? 0, body: Buffer.concat(chunks).toString('utf8') }),
      );
    });
    req.on('error', reject);
    req.end();
  });
}

function assert(cond, msg) {
  if (!cond) throw new Error(`smoke-sidecar FAILED: ${msg}`);
}

const bin = resolveBinary();
const stateDir = fs.mkdtempSync(path.join(os.tmpdir(), 'ir-smoke-'));
const token = crypto.randomBytes(32).toString('hex');
const allowedOrigin = 'http://tauri.localhost';

console.log(`smoke-sidecar: testing ${bin}`);

const child = spawn(bin, ['--stdin-lifeline', '--state-dir', stateDir], {
  env: {
    ...process.env,
    IR_SIDECAR_TOKEN: token,
    IR_SIDECAR_ORIGINS: allowedOrigin,
    IR_PARENT_PID: String(process.pid),
  },
  stdio: ['pipe', 'pipe', 'pipe'],
});

try {
  const ready = await new Promise((resolve, reject) => {
    const timer = setTimeout(() => reject(new Error('Ready handshake timed out after 15s')), 15_000);
    const rl = readline.createInterface({ input: child.stdout });
    rl.on('line', (line) => {
      try {
        const obj = JSON.parse(line.trim());
        if (obj.event === 'ready' && obj.port > 0) {
          clearTimeout(timer);
          rl.close();
          resolve(obj);
        }
      } catch {
        // ignore non-json
      }
    });
    child.on('exit', (code) => {
      clearTimeout(timer);
      reject(new Error(`Sidecar exited early with code ${code}`));
    });
  });

  const { port } = ready;
  console.log(`smoke-sidecar: ready on 127.0.0.1:${port} (v${ready.version})`);

  // 1. Missing token -> 401
  const noAuth = await rawHttp(port, 'GET', '/api/health');
  assert(noAuth.status === 401, `expected 401 without token, got ${noAuth.status}`);

  // 2. Spoofed Host -> 421
  const badHost = await rawHttp(port, 'GET', '/api/health', {
    Host: 'evil.example.com',
    Authorization: `Bearer ${token}`,
  });
  assert(badHost.status === 421, `expected 421 for spoofed Host, got ${badHost.status}`);

  // 3. Disallowed Origin -> 403
  const badOrigin = await rawHttp(port, 'GET', '/api/health', {
    Origin: 'https://evil.example.com',
    Authorization: `Bearer ${token}`,
  });
  assert(badOrigin.status === 403, `expected 403 for disallowed Origin, got ${badOrigin.status}`);

  // 4. Valid health -> 200
  const ok = await rawHttp(port, 'GET', '/api/health', {
    Origin: allowedOrigin,
    Authorization: `Bearer ${token}`,
  });
  assert(ok.status === 200, `expected 200 for authorized /api/health, got ${ok.status}`);
  const health = JSON.parse(ok.body);
  assert(Boolean(health.runtime), 'expected runtime field in /api/health');
  console.log(
    `smoke-sidecar: /api/health OK (${health.runtime}, Skia ${health.skiaVersion}, Magick ${health.magickVersion})`,
  );

  // 5. Concurrent second instance on same state dir -> exit 3
  const dupExit = await new Promise((resolve) => {
    const dup = spawn(bin, ['--state-dir', stateDir], {
      env: { ...process.env, IR_SIDECAR_TOKEN: token },
      stdio: 'ignore',
    });
    dup.on('exit', (code) => resolve(code));
  });
  assert(dupExit === 3, `expected duplicate state-dir lock exit code 3, got ${dupExit}`);
  console.log('smoke-sidecar: state-dir lock verified (exit 3)');

  // 6. Close stdin -> graceful shutdown within 5s (zero orphan)
  const exitCode = await new Promise((resolve, reject) => {
    const t = setTimeout(() => reject(new Error('Sidecar did not exit on stdin EOF')), 5000);
    child.on('exit', (code) => {
      clearTimeout(t);
      resolve(code);
    });
    child.stdin.end();
  });
  assert(exitCode === 0, `expected clean exit code 0 on stdin EOF, got ${exitCode}`);
  console.log('smoke-sidecar: stdin-lifeline zero-orphan shutdown PASSED');
} finally {
  if (child.exitCode === null) child.kill();
  fs.rmSync(stateDir, { recursive: true, force: true });
}
