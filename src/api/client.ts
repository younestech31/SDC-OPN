import { toast } from '../toast/toastStore.js';
import type {
  AccountCode,
  AttachmentDto,
  AttachmentListDto,
  AuditLogEntryDto,
  DocumentCatalogTypeDto,
  DocumentEventDto,
  DocumentPreviewResultDto,
  DocumentTemplateDto,
  DocumentTemplateVersionDto,
  IssuedDocumentResultDto,
  IssuedDocumentSummaryDto,
  LedgerEntryPageDto,
  NotificationListDto,
  OfficeProfileDto,
  PromoterEligibilityResultDto,
  PromoterReportSnapshotDto,
  WorkspaceSnapshotDto,
} from '../types/compta.js';

// Bearer session token is kept strictly in process memory — never written to localStorage/sessionStorage.
let memoryBearerToken: string | null = null;
let sessionGeneration = 0;

export function setSessionToken(token: string | null): void {
  memoryBearerToken = token;
  sessionGeneration++;
}

export interface StreamingBackupDownloadResult {
  blob: Blob;
  fileName: string;
  sizeBytes: number;
  sha256: string;
  createdAtUtc: string;
}

class StaleSessionResponseError extends Error {
  constructor() {
    super('وصل رد لطلب من جلسة سابقة بعد تغيير الجلسة؛ قد تكون العملية قد نُفذت. تحقق من الحالة قبل تكرارها.');
    this.name = 'StaleSessionResponseError';
  }
}

// Lifecycle requests issue or invalidate sessions themselves. They require
// their own outcome handling and cannot use a protected-request generation check.
function isSessionBoundRequest(url: string): boolean {
  return url.startsWith('/api/') && !url.startsWith('/api/auth/') &&
    url !== '/api/health' && url !== '/api/backup/restore';
}

function ensureCurrentSession(generation: number): void {
  if (generation !== sessionGeneration) throw new StaleSessionResponseError();
}

export function hasSessionToken(): boolean {
  return memoryBearerToken !== null;
}

/**
 * Requests whose UX already reports its own result inline (passphrase modals,
 * the notification bell dropdown, live document preview) stay silent so the
 * same event is never announced twice.
 */
function isSilentUrl(url: string): boolean {
  return (
    url.startsWith('/api/auth/init') ||
    url.startsWith('/api/auth/unlock') ||
    url.includes('/notifications') ||
    url.includes('/api/documents/preview')
  );
}

/** Arabic success label derived from the endpoint + HTTP verb. */
function mutationSuccessTitle(url: string, method: string): string {
  if (method === 'DELETE') return 'تم الحذف بنجاح';
  if (url.includes('/auth/lock')) return 'تم قفل القاعدة';
  if (url.includes('/backup/export')) return 'تم تصدير النسخة الاحتياطية';
  if (url.includes('/backup/restore')) return 'تمت الاستعادة بنجاح';
  if (url.includes('/seed-synthetic')) return 'تم توليد المعطى التجريبي';
  if (url.includes('/documents/issue')) return 'تم إصدار الوثيقة الرسمية وأرشفتها';
  if (url.includes('/documents/') && url.includes('/revise')) return 'تم إصدار النسخة المصححة وأرشفتها';
  if (url.includes('/approve')) return 'تم الاعتماد بنجاح';
  if (url.includes('/cancel')) return 'تم الإلغاء بنجاح';
  if (method === 'PUT') return 'تم التحديث بنجاح';
  return 'تم الحفظ بنجاح';
}

