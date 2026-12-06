// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { describe, expect, it, vi } from 'vitest';
import { BackupRestoreModal } from '../components/BackupRestoreModal.js';
import { SettingsSecuritySection } from '../components/sections/SettingsSecuritySection.js';
import type { WorkspaceSnapshotDto } from '../types/compta.js';

describe('backup and rekey guidance', () => {
  it('keeps backup media guidance within the approved office policy', async () => {
    (globalThis as typeof globalThis & { IS_REACT_ACT_ENVIRONMENT: boolean }).IS_REACT_ACT_ENVIRONMENT = true;
    const container = document.createElement('div');
    document.body.appendChild(container);
    const root = createRoot(container);
    try {
      await act(async () => root.render(<BackupRestoreModal onClose={vi.fn()} onRestored={vi.fn()} />));
      expect(container.textContent).toContain('داخل مقر المكتب');
      expect(container.textContent).toContain('لا تنقل النسخة خارج المقر دون اعتماد');
      expect(container.textContent).toContain('لا يثبت ذلك سلامة جميع القيود والبيانات');
    } finally {
      await act(async () => root.unmount());
      container.remove();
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
