// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { BackupRestoreModal } from '../components/BackupRestoreModal.js';
import { PassphraseModal } from '../components/PassphraseModal.js';
import { SettingsSecuritySection } from '../components/sections/SettingsSecuritySection.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

describe('backup and rekey guidance', () => {
  it('keeps backup media guidance within the approved office policy', async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(<BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} onRestoreUncertain={vi.fn()} />));
      expect(container.textContent).toContain('داخل مقر المكتب');
      expect(container.textContent).toContain('لا تنقل النسخة خارج المقر دون اعتماد');
      expect(container.textContent).toContain('لا يثبت ذلك سلامة جميع القيود والبيانات');
      expect(container.textContent).toContain('نجاح التصدير وحده لا يثبت إمكانية الاستعادة');
    } finally {
      await act(async () => root.unmount());
      container.remove();
    }
  });

  it('shows the size warning during restore from the locked screen', async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    vi.stubGlobal('FileReader', class {
      result = 'data:application/octet-stream;base64,U1lO';
      onload: (() => void) | null = null;
      readAsDataURL() { this.onload?.(); }
    });
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(<PassphraseModal databaseExists onUnlocked={vi.fn()} />));
      const input = container.querySelector('input[type="file"]') as HTMLInputElement;
      Object.defineProperty(input, 'files', { value: [new File(['SYN'], 'synthetic.db.enc')], configurable: true });
      await act(async () => input.dispatchEvent(new Event('change', { bubbles: true })));
      expect(container.textContent).toContain('قد تتعذر استعادة النسخ الكبيرة');
      expect(container.textContent).toContain('نجاح التصدير وحده لا يثبت إمكانية الاستعادة');
    } finally {
      await act(async () => root.unmount());
      container.remove();
      vi.unstubAllGlobals();
    }
  });

  it('warns that old backups still need their original passphrase', async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    const snapshot = { officeProfile: { officeName: '', notaryName: '', address: '', wilaya: '', taxId: '' } } as WorkspaceSnapshotDto;
    try {
      await act(async () => root.render(<SettingsSecuritySection snapshot={snapshot} onUpdated={vi.fn()} onError={vi.fn()} />));
      expect(container.textContent).toContain('النسخ التي أُنشئت سابقاً لا تتغير');
      expect(container.textContent).toContain('عبارة المرور القديمة عند استعادتها');
      expect(container.textContent).not.toContain('AES-256-GCM');
      expect(container.textContent).not.toContain('غير صالحة تلقائياً');
    } finally {
      await act(async () => root.unmount());
      container.remove();
    }
  });
});
