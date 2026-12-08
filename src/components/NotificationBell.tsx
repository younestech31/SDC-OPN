import React, { useCallback, useEffect, useRef, useState } from 'react';
import { Bell, CheckCheck, RefreshCw } from 'lucide-react';
import { comptaApi } from '../api/client.js';
import type { NotificationDto, NotificationSeverity } from '../types/compta.js';
import { formatTimestampFr } from '../utils/format.js';

interface NotificationBellProps {
  onError: (message: string) => void;
  /**
   * PERF-01: opening the workspace no longer forces a full notification rule
   * recomputation. The bell renders the stored set, and `refreshToken` (bumped
   * by the app after a mutation) triggers recomputation only when data changed.
   */
  refreshToken?: number;
}

const SEVERITY_STYLES: Record<NotificationSeverity, { dot: string; badge: string; label: string }> = {
  Critical: { dot: 'bg-red-600', badge: 'bg-red-50 text-red-700 border-red-200', label: 'حرج' },
  Warning: { dot: 'bg-amber-500', badge: 'bg-amber-50 text-amber-700 border-amber-200', label: 'تنبيه' },
  Info: { dot: 'bg-sky-500', badge: 'bg-sky-50 text-sky-700 border-sky-200', label: 'معلومة' },
};

/**
 * Global operational notification bell: shows stored notifications with
 * severity coding, supports read/read-all, and recomputes the rule-based active
 * set on demand (manual refresh) or after the app reports a data mutation.
 */