async function request<T>(url: string, options: RequestInit & { silent?: boolean } = {}): Promise<T> {
  const { silent = false, ...init } = options;
  const method = (init.method ?? 'GET').toUpperCase();
  const isMutation = method !== 'GET' && method !== 'HEAD';
  const quiet = silent || isSilentUrl(url);
  const headers = new Headers(init.headers);
  if (!headers.has('Content-Type') && init.body) {
    headers.set('Content-Type', 'application/json');
  }
  if (memoryBearerToken) {
    headers.set('Authorization', `Bearer ${memoryBearerToken}`);
  }
  const generation = sessionGeneration;
  const bound = isSessionBoundRequest(url);
  try {
    const res = await fetch(url, { ...init, headers });
    const payload = (await res.json().catch(() => ({}))) as ({ error?: string } & T) | null;
    if (bound) ensureCurrentSession(generation);
    if (!res.ok) {
      // The seed endpoint may be disabled by the server, including in production.
      // A 404 can also mean an older or mismatched server, so do not claim a
      // specific configuration as the cause.
      const message = url === '/api/workspace/seed-synthetic' && res.status === 404
        ? 'البيانات التجريبية غير متاحة على هذا الخادم. راجع إعداد بيئة الاختبار.'
        : payload?.error || `خطأ في الطلب (${res.status})`;
      if (isMutation && !quiet) {
        toast.error('تعذّرت العملية', message);
      }
      throw new Error(message);
    }
    if (isMutation && !quiet) {
      toast.success(mutationSuccessTitle(url, method));
    }
    return payload as T;
  } catch (error) {
    if (bound) ensureCurrentSession(generation);
    throw error;
  }
}

// These financial screens report their result inline. Validate the envelope
// before they clear forms or announce success; a malformed reply remains an
// unknown outcome, not evidence that the server rolled back the operation.
const workspaceArrays: (keyof WorkspaceSnapshotDto)[] = [
  'accounts', 'opnLedgerEntries', 'sdcLedgerEntries', 'statements', 'parties',
  'partyFileRoles', 'sdcSourceReceipts', 'sdcAllocationHolds', 'sdcClientEntries',
  'clientBalances', 'incomingLoanCheques', 'officeDeposits', 'promoterBatches',
  'officeFiles', 'cashMovements', 'officeParties',
];

function requestFinancialSnapshot(url: string, options: RequestInit, requireId: true): Promise<{ id: string; snapshot: WorkspaceSnapshotDto }>;
function requestFinancialSnapshot(url: string, options: RequestInit, requireId: false): Promise<{ snapshot: WorkspaceSnapshotDto }>;
async function requestFinancialSnapshot(url: string, options: RequestInit, requireId: boolean): Promise<{ id?: string; snapshot: WorkspaceSnapshotDto }> {
  const result = await request<unknown>(url, { ...options, silent: true });
  const envelope = result && typeof result === 'object' ? result as Record<string, unknown> : null;
  const snapshot = envelope?.snapshot && typeof envelope.snapshot === 'object'
    ? envelope.snapshot as Record<string, unknown> : null;
  const kpis = snapshot?.kpis && typeof snapshot.kpis === 'object' ? snapshot.kpis as Record<string, unknown> : null;
  if (!snapshot || workspaceArrays.some(key => !Array.isArray(snapshot[key])) ||
      !kpis || !['totalFiles', 'openFiles', 'totalMovements'].every(key => Number.isSafeInteger(kpis[key])) ||
      !snapshot.officeProfile || typeof snapshot.officeProfile !== 'object' || Array.isArray(snapshot.officeProfile) ||
      (requireId && (typeof envelope?.id !== 'string' || !envelope.id.trim()))) {
    throw new Error('تعذر تأكيد استجابة العملية المالية.');
  }
  return result as { id?: string; snapshot: WorkspaceSnapshotDto };
}

export interface StreamingBackupDownloadResult {
  fileName: string;
  sizeBytes: number;
  sha256: string;
  createdAtUtc: string;
  base64Content: string;
}

export interface RestoreResponse {
  token: string;
  restoreInfo: {
    preservedPreviousPath: string | null;
    sizeBytes: number;
    sha256: string;
    restoredAtUtc: string;
  };
  snapshot: WorkspaceSnapshotDto;
}

