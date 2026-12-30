// Optional Authenticode signing hook (mirrors ShoutingIguana).
// Signs Windows binaries when IR_SIGN_COMMAND (or SignPath/signtool env vars) are configured;
// otherwise skips explicitly so unsigned local/CI builds succeed cleanly.
import { spawnSync } from 'node:child_process';

const targetFile = process.argv[2];
if (!targetFile) {
  console.error('sign: missing target file argument.');
  process.exit(1);
}

const signCmd = process.env.IR_SIGN_COMMAND;
if (!signCmd) {
  console.log(`sign: skipped (no signing certificate configured) for ${targetFile}`);
  process.exit(0);
}

const result = spawnSync(signCmd.replaceAll('%1', targetFile), { shell: true, stdio: 'inherit' });
process.exit(result.status ?? 1);
