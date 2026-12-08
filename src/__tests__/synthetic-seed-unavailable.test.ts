import { afterEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import { clearToasts, getToastSnapshot } from '../toast/toastStore.js';

describe('synthetic seed availability', () => {
  afterEach(() => { vi.unstubAllGlobals(); setSessionToken(null); clearToasts(); });

  it('explains a missing or disabled endpoint without announcing success', async () => {
    setSessionToken('SYN-TOKEN');
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(null, { status: 404 })));
    await expect(comptaApi.seedSynthetic()).rejects.toThrow('البيانات التجريبية غير متاحة على هذا الخادم');
    expect(getToastSnapshot().some(item => item.kind === 'success')).toBe(false);
  });

  it('preserves other server errors', async () => {
    setSessionToken('SYN-TOKEN');
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue(new Response(JSON.stringify({ error: 'القاعدة غير فارغة' }), { status: 400 })));
    await expect(comptaApi.seedSynthetic()).rejects.toThrow('القاعدة غير فارغة');
  });
});
