// Exact port of NotaryPro.Application.Workspace.MoneyInputParser and NotaryPro.Domain.ValueObjects.Money
// Strictly uses integer centimes (no floating-point arithmetic on monetary values).

const MAX_SAFE_CENTIMES = Number.MAX_SAFE_INTEGER;

function normalizeDigits(input: string): string {
  let out = '';
  for (let i = 0; i < input.length; i++) {
    const code = input.charCodeAt(i);
    // Arabic-Indic digits \u0660-\u0669
    if (code >= 0x0660 && code <= 0x0669) {
      out += String(code - 0x0660);
    }
    // Extended Arabic-Indic digits \u06F0-\u06F9
    else if (code >= 0x06f0 && code <= 0x06f9) {
      out += String(code - 0x06f0);
    } else {
      out += input[i];
    }
  }
  return out;
}

export function assertSafeCentimes(value: number, label = 'المبلغ'): number {
  if (!Number.isSafeInteger(value) || value < 0 || value > MAX_SAFE_CENTIMES) {
    throw new Error(`${label} يتجاوز الحدود المسموح بها للأعداد الصحيحة.`);
  }
  return value;
}

export function addCentimes(a: number, b: number): number {
  const sum = a + b;
  if (!Number.isSafeInteger(sum) || sum > MAX_SAFE_CENTIMES) {
    throw new Error('تجاوز المجموع المالي الحد الأقصى المسموح به.');
  }
  return sum;
}

export function subCentimes(a: number, b: number): number {
  const diff = a - b;
  if (!Number.isSafeInteger(diff)) {
    throw new Error('خطأ في الطرح المالي.');
  }
  return diff;
}

export function parseMoneyCentimes(
  raw: string | number | null | undefined,
  options: { allowZero?: boolean; allowNegative?: boolean; fieldLabel?: string } = {}
): number {
  const { allowZero = false, allowNegative = false, fieldLabel = 'المبلغ' } = options;

  if (typeof raw === 'number') {
    if (!Number.isFinite(raw)) {
      throw new Error(`${fieldLabel} غير صالح.`);
    }
    raw = String(raw);
  }

  if (typeof raw !== 'string' || raw.trim().length === 0) {
    throw new Error(`${fieldLabel} مطلوب.`);
  }

  let normalized = normalizeDigits(raw.trim());
  let sign = 1;
  if (normalized.startsWith('-')) {
    if (!allowNegative) {
      throw new Error(`${fieldLabel} لا يمكن أن يكون سالباً.`);
    }
    sign = -1;
    normalized = normalized.slice(1).trim();
  } else if (normalized.startsWith('+')) {
    normalized = normalized.slice(1).trim();
  }

  // Reject whitespace or thousands separators inside
  if (/\s/.test(normalized)) {
    throw new Error(`${fieldLabel} غير صالح: لا يُسمح بفواصل الآلاف أو المسافات.`);
  }

  // Standardize decimal separator ('.', ',', or Arabic decimal '\u066B')
  const sepMatches = normalized.match(/[.,\u066B]/g);
  if (sepMatches && sepMatches.length > 1) {
    throw new Error(`${fieldLabel} غير صالح: لا يُسمح إلا بفاصل عشري واحد ولا تُقبل فواصل الآلاف.`);
  }

  const unified = normalized.replace(/[,.\u066B]/g, '.');
  if (!/^\d+(\.\d{1,2})?$/.test(unified)) {
    throw new Error(`${fieldLabel} غير صالح. استعمل أرقاماً مع منزلتين عشريتين على الأكثر (مثال: 1500.00).`);
  }

  const [wholeStr, fracStr = ''] = unified.split('.');
  const whole = Number(wholeStr);
  const cents = Number(fracStr.padEnd(2, '0'));
  const absCentimes = whole * 100 + cents;

  if (!Number.isSafeInteger(absCentimes) || absCentimes > MAX_SAFE_CENTIMES) {
    throw new Error(`${fieldLabel} كبير جداً.`);
  }

  const result = sign * absCentimes;
  if (!allowNegative && !allowZero && result <= 0) {
    throw new Error(`يجب أن يكون ${fieldLabel} أكبر من الصفر.`);
  }
  if (!allowNegative && allowZero && result < 0) {
    throw new Error(`يجب أن يكون ${fieldLabel} صفراً أو موجباً.`);
  }
  return result;
}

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
