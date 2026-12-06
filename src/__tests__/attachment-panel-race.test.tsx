// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot, type Root } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi } from '../api/client.js';
import { AttachmentPanel } from '../components/AttachmentPanel.js';
import type { AttachmentListDto } from '../types/compta.js';

function deferred<T>() {
  let resolve!: (value: T) => void;
  let reject!: (reason: Error) => void;
  const promise = new Promise<T>((yes, no) => { resolve = yes; reject = no; });
  return { promise, resolve, reject };
}

function result(id: string): AttachmentListDto {
  return { attachments: [{ id, linkedType: 'file', linkedId: id, fileName: `${id}.pdf`,
    contentType: 'application/pdf', sizeBytes: 10, sha256: 'a'.repeat(64), createdAtUtcUnixMs: 1 }] };
}

describe('AttachmentPanel entity switching', () => {
  let container: HTMLDivElement;
  let root: Root;
  beforeEach(() => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    container = document.createElement('div');
    document.body.appendChild(container);
    root = createRoot(container);
  });
  afterEach(async () => {
    await act(async () => root.unmount());
    container.remove();
    vi.restoreAllMocks();
  });

  it('never shows an earlier entity when its response arrives after the new entity', async () => {
    const first = deferred<AttachmentListDto>();
    const second = deferred<AttachmentListDto>();
    vi.spyOn(comptaApi, 'listAttachments').mockImplementation((_type, id) => id === 'SYN-A' ? first.promise : second.promise);
    const onError = vi.fn();
    await act(async () => root.render(<AttachmentPanel linkedType="file" linkedId="SYN-A" onError={onError} />));
    await act(async () => root.render(<AttachmentPanel linkedType="file" linkedId="SYN-B" onError={onError} />));
    await act(async () => second.resolve(result('SYN-B')));
    expect(container.textContent).toContain('SYN-B.pdf');
    await act(async () => first.resolve(result('SYN-A')));
    expect(container.textContent).toContain('SYN-B.pdf');
    expect(container.textContent).not.toContain('SYN-A.pdf');
    expect(onError).not.toHaveBeenCalled();
  });

  it('clears previous entity content when the selection changes', async () => {
    const first = deferred<AttachmentListDto>();
    const second = deferred<AttachmentListDto>();
    vi.spyOn(comptaApi, 'listAttachments').mockImplementation((_type, id) => id === 'SYN-A' ? first.promise : second.promise);
    const onError = vi.fn();
    await act(async () => root.render(<AttachmentPanel linkedType="file" linkedId="SYN-A" onError={onError} />));
    await act(async () => first.resolve(result('SYN-A')));
    expect(container.textContent).toContain('SYN-A.pdf');
    await act(async () => root.render(<AttachmentPanel linkedType="file" linkedId="SYN-B" onError={onError} />));
    expect(container.textContent).not.toContain('SYN-A.pdf');
    await act(async () => second.resolve(result('SYN-B')));
    expect(container.textContent).toContain('SYN-B.pdf');
  });


  it('ignores an older refresh when a newer refresh of the same entity finishes first', async () => {
    const first = deferred<AttachmentListDto>();
    const second = deferred<AttachmentListDto>();
    vi.spyOn(comptaApi, 'listAttachments').mockReturnValueOnce(first.promise).mockReturnValueOnce(second.promise);
    await act(async () => root.render(<AttachmentPanel linkedType="file" linkedId="SYN-A" onError={() => {}} />));
    await act(async () => root.render(<AttachmentPanel linkedType="file" linkedId="SYN-A" onError={() => {}} />));
    await act(async () => second.resolve(result('SYN-new')));
    await act(async () => first.resolve(result('SYN-old')));
    expect(container.textContent).toContain('SYN-new.pdf');
    expect(container.textContent).not.toContain('SYN-old.pdf');
  });

  it('does not report a stale request error after selecting a different entity', async () => {
    const first = deferred<AttachmentListDto>();
    const second = deferred<AttachmentListDto>();
    vi.spyOn(comptaApi, 'listAttachments').mockImplementation((_type, id) => id === 'SYN-A' ? first.promise : second.promise);
    const onError = vi.fn();
    await act(async () => root.render(<AttachmentPanel linkedType="file" linkedId="SYN-A" onError={onError} />));
    await act(async () => root.render(<AttachmentPanel linkedType="file" linkedId="SYN-B" onError={onError} />));
    await act(async () => first.reject(new Error('SYN-stale-error')));
    expect(onError).not.toHaveBeenCalled();
    await act(async () => second.resolve(result('SYN-B')));
    expect(container.textContent).toContain('SYN-B.pdf');
  });
});
