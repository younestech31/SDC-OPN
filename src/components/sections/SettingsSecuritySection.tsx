import React, { useMemo, useState } from 'react';
import { Building2, KeyRound, Lock, ScrollText, Sprout, Shield } from 'lucide-react';
import type { AuditLogEntryDto, OfficeProfileDto, WorkspaceSnapshotDto } from '../../types/compta.js';
import { comptaApi } from '../../api/client.js';
import { formatTimestampFr, isolateLtr } from '../../utils/format.js';
import { CodeValue } from '../BidiPrimitives.js';
import { ConfirmDialog } from '../ConfirmDialog.js';
import { useUnsavedDraft } from '../UnsavedWorkContext.js';

interface Props {
  snapshot: WorkspaceSnapshotDto;
  onUpdated: (snapshot: WorkspaceSnapshotDto, msg: string) => void;
  onError: (err: string) => void;
}

export const SettingsSecuritySection: React.FC<Props> = ({ snapshot, onUpdated, onError }) => {
  // Office profile state (MVP-01)
  const [profile, setProfile] = useState<OfficeProfileDto>(snapshot.officeProfile);
  const [savingProfile, setSavingProfile] = useState(false);

  // Backup state (open modal from App header; quick export here too)
  const [exporting, setExporting] = useState(false);

  // Rekey state (MVP-07)
  const [rekeyOpen, setRekeyOpen] = useState(false);
  const [currentPass, setCurrentPass] = useState('');
  const [newPass, setNewPass] = useState('');
  const [confirmPass, setConfirmPass] = useState('');
  const [rekeying, setRekeying] = useState(false);

  // Seed state
  const [seeding, setSeeding] = useState(false);
  const [seedConfirmOpen, setSeedConfirmOpen] = useState(false);


  // Audit log viewer (MVP-04)
  const [auditLog, setAuditLog] = useState<AuditLogEntryDto[] | null>(null);
  const [loadingAudit, setLoadingAudit] = useState(false);
  const [auditAction, setAuditAction] = useState('');
  const [auditActor, setAuditActor] = useState('');
  const [auditFrom, setAuditFrom] = useState('');
  const [auditTo, setAuditTo] = useState('');

  // UX-04: warn before leaving with typed-but-unsaved settings input.
  useUnsavedDraft({
    officeName: profile.officeName ?? '',
    officeAddress: profile.address ?? '',
    officeNotary: profile.notaryName ?? '',
    officeWilaya: profile.wilaya ?? '',
    officeTaxId: profile.taxId ?? '',
    currentPass, newPass, confirmPass,
    auditAction, auditActor, auditFrom, auditTo,
  });

  const filteredAudit = useMemo(() => {
    if (!auditLog) return [];
    return auditLog.filter((e) => {
      if (auditAction && !e.action.includes(auditAction)) return false;
      if (auditActor && !(e.detail ?? '').includes(auditActor)) return false;
      const day = new Date(e.occurredAtUtcUnixMs).toISOString().slice(0, 10);
      if (auditFrom && day < auditFrom) return false;
      if (auditTo && day > auditTo) return false;
      return true;
    });
  }, [auditLog, auditAction, auditActor, auditFrom, auditTo]);

  const handleSaveProfile = async (e: React.FormEvent) => {
    e.preventDefault();
    setSavingProfile(true);
    try {
      const updated = await comptaApi.updateOfficeProfile(profile);
      onUpdated({ ...snapshot, officeProfile: updated }, 'تم حفظ هوية المكتب — ستظهر في كل التقارير المطبوعة.');
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setSavingProfile(false);
    }
  };

  const handleQuickExport = async () => {
    setExporting(true);
    try {
      const result = await comptaApi.exportBackup();
      const binary = Uint8Array.from(atob(result.base64Content), (c) => c.charCodeAt(0));
      const blob = new Blob([binary], { type: 'application/octet-stream' });
      const url = URL.createObjectURL(blob);
      const anchor = document.createElement('a');
      anchor.href = url;
      anchor.download = result.fileName;
      document.body.appendChild(anchor);
      anchor.click();
      anchor.remove();
      URL.revokeObjectURL(url);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setExporting(false);
    }
  };

  const handleRekey = async (e: React.FormEvent) => {
    e.preventDefault();
    if (newPass !== confirmPass) {
      onError('تأكيد الباسورد الجديد غير مطابق.');
      return;
    }
    setRekeying(true);
    try {
      const result = await comptaApi.rekeyPassphrase(currentPass, newPass);
      if (!result.rekeyed) {
        throw new Error('لم يُنفَّذت إعادة التشفير — تأكد من الباسورد الحالي.');
      }
      onUpdated({ ...snapshot }, 'تم تغيير عبارة مرور القاعدة. النسخ السابقة تبقى بعبارة المرور المستخدمة عند إنشائها.');
      setCurrentPass('');
      setNewPass('');
      setConfirmPass('');
      setRekeyOpen(false);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setRekeying(false);
    }
  };

  const handleSeed = async () => {
    setSeeding(true);
    try {
      const result = await comptaApi.seedSynthetic();
      setSeedConfirmOpen(false);
      onUpdated(result.snapshot, 'تمت إضافة البيانات الاصطناعية بنجاح.');
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setSeeding(false);
    }
  };

  const handleLoadAudit = async () => {
    setLoadingAudit(true);
    try {
      const res = await comptaApi.getAuditLog(200);
      setAuditLog(res.entries);
    } catch (err) {
      onError((err as Error).message);
    } finally {
      setLoadingAudit(false);
    }
  };

  const inputCls =
    'w-full h-10 px-3 border border-[#CBD5E1] rounded-lg text-sm bg-white focus:outline-none focus:border-[#203A5C] focus:ring-2 focus:ring-[#203A5C]/20';

  return (
    <div className="space-y-6">
      {seedConfirmOpen && (
        <ConfirmDialog
          title="إضافة بيانات UAT اصطناعية؟"
          description={
            <div className="space-y-2">
              <p>
                ستُضاف ملفان وأطراف وحركات اصطناعية موسومة «اصطناعي» إلى قاعدة فارغة فقط. يرفض الخادم
                العملية إذا وُجد أي ملف أو طرف أو حركة OPN/SDC، ولا يستبدل أي دفتر قائم.
              </p>
              <p className="font-semibold text-amber-900">
                هذه بيانات تجربة، وليست بديلاً عن نسخة احتياطية قبل أي عمل حقيقي.
              </p>
            </div>
          }
          confirmLabel="إضافة البيانات"
          busy={seeding}
          onConfirm={handleSeed}
          onCancel={() => setSeedConfirmOpen(false)}
        />
      )}

      {/* 1) Office identity (MVP-01 header metadata) */}
      <div className="bg-white border border-[#E2E8F0] rounded-xl p-5">
        <div className="flex items-center gap-2 mb-1">
          <Building2 className="w-5 h-5 text-[#203A5C]" />
          <h3 className="text-base font-bold text-[#1F2937]">1. هوية المكتب والترويسة الطباعية (MVP-01)</h3>
        </div>
        <p className="text-xs text-[#64748B] mb-4">
          تُخزَّن في قاعدة بيانات واحدة وتُطبع تلقائياً في رأس كل كشف وتقرير.
        </p>

        <form onSubmit={handleSaveProfile} className="grid grid-cols-1 md:grid-cols-2 gap-4">
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">اسم المكتب الرسمي</label>
            <input
              type="text"
              value={profile.officeName}
              onChange={(e) => setProfile({ ...profile, officeName: e.target.value })}
              placeholder="مثال: مكتب محمد بن صالح للتوثيق"
              className={inputCls}
              required
            />
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">اسم الموثّق</label>
            <input
              type="text"
              value={profile.notaryName}
              onChange={(e) => setProfile({ ...profile, notaryName: e.target.value })}
              placeholder="مثال: الأستاذ محمد بن صالح"
              className={inputCls}
              required
            />
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">الولاية (الرمز الإحصائي)</label>
            <input
              type="text"
              value={profile.wilaya}
              onChange={(e) => setProfile({ ...profile, wilaya: e.target.value })}
              placeholder="مثال: 16"
              className={inputCls}
              required
            />
          </div>
          <div>
            <label className="block text-xs font-semibold text-[#475569] mb-1">رقم التعريف الجبائي (NIF)</label>
            <input
              type="text"
              value={profile.taxId}
              onChange={(e) => setProfile({ ...profile, taxId: e.target.value })}
              placeholder="مثال: 160000000000000"
              className={inputCls}
            />
          </div>
          <div className="md:col-span-2">
            <label className="block text-xs font-semibold text-[#475569] mb-1">العنوان الكامل</label>
            <input
              type="text"
              value={profile.address}
              onChange={(e) => setProfile({ ...profile, address: e.target.value })}
              placeholder="شارع ... — بلدية ... — ولاية ..."
              className={inputCls}
            />
          </div>
          <div className="md:col-span-2 flex justify-end">
            <button
              type="submit"
              disabled={savingProfile}
              className="px-5 py-2.5 text-sm font-semibold rounded-lg bg-[#203A5C] hover:bg-[#172B45] text-white disabled:opacity-50"
            >
              {savingProfile ? 'جاري الحفظ...' : 'حفظ هوية المكتب'}
            </button>
          </div>
        </form>
      </div>

      {/* 2) Backup + Rekey + Seed + Audit (MVP-04/07) */}
      <div className="grid grid-cols-1 lg:grid-cols-2 gap-4">
        {/* Backup */}
        <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-3">
          <div className="flex items-center gap-2">
            <Shield className="w-5 h-5 text-[#203A5C]" />
            <h3 className="text-sm font-bold text-[#1F2937]">2. النسخ الاحتياطي المشفّر (MVP-04)</h3>
          </div>
          <p className="text-xs text-[#64748B] leading-relaxed">
            النسخة الاحتياطية قاعدة بيانات مشفّرة تتضمن المرفقات المخزّنة داخلها. كل نسخة تحتاج عبارة المرور
            التي استُخدمت عند إنشائها، حتى بعد تغيير عبارة مرور القاعدة الحالية.
          </p>
          <button
            type="button"
            onClick={handleQuickExport}
            disabled={exporting}
            className="w-full px-4 py-2.5 text-sm font-semibold rounded-lg border border-[#203A5C] text-[#203A5C] hover:bg-blue-50 disabled:opacity-50"
          >
            {exporting ? 'جاري التصدير...' : 'تصدير نسخة احتياطية مشفّرة الآن'}
          </button>
          <p className="text-[11px] text-[#94A3B8]">
            للاستعادة الكاملة: استخدم الاستعادة من نسخة مرفوعة (تستبدل قاعدة البيانات بعد تحقق من السلامة).
          </p>
        </div>

        {/* Rekey */}
        <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-3">
          <div className="flex items-center gap-2">
            <KeyRound className="w-5 h-5 text-[#203A5C]" />
            <h3 className="text-sm font-bold text-[#1F2937]">3. إعادة تشفير قاعدة البيانات (MVP-07)</h3>
          </div>
          {!rekeyOpen ? (
            <>
              <p className="text-xs text-[#64748B] leading-relaxed">
                تغيير عبارة المرور يعيد تشفير القاعدة الحالية. النسخ التي أُنشئت سابقاً لا تتغير وتبقى بحاجة
                لعبارة المرور القديمة عند استعادتها؛ احتفظ بها بأمان. النسخ الجديدة تستخدم العبارة الجديدة.
              </p>
              <button
                type="button"
                onClick={() => setRekeyOpen(true)}
                className="w-full px-4 py-2.5 text-sm font-semibold rounded-lg bg-[#B45309] hover:bg-[#92400E] text-white"
              >
                إعادة تشفير القاعدة الحالية بباسورد جديد
              </button>
            </>
          ) : (
            <form onSubmit={handleRekey} className="space-y-3">
              <div>
                <label className="block text-xs font-semibold text-[#475569] mb-1">الباسورد الحالي</label>
                <input
                  type="password"
                  value={currentPass}
                  onChange={(e) => setCurrentPass(e.target.value)}
                  className={inputCls}
                  required
                  autoComplete="current-password"
                />
              </div>
              <div>
                <label className="block text-xs font-semibold text-[#475569] mb-1">الباسورد الجديد</label>
                <input
                  type="password"
                  value={newPass}
                  onChange={(e) => setNewPass(e.target.value)}
                  className={inputCls}
                  required
                  minLength={12}
                  autoComplete="new-password"
                />
              </div>
              <div>
                <label className="block text-xs font-semibold text-[#475569] mb-1">تأكيد الباسورد الجديد</label>
                <input
                  type="password"
                  value={confirmPass}
                  onChange={(e) => setConfirmPass(e.target.value)}
                  className={inputCls}
                  required
                  autoComplete="new-password"
                />
              </div>
              <div className="flex gap-2">
                <button
                  type="submit"
                  disabled={rekeying}
                  className="flex-1 px-4 py-2.5 text-sm font-semibold rounded-lg bg-[#B45309] hover:bg-[#92400E] text-white disabled:opacity-50"
                >
                  {rekeying ? 'جاري إعادة التشفير...' : 'تأكيد إعادة التشفير'}
                </button>
                <button
                  type="button"
                  onClick={() => setRekeyOpen(false)}
                  className="px-4 py-2.5 text-sm font-semibold rounded-lg border border-[#CBD5E1] text-[#475569] hover:bg-slate-50"
                >
                  إلغاء
                </button>
              </div>
            </form>
          )}
        </div>

        {/* Seed */}
        <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-3">
          <div className="flex items-center gap-2">
            <Sprout className="w-5 h-5 text-[#15803D]" />
            <h3 className="text-sm font-bold text-[#1F2937]">4. البيانات الاصطناعية للتجربة</h3>
          </div>
          <p className="text-xs text-[#64748B] leading-relaxed">
            ملفان اصطناعيان، خمسة أطراف موسومة «اصطناعي»، وحركات OPN وSDC مع وديعة ضريبية ودفعة مرقٍّ
            تجريبية. تُقبل العملية فقط إذا كانت القاعدة فارغة تماماً من الملفات والأطراف وحركات OPN وSDC؛
            وإلا يرفضها الخادم ولا يغيّر أي بيانات قائمة.
          </p>
          <button
            type="button"
            onClick={() => setSeedConfirmOpen(true)}
            disabled={seeding}
            className="w-full px-4 py-2.5 text-sm font-semibold rounded-lg border border-[#15803D] text-[#15803D] hover:bg-emerald-50 disabled:opacity-50"
          >
            {seeding ? 'جاري الإضافة...' : 'إضافة بيانات UAT الاصطناعية'}
          </button>
          <p className="text-[11px] text-[#64748B]">
            تظهر هذه الأداة للتجربة والفحص فقط؛ قد لا تكون متاحة على هذا الخادم. قد يتطلب تفعيلها بيئة اختبار
            وإعداداً صريحاً. لا تُستخدم في قاعدة تحتوي عملاء أو حركات حقيقية.
          </p>
        </div>

        {/* Audit log */}
        <div className="bg-white border border-[#E2E8F0] rounded-xl p-5 space-y-3">
          <div className="flex items-center gap-2">
            <ScrollText className="w-5 h-5 text-[#203A5C]" />
            <h3 className="text-sm font-bold text-[#1F2937]">5. سجل التدقيق الإضافي (MVP-04)</h3>
          </div>
          <p className="text-xs text-[#64748B] leading-relaxed">
            سجل append-only إضافي لكل عملية حساسة (تسجيل/ترحيل/تصحيح/دورة حياة/تغيير باسورد/استعادة/إعادة تشفير)
            — يُقرأ لاحقاً بمحوّل SQL. القيود المحاسبية نفسها محفوظة بطلقة مرساة.
          </p>

          {!auditLog ? (
            <button
              type="button"
              onClick={handleLoadAudit}
              disabled={loadingAudit}
              className="w-full px-4 py-2.5 text-sm font-semibold rounded-lg border border-[#203A5C] text-[#203A5C] hover:bg-blue-50 disabled:opacity-50"
            >
              {loadingAudit ? 'جاري التحميل...' : 'تحميل سجل التدقيق (آخر 200 حدثة)'}
            </button>
          ) : (
            <div className="space-y-2">
              <div className="grid grid-cols-2 sm:grid-cols-4 gap-2">
                <input
                  type="text"
                  value={auditAction}
                  onChange={(e) => setAuditAction(e.target.value)}
                  placeholder="تصفية: الإجراء"
                  className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs"
                />
                <input
                  type="text"
                  value={auditActor}
                  onChange={(e) => setAuditActor(e.target.value)}
                  placeholder="تصفية: المنفّذ"
                  className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs"
                />
                <input
                  type="date"
                  value={auditFrom}
                  onChange={(e) => setAuditFrom(e.target.value)}
                  className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs"
                  aria-label="من تاريخ"
                />
                <input
                  type="date"
                  value={auditTo}
                  onChange={(e) => setAuditTo(e.target.value)}
                  className="h-8 px-2 border border-[#CBD5E1] rounded-lg text-xs"
                  aria-label="إلى تاريخ"
                />
              </div>
              <div className="max-h-64 overflow-y-auto border border-slate-200 rounded-lg">
                <table className="w-full text-[11px]">
                  <thead className="bg-slate-50 sticky top-0">
                    <tr>
                      <th className="p-1.5 text-right font-semibold">الإجراء</th>
                      <th className="p-1.5 text-right font-semibold">الكيان</th>
                      <th className="p-1.5 text-right font-semibold">المعرّف</th>
                      <th className="p-1.5 text-right font-semibold">النتيجة</th>
                      <th className="p-1.5 text-right font-semibold">التفصيل</th>
                      <th className="p-1.5 text-right font-semibold">الوقت (UTC)</th>
                    </tr>
                  </thead>
                  <tbody>
                    {filteredAudit.length === 0 ? (
                      <tr>
                        <td colSpan={6} className="p-3 text-center text-[#64748B]">
                          لا توجد حدثات مطابقة.
                        </td>
                      </tr>
                    ) : (
                      filteredAudit.map((e) => (
                        <tr key={e.id} className="border-t border-slate-100">
                          <td className="p-1.5 font-semibold">{e.action}</td>
                          <td className="p-1.5">{e.entityType ?? '—'}</td>
                          <td className="p-1.5"><CodeValue value={isolateLtr(e.entityId ?? '')} /></td>
                          <td className="p-1.5">
                            <span className={e.outcome === 'Success' ? 'text-emerald-700 font-semibold' : 'text-red-700 font-semibold'}>
                              {e.outcome === 'Success' ? 'نجاح' : 'فشل'}
                              {e.httpStatus != null ? ` (${e.httpStatus})` : ''}
                            </span>
                          </td>
                          <td className="p-1.5 max-w-[180px] truncate" title={e.detail ?? ''}>{e.detail ?? '—'}</td>
                          <td className="p-1.5 tabular-nums whitespace-nowrap">{formatTimestampFr(e.occurredAtUtcUnixMs)}</td>
                        </tr>
                      ))
                    )}
                  </tbody>
                </table>
              </div>
              <button
                type="button"
                onClick={() => setAuditLog(null)}
                className="text-xs text-[#64748B] hover:text-[#1F2937]"
              >
                إخفاء السجل
              </button>
            </div>
          )}
        </div>
      </div>

      {/* Security posture summary */}
      <div className="bg-[#F8FAFC] border border-[#E2E8F0] rounded-xl p-5">
        <div className="flex items-center gap-2 mb-2">
          <Lock className="w-4 h-4 text-[#203A5C]" />
          <h3 className="text-sm font-bold text-[#1F2937]">الوضع الأمني الحالي</h3>
        </div>
        <ul className="text-xs text-[#475569] space-y-1 leading-relaxed">
          <li>• قاعدة البيانات مشفّرة (SQLCipher) — الحماية النشطة في كل طبقات الوصول.</li>
          <li>• تسجيل الدخول يتطلب إدخال باسورد النسخ الاحتياطي، والجلسة تنتهي تلقائياً (30 دقيقة).</li>
          <li>• القيود المحاسبية append-only (SQL triggers على كل الجداول الرئيسية).</li>
          <li>• سجل تدقيق إضافي append-only لكل عملية حساسة (أعلاه).</li>
          <li>• لا توجد قناة بيانات خارجية — كل شيء محلي على جهاز المكتب.</li>
          <li>
            • آخر تحديث لهوية المكتب:{' '}
            <span className="tabular-nums">{formatTimestampFr(snapshot.officeProfile.updatedAtUtcUnixMs)}</span>
          </li>
        </ul>
      </div>
    </div>
  );
};
