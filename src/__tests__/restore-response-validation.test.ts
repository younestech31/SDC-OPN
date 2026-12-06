import { afterEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import { clearToasts, getToastSnapshot } from '../toast/toastStore.js';

describe('restore response validation', () => {
  afterEach(() => { vi.unstubAllGlobals(); setSessionToken(null); clearToasts(); });

  it.each(['{}', 'null', 'not json'])('does not report success for an incomplete 2xx response: %s', async body => {
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(body, { status: 200 })));
    await expect(comptaApi.restoreBackup('SYN-passphrase', 'U1lO')).rejects.toThrow('تعذر تأكيد استجابة الاستعادة');
    expect(getToastSnapshot().some(item => item.kind === 'success')).toBe(false);
  });

  it('accepts a minimally valid server response without emitting a premature toast', async () => {
    const payload = {
      token: 'a'.repeat(64),
      restoreInfo: { preservedPreviousPath: null, sizeBytes: 4096, sha256: 'b'.repeat(64), restoredAtUtc: '2026-12-05T00:00:00Z' },
      snapshot: { accounts: [], kpis: {} },
    };
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify(payload), { status: 200 })));
    expect(await comptaApi.restoreBackup('SYN-passphrase', 'U1lO')).toEqual(payload);
    expect(getToastSnapshot().some(item => item.kind === 'success')).toBe(false);
  });
});