export const comptaApi = {
  getAuthStatus: () => request<{ databaseExists: boolean; isUnlocked: boolean }>('/api/auth/status'),
  initDatabase: (passphrase: string) =>
    request<{ token: string; snapshot: WorkspaceSnapshotDto }>('/api/auth/init', {
      method: 'POST',
      body: JSON.stringify({ passphrase }),
    }),
  unlockDatabase: (passphrase: string) =>
    request<{ token: string; snapshot: WorkspaceSnapshotDto }>('/api/auth/unlock', {
      method: 'POST',
      body: JSON.stringify({ passphrase }),
    }),
  lockDatabase: () =>
    request<{ locked: boolean }>('/api/auth/lock', { method: 'POST' }),

  exportBackup: () => requestBackupDownload(),
  restoreBackup: async (passphrase: string, fileBase64: string): Promise<RestoreResponse> => {
    // Restore UI reports its own outcome. In particular, an incomplete 2xx
    // response must not generate a success toast or install a bogus session.
    const result = await request<Partial<RestoreResponse> | null>('/api/backup/restore', {
      method: 'POST',
      body: JSON.stringify({ passphrase, fileBase64 }),
      silent: true,
    });
    const info = result?.restoreInfo;
    if (!result || typeof result.token !== 'string' || !/^[0-9a-f]{64}$/.test(result.token) ||
        !result.snapshot || !Array.isArray(result.snapshot.accounts) || !result.snapshot.kpis ||
        !info || !(info.preservedPreviousPath === null || typeof info.preservedPreviousPath === 'string') ||
        !Number.isSafeInteger(info.sizeBytes) || info.sizeBytes <= 0 ||
        typeof info.sha256 !== 'string' || !/^[0-9a-f]{64}$/.test(info.sha256) ||
        typeof info.restoredAtUtc !== 'string' || !info.restoredAtUtc) {
      throw new Error('تعذر تأكيد استجابة الاستعادة.');
    }
    return result as RestoreResponse;
  },

  getWorkspace: () => request<{ snapshot: WorkspaceSnapshotDto }>('/api/workspace'),
  seedSynthetic: () => request<{ snapshot: WorkspaceSnapshotDto }>('/api/workspace/seed-synthetic', { method: 'POST' }),

  // Ledger
  registerLedgerEntry: (body: {
    accountCode: 'OPN' | 'SDC';
    direction: 'Receipt' | 'Disbursement';
    amount: string;
    occurredOn: string;
    reference?: string;
    notes?: string;
    paymentMethod?: string;
  }) => request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/ledger/entries', { method: 'POST', body: JSON.stringify(body) }),
  postLedgerEntry: (entryId: string, evidenceReference: string) =>
    request<{ snapshot: WorkspaceSnapshotDto }>(`/api/ledger/entries/${entryId}/post`, {
      method: 'POST',
      body: JSON.stringify({ evidenceReference }),
    }),

  // Reconciliation
  createStatement: (body: {
    accountCode: 'OPN' | 'SDC';
    reference: string;
    periodStart: string;
    periodEnd: string;
    openingBalance: string;
    closingBalance: string;
  }) => request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/reconciliation/statements', { method: 'POST', body: JSON.stringify(body) }),
  addStatementLine: (
    statementId: string,
    body: { direction: 'Receipt' | 'Disbursement'; amount: string; occurredOn: string; reference?: string; description?: string }
  ) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>(`/api/reconciliation/statements/${statementId}/lines`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),
  matchStatementLine: (statementLineId: string, ledgerEntryId: string) =>
    request<{ snapshot: WorkspaceSnapshotDto }>(`/api/reconciliation/lines/${statementLineId}/match`, {
      method: 'POST',
      body: JSON.stringify({ ledgerEntryId }),
    }),

  // Parties & File Roles
  createParty: (body: { displayName: string; partyType: 'Individual' | 'Organization'; notes?: string }) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/parties', { method: 'POST', body: JSON.stringify(body) }),
  assignPartyFileRole: (body: { partyId: string; officeFileId: string; role: string }) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/party-file-roles', { method: 'POST', body: JSON.stringify(body) }),

  // SDC Subledger & Holds
  recordClientEntry: (body: {
    entryType: 'Allocation' | 'Payment';
    partyId: string;
    sourceLedgerEntryId: string;
    amount: string;
    occurredOn: string;
    reference?: string;
    notes?: string;
    officeFileId?: string;
    promoterPartyId?: string;
    rightsHolderPartyId?: string;
    projectReference?: string;
    propertyUnitReference?: string;
  }) => request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/subledger/entries', { method: 'POST', body: JSON.stringify(body) }),
  reverseClientEntry: (originalEntryId: string, body: { occurredOn: string; notes: string; amount?: string }) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>(`/api/subledger/entries/${originalEntryId}/reverse`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),
  createHold: (body: { sourceLedgerEntryId: string; amount: string; reason: string }) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/subledger/holds', { method: 'POST', body: JSON.stringify(body) }),
  releaseHold: (holdId: string, body: { amount: string; reason: string }) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>(`/api/subledger/holds/${holdId}/release`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),

  // Loan Cheques
  registerLoanCheque: (body: Record<string, string>) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/loan-cheques', { method: 'POST', body: JSON.stringify(body) }),
  recordLoanChequeEvent: (
    chequeId: string,
    body: { eventType: string; reference?: string; notes?: string; sdcLedgerEntryId?: string }
  ) =>
    requestFinancialSnapshot(`/api/loan-cheques/${chequeId}/events`, {
      method: 'POST',
      body: JSON.stringify(body),
    }, true),

  // Deposits & Tax & Settlements
  recordDeposit: (body: Record<string, string>) =>
    requestFinancialSnapshot('/api/deposits', { method: 'POST', body: JSON.stringify(body) }, true),
  verifyDepositTax: (depositId: string, body: Record<string, string>) =>
    requestFinancialSnapshot(`/api/deposits/${depositId}/verify-tax`, {
      method: 'POST',
      body: JSON.stringify(body),
    }, true),
  prepareSettlement: (depositId: string) =>
    requestFinancialSnapshot(`/api/deposits/${depositId}/prepare-settlement`, { method: 'POST' }, true),
  recordSettlementChequeEvent: (chequeId: string, body: Record<string, string>) =>
    requestFinancialSnapshot(`/api/settlement-cheques/${chequeId}/events`, {
      method: 'POST',
      body: JSON.stringify(body),
    }, true),

  // Promoter Eligibility, Batches, Cheques & Report
  extractPromoterEligibility: (body: { promoterPartyId: string; periodStart: string; periodEnd: string }) =>
    request<{ eligibility: PromoterEligibilityResultDto }>('/api/promoter/eligibility', {
      method: 'POST',
      body: JSON.stringify(body),
      silent: true,
    }),
  createPromoterBatch: (body: { promoterPartyId: string; periodStart: string; periodEnd: string; selectedCandidateKeys: string[] }) =>
    requestFinancialSnapshot('/api/promoter/batches', { method: 'POST', body: JSON.stringify(body) }, true),
  reviewPromoterBatchLine: (
    batchId: string,
    body: { lineId: string; lineKind: 'Allocation' | 'DepositNet'; decision: 'Included' | 'Excluded' | 'Deferred'; proposedAmount?: string; reason?: string }
  ) =>
    requestFinancialSnapshot(`/api/promoter/batches/${batchId}/review-line`, {
      method: 'POST',
      body: JSON.stringify(body),
    }, false),
  approvePromoterBatch: (batchId: string) =>
    requestFinancialSnapshot(`/api/promoter/batches/${batchId}/approve`, { method: 'POST' }, false),
  cancelPromoterBatch: (batchId: string) =>
    requestFinancialSnapshot(`/api/promoter/batches/${batchId}/cancel`, { method: 'POST' }, false),
  issuePromoterCheque: (batchId: string, body: { chequeNumber: string; chequeDate: string }) =>
    requestFinancialSnapshot(`/api/promoter/batches/${batchId}/issue-cheque`, {
      method: 'POST',
      body: JSON.stringify(body),
    }, true),
  recordPromoterChequeEvent: (
    chequeId: string,
    body: { eventType: string; evidenceReference?: string; notes?: string; treasuryLedgerEntryId?: string }
  ) =>
    requestFinancialSnapshot(`/api/promoter/cheques/${chequeId}/events`, {
      method: 'POST',
      body: JSON.stringify(body),
    }, true),
  getPromoterReport: (batchId: string) =>
    request<{ report: PromoterReportSnapshotDto }>(`/api/promoter/batches/${batchId}/report`),

  // Files & Legacy Movements & Legacy Parties
  createFile: (body: { reference: string; title: string; openedOn: string }) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/files', { method: 'POST', body: JSON.stringify(body) }),
  updateFileStatus: (fileId: string, status: 'Closed' | 'Archived') =>
    request<{ snapshot: WorkspaceSnapshotDto }>(`/api/files/${fileId}/status`, {
      method: 'POST',
      body: JSON.stringify({ status }),
    }),
  registerMovement: (body: Record<string, string>) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/movements', { method: 'POST', body: JSON.stringify(body) }),
  settleMovement: (movementId: string, status: 'Confirmed' | 'Rejected', note?: string) =>
    request<{ snapshot: WorkspaceSnapshotDto }>(`/api/movements/${movementId}/settle`, {
      method: 'POST',
      body: JSON.stringify({ status, note }),
    }),
  addLegacyParty: (body: { officeFileId?: string; fullName: string; role: string }) =>
    request<{ id: string; snapshot: WorkspaceSnapshotDto }>('/api/legacy-parties', { method: 'POST', body: JSON.stringify(body) }),

  // Settings & Security (MVP Module 7)
  rekeyPassphrase: (currentPassphrase: string, newPassphrase: string) =>
    request<{ rekeyed: boolean }>('/api/auth/rekey', {
      method: 'POST',
      body: JSON.stringify({ currentPassphrase, newPassphrase }),
    }),
  getOfficeProfile: () => request<OfficeProfileDto>('/api/settings/office-profile'),
  updateOfficeProfile: (body: {
    officeName: string;
    notaryName: string;
    address: string;
    wilaya: string;
    taxId: string;
  }) => request<OfficeProfileDto>('/api/settings/office-profile', { method: 'POST', body: JSON.stringify(body) }),
  getAuditLog: (take = 200) => request<{ entries: AuditLogEntryDto[] }>(`/api/audit-log?take=${take}`),

  // Server-side ledger search & paging over the full account history (FIN-R05).
  // The snapshot window (latest 500 per account) cannot reach every pending entry.
  queryLedgerEntries: (params: {
    accountCode: AccountCode;
    reference?: string;
    status?: string;
    direction?: string;
    occurredFrom?: string;
    occurredTo?: string;
    amount?: string;
    page?: number;
    pageSize?: number;
  }) => {
    const query = new URLSearchParams({ accountCode: params.accountCode });
    if (params.reference?.trim()) query.set('reference', params.reference.trim());
    if (params.status) query.set('status', params.status);
    if (params.direction) query.set('direction', params.direction);
    if (params.occurredFrom) query.set('occurredFrom', params.occurredFrom);
    if (params.occurredTo) query.set('occurredTo', params.occurredTo);
    if (params.amount?.trim()) query.set('amount', params.amount.trim());
    query.set('page', String(params.page ?? 1));
    query.set('pageSize', String(params.pageSize ?? 50));
    return request<LedgerEntryPageDto>(`/api/ledger/entries?${query.toString()}`);
  },

  // Operational notifications (header bell)
  getNotifications: (unreadOnly = false, take = 100) =>
    request<NotificationListDto>(`/api/notifications?unreadOnly=${unreadOnly}&take=${take}`),
  refreshNotifications: () =>
    request<NotificationListDto>('/api/notifications/refresh', { method: 'POST' }),
  markNotificationRead: (id: string) =>
    request<{ read: boolean }>(`/api/notifications/${id}/read`, { method: 'POST' }),
  markAllNotificationsRead: () =>
    request<{ count: number }>('/api/notifications/read-all', { method: 'POST' }),

  // Document studio (regulated QuestPDF engine, versioned AST templates, immutable archive)
  listTemplates: () => request<{ templates: DocumentTemplateDto[] }>('/api/templates'),
  getTemplate: (id: string) => request<DocumentTemplateDto>(`/api/templates/${id}`),
  saveTemplate: (body: {
    id?: string;
    code: string;
    name: string;
    category: string;
    paperSize: string;
    orientation: string;
    bodyHtml: string;
    isActive: boolean;
  }) => request<DocumentTemplateDto>('/api/templates', { method: 'POST', body: JSON.stringify(body) }),
  deleteTemplate: (id: string) =>
    request<{ deleted: boolean }>(`/api/templates/${id}`, { method: 'DELETE' }),
  listTemplateVersions: (id: string) =>
    request<{ versions: DocumentTemplateVersionDto[] }>(`/api/templates/${id}/versions`),
  createTemplateVersion: (
    id: string,
    body: {
      documentType: string;
      title: string;
      paperSize: string;
      orientation: string;
      componentsJson: string;
      notes?: string;
    }
  ) =>
    request<DocumentTemplateVersionDto>(`/api/templates/${id}/versions`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),
  approveTemplateVersion: (versionId: string) =>
    request<DocumentTemplateVersionDto>(`/api/templates/versions/${versionId}/approve`, {
      method: 'POST',
    }),
  getDocumentCatalog: () =>
    request<{ documentTypes: DocumentCatalogTypeDto[] }>('/api/documents/catalog'),
  previewDocument: (body: {
    documentType: string;
    templateId?: string;
    templateVersionId?: string;
    draftComponentsJson?: string;
    paperSize?: string;
    orientation?: string;
    targetId?: string;
    accountCode?: string;
  }) =>
    request<DocumentPreviewResultDto>('/api/documents/preview', {
      method: 'POST',
      body: JSON.stringify(body),
    }),
  issueDocument: (body: {
    documentType: string;
    templateId?: string;
    templateVersionId?: string;
    targetId?: string;
    accountCode?: string;
    idempotencyKey: string;
  }) =>
    request<IssuedDocumentResultDto>('/api/documents/issue', {
      method: 'POST',
      body: JSON.stringify(body),
    }),
  listDocuments: (filters?: {
    documentType?: string;
    sourceEntityType?: string;
    sourceEntityId?: string;
  }) => {
    const params = new URLSearchParams();
    if (filters?.documentType) params.set('documentType', filters.documentType);
    if (filters?.sourceEntityType) params.set('sourceEntityType', filters.sourceEntityType);
    if (filters?.sourceEntityId) params.set('sourceEntityId', filters.sourceEntityId);
    const qs = params.toString();
    return request<{ documents: IssuedDocumentSummaryDto[] }>(`/api/documents${qs ? `?${qs}` : ''}`);
  },
  getDocumentPdf: (id: string) => requestBlob(`/api/documents/${id}/pdf`),
  reviseDocument: (
    id: string,
    body: { templateVersionId?: string; revisionReason: string; idempotencyKey: string }
  ) =>
    request<IssuedDocumentResultDto>(`/api/documents/${id}/revise`, {
      method: 'POST',
      body: JSON.stringify(body),
    }),
  listDocumentEvents: (id: string) =>
    request<{ events: DocumentEventDto[] }>(`/api/documents/${id}/events`),

  // Attachments (schema v20, SEC-06)
  listAttachments: (linkedType: string, linkedId: string) =>
    request<AttachmentListDto>(
      `/api/attachments?linkedType=${encodeURIComponent(linkedType)}&linkedId=${encodeURIComponent(linkedId)}`
    ),
  createAttachment: (body: CreateAttachmentInput) =>
    request<AttachmentDto>('/api/attachments', { method: 'POST', body: JSON.stringify(body) }),
  deleteAttachment: (id: string) =>
    request<{ deleted: boolean }>(`/api/attachments/${id}`, { method: 'DELETE' }),
  getAttachmentContent: (id: string) => requestBlob(`/api/attachments/${id}/content`),
};

