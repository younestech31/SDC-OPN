import { execFileSync } from 'node:child_process';
import { chmodSync, mkdtempSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import path from 'node:path';
import { describe, expect, it } from 'vitest';
import { hasSessionToken, setSessionToken } from '../api/client.js';
import {
  LRI,
  NBSP,
  PDI,
  RLI,
  formatDateFr,
  formatDateFrPlain,
  formatDzd,
  formatDzdCurrency,
  formatDzdPlain,
  formatInteger,
  isolateLtr,
  monthStartIso,
  normalizeAmountInput,
  rtlPlaceholder,
  todayIso,
} from '../utils/format.js';

describe('ComptaOPN Frontend RTL Bidi, Formatting & Local Calendar Invariants', () => {
  it('formats centimes into exact Algerian Dinar strings with non-breaking spaces and LTR bidi isolation', () => {
    expect(formatDzdPlain(0)).toBe('0,00');
    expect(formatDzdPlain(5)).toBe('0,05');
    expect(formatDzdPlain(123456789)).toBe(`1${NBSP}234${NBSP}567,89`);
    expect(formatDzdPlain(-350000)).toBe(`-3${NBSP}500,00`);

    // Wrapped in Unicode Left-to-Right Isolate (LRI ... PDI) so negative signs and
    // thousands groups never reverse inside Arabic dir="rtl" sentences or <option> items.
    expect(formatDzd(123456789)).toBe(`${LRI}1${NBSP}234${NBSP}567,89${PDI}`);
    expect(formatDzd(-350000)).toBe(`${LRI}-3${NBSP}500,00${PDI}`);
    expect(formatDzdCurrency(200000000)).toBe(`${LRI}2${NBSP}000${NBSP}000,00${PDI}${NBSP}دج`);
    expect(formatDzdCurrency(-7500050)).toBe(`${LRI}-75${NBSP}000,50${PDI}${NBSP}دج`);
    expect(formatInteger(14500)).toBe(`${LRI}14${NBSP}500${PDI}`);
  });

  it('normalizes Eastern Arabic-Indic digits, Arabic decimal marks, and pasted bidi isolates in amount inputs', () => {
    expect(normalizeAmountInput('١٥٠٠٠٫٥٠')).toBe('15000.50');
    expect(normalizeAmountInput('۱۲۳۴.۵۶')).toBe('1234.56');
    expect(normalizeAmountInput(`${LRI}−3٬500.25${PDI}`)).toBe('-3500.25');
    expect(isolateLtr('NOT-2026-003')).toBe(`${LRI}NOT-2026-003${PDI}`);
    expect(isolateLtr('—')).toBe('—');
    expect(rtlPlaceholder('الدين الضريبي (0.00 = معفى)')).toBe(
      `${RLI}الدين الضريبي (${LRI}0.00${PDI} = معفى)${PDI}`
    );
  });

  it('formats ISO YYYY-MM-DD dates as LTR-isolated DD/MM/YYYY safely', () => {
    expect(formatDateFrPlain('2026-12-05')).toBe('05/12/2026');
    expect(formatDateFr('2026-12-05')).toBe(`${LRI}05/12/2026${PDI}`);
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
    } finally {
      rmSync(tempDir, { recursive: true, force: true });
    }
  });
});
