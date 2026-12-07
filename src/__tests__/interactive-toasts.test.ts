import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi } from '../api/client.js';
import {
  clearToasts,
  dismissToast,
  getToastSnapshot,
  pushToast,
  setToastsPaused,
  sweepToasts,
} from '../toast/toastStore.js';

function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), {
    status,
    headers: { 'Content-Type': 'application/json' },
  });
}

describe('Interactive toast store (queue, expiry, pause)', () => {
  beforeEach(() => {
    clearToasts();
  });

  afterEach(() => {
    vi.useRealTimers();
    vi.unstubAllGlobals();
  });

  it('pushes toasts, keeps only the newest 4, and dismisses by id', () => {
    const first = pushToast({ kind: 'info', title: 'أول' });
    pushToast({ kind: 'success', title: 'ثاني' });
    pushToast({ kind: 'warning', title: 'ثالث' });
    pushToast({ kind: 'error', title: 'رابع' });
    pushToast({ kind: 'success', title: 'خامس' });

    const items = getToastSnapshot();
    expect(items).toHaveLength(4);
    expect(items.map((t) => t.title)).toEqual(['ثاني', 'ثالث', 'رابع', 'خامس']);
    expect(items.some((t) => t.id === first)).toBe(false);

    dismissToast(items[0].id);
    expect(getToastSnapshot().map((t) => t.title)).toEqual(['ثالث', 'رابع', 'خامس']);
  });

  it('sweeps expired toasts but never while paused (pause shifts expiry forward)', () => {
    vi.useFakeTimers();
    const base = Date.now();
    pushToast({ kind: 'success', title: 'سريعة', durationMs: 500 });
    pushToast({ kind: 'error', title: 'دائمة', durationMs: 0 });

    // Not yet expired.
    sweepToasts(base + 400);
    expect(getToastSnapshot()).toHaveLength(2);

    // Paused for 5s (hover): expired entries survive the sweep.
    setToastsPaused(true);
    vi.advanceTimersByTime(5_000);
    sweepToasts(Date.now());
    expect(getToastSnapshot()).toHaveLength(2);

    // Resume shifts the fast toast's deadline by the pause duration (+5s).
    setToastsPaused(false);
    sweepToasts(base + 900);
    expect(getToastSnapshot().map((t) => t.title)).toEqual(['سريعة', 'دائمة']);

    // Past the shifted deadline (base+500+5000) → only the sticky one remains.
    sweepToasts(base + 6_000);
    expect(getToastSnapshot().map((t) => t.title)).toEqual(['دائمة']);
  });
});

describe('API client auto-toast wiring (mutations speak, reads stay quiet)', () => {
  beforeEach(() => {
    clearToasts();
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('shows a success toast after a save mutation', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => jsonResponse({ id: 'tpl-1', code: 'X' }))
    );

    await comptaApi.saveTemplate({
      code: 'X',
      name: 'قالب',
      category: ' عام',
      paperSize: 'A4',
      orientation: 'portrait',
      bodyHtml: '<p>م</p>',
      isActive: true,
    });

    const items = getToastSnapshot();
    expect(items).toHaveLength(1);
    expect(items[0].kind).toBe('success');
    expect(items[0].title).toBe('تم الحفظ بنجاح');
  });

  it('shows a success toast with the delete label on DELETE', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => jsonResponse({ deleted: true }))
    );

    await comptaApi.deleteTemplate('tpl-1');
    expect(getToastSnapshot()[0]?.title).toBe('تم الحذف بنجاح');
  });

  it('shows an error toast carrying the server message and still throws', async () => {
    vi.stubGlobal(
      'fetch',
      vi.fn(async () => jsonResponse({ error: 'الرمز مستخدم من قبل' }, 400))
    );

    await expect(
      comptaApi.saveTemplate({
        code: 'dup',
        name: 'قالب',
        category: ' عام',
        paperSize: 'A4',
        orientation: 'portrait',
        bodyHtml: '<p>م</p>',
        isActive: true,
      })
    ).rejects.toThrow('الرمز مستخدم من قبل');

    const items = getToastSnapshot();
    expect(items).toHaveLength(1);
    expect(items[0].kind).toBe('error');
    expect(items[0].message).toBe('الرمز مستخدم من قبل');
  });

  it('shows official issue toast on document issue and keeps preview silent', async () => {
    const fetchMock = vi.fn(async (input: RequestInfo | URL) => {
      const url = String(input);
      if (url.includes('/api/documents/preview')) {
        return jsonResponse({
          pdfBase64: 'JVBERi0=',
          contentType: 'application/pdf',
          fileName: 'preview-client-statement.pdf',
          documentType: 'client-statement',
          templateVersionNumber: 1,
          paperSize: 'A4',
          orientation: 'Portrait',
          warnings: [],
        });
      }
      if (url.includes('/api/documents/issue')) {
        return jsonResponse({
          id: 'doc-1',
          documentNumber: 'DOC-2026-000001',
          documentType: 'client-statement',
          sha256: 'abc',
          status: 'Issued',
          revisesDocumentId: null,
        });
      }
      if (url.includes('/notifications')) return jsonResponse({ notifications: [], unreadCount: 0 });
      if (url.includes('/auth/unlock')) return jsonResponse({ token: 't', snapshot: {} });
      return jsonResponse({ templates: [] });
    });
    vi.stubGlobal('fetch', fetchMock);

    await comptaApi.listTemplates();
    await comptaApi.getNotifications();
    await comptaApi.refreshNotifications();
    await comptaApi.previewDocument({ documentType: 'client-statement' });
    await comptaApi.unlockDatabase('pass');

    expect(getToastSnapshot()).toHaveLength(0);

    await comptaApi.issueDocument({
      documentType: 'client-statement',
      idempotencyKey: 'key-12345678',
    });

    const items = getToastSnapshot();
    expect(items).toHaveLength(1);
    expect(items[0].kind).toBe('success');
    expect(items[0].title).toBe('تم إصدار الوثيقة الرسمية وأرشفتها');
    expect(fetchMock).toHaveBeenCalledTimes(6);
  });
});