// --- Encrypted backup download (SEC-05 streaming export) ---
async function requestBackupDownload(): Promise<StreamingBackupDownloadResult> {
  const headers = new Headers();
  if (memoryBearerToken) {
    headers.set('Authorization', `Bearer ${memoryBearerToken}`);
  }
  const generation = sessionGeneration;

  try {
    const response = await fetch('/api/backup/export', { method: 'POST', headers });
    if (!response.ok) {
      const payload = (await response.json().catch(() => ({}))) as { error?: string } | null;
      ensureCurrentSession(generation);
      throw new Error(payload?.error || `خطأ في الطلب (${response.status})`);
    }

    ensureCurrentSession(generation);
    const contentType = response.headers.get('Content-Type')?.split(';', 1)[0].trim().toLowerCase();
    if (contentType !== 'application/octet-stream') {
      throw new Error('استجابة النسخة الاحتياطية ليست ملفاً ثنائياً صالحاً.');
    }

    const sha256 = response.headers.get('X-Backup-SHA256')?.trim().toLowerCase() ?? '';
    const sizeHeader = response.headers.get('X-Backup-Size-Bytes');
    const sizeBytes = sizeHeader ? Number(sizeHeader) : Number.NaN;
    const createdAtUtc = response.headers.get('X-Backup-Created-At-UTC')?.trim() ?? '';
    const contentLengthHeader = response.headers.get('Content-Length');
    const contentLength = contentLengthHeader ? Number(contentLengthHeader) : Number.NaN;
    const dispositionParts = (response.headers.get('Content-Disposition') ?? '')
      .split(';')
      .map(part => part.trim());
    const extendedPart = dispositionParts.find(part => part.toLowerCase().startsWith('filename*='));
    const plainPart = dispositionParts.find(part => part.toLowerCase().startsWith('filename='));
    const extendedValue = extendedPart?.slice(extendedPart.indexOf("''") + 2);
    const plainValue = plainPart?.slice('filename='.length);
    let fileName = (extendedValue ?? plainValue ?? '').trim().replace(/^"|"$/g, '');
    try {
      fileName = decodeURIComponent(fileName);
    } catch {
      throw new Error('اسم ملف النسخة الاحتياطية في الاستجابة غير صالح.');
    }

    const expectedName = new RegExp('^comptaopn-[0-9]{8}-[0-9]{6}-[0-9]{3}[.]db[.]enc$', 'i');
    if (!/^[0-9a-f]{64}$/.test(sha256) ||
        !Number.isSafeInteger(sizeBytes) ||
        sizeBytes < 4096 ||
        sizeBytes > 64 * 1024 * 1024 ||
        (Number.isFinite(contentLength) && contentLength !== sizeBytes) ||
        !createdAtUtc ||
        !Number.isFinite(Date.parse(createdAtUtc)) ||
        !expectedName.test(fileName)) {
      throw new Error('بيانات التحقق من النسخة الاحتياطية غير مكتملة أو غير متطابقة.');
    }

    // Fetch consumes the response as a Blob without creating a Base64 string
    // or an additional Uint8Array copy of the whole encrypted backup.
    const blob = await response.blob();
    ensureCurrentSession(generation);
    if (blob.size !== sizeBytes) {
      throw new Error('حجم النسخة المنزّلة لا يطابق الحجم الذي سجله الخادم.');
    }

    toast.success(mutationSuccessTitle('/api/backup/export', 'POST'));
    return { blob, fileName, sizeBytes, sha256, createdAtUtc };
  } catch (error) {
    ensureCurrentSession(generation);
    const message = error instanceof Error ? error.message : 'فشل تنزيل النسخة الاحتياطية المشفّرة.';
    if (!(error instanceof StaleSessionResponseError)) {
      toast.error('تعذّر تصدير النسخة الاحتياطية', message);
    }
    throw error;
  }
}

// --- Attachments (schema v20, SEC-06) ---
async function requestBlob(url: string): Promise<Blob> {
  const headers = new Headers();
  if (memoryBearerToken) {
    headers.set('Authorization', `Bearer ${memoryBearerToken}`);
  }
  const generation = sessionGeneration;
  try {
    const res = await fetch(url, { headers });
    if (!res.ok) {
      const payload = (await res.json().catch(() => ({}))) as { error?: string } | null;
      ensureCurrentSession(generation);
      throw new Error(payload?.error || `خطأ في الطلب (${res.status})`);
    }
    const blob = await res.blob();
    ensureCurrentSession(generation);
    return blob;
  } catch (error) {
    ensureCurrentSession(generation);
    throw error;
  }
}

export interface CreateAttachmentInput {
  linkedType: string;
  linkedId: string;
  fileName: string;
  contentType: string;
  contentBase64: string;
}
