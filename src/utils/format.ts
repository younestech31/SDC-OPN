/**
 * Unicode Bidirectional Isolates (UAX #9 §2.4):
 * - LRI (\u2066) ... PDI (\u2069) isolates LTR numbers, negative signs, thousands
 *   groups, dates, timestamps, and reference codes inside Arabic RTL text so digit
 *   groups never reverse and minus signs never jump to the right, while behaving
 *   externally as a neutral object so RTL ranges (A — B, A / B) keep right-to-left flow.
 * - RLI (\u2067) ... PDI (\u2069) preserves Arabic RTL word & punctuation order inside
 *   placeholder attributes of `dir="ltr"` inputs across Blink, WebKit, and Gecko.
 */
export const LRI = '\u2066';
export const RLI = '\u2067';
export const PDI = '\u2069';
export const NBSP = '\u00A0';

export function isolateLtr(value: string | number | null | undefined): string {
  if (value === null || value === undefined) return '';
  const str = String(value);
  if (!str || str === '—') return str;
  if (str.startsWith(LRI) && str.endsWith(PDI)) return str;
  return `${LRI}${str}${PDI}`;
}

export function rtlPlaceholder(text: string): string {
  if (!text) return '';
  if (text.startsWith(RLI) && text.endsWith(PDI)) return text;
  // Isolate any embedded decimal/numeric tokens such as "0.00" inside the RTL placeholder.
  const withIsolatedNumbers = text.replace(/([+-]?\d+(?:[.,]\d+)?)/g, `${LRI}$1${PDI}`);
  return `${RLI}${withIsolatedNumbers}${PDI}`;
}

export function normalizeAmountInput(raw: string): string {
  if (!raw) return '';
  let out = '';
  for (const ch of raw) {
    const code = ch.charCodeAt(0);
    // Eastern Arabic-Indic digits ٠..٩ (U+0660..U+0669)
    if (code >= 0x0660 && code <= 0x0669) {
      out += String(code - 0x0660);
      continue;
    }
    // Extended Arabic-Indic digits ۰..۹ (U+06F0..U+06F9)
    if (code >= 0x06f0 && code <= 0x06f9) {
      out += String(code - 0x06f0);
      continue;
    }
    // Arabic decimal separator '٫' -> '.'
    if (code === 0x066b) {
      out += '.';
      continue;
    }
    // Strip Arabic thousands separator '٬' and Unicode bidi control marks
    if (
      code === 0x066c ||
      code === 0x200e ||
      code === 0x200f ||
      (code >= 0x202a && code <= 0x202e) ||
      (code >= 0x2066 && code <= 0x2069)
    ) {
      continue;
    }
    // Normalize typographic minus '−' (U+2212) to ASCII '-'
    if (code === 0x2212) {
      out += '-';
      continue;
    }
    out += ch;
  }
  return out;
}

export function formatDzdPlain(centimes: number): string {
  const negative = centimes < 0;
  const abs = Math.abs(Math.trunc(centimes));
  const whole = Math.floor(abs / 100);
  const frac = String(abs % 100).padStart(2, '0');
  const wholeFormatted = whole.toString().replace(/\B(?=(\d{3})+(?!\d))/g, NBSP);
  return `${negative ? '-' : ''}${wholeFormatted},${frac}`;
}

export function formatDzd(centimes: number): string {
  return `${LRI}${formatDzdPlain(centimes)}${PDI}`;
}

export function formatDzdCurrency(centimes: number): string {
  return `${formatDzd(centimes)}${NBSP}دج`;
}

export function formatInteger(value: number): string {
  const negative = value < 0;
  const abs = Math.abs(Math.trunc(value));
  const formatted = abs.toString().replace(/\B(?=(\d{3})+(?!\d))/g, NBSP);
  return `${LRI}${negative ? '-' : ''}${formatted}${PDI}`;
}

export function formatDateFrPlain(isoDate: string | null | undefined): string {
  if (!isoDate) return '—';
  const m = /^(\d{4})-(\d{2})-(\d{2})/.exec(isoDate);
  if (!m) return isoDate;
  return `${m[3]}/${m[2]}/${m[1]}`;
}

export function formatDateFr(isoDate: string | null | undefined): string {
  const plain = formatDateFrPlain(isoDate);
  return plain === '—' ? '—' : `${LRI}${plain}${PDI}`;
}

export function formatTimestampFrPlain(unixMs: number | null | undefined): string {
  if (!unixMs) return '—';
  const d = new Date(unixMs);
  const dd = String(d.getDate()).padStart(2, '0');
  const mm = String(d.getMonth() + 1).padStart(2, '0');
  const yyyy = d.getFullYear();
  const hh = String(d.getHours()).padStart(2, '0');
  const min = String(d.getMinutes()).padStart(2, '0');
  return `${dd}/${mm}/${yyyy}${NBSP}${hh}:${min}`;
}

export function formatTimestampFr(unixMs: number | null | undefined): string {
  const plain = formatTimestampFrPlain(unixMs);
  return plain === '—' ? '—' : `${LRI}${plain}${PDI}`;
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
