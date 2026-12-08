// Match the server's decoded backup limit. This is an early UX/memory guard,
// not a substitute for server-side validation.
export const MAX_RESTORE_BACKUP_BYTES = 64 * 1024 * 1024;
export const RESTORE_BACKUP_TOO_LARGE = 'حجم ملف النسخة الاحتياطية يتجاوز الحد المسموح به (64 ميبيبايت).';
