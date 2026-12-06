import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi, setSessionToken } from '../api/client.js';
import { clearToasts, getToastSnapshot } from '../toast/toastStore.js';

describe('Attachment API client (SEC-06b)', () => {
  beforeEach(() => {
    clearToasts();
    setSessionToken('session-token-for-tests');
  });

  afterEach(() => {
    vi.unstubAllGlobals();
    setSessionToken(null);
    clearToasts();
  });

  it('lists attachments with query parameters and the session header', async () => {
    const fetchMock = vi.fn(async () =>
      new Response(JSON.stringify({ attachments: [] }), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      })
    );
    vi.stubGlobal('fetch', fetchMock);

    const res = await comptaApi.listAttachments('file', 'SYN-FILE-001');
    expect(res.attachments).toEqual([]);

    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe('/api/attachments?linkedType=file&linkedId=SYN-FILE-001');
    expect(new Headers(init.headers).get('Authorization')).toBe('Bearer session-token-for-tests');
  });

  it('creates an attachment with a JSON body and raises the success toast', async () => {
    const fetchMock = vi.fn(async () =>
      new Response(
        JSON.stringify({
          id: 'att-1',
          linkedType: 'file',
          linkedId: 'SYN-FILE-001',
          fileName: 'contract.pdf',
          contentType: 'application/pdf',
          sizeBytes: 42,
          sha256: 'a'.repeat(64),
          createdAtUtcUnixMs: 1,
        }),
        { status: 200, headers: { 'Content-Type': 'application/json' } }
      )
    );
    vi.stubGlobal('fetch', fetchMock);

    const created = await comptaApi.createAttachment({
      linkedType: 'file',
      linkedId: 'SYN-FILE-001',
      fileName: 'contract.pdf',
      contentType: 'application/pdf',
      contentBase64: 'JVBERi0=',
    });

    expect(created.id).toBe('att-1');
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe('/api/attachments');
    expect(init.method).toBe('POST');
    const body = JSON.parse(String(init.body)) as { contentBase64: string };
    expect(body.contentBase64).toBe('JVBERi0=');
    // Mutation speaks through the interactive toast system.
    expect(getToastSnapshot()[0]?.title).toBe('تم الحفظ بنجاح');
  });

  it('deletes an attachment and reports success', async () => {
    const fetchMock = vi.fn(async () =>
      new Response(JSON.stringify({ deleted: true }), {
        status: 200,
        headers: { 'Content-Type': 'application/json' },
      })
    );
    vi.stubGlobal('fetch', fetchMock);

    const res = await comptaApi.deleteAttachment('att-1');
    expect(res.deleted).toBe(true);
    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe('/api/attachments/att-1');
    expect(init.method).toBe('DELETE');
    expect(getToastSnapshot()[0]?.title).toBe('تم الحذف بنجاح');
  });

  it('downloads content as a Blob with the session header', async () => {
    const payload = new Uint8Array([0x25, 0x50, 0x44, 0x46]); // %PDF
    const fetchMock = vi.fn(async () => new Response(payload, { status: 200 }));
    vi.stubGlobal('fetch', fetchMock);

    const blob = await comptaApi.getAttachmentContent('att-1');
    expect(blob.size).toBe(4);

    const [url, init] = fetchMock.mock.calls[0] as unknown as [string, RequestInit];
    expect(url).toBe('/api/attachments/att-1/content');
    expect(new Headers(init.headers).get('Authorization')).toBe('Bearer session-token-for-tests');
  });

  it('propagates server errors from content download without a toast (GET)', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () =>
        new Response(JSON.stringify({ error: 'المرفق غير موجود.' }), {
          status: 404,
          headers: { 'Content-Type': 'application/json' },
        })
      )
    );

    await expect(comptaApi.getAttachmentContent('missing')).rejects.toThrow('المرفق غير موجود.');
    expect(getToastSnapshot()).toHaveLength(0);
  });
});
