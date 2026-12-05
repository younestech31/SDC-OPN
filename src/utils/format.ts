export function formatDzd(centimes: number): string {
  const negative = centimes < 0;
  const abs = Math.abs(Math.trunc(centimes));
  const whole = Math.floor(abs / 100);
  const frac = String(abs % 100).padStart(2, '0');
  const wholeFormatted = whole.toString().replace(/\B(?=(\d{3})+(?!\d))/g, ' ');
  return `${negative ? '-' : ''}${wholeFormatted},${frac}`;
}

export function formatDzdCurrency(centimes: number): string {
  return `${formatDzd(centimes)} دج`;
}

export function formatDateFr(isoDate: string | null | undefined): string {
  if (!isoDate) return '—';
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(isoDate);
  if (!m) return isoDate;
  return `${m[3]}/${m[2]}/${m[1]}`;
}

export function formatTimestampFr(unixMs: number | null | undefined): string {
  if (!unixMs) return '—';
  const d = new Date(unixMs);
  const dd = String(d.getDate()).padStart(2, '0');
  const mm = String(d.getMonth() + 1).padStart(2, '0');
  const yyyy = d.getFullYear();
  const hh = String(d.getHours()).padStart(2, '0');
  const min = String(d.getMinutes()).padStart(2, '0');
  return `${dd}/${mm}/${yyyy} ${hh}:${min}`;
}

export function todayIso(now: Date = new Date()): string {
  const yyyy = now.getFullYear();
  const mm = String(now.getMonth() + 1).padStart(2, '0');
  const dd = String(now.getDate()).padStart(2, '0');
  return `${yyyy}-${mm}-${dd}`;
}

export function monthStartIso(now: Date = new Date()): string {
  return `${now.getFullYear()}-${String(now.getMonth() + 1).padStart(2, '0')}-01`;
}

export const LABELS = {
  direction: {
    Receipt: 'قبض',
    Disbursement: 'صرف',
  },
  entryStatus: {
    PendingEvidence: 'بانتظار الإثبات',
    Posted: 'مرحّل ومثبت',
  },
  partyType: {
    Individual: 'شخص طبيعي',
    Organization: 'شخص معنوي',
  },
  fileStatus: {
    Open: 'مفتوح',
    Closed: 'مغلق',
    Archived: 'مؤرشف',
  },
  partyFileRole: {
    Client: 'زبون',
    Depositor: 'مودع',
    RightsHolder: 'صاحب حق',
    Beneficiary: 'مستفيد',
    Promoter: 'مرقٍ عقاري',
    Bank: 'بنك',
    TaxCollector: 'مصلحة الضرائب',
    Other: 'آخر',
  },
  legacyRole: {
    Buyer: 'مشتري',
    Seller: 'بائع',
    Borrower: 'مقترض',
    Promoter: 'مرقٍ عقاري',
    Creditor: 'دائن',
    Representative: 'وكيل / ممثل',
    Other: 'آخر',
  },
  paymentMethod: {
    Cash: 'نقداً',
    BankTransfer: 'تحويل بنكي',
    Cheque: 'شيك',
    Other: 'أخرى',
  },
  fundPool: {
    OfficeOwn: 'حساب المكتب (OPN)',
    ClientHeld: 'حساب الزبائن (SDC)',
  },
  settlementStatus: {
    Pending: 'قيد الانتظار',
    Confirmed: 'مؤكد',
    Rejected: 'مرفوض',
  },
  sdcClientEntryType: {
    Allocation: 'تخصيص قبض',
    Payment: 'صرف للزبون',
    Correction: 'تصحيح / عكس',
  },
  loanEvent: {
    Received: 'مستلم',
    Deposited: 'مودع للتحصيل',
    PendingCollection: 'قيد التحصيل',
    Collected: 'محصّل في SDC',
    Returned: 'مرتجع',
    Rejected: 'مرفوض',
    Cancelled: 'ملغى',
  },
  depositStatus: {
    PendingTaxVerification: 'بانتظار التحقق الجبائي',
    TaxVerified: 'تم التحقق الجبائي',
    SettlementPrepared: 'التسوية محضّرة',
    Settled: 'مسوّاة بالكامل',
    Cancelled: 'ملغاة',
  },
  chequeLifecycle: {
    Prepared: 'محضّر',
    Issued: 'صادر',
    Delivered: 'مسلّم',
    Cleared: 'مصروف / مقاصّة',
    Returned: 'مرتجع',
    Rejected: 'مرفوض',
    Cancelled: 'ملغى',
    ConsolidatedIntoPromoterBatch: 'محجوز في دفعة مرقٍ',
    PaidThroughPromoterBatch: 'مدفوع ضمن دفعة مرقٍ',
  },
  batchStatus: {
    Draft: 'مسودة',
    Approved: 'معتمدة',
    Cancelled: 'ملغاة',
  },
  batchDecision: {
    Included: 'مدرج',
    Excluded: 'مستبعد',
    Deferred: 'مؤجل',
  },
  sourceType: {
    BankLoanAllocation: 'شيك قرض بنكي',
    ClientReceiptAllocation: 'قبض زبون مباشر',
    DepositNet: 'صافي وديعة موثقة',
  },
} as const;
