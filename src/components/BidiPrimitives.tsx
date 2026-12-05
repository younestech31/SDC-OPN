import React from 'react';
import { formatDateFrPlain, formatDzdPlain, formatTimestampFrPlain, normalizeAmountInput, rtlPlaceholder } from '../utils/format.js';

export const DzdAmount: React.FC<{
  centimes: number;
  withCurrency?: boolean;
  className?: string;
  unitClassName?: string;
}> = ({ centimes, withCurrency = false, className = '', unitClassName = 'text-[0.85em] font-semibold opacity-85' }) => {
  if (!withCurrency) {
    return (
      <bdi dir="ltr" className={`num-ltr ${className}`.trim()}>
        {formatDzdPlain(centimes)}
      </bdi>
    );
  }

  return (
    <span className={`money-inline ${className}`.trim()}>
      <bdi dir="ltr" className="num-ltr">
        {formatDzdPlain(centimes)}
      </bdi>
      <span className={unitClassName}>دج</span>
    </span>
  );
};

export const DateValue: React.FC<{
  isoDate: string | null | undefined;
  className?: string;
}> = ({ isoDate, className = '' }) => {
  const plain = formatDateFrPlain(isoDate);
  if (plain === '—') return <span>—</span>;
  return (
    <bdi dir="ltr" className={`num-ltr ${className}`.trim()}>
      {plain}
    </bdi>
  );
};

export const TimestampValue: React.FC<{
  unixMs: number | null | undefined;
  className?: string;
}> = ({ unixMs, className = '' }) => {
  const plain = formatTimestampFrPlain(unixMs);
  if (plain === '—') return <span>—</span>;
  return (
    <bdi dir="ltr" className={`num-ltr ${className}`.trim()}>
      {plain}
    </bdi>
  );
};

export const CodeValue: React.FC<{
  value: string | null | undefined;
  fallback?: string;
  className?: string;
}> = ({ value, fallback = '—', className = '' }) => {
  if (!value) return <span>{fallback}</span>;
  return (
    <bdi dir="ltr" className={`mono-num inline-block ${className}`.trim()}>
      {value}
    </bdi>
  );
};

interface AmountInputProps extends Omit<React.InputHTMLAttributes<HTMLInputElement>, 'type' | 'dir' | 'onChange'> {
  value: string;
  onValueChange: (normalized: string) => void;
}

export const AmountInput: React.FC<AmountInputProps> = ({
  value,
  onValueChange,
  placeholder,
  className = '',
  ...rest
}) => {
  const hasArabicPlaceholder = placeholder ? /[\u0600-\u06FF]/.test(placeholder) : false;
  return (
    <input
      {...rest}
      type="text"
      dir="ltr"
      inputMode="decimal"
      autoComplete="off"
      value={value}
      onChange={(e) => onValueChange(normalizeAmountInput(e.target.value))}
      placeholder={placeholder ? (hasArabicPlaceholder ? rtlPlaceholder(placeholder) : placeholder) : undefined}
      className={`ltr-input ${className}`.trim()}
    />
  );
};
