// @vitest-environment jsdom
import React, { act } from 'react';
import { createRoot } from 'react-dom/client';
import { afterEach, beforeEach, describe, expect, it } from 'vitest';
import { Alert, Button, Card, EmptyState, FormField, LoadingState, StatusBadge } from '../components/ui.js';

describe('UX-03 shared components', () => {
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
  });

  it('links a FormField label to its control and exposes hint text', async () => {
    await act(async () =>
      root.render(
        <FormField label="رقم الشيك" hint="أرقام لاتينية فقط">
          <input defaultValue="" />
        </FormField>,
      ),
    );
    const input = container.querySelector('input') as HTMLInputElement;
    const label = container.querySelector('label') as HTMLLabelElement;
    expect(input.id).toBeTruthy();
    expect(label.htmlFor).toBe(input.id);
    const describedBy = input.getAttribute('aria-describedby');
    expect(describedBy).toBeTruthy();
    expect(container.querySelector(`#${describedBy}`)?.textContent).toContain('أرقام لاتينية');
  });

  it('marks an invalid FormField with aria-invalid and an alert message', async () => {
    await act(async () =>
      root.render(
        <FormField label="المبلغ" error="المبلغ مطلوب" required>
          <input defaultValue="" />
        </FormField>,
      ),
    );
    const input = container.querySelector('input') as HTMLInputElement;
    expect(input.getAttribute('aria-invalid')).toBe('true');
    expect(input.getAttribute('aria-required')).toBe('true');
    const errorId = input.getAttribute('aria-describedby')!;
    const error = container.querySelector(`#${errorId}`)!;
    expect(error.getAttribute('role')).toBe('alert');
    expect(error.textContent).toContain('المبلغ مطلوب');
  });

  it('never conveys status by color alone and flags unknown statuses', async () => {
    await act(async () =>
      root.render(
        <div>
          <StatusBadge status="Cleared" labels={{ Cleared: 'محصّل' }} tone="emerald" />
          <StatusBadge status="Mystery" labels={{ Cleared: 'محصّل' }} />
        </div>,
      ),
    );
    const badges = [...container.querySelectorAll('span')].filter((el) => el.className.includes('rounded-full') && el.className.includes('border'));
    expect(badges[0].textContent).toContain('محصّل');
    expect(badges[1].textContent).toContain('حالة غير معروفة');
    expect(badges[1].textContent).toContain('Mystery');
  });

  it('disables buttons while busy and defaults to type=button', async () => {
    await act(async () => root.render(<Button disabled>حفظ</Button>));
    const button = container.querySelector('button')!;
    expect(button.type).toBe('button');
    expect(button.disabled).toBe(true);
  });

  it('renders empty, loading and alert states accessibly', async () => {
    await act(async () =>
      root.render(
        <div>
          <Card>
            <EmptyState title="لا توجد شيكات" description="أضف شيكاً لبدء المتابعة." />
          </Card>
          <LoadingState />
          <Alert variant="error" title="تعذر الحفظ">
            أعد المحاولة.
          </Alert>
        </div>,
      ),
    );
    const status = container.querySelector('[role="status"]')!;
    expect(status.textContent).toContain('جاري التحميل');
    const alert = container.querySelector('[role="alert"]')!;
    expect(alert.textContent).toContain('تعذر الحفظ');
    expect(container.textContent).toContain('لا توجد شيكات');
  });
});
