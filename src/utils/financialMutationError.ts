/** A failed response does not prove that a financial mutation was rolled back. */
export function financialMutationError(error: unknown, fallback: string): string {
  const detail = error instanceof Error && error.message ? error.message : fallback;
  return `${detail} لم يتأكد تنفيذ العملية أو عدم تنفيذها. لا تكرر الطلب قبل تحديث البيانات والتحقق من السجل والحالة، والاستعانة بالمسؤول عند استمرار الشك.`;
}
