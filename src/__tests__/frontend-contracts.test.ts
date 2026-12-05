import { execFileSync } from 'node:child_process';
import { chmodSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { hasSessionToken, setSessionToken } from '../api/client.js';
import { formatDateFr, formatDzd, formatDzdCurrency, monthStartIso, todayIso } from '../utils/format.js';

describe('ComptaOPN Frontend Formatting & Local Calendar Invariants', () => {
  it('formats centimes into exact Algerian Dinar strings without floating-point drift', () => {
    expect(formatDzd(0)).toBe('0,00');
    expect(formatDzd(5)).toBe('0,05');
    expect(formatDzd(123456789)).toBe('1 234 567,89');
    expect(formatDzd(-350000)).toBe('-3 500,00');
    expect(formatDzdCurrency(200000000)).toBe('2 000 000,00 دج');
  });

  it('formats ISO YYYY-MM-DD dates as DD/MM/YYYY safely', () => {
    expect(formatDateFr('2026-12-05')).toBe('05/12/2026');
    expect(formatDateFr(null)).toBe('—');
    expect(formatDateFr(undefined)).toBe('—');
  });

  it('computes todayIso and monthStartIso from local calendar date rather than UTC slice', () => {
    const localFirstOfMonth = new Date(2026, 11, 1, 0, 15, 0); // Dec 1, 2026 00:15 local
    expect(todayIso(localFirstOfMonth)).toBe('2026-12-01');
    expect(monthStartIso(localFirstOfMonth)).toBe('2026-12-01');
    expect(todayIso(localFirstOfMonth) >= monthStartIso(localFirstOfMonth)).toBe(true);
  });
});

describe('ComptaOPN Session Memory & Offline Privacy Invariants', () => {
  it('keeps Bearer session token strictly in module memory', () => {
    setSessionToken(null);
    expect(hasSessionToken()).toBe(false);
    setSessionToken('deadbeef0123456789');
    expect(hasSessionToken()).toBe(true);
    setSessionToken(null);
    expect(hasSessionToken()).toBe(false);
  });

  it('contains zero external Google Fonts or third-party CDN links in index.html', () => {
    const html = readFileSync(path.resolve(process.cwd(), 'index.html'), 'utf8');
    expect(html).not.toContain('fonts.googleapis.com');
    expect(html).not.toContain('fonts.gstatic.com');
  });
});

describe('ComptaOPN User-Space .NET 10 Auto-Provisioner (Google AI Studio)', () => {
  it('detects a user-space .dotnet 10 SDK and forwards environment variables via run-dotnet.mjs', () => {
    const tempDir = mkdtempSync(path.join(tmpdir(), 'comptaopn-dotnet-test-'));
    try {
      const fakeDotnet = path.join(tempDir, 'dotnet');
      writeFileSync(
        fakeDotnet,
        `#!/usr/bin/env bash
if [[ "\${1:-}" == "--list-sdks" ]]; then
  echo "10.0.100 [${tempDir}/sdk]"
  exit 0
fi
if [[ "\${1:-}" == "--info-env" ]]; then
  echo "TELEMETRY=\${DOTNET_CLI_TELEMETRY_OPTOUT:-}"
  echo "NOLOGO=\${DOTNET_NOLOGO:-}"
  exit 0
fi
exit 0
`,
        'utf8'
      );
      chmodSync(fakeDotnet, 0o755);

      const resolvedPath = execFileSync(
        'bash',
        [path.resolve(process.cwd(), 'scripts/ensure-dotnet.sh'), '--print-dotnet-path'],
        {
          env: { ...process.env, PATH: '/usr/bin:/bin', DOTNET_INSTALL_DIR: tempDir },
          encoding: 'utf8',
        }
      ).trim();

      expect(resolvedPath).toBe(fakeDotnet);

      const execOut = execFileSync(
        process.execPath,
        [path.resolve(process.cwd(), 'scripts/run-dotnet.mjs'), 'exec', '--info-env'],
        {
          env: { ...process.env, PATH: '/usr/bin:/bin', DOTNET_INSTALL_DIR: tempDir },
          encoding: 'utf8',
        }
      );

      expect(execOut).toContain('TELEMETRY=1');
      expect(execOut).toContain('NOLOGO=1');
    } finally {
      rmSync(tempDir, { recursive: true, force: true });
    }
  });
});
