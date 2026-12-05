#!/usr/bin/env node
/**
 * ComptaOPN — Cross-Platform User-Space .NET 10 Launcher & Single-Server Orchestrator
 *
 * Ensures .NET 10 SDK is available in user-space (especially inside Google AI Studio's
 * rootless web-builder container) and runs `NotaryPro.Web` as the single backend + SPA host.
 *
 * Commands:
 *   node scripts/run-dotnet.mjs ensure [--soft]
 *   node scripts/run-dotnet.mjs serve [--skip-ui-build]
 *   node scripts/run-dotnet.mjs dev
 *   node scripts/run-dotnet.mjs build
 *   node scripts/run-dotnet.mjs test
 *   node scripts/run-dotnet.mjs exec <dotnet args...>
 */

import { spawn, spawnSync } from 'node:child_process';
import { existsSync, mkdirSync } from 'node:fs';
import path from 'node:path';
import { fileURLToPath } from 'node:url';

const __filename = fileURLToPath(import.meta.url);
const __dirname = path.dirname(__filename);
const repoRoot = path.resolve(__dirname, '..');

const args = process.argv.slice(2);
const subcommand = args[0] ?? 'serve';
const restArgs = args.slice(1);
const isWindows = process.platform === 'win32';

function buildChildEnv(dotnetPath) {
  const dotnetDir = path.dirname(dotnetPath);
  const toolsDir = path.join(dotnetDir, 'tools');
  const nugetDir = process.env.NUGET_PACKAGES || path.join(repoRoot, '.nuget', 'packages');
  mkdirSync(nugetDir, { recursive: true });

  const pathSep = isWindows ? ';' : ':';
  const currentPath = process.env.PATH || '';
  const updatedPath = [dotnetDir, toolsDir, currentPath].filter(Boolean).join(pathSep);

  // Determine DOTNET_ROOT only when pointing at a self-contained install dir (contains sdk/ & shared/)
  const hasLocalLayout =
    existsSync(path.join(dotnetDir, 'sdk')) && existsSync(path.join(dotnetDir, 'shared'));

  return {
    ...process.env,
    ...(hasLocalLayout ? { DOTNET_ROOT: dotnetDir } : {}),
    PATH: updatedPath,
    DOTNET_CLI_TELEMETRY_OPTOUT: '1',
    DOTNET_NOLOGO: '1',
    DOTNET_SKIP_FIRST_TIME_EXPERIENCE: '1',
    NUGET_PACKAGES: nugetDir,
  };
}

function ensureDotnet({ soft = false } = {}) {
  if (isWindows) {
    const localWin = path.join(repoRoot, '.dotnet', 'dotnet.exe');
    if (existsSync(localWin)) {
      return localWin;
    }
    const probe = spawnSync('dotnet', ['--list-sdks'], { encoding: 'utf8', stdio: 'pipe' });
    if (probe.status === 0 && /^10\.\d+\.\d+/m.test(probe.stdout || '')) {
      return 'dotnet';
    }
    const psCmd =
      `& { $ErrorActionPreference='Stop'; ` +
      `$dir='${path.join(repoRoot, '.dotnet').replace(/'/g, "''")}'; ` +
      `New-Item -ItemType Directory -Force -Path $dir | Out-Null; ` +
      `$script=Join-Path $env:TEMP 'dotnet-install.ps1'; ` +
      `Invoke-WebRequest -UseBasicParsing 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script; ` +
      `& $script -Channel 10.0 -Quality GA -InstallDir $dir -NoPath }`;
    const install = spawnSync('powershell', ['-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', psCmd], {
      cwd: repoRoot,
      stdio: 'inherit',
    });
    if (install.status === 0 && existsSync(localWin)) {
      return localWin;
    }
    if (soft) {
      return null;
    }
    process.exit(install.status || 1);
  }

  const ensureScript = path.join(repoRoot, 'scripts', 'ensure-dotnet.sh');
  const flags = ['--print-dotnet-path', ...(soft ? ['--soft'] : [])];
  const result = spawnSync('bash', [ensureScript, ...flags], {
    cwd: repoRoot,
    encoding: 'utf8',
    stdio: ['ignore', 'pipe', 'inherit'],
  });

  if (result.status !== 0) {
    if (soft) return null;
    process.exit(result.status || 1);
  }

  const resolved = (result.stdout || '').trim().split(/\r?\n/).filter(Boolean).pop();
  return resolved || null;
}

function runSyncOrExit(cmd, cmdArgs, options = {}) {
  const res = spawnSync(cmd, cmdArgs, {
    cwd: repoRoot,
    stdio: 'inherit',
    ...options,
  });
  if (res.status !== 0) {
    process.exit(res.status || 1);
  }
}