export const NotificationBell: React.FC<NotificationBellProps> = ({ onError, refreshToken = 0 }) => {
  const [notifications, setNotifications] = useState<NotificationDto[]>([]);
  const [unreadCount, setUnreadCount] = useState(0);
  const [open, setOpen] = useState(false);
  const [busy, setBusy] = useState(false);
  const containerRef = useRef<HTMLDivElement>(null);

  const applyList = useCallback((list: NotificationDto[], unread: number) => {
    setNotifications(list);
    setUnreadCount(unread);
  }, []);

  const loadStored = useCallback(async () => {
    setBusy(true);
    try {
      const res = await comptaApi.getNotifications();
      applyList(res.notifications, res.unreadCount);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setBusy(false);
    }
  }, [applyList, onError]);

  const refresh = useCallback(async () => {
    setBusy(true);
    try {
      const res = await comptaApi.refreshNotifications();
      applyList(res.notifications, res.unreadCount);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setBusy(false);
    }
  }, [applyList, onError]);

  const refreshRef = useRef(refresh);
  refreshRef.current = refresh;

  // Initial load is a cheap read of the stored list. Rules are recomputed only
  // when the app signals that workspace data changed after boot.
  useEffect(() => {
    void loadStored();
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, []);

  const lastRefreshToken = useRef(refreshToken);
  useEffect(() => {
    if (refreshToken === lastRefreshToken.current) return;
    lastRefreshToken.current = refreshToken;
    void refreshRef.current();
  }, [refreshToken]);

  useEffect(() => {
    if (!open) return;
    const onDocClick = (e: MouseEvent) => {
      if (containerRef.current && !containerRef.current.contains(e.target as Node)) {
        setOpen(false);
      }
    };
    document.addEventListener('mousedown', onDocClick);
    return () => document.removeEventListener('mousedown', onDocClick);
  }, [open]);

  const markRead = async (id: string) => {
    try {
      await comptaApi.markNotificationRead(id);
      setNotifications((prev) =>
        prev.map((n) => (n.id === id ? { ...n, readAtUtcUnixMs: Date.now() } : n))
      );
      setUnreadCount((prev) => Math.max(0, prev - 1));
    } catch (err) {
      onError((err as Error).message);
    }
  };

  const markAllRead = async () => {
    try {
      await comptaApi.markAllNotificationsRead();
      const now = Date.now();
      setNotifications((prev) => prev.map((n) => ({ ...n, readAtUtcUnixMs: n.readAtUtcUnixMs ?? now })));
      setUnreadCount(0);
    } catch (err) {
      onError((err as Error).message);
    }
  };

  const sorted = [...notifications].sort((a, b) => {
    const aRead = a.readAtUtcUnixMs !== null ? 1 : 0;
    const bRead = b.readAtUtcUnixMs !== null ? 1 : 0;
    if (aRead !== bRead) return aRead - bRead;
    const sev = (s: NotificationSeverity) => (s === 'Critical' ? 0 : s === 'Warning' ? 1 : 2);
    if (sev(a.severity) !== sev(b.severity)) return sev(a.severity) - sev(b.severity);
    return b.createdAtUtcUnixMs - a.createdAtUtcUnixMs;
  });

  return (
    <div ref={containerRef} className="relative shrink-0">
      <button
        type="button"
        onClick={() => setOpen((v) => !v)}
        className="relative inline-flex items-center justify-center h-9 w-9 rounded-lg border border-[#CBD5E1] bg-white hover:bg-slate-50"
        aria-label={`الإشعارات (${unreadCount} غير مقروء)`}
      >
        <Bell className="w-4 h-4 text-[#203A5C]" />
        {unreadCount > 0 && (
          <span className="absolute -top-1.5 -left-1.5 min-w-[18px] h-[18px] px-1 rounded-full bg-red-600 text-white text-[10px] font-bold flex items-center justify-center tabular-nums">
            {unreadCount > 99 ? '99+' : unreadCount}
          </span>
        )}
      </button>

      {open && (
        <div className="absolute left-0 mt-2 w-[380px] max-w-[90vw] bg-white border border-[#E2E8F0] rounded-xl shadow-xl z-50 overflow-hidden">
          <div className="flex items-center justify-between px-4 py-3 border-b border-[#E2E8F0] bg-[#F8FAFC]">
            <div className="text-sm font-bold text-[#1F2937]">
              الإشعارات التشغيلية
              {unreadCount > 0 && (
                <span className="mr-1.5 text-xs font-semibold text-red-600">({unreadCount} جديد)</span>
              )}
            </div>
            <div className="flex items-center gap-1">
              <button
                type="button"
                onClick={() => void refresh()}
                disabled={busy}
                className="p-1.5 rounded hover:bg-slate-100 text-[#475569] disabled:opacity-50"
                title="إعادة حساب القواعد"
              >
                <RefreshCw className={`w-3.5 h-3.5 ${busy ? 'animate-spin' : ''}`} />
              </button>
              <button
                type="button"
                onClick={() => void markAllRead()}
                disabled={unreadCount === 0}
                className="p-1.5 rounded hover:bg-slate-100 text-[#475569] disabled:opacity-50"
                title="تعليم الكل كمقروء"
              >
                <CheckCheck className="w-3.5 h-3.5" />
              </button>
            </div>
          </div>

          <div className="max-h-[420px] overflow-y-auto">
            {sorted.length === 0 ? (
              <div className="px-4 py-8 text-center text-xs text-[#64748B]">
                لا توجد إشعارات — كل العمليات ضمن الحدود الطبيعية.
              </div>
            ) : (
              sorted.map((n) => {
                const styles = SEVERITY_STYLES[n.severity];
                const isUnread = n.readAtUtcUnixMs === null;
                return (
                  <button
                    key={n.id}
                    type="button"
                    onClick={() => {
                      if (isUnread) void markRead(n.id);
                    }}
                    className={`w-full text-right px-4 py-3 border-b border-slate-100 hover:bg-slate-50 transition-colors ${
                      isUnread ? 'bg-white' : 'bg-slate-50/50'
                    }`}
                  >
                    <div className="flex items-start gap-2">
                      <span className={`mt-1.5 w-2 h-2 rounded-full shrink-0 ${styles.dot}`} />
                      <div className="min-w-0 flex-1">
                        <div className="flex items-center gap-2 flex-wrap">
                          <span className="text-xs font-bold text-[#1F2937]">{n.title}</span>
                          <span className={`text-[10px] px-1.5 py-0.5 rounded border ${styles.badge}`}>
                            {styles.label}
                          </span>
                          {!isUnread && <span className="text-[10px] text-[#94A3B8]">مقروء</span>}
                        </div>
                        <p className="text-[11px] text-[#475569] leading-relaxed mt-0.5">{n.body}</p>
                        <div className="text-[10px] text-[#94A3B8] mt-1 tabular-nums" dir="ltr">
                          {formatTimestampFr(n.createdAtUtcUnixMs)}
                        </div>
                      </div>
                    </div>
                  </button>
                );
              })
            )}
          </div>

          <div className="px-4 py-2 border-t border-[#E2E8F0] bg-[#F8FAFC] text-[10px] text-[#94A3B8]">
            قواعد محلية: أرصدة، ودائع، شيكات، دفعات مرقّين، وسجل التدقيق — تُحسب محلياً دون إنترنت.
          </div>
        </div>
      )}
    </div>
  );
};
