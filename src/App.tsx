import React, { useCallback, useEffect, useMemo, useRef, useState } from 'react';
import {
  AlertTriangle,
  Banknote,
  DatabaseBackup,
  FileSpreadsheet,
  FileText,
  FolderKanban,
  Landmark,
  Lock,
  RefreshCw,
  ShieldCheck,
  Sparkles,
  Users,
  WalletCards,
} from 'lucide-react';
import { comptaApi, hasSessionToken, setSessionToken } from './api/client.js';
import type { AccountCode, WorkspaceSnapshotDto } from './types/compta.js';
import { selectWorkspaceIndicators } from './utils/workspaceIndicators.js';
import { formatInteger } from './utils/format.js';
import { DzdAmount } from './components/BidiPrimitives.js';
import { PassphraseModal } from './components/PassphraseModal.js';
import { BackupRestoreModal } from './components/BackupRestoreModal.js';
import { RESTORE_OUTCOME_WARNING } from './components/restoreOutcomeWarning.js';
import { LedgerAndReconciliationSection } from './components/sections/LedgerAndReconciliationSection.js';
import { SubledgerAndLoansSection } from './components/sections/SubledgerAndLoansSection.js';
import { DepositsAndPromoterSection } from './components/sections/DepositsAndPromoterSection.js';
import { FilesRolesAndLegacySection } from './components/sections/FilesRolesAndLegacySection.js';
import { ChequesSection } from './components/sections/ChequesSection.js';
import { ReportsSection } from './components/sections/ReportsSection.js';
import { SettingsSecuritySection } from './components/sections/SettingsSecuritySection.js';
import { DocumentStudioSection } from './components/sections/DocumentStudioSection.js';
import { NotificationBell } from './components/NotificationBell.js';
import { ToastHost } from './components/ToastHost.js';
import { UnsavedChangesDialog } from './components/UnsavedChangesDialog.js';
import { ConfirmDialog } from './components/ConfirmDialog.js';
import { UnsavedInputProvider } from './components/UnsavedWorkContext.js';

type ActiveTab = 'treasury' | 'clients' | 'cheques' | 'deposits' | 'promoters' | 'reports' | 'docs' | 'settings';

const ALL_TABS: readonly ActiveTab[] = ['treasury', 'clients', 'cheques', 'deposits', 'promoters', 'reports', 'docs', 'settings'];

const TAB_LABELS: Record<ActiveTab, string> = {
  treasury: 'الخزينة والحسابات',
  clients: 'الزبائن والملفات',
  cheques: 'الشيكات',
  deposits: 'الودائع والتسويات',
  promoters: 'المرقّون العقاريون',
  reports: 'التقارير والمطابقة',
  docs: 'الوثائق',
  settings: 'الإعدادات والحماية',
};