function ensureUiBuilt(force = false) {
  const distIndex = path.join(repoRoot, 'dist', 'index.html');
  if (!force && existsSync(distIndex)) {
    return;
  }
  console.error('[ComptaOPN] Building React SPA bundle into dist/ via Vite...');
  const npmCmd = isWindows ? 'npm.cmd' : 'npm';
  runSyncOrExit(npmCmd, ['run', 'build:ui']);
}

function spawnManaged(cmd, cmdArgs, env) {
  const child = spawn(cmd, cmdArgs, {
    cwd: repoRoot,
    env,
    stdio: 'inherit',
  });

  const forwardSignal = (sig) => {
    if (!child.killed) {
      child.kill(sig);
    }
  };

  process.on('SIGINT', () => forwardSignal('SIGINT'));
  process.on('SIGTERM', () => forwardSignal('SIGTERM'));

  return child;
}

if (subcommand === 'ensure') {
  const soft = restArgs.includes('--soft');
  ensureDotnet({ soft });
  process.exit(0);
}

const dotnetBin = ensureDotnet({ soft: false });
if (!dotnetBin) {
  console.error('[ComptaOPN] Failed to locate or provision .NET 10 SDK.');
  process.exit(1);
}
const env = buildChildEnv(dotnetBin);
const webProject = path.join('src', 'NotaryPro.Web', 'NotaryPro.Web.csproj');
const testProject = path.join('tests', 'NotaryPro.Domain.Tests', 'NotaryPro.Domain.Tests.csproj');

switch (subcommand) {
  case 'serve': {
    if (!restArgs.includes('--skip-ui-build')) {
      ensureUiBuilt(false);
    }
    const port = process.env.PORT || '3000';
    console.error(`[ComptaOPN] Starting single unified .NET 10 server (NotaryPro.Web) on 127.0.0.1:${port} (loopback default; set SDC_OPN_LISTEN_NETWORK=1 to bind all interfaces)...`);
    const child = spawnManaged(
      dotnetBin,
      ['run', '--project', webProject, '-c', 'Release', '--no-launch-profile'],
      env
    );
    child.on('exit', (code) => process.exit(code ?? 0));
    break;
  }

  case 'dev': {
    // Build initial dist/ once, watch frontend changes into dist/, and run NotaryPro.Web as the ONLY HTTP server.
    ensureUiBuilt(false);
    const npmCmd = isWindows ? 'npm.cmd' : 'npm';
    const viteWatcher = spawn(npmCmd, ['exec', '--', 'vite', 'build', '--watch'], {
      cwd: repoRoot,
      env,
      stdio: 'inherit',
    });

    const port = process.env.PORT || '3000';
    console.error(`[ComptaOPN] Running NotaryPro.Web (.NET 10 single server) on http://127.0.0.1:${port} with live UI rebuild (loopback default; SDC_OPN_LISTEN_NETWORK=1 opens the network)...`);
    const serverProc = spawnManaged(
      dotnetBin,
      ['run', '--project', webProject, '--no-launch-profile'],
      { ...env, ASPNETCORE_ENVIRONMENT: env.ASPNETCORE_ENVIRONMENT || 'Development' }
    );

    const cleanupAll = () => {
      if (!viteWatcher.killed) viteWatcher.kill('SIGTERM');
    };
    process.on('SIGINT', cleanupAll);
    process.on('SIGTERM', cleanupAll);

    serverProc.on('exit', (code) => {
      cleanupAll();
      process.exit(code ?? 0);
    });
    break;
  }

  case 'build': {
    ensureUiBuilt(true);
    if (isWindows) {
      runSyncOrExit(dotnetBin, ['build', 'ComptaOPN.sln', '-c', 'Release'], { env });
    } else {
      runSyncOrExit(dotnetBin, ['build', webProject, '-c', 'Release'], { env });
      runSyncOrExit(dotnetBin, ['build', testProject, '-c', 'Release'], { env });
    }
    break;
  }

  case 'build:dotnet': {
    if (isWindows) {
      runSyncOrExit(dotnetBin, ['build', 'ComptaOPN.sln', '-c', 'Release'], { env });
    } else {
      runSyncOrExit(dotnetBin, ['build', webProject, '-c', 'Release'], { env });
      runSyncOrExit(dotnetBin, ['build', testProject, '-c', 'Release'], { env });
    }
    break;
  }

  case 'test': {
    runSyncOrExit(dotnetBin, ['test', testProject, '-c', 'Release'], { env });
    break;
  }

  case 'exec': {
    runSyncOrExit(dotnetBin, restArgs, { env });
    break;
  }

  default: {
    console.error(`Unknown run-dotnet.mjs command: '${subcommand}'`);
    process.exit(1);
  }
}
