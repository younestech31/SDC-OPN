// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';
import { comptaApi } from '../api/client.js';
import { NotificationBell } from '../components/NotificationBell.js';
import type { NotificationDto } from '../types/compta.js';

const storedNotification: NotificationDto = {
  id: '11111111-1111-4111-8111-111111111111',
  kind: 'deposit.unsettled',
  severity: 'Warning',
  title: 'وديعة غير مسوّاة',
  body: 'بيانات اصطناعية للاختبار.',
  entityType: 'OfficeDeposit',
  entityId: null,
  createdAtUtcUnixMs: 1_766_000_000_000,
  readAtUtcUnixMs: null,
  dueOn: null,
};

describe('notification bell load behaviour (PERF-01)', () => {
  let container: HTMLDivElement;
  let root: ReturnType<typeof createRoot>;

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

  it('opens the workspace with one stored-list read instead of recomputing every rule', async () => {
    const getStored = vi
      .spyOn(comptaApi, 'getNotifications')
      .mockResolvedValue({ notifications: [storedNotification], unreadCount: 1 });
    const recompute = vi
      .spyOn(comptaApi, 'refreshNotifications')
      .mockResolvedValue({ notifications: [storedNotification], unreadCount: 1 });

    await act(async () => {
      root.render(<NotificationBell onError={() => {}} />);
    });

    expect(getStored).toHaveBeenCalledTimes(1);
    expect(recompute).not.toHaveBeenCalled();
    expect(container.textContent).toContain('1');
  });

  it('recomputes the rule-based set after the app reports a mutation', async () => {
    const getStored = vi
      .spyOn(comptaApi, 'getNotifications')
      .mockResolvedValue({ notifications: [], unreadCount: 0 });
    const recompute = vi
      .spyOn(comptaApi, 'refreshNotifications')
      .mockResolvedValue({ notifications: [storedNotification], unreadCount: 1 });

    await act(async () => {
      root.render(<NotificationBell onError={() => {}} refreshToken={0} />);
    });
    expect(recompute).not.toHaveBeenCalled();

    await act(async () => {
      root.render(<NotificationBell onError={() => {}} refreshToken={1} />);
    });

    expect(getStored).toHaveBeenCalledTimes(1);
    expect(recompute).toHaveBeenCalledTimes(1);
  });
});