export function App() {
  const [booting, setBooting] = useState(true);
  const [databaseExists, setDatabaseExists] = useState(false);
  const [unlocked, setUnlocked] = useState(false);
  const [snapshot, setSnapshot] = useState<WorkspaceSnapshotDto | null>(null);
  const [activeTab, setActiveTab] = useState<ActiveTab>('treasury');
  const [worklistNavigation, setWorklistNavigation] = useState<{ mode: 'deposits' | 'promoter'; sequence: number } | null>(null);
  const [treasuryNavigation, setTreasuryNavigation] = useState<{ account: AccountCode | 'all'; pendingOnly: boolean; sequence: number }>({ account: 'all', pendingOnly: false, sequence: 0 });
  const [showBackupModal, setShowBackupModal] = useState(false);
  const [statusMessage, setStatusMessage] = useState<string>('جاهز للعمل.');
  const [errorMessage, setErrorMessage] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const [locking, setLocking] = useState(false);
  const [lockWarning, setLockWarning] = useState<string | null>(null);
  const lockInFlight = useRef(false);
  // UX-04: unsaved-input guard. Sections report dirty state; navigation
  // and lock are intercepted with a confirmation instead of silently
  // unmounting the section and losing in-memory input.
  const [dirtyTabs, setDirtyTabs] = useState<Record<ActiveTab, boolean>>({
    treasury: false, clients: false, cheques: false, deposits: false,
    promoters: false, reports: false, docs: false, settings: false,
  });
  const [pendingAction, setPendingAction] = useState<{ label: string; run: () => void } | null>(null);
  const [showSeedConfirm, setShowSeedConfirm] = useState(false);
  // PERF-01: the notification bell recomputes its rules only after a mutation,
  // not on every workspace load.
  const [notificationsVersion, setNotificationsVersion] = useState(0);

  const setTabDirty = useCallback((tab: ActiveTab, dirty: boolean) => {
    setDirtyTabs((prev) => (prev[tab] === dirty ? prev : { ...prev, [tab]: dirty }));
  }, []);

  const dirtyHandlers = useMemo(() => {
    const map = {} as Record<ActiveTab, (dirty: boolean) => void>;
    for (const tab of ALL_TABS) map[tab] = (dirty: boolean) => setTabDirty(tab, dirty);
    return map;
  }, [setTabDirty]);

  const hasUnsavedInput = useMemo(() => ALL_TABS.some((tab) => dirtyTabs[tab]), [dirtyTabs]);

  useEffect(() => {
    if (!hasUnsavedInput) return;
    const onBeforeUnload = (event: BeforeUnloadEvent) => {
      event.preventDefault();
    };
    window.addEventListener('beforeunload', onBeforeUnload);
    return () => window.removeEventListener('beforeunload', onBeforeUnload);
  }, [hasUnsavedInput]);

  const requestNavigation = useCallback((label: string, run: () => void) => {
    if (dirtyTabs[activeTab]) {
      setPendingAction({ label, run });
    } else {
      run();
    }
  }, [activeTab, dirtyTabs]);

  useEffect(() => {
    (async () => {
      try {
        const status = await comptaApi.getAuthStatus();
        setDatabaseExists(status.databaseExists);
        if (status.isUnlocked && hasSessionToken()) {
          const ws = await comptaApi.getWorkspace();
          setSnapshot(ws.snapshot);
          setUnlocked(true);
        }
      } catch {
        // Stay locked if no valid session token in memory
      } finally {
        setBooting(false);
      }
    })();
  }, []);

  const handleUpdated = (nextSnapshot: WorkspaceSnapshotDto, message: string) => {
    setSnapshot(nextSnapshot);
    setErrorMessage(null);
    setStatusMessage(message);
    setNotificationsVersion((version) => version + 1);
  };

  const handleError = (message: string) => {
    setErrorMessage(message);
  };

  const handleRefresh = async () => {
    setBusy(true);
    try {
      const res = await comptaApi.getWorkspace();
      handleUpdated(res.snapshot, 'تم تحديث بيانات الخزينة والملفات.');
    } catch (err) {
      handleError(err instanceof Error ? err.message : 'تعذر تحديث البيانات.');
    } finally {
      setBusy(false);
    }
  };

  const handleSeedSynthetic = async () => {
    setBusy(true);
    try {
      const res = await comptaApi.seedSynthetic();
      setShowSeedConfirm(false);
      handleUpdated(res.snapshot, 'تم تحميل بيانات اختبارية (UAT) متكاملة بنجاح.');
    } catch (err) {
      handleError(err instanceof Error ? err.message : 'تعذر تحميل البيانات الاختبارية.');
    } finally {
      setBusy(false);
    }
  };

  const handleLock = async () => {
    if (lockInFlight.current) return;
    if (hasUnsavedInput) {
      setPendingAction({ label: 'قفل القاعدة', run: () => void doLock() });
      return;
    }
    await doLock();
  };

  const doLock = async () => {
    if (lockInFlight.current) return;
    lockInFlight.current = true;
    setLocking(true);
    try {
      let confirmed = false;
      try {
        const result = await comptaApi.lockDatabase();
        confirmed = result.locked === true;
      } catch {
        // Hide local data regardless, but do not imply that the server locked.
      }
      setLockWarning(confirmed ? null :
        'تعذر التأكد من قفل قاعدة البيانات على الخادم. أعد فتح مساحة العمل بعبارة المرور ثم حاول القفل مجدداً.');
      setSessionToken(null);
      setUnlocked(false);
      setSnapshot(null);
      setDirtyTabs({ treasury: false, clients: false, cheques: false, deposits: false, promoters: false, reports: false, docs: false, settings: false });
      setPendingAction(null);
      const status = await comptaApi.getAuthStatus().catch(() => ({ databaseExists: true, isUnlocked: false }));
      setDatabaseExists(status.databaseExists);
    } finally {
      lockInFlight.current = false;
      setLocking(false);
    }
  };

  if (booting) {
    return (
      <div className="min-h-screen bg-[#F3F5F8] flex items-center justify-center text-sm text-[#475569]">
        جاري التحقق من حالة قاعدة البيانات المحلية المشفّرة...
      </div>
    );
  }

  if (!unlocked || !snapshot) {
    return (
      <>
        <ToastHost />
        {lockWarning && (
          <div role="alert" dir="rtl" className="mx-auto mt-4 max-w-md rounded-lg border border-amber-300 bg-amber-50 p-3 text-sm text-amber-950">
            {lockWarning}
          </div>
        )}
        <PassphraseModal
          databaseExists={databaseExists}
          onUnlocked={(snap, msg) => {
            setSnapshot(snap);
            setLockWarning(null);
            setUnlocked(true);
            setDatabaseExists(true);
            setStatusMessage(msg);
            setErrorMessage(null);
            // Opening the database is a data change: let the bell recompute once.
            setNotificationsVersion((version) => version + 1);
          }}
        />
      </>
    );
  }

  const indicators = selectWorkspaceIndicators(snapshot);
  const openTreasury = (account: AccountCode, pendingOnly: boolean) => {
    requestNavigation(TAB_LABELS.treasury, () => {
      setTreasuryNavigation((previous) => ({ account, pendingOnly, sequence: previous.sequence + 1 }));
      setActiveTab('treasury');
    });
  };

  const openWorklist = (mode: 'deposits' | 'promoter') => {
    const targetTab: ActiveTab = mode === 'promoter' ? 'promoters' : 'deposits';
    requestNavigation(TAB_LABELS[targetTab], () => {
      setWorklistNavigation((previous) => ({ mode, sequence: (previous?.sequence ?? 0) + 1 }));
      setActiveTab(targetTab);
    });
  };

  const navTabs: Array<{ id: ActiveTab; label: string; icon: React.ReactNode }> = [
    { id: 'treasury', label: 'الخزينة والحسابات', icon: <Banknote className="w-4 h-4" /> },
    { id: 'clients', label: 'الزبائن والملفات', icon: <Users className="w-4 h-4" /> },
    { id: 'cheques', label: 'الشيكات', icon: <FileSpreadsheet className="w-4 h-4" /> },
    { id: 'deposits', label: 'الودائع والتسويات', icon: <Landmark className="w-4 h-4" /> },
    { id: 'promoters', label: 'المرقّون العقاريون', icon: <WalletCards className="w-4 h-4" /> },
    { id: 'reports', label: 'التقارير والمطابقة', icon: <FolderKanban className="w-4 h-4" /> },
    { id: 'docs', label: 'الوثائق', icon: <FileText className="w-4 h-4" /> },
    { id: 'settings', label: 'الإعدادات والحماية', icon: <ShieldCheck className="w-4 h-4" /> },
  ];

  return (
    <div className="min-h-screen bg-[#F3F5F8] text-[#1F2937] flex flex-col" dir="rtl">
      <ToastHost />
      {pendingAction && (
        <UnsavedChangesDialog
          sectionLabel={pendingAction.label}
          onStay={() => setPendingAction(null)}
          onDiscard={() => {
            const action = pendingAction;
            setPendingAction(null);
            setDirtyTabs({ treasury: false, clients: false, cheques: false, deposits: false, promoters: false, reports: false, docs: false, settings: false });
            action.run();
          }}
        />
      )}

      {showSeedConfirm && (
        <ConfirmDialog
          title="تحميل بيانات UAT تجريبية؟"
          description={
            <div className="space-y-2">
              <p>
                تُحمَّل بيانات اختبارية (ملفات وأطراف وحركات OPN/SDC) بدل قاعدة فارغة. تُرفض العملية
                من الخادم إذا كانت القاعدة تحتوي أي ملف أو طرف أو حركة فعلية. قد تكون أداة التجربة
                غير متاحة على هذا الخادم؛ قد يتطلب تفعيلها بيئة اختبار وإعداداً صريحاً.
              </p>
              <p className="font-semibold text-amber-900">
                لا تُستعمل هذه البيانات في عمل حقيقي، ولا يمكن التراجع عنها إلا باستعادة نسخة احتياطية.
              </p>
            </div>
          }
          confirmLabel="تحميل البيانات التجريبية"
          busy={busy}
          onConfirm={handleSeedSynthetic}
          onCancel={() => setShowSeedConfirm(false)}
        />
      )}

      {showBackupModal && (
        <BackupRestoreModal
          onClose={() => setShowBackupModal(false)}
          onRestored={(snap, msg) => handleUpdated(snap, msg)}
          onRestoreUncertain={() => {
            setSessionToken(null);
            setShowBackupModal(false);
            setSnapshot(null);
            setUnlocked(false);
            setDatabaseExists(true); // this screen started with an existing open database
            setLockWarning(RESTORE_OUTCOME_WARNING);
          }}
        />
      )}

      {/* Top Sticky Header */}
      <header className="no-print sticky top-0 z-30 bg-white border-b border-[#E2E8F0]">
        <div className="max-w-7xl mx-auto px-4 sm:px-6 py-3 flex flex-wrap items-center justify-between gap-3">
          <div className="flex items-center gap-3">
            <div className="w-9 h-9 rounded-lg bg-[#203A5C] text-white flex items-center justify-center font-bold text-sm shrink-0">
              OPN
            </div>
            <div>
              <h1 className="text-base font-bold text-[#1F2937] leading-tight">ComptaOPN — تسيير خزينة مكتب التوثيق</h1>
              <p className="text-xs text-[#64748B]">عمل محلي مشفّر بالكامل دون اتصال — فصل صارم بين OPN و SDC</p>
            </div>
          </div>

          <div className="flex flex-wrap items-center gap-2">
            <NotificationBell onError={handleError} refreshToken={notificationsVersion} />
            {snapshot.kpis.totalFiles === 0 && (
              <button
                type="button"
                disabled={busy}
                onClick={() => setShowSeedConfirm(true)}
                className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-[#B68A4B] bg-[#B68A4B]/10 text-[#8A6430] hover:bg-[#B68A4B]/20 text-xs font-semibold whitespace-nowrap shrink-0"
              >
                <Sparkles className="w-3.5 h-3.5" />
                <span>تحميل بيانات UAT تجريبية</span>
              </button>
            )}
            <button
              type="button"
              onClick={() => setShowBackupModal(true)}
              className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-[#CBD5E1] bg-white hover:bg-slate-50 text-xs font-semibold text-[#1F2937] whitespace-nowrap shrink-0"
            >
              <DatabaseBackup className="w-3.5 h-3.5 text-[#203A5C]" />
              <span>النسخ الاحتياطي والاستعادة</span>
            </button>
            <button
              type="button"
              disabled={busy}
              onClick={handleRefresh}
              className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg border border-[#CBD5E1] bg-white hover:bg-slate-50 text-xs font-semibold text-[#1F2937] whitespace-nowrap shrink-0"
            >
              <RefreshCw className="w-3.5 h-3.5" />
              <span>تحديث</span>
            </button>
            <button
              type="button"
              onClick={handleLock}
              disabled={locking}
              className="inline-flex items-center gap-1.5 h-9 px-3 rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white text-xs font-semibold whitespace-nowrap shrink-0"
            >
              <Lock className="w-3.5 h-3.5" />
              <span>قفل القاعدة</span>
            </button>
          </div>
        </div>

        {/* Navigation Tabs — الوحدات السبع للميثاق */}
        <nav className="max-w-7xl mx-auto px-4 sm:px-6 flex items-center gap-1.5 overflow-x-auto border-t border-slate-100 py-2">
          {navTabs.map((tab) => {
            const active = activeTab === tab.id;
            return (
              <button
                key={tab.id}
                type="button"
                onClick={() => {
                  if (tab.id === activeTab) return;
                  requestNavigation(tab.label, () => setActiveTab(tab.id));
                }}
                aria-current={active ? 'page' : undefined}
                className={`inline-flex items-center gap-1.5 px-3.5 py-2 rounded-lg text-xs font-semibold transition-colors whitespace-nowrap shrink-0 ${
                  active
                    ? 'bg-[#203A5C] text-white'
                    : 'text-[#475569] hover:bg-slate-100 hover:text-[#1F2937]'
                }`}
              >
                {tab.icon}
                <span>{tab.label}</span>
              </button>
            );
          })}
        </nav>
      </header>

      {/* Main Content */}
      <main className="no-print max-w-7xl w-full mx-auto px-4 sm:px-6 py-5 space-y-5 flex-1">
        {/* Non-blocking Scope Notice */}
        <div className="rounded-lg border border-amber-200 bg-amber-50 px-4 py-2.5 text-xs text-amber-950 flex items-center gap-2">
          <AlertTriangle className="w-4 h-4 text-amber-700 shrink-0" />
          <span>
            تسيير الخزينة المحلي: لا يحسب البرنامج الضرائب تلقائياً ولا يصدر أوامر دفع إلكترونية ولا يغني عن المحاسبة العامة ذات القيد المزدوج.
          </span>
        </div>

        {/* Top KPI Cards */}
        <div className="grid grid-cols-2 lg:grid-cols-5 gap-3">
          {(['OPN', 'SDC'] as const).map((code) => {
            const account = indicators.accounts[code];
            return (
              <div key={code} className="bg-white border border-[#E2E8F0] rounded-xl p-4">
                <button type="button" onClick={() => openTreasury(code, false)}
                  className="w-full text-right rounded focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#203A5C]"
                  aria-label={`عرض دفتر حساب ${code}`}>
                  <span className="block text-xs text-[#64748B]">{code === 'OPN' ? 'رصيد حساب المكتب (OPN)' : 'رصيد حساب الزبائن (SDC)'}</span>
                  <span className="block text-lg font-bold text-[#203A5C] tabular-nums mt-1">
                    {account ? <DzdAmount centimes={account.balanceCentimes} withCurrency /> : 'غير متاح'}
                  </span>
                </button>
                <div className="text-[11px] text-[#64748B] mt-1 tabular-nums">
                  مرحّل: {account ? formatInteger(account.postedCount) : 'غير متاح'} |{' '}
                  <button type="button" onClick={() => openTreasury(code, true)}
                    className="underline rounded focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#203A5C]"
                    aria-label={`عرض حركات ${code} بانتظار الإثبات من أحدث 500 حركة`}>
                    بانتظار الإثبات: {account ? formatInteger(account.pendingCount) : 'غير متاح'}
                  </button>
                </div>
              </div>
            );
          })}

          <div className="bg-white border border-[#E2E8F0] rounded-xl p-4">
            <div className="text-xs text-[#64748B]">إجمالي الملفات</div>
            <div className="text-lg font-bold text-[#1F2937] tabular-nums mt-1">
              <bdi dir="ltr" className="num-ltr">{snapshot.kpis.totalFiles}</bdi>
            </div>
            <div className="text-[11px] text-[#64748B] mt-1 tabular-nums">
              مفتوحة حالياً: {formatInteger(snapshot.kpis.openFiles)}
            </div>
          </div>

          <div className="bg-white border border-[#E2E8F0] rounded-xl p-4">
            <div className="text-xs text-[#64748B]">الودائع / القروض البنكية</div>
            <div className="text-lg font-bold text-[#1F2937] tabular-nums mt-1">
              <bdi dir="ltr" className="num-ltr">{snapshot.officeDeposits.length}</bdi>
              {' / '}
              <bdi dir="ltr" className="num-ltr">{snapshot.incomingLoanCheques.length}</bdi>
            </div>
            <div className="text-[11px] text-[#64748B] mt-1">ودائع مكتب / شيكات قروض</div>
            <button type="button" onClick={() => openWorklist('deposits')} disabled={indicators.unsettledDeposits === null}
              className="text-[11px] text-[#203A5C] underline rounded disabled:text-[#64748B] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#203A5C]">
              الودائع غير المسوّاة: {indicators.unsettledDeposits === null ? 'غير متاح' : formatInteger(indicators.unsettledDeposits)}
            </button>
          </div>

          <div className="bg-white border border-[#E2E8F0] rounded-xl p-4">
            <div className="text-xs text-[#64748B]">دفعات المرقّين</div>
            <div className="text-lg font-bold text-[#B68A4B] tabular-nums mt-1">
              <bdi dir="ltr" className="num-ltr">{snapshot.promoterBatches.length}</bdi>
            </div>
            <div className="text-[11px] text-[#64748B] mt-1 tabular-nums">
              معتمدة: {formatInteger(snapshot.promoterBatches.filter((b) => b.status === 'Approved').length)}
            </div>
            <button type="button" onClick={() => openWorklist('promoter')} disabled={indicators.promoterDrafts === null}
              className="text-[11px] text-[#203A5C] underline rounded disabled:text-[#64748B] focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-[#203A5C]">
              مسودات المرقّين: {indicators.promoterDrafts === null ? 'غير متاح' : formatInteger(indicators.promoterDrafts)}
            </button>
          </div>
        </div>

        {/* Status / Validation Error Bar */}
        {errorMessage && (
          <div className="rounded-lg border border-red-300 bg-red-50 px-4 py-2.5 text-xs font-medium text-red-900 flex items-center justify-between gap-2">
            <span>{errorMessage}</span>
            <button type="button" onClick={() => setErrorMessage(null)} className="underline text-xs shrink-0">
              إخفاء
            </button>
          </div>
        )}

        {/* الوحدة 1: الخزينة والحسابات (MVP-03) */}
        {activeTab === 'treasury' && (
          <UnsavedInputProvider onDirtyChange={dirtyHandlers.treasury}>
            <LedgerAndReconciliationSection snapshot={snapshot} mode="treasury" navigation={treasuryNavigation} onUpdated={handleUpdated} onError={handleError} />
          </UnsavedInputProvider>
        )}

        {/* الوحدة 2: الزبائن والملفات (MVP-02) */}
        {activeTab === 'clients' && (
          <UnsavedInputProvider onDirtyChange={dirtyHandlers.clients}>
            <FilesRolesAndLegacySection snapshot={snapshot} onUpdated={handleUpdated} onError={handleError} />
            <div className="pt-2">
              <SubledgerAndLoansSection mode="clients" snapshot={snapshot} onUpdated={handleUpdated} onError={handleError} />
            </div>
          </UnsavedInputProvider>
        )}

        {/* الوحدة 3: مركز الشيكات الموحد (MVP-09) */}
        {activeTab === 'cheques' && (
          <UnsavedInputProvider onDirtyChange={dirtyHandlers.cheques}>
            <ChequesSection snapshot={snapshot} onUpdated={handleUpdated} onError={handleError} />
          </UnsavedInputProvider>
        )}

        {/* الوحدة 4: ودائع الخزينة (MVP-09) */}
        {activeTab === 'deposits' && (
          <UnsavedInputProvider onDirtyChange={dirtyHandlers.deposits}>
            <DepositsAndPromoterSection snapshot={snapshot} mode="deposits" navigation={worklistNavigation} onUpdated={handleUpdated} onError={handleError} />
          </UnsavedInputProvider>
        )}

        {/* الوحدة 5: دفعات المرقّين (MVP-10) */}
        {activeTab === 'promoters' && (
          <UnsavedInputProvider onDirtyChange={dirtyHandlers.promoters}>
            <DepositsAndPromoterSection snapshot={snapshot} mode="promoter" navigation={worklistNavigation} onUpdated={handleUpdated} onError={handleError} />
          </UnsavedInputProvider>
        )}

        {/* الوحدة 6: المطابقة والتقارير المطبوعة (MVP-11) */}
        {activeTab === 'reports' && (
          <UnsavedInputProvider onDirtyChange={dirtyHandlers.reports}>
            <ReportsSection snapshot={snapshot} onUpdated={handleUpdated} onError={handleError} />
          </UnsavedInputProvider>
        )}

        {/* الوحدة 8: استوديو الوثائق الرسمي — محرك QuestPDF المحلي وأرشيف الوثائق غير القابلة للتعديل */}
        {activeTab === 'docs' && (
          <UnsavedInputProvider onDirtyChange={dirtyHandlers.docs}>
            <DocumentStudioSection snapshot={snapshot} onError={handleError} />
          </UnsavedInputProvider>
        )}

        {/* الوحدة 7: الإعدادات والحماية (MVP-01/04/07) */}
        {activeTab === 'settings' && (
          <UnsavedInputProvider onDirtyChange={dirtyHandlers.settings}>
            <SettingsSecuritySection snapshot={snapshot} onUpdated={handleUpdated} onError={handleError} />
          </UnsavedInputProvider>
        )}
      </main>

      {/* Bottom Status Bar */}
      <footer className="no-print bg-white border-t border-[#E2E8F0] py-2.5 px-4 sm:px-6">
        <div className="max-w-7xl mx-auto flex flex-wrap items-center justify-between gap-2 text-xs text-[#64748B]">
          <div className="flex items-center gap-1.5">
            <ShieldCheck className="w-3.5 h-3.5 text-emerald-700" />
            <span>{statusMessage}</span>
          </div>
          <div className="tabular-nums">
            الأطراف المسجلة: {formatInteger(snapshot.parties.length)} | ملفات التوثيق: {formatInteger(snapshot.kpis.totalFiles)}
          </div>
        </div>
      </footer>
    </div>
  );
}

export default App;
