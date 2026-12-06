import { afterEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import { clearToasts, getToastSnapshot } from '../toast/toastStore.js';

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((yes, no) => { resolve = yes; reject = no; });
  return { promise, resolve, reject };
}

describe('old-session response handling', () => {
  afterEach(() => { vi.unstubAllGlobals(); setSessionToken(null); clearToasts(); });

  it('rejects a workspace body that arrives after a replacement session', async () => {
    setSessionToken('SYN-OLD');
    const body = deferred<unknown>();
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, json: () => body.promise }));
    const result = comptaApi.getWorkspace();
    await Promise.resolve(); // response headers available; body deliberately unresolved
    setSessionToken('SYN-NEW');
    body.resolve({ snapshot: { marker: 'SYN-OLD-DATA' } });
    await expect(result).rejects.toThrow('جلسة سابقة');
  });

  it('rejects an attachment body that arrives after local lock', async () => {
    setSessionToken('SYN-OLD');
    const body = deferred<Blob>();
    vi.stubGlobal('fetch', vi.fn().mockResolvedValue({ ok: true, blob: () => body.promise }));
    const result = comptaApi.getAttachmentContent('SYN-ID');
    await Promise.resolve();
    setSessionToken(null);
    body.resolve(new Blob(['SYN-OLD-CONTENT']));
    await expect(result).rejects.toThrow('جلسة سابقة');
  });

  it('does not announce success for a late mutation after session replacement', async () => {
    setSessionToken('SYN-OLD');
    const response = deferred<Response>();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(response.promise));
    const result = comptaApi.seedSynthetic();
    setSessionToken('SYN-NEW');
    response.resolve(new Response(JSON.stringify({ snapshot: {} }), { status: 200 }));
    await expect(result).rejects.toThrow('جلسة سابقة');
    expect(getToastSnapshot()).toHaveLength(0);
  });

  it('does not surface an old-session server error or toast in the new session', async () => {
    setSessionToken('SYN-OLD');
    const response = deferred<Response>();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(response.promise));
    const result = comptaApi.seedSynthetic();
    setSessionToken('SYN-NEW');
    response.resolve(new Response(JSON.stringify({ error: 'SYN-OLD-ERROR' }), { status: 400 }));
    await expect(result).rejects.toThrow('جلسة سابقة');
    expect(getToastSnapshot()).toHaveLength(0);
  });
  it('treats even reinstallation of the same token as a new generation', async () => {
    setSessionToken('SYN-OLD');
    const response = deferred<Response>();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(response.promise));
    const result = comptaApi.getWorkspace();
    setSessionToken(null);
    setSessionToken('SYN-OLD');
    response.resolve(new Response(JSON.stringify({ snapshot: {} }), { status: 200 }));
    await expect(result).rejects.toThrow('جلسة سابقة');
  });

  it('does not expose a network error from an obsolete session', async () => {
    setSessionToken('SYN-OLD');
    const response = deferred<Response>();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(response.promise));
    const result = comptaApi.seedSynthetic();
    setSessionToken('SYN-NEW');
    response.reject(new Error('SYN old network detail'));
    await expect(result).rejects.toThrow('جلسة سابقة');
    expect(getToastSnapshot()).toHaveLength(0);
  });

  it('leaves lifecycle requests able to issue their own sessions', async () => {
    setSessionToken('SYN-OLD');
    const response = deferred<Response>();
    vi.stubGlobal('fetch', vi.fn().mockReturnValue(response.promise));
    const result = comptaApi.unlockDatabase('SYN-key');
    setSessionToken(null);
    response.resolve(new Response(JSON.stringify({ token: 'SYN-NEW', snapshot: {} }), { status: 200 }));
    await expect(result).resolves.toMatchObject({ token: 'SYN-NEW' });
  });

});
