import { spawn } from 'node:child_process';
import { existsSync } from 'node:fs';
import { dirname, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = resolve(dirname(fileURLToPath(import.meta.url)), '..');
const localDotnet = resolve(root, '.tools/dotnet', process.platform === 'win32' ? 'dotnet.exe' : 'dotnet');
const dotnetBin = existsSync(localDotnet) ? localDotnet : 'dotnet';

const child = spawn(dotnetBin, process.argv.slice(2), {
  cwd: root,
  stdio: 'inherit',
  shell: false,
});

child.on('error', err => {
  console.error(`No se pudo ejecutar dotnet (${dotnetBin}): ${err.message}`);
  process.exit(1);
});

child.on('exit', code => {
  process.exit(code ?? 1);
});
