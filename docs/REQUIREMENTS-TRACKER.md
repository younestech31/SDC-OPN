# سجل المتطلبات — SDC-OPN

> سجل التتبع الإلزامي (المرحلة 1.3): معرف فريد · أولوية · وصف · ملفات · اختبارات · حالة · PR/التزام.
> **لا يُسجَّل «مكتمل» بكتابة الكود وحدها.** آخر تحديث: 11 ديسمبر 2026 (رأس main `b911bcd09336a6100d82b3c3fd64ccb74a5bdeb0` بعد PR #68 الوثائقي؛ خط الأساس البرمجي/الاختباري `fc90c728a56e0fc4d009a6b6a0d6f3464ed7ae32` بعد PR #66؛ Schema v21، 62 PR مدمجة. CI PR #68 [#48662604607](https://github.com/younestech31/SDC-OPN/actions/runs/48662604607) ناجح 3/3؛ CI main بعد الدمج [#48682818698](https://github.com/younestech31/SDC-OPN/actions/runs/48682818698) قيد التنفيذ عند آخر تحقق).

> ## ⚠️ فصل المعرّفات — إلزامي
>
> تُحجز بادئة **`UX-nn`** حصراً لمهام خطة الواجهة في [`docs/UI-UX-RESEARCH-PLAN.md`](UI-UX-RESEARCH-PLAN.md)
> (UX-01..UX-11 وUX-DEP-01 وUX-PROM-01 وUX-USR-01 وUX-DOC-01). لا يُعاد استخدامها هنا لأي غرض آخر.
>
> كانت البنود القديمة في §P2 تستخدم `UX-01/02/03` بمعانٍ مختلفة (تدقيق الجرس، تدقيق Toast، RTL)،
> وقد أُعيدت تسميتها إلى **`UXQ-01/02/03`** (تدقيق تجربة قديم) لإزالة الالتباس. أي إشارة قديمة إلى
> «UX-01» بمعنى «تدقيق الجرس» تشير الآن إلى `UXQ-01`.

## الحالة

`مكتمل` = منفذ + مُختبَر + مدموج · `مفتوح` = لم يبدأ · `قيد التنفيذ` = يعمل عليه الآن.

## أ. الأعمال المكتملة (بمُتحقق من CI والدمج)

| ID | الأولوية | الوصف | الملفات/الطبقات | الاختبارات | الحالة | PR / التزام |
| --- | --- | --- | --- | --- | --- | --- |
| BASE-01 | P0 | خادم .NET 10 الموحّد + مثبّت فضاء المستخدم | `NotaryPro.Web`, `scripts/` | CI 3 وظائف | مكتمل | PR #1 / `b8b4969` |
| BASE-02 | P0 | إصلاح RTL ثنائي الاتجاه والمدخلات المالية | `BidiPrimitives`, `format.ts` | vitest | مكتمل | PR #2 / `b61c472` |
| MVP-01..12 | P0 | ميثاق MVP: وحدات سبع + ضوابط API + Schema v18 | واجهة + خلفية | **12/12 قبول** | مكتمل | PR #3 / `d2a67e5` |
| NOTIF-01 | P1 | إشعارات تشغيلية: جدول v19 + محرّك 12 قاعدة + جرس | `NotificationEngine`, `notifications` | 7 حقائق | مكتمل | PR #4 / `ef3cff6` |
| DOCST-01 | P1 | استوديو وثائق: قوالب v19 + mustache + 6 قوالب + سياقات | `DocumentTemplateRenderer`, `DocumentContextBuilder` | ضمن الـ7 | مكتمل | PR #4 / `ef3cff6` |
| DOCST-02 | P2 | معاينة A4/A5 + طباعة + DOCX انتقالي (**أُزيل وأوقف عبر `410 Gone` واستُبدل بـ PDF المؤرشف**) | `DocumentGenerationService`, `QuestPdfDocumentRenderer` | `DocumentEngineAndArchiveTests` | مستبدل (DOC-06) | المخطط v21 |
| TOAST-01 | P1 | إشعارات تفاعلية: مخزن + مضيف + ربط API تلقائي | `toastStore.ts`, `ToastHost.tsx`, `client.ts` | 6 حقائق | مكتمل | PR #5 / `2679d29` |
| DOC-ENG-01 | P0 | توثيق مواصفة محرك الوثائق وسياسة الترحيل | `docs/DOCUMENT-ENGINE.md` | متزامن مع v21 | مكتمل | PR #6 + v21 |
| DOCS-01 | P0 | توحيد الوثائق: خط أساس + معمارية + أمن + ثوابت + استراتيجية + خريطة + متتبع | `docs/*.md` + README + implementation-status | محدث لمخطط v21 وFIN-R01 وDOC-02..07 | مكتمل | PR #6 + v21 |
| PERF-01 | إعادة استعمال اتصال SQLCipher دافئ واحد بدل اتصال لكل قراءة، وإزالة N+1 لأحداث شيكات التسوية في اللقطة (P0)، وتحميل الإشعارات المخزّنة بدل إعادة حساب القواعد عند الدخول (P1) | `SqliteOfficeDatabase`, `WorkspaceSnapshotBuilder`, `IDepositSettlementRepository` + `SqliteDepositSettlementRepository`, `NotificationBell`, `App` | `PerformanceBaselineTests` + `notification-bell-load.test.tsx`؛ CI PR #29 ناجح | منفذ ومدمج في PR #29؛ قياس P50/P95 وحجم اللقطة/التحميل يبقى في PERF-02؛ FIN-R05 pagination/search أُغلق في PR #30 | PR #29 / `c17f8029` — انظر [`PERF-01-PERFORMANCE-AUDIT.md`](PERF-01-PERFORMANCE-AUDIT.md) |

## ب. المتطلبات المفتوحة (مرتبة بالأولوية)

### P0 — سلامة المشروع

| ID | الوصف | الملفات/الطبقات | اختبارات القبول | الحالة | الفرع المقترح |
| --- | --- | --- | --- | --- | --- |
| SEC-01 | ربط loopback افتراضي + وضع شبكي صريح موثّق | `Hosting/ListenConfiguration.cs`, `Program.cs`, `run-dotnet.mjs`, `vite.config.ts` | `ListenConfigurationTests` (18 حالة) | مكتمل | PR #7 / `d85a03c` |
| WIN-ARCH | توحيد تطبيق Windows عبر WPF + WebView2 لواجهة React نفسها | `NotaryPro.Desktop`, `App.xaml.cs`, `MainWindow.xaml` | قبول WebView2 offline، session/lock، backup/restore، وعدم ازدواج runtime | مفتوح — فجوة معمارية مؤكدة | Linear YOU-107 / M11 |
| SEC-02 | اختبارات Origin/CSRF/الجلسات/مقاومة التخمين | `Hosting/OriginGuard.cs` + `Hosting/ProxyTrustConfiguration.cs` + `OriginGuardTests` + `SessionSecurityTests` | اختبارات أصل ووكيل حلقة محلية وجلسات؛ القبول الكامل للنظام والمراجعة المستقلة مفتوحان | جزئي | PR #9 و#16 + متابعة الوكيل |
| SEC-02c | مصادقة قفل مساحة العمل وعدم الإيحاء بالقفل عند الفشل | `Program.cs`, `WorkspaceVaultManager`, `App.tsx` | HTTP فعلي ببيانات اصطناعية، رمز قديم/منتهي، اختبار الواجهة؛ مراجعة مستقلة مطلوبة | مدمج (PR #19)؛ القبول مفتوح | PR #19 / `39e52c6` |
| SEC-02d | إعادة التحقق من الجلسة المحمية داخل بوابة دورة الحياة | `SessionBoundWorkspace` و`WorkspaceVaultManager` ومرشح `/api` | إعادة إنتاج حتمية وتحقق HTTP وCI؛ مراجعة بقية دورة الحياة ومراجعة مستقلة مفتوحتان | قيد المراجعة | PR #19 / [Issue #20](https://github.com/younestech31/SDC-OPN/issues/20) |
| SEC-02e | حماية عمل استجابة دورة الحياة وتدقيق إعادة المفتاح من الاستبدال المتزامن | `WorkspaceVaultManager`, `Program.cs` | إعادة إنتاج اصطناعية، تسلسل وقفل وإلغاء وHTTP؛ مراجعة مستقلة وسباق HTTP والتسليم مفتوحة | قيد المراجعة | PR #19 / [Issue #22](https://github.com/younestech31/SDC-OPN/issues/22) |
| SEC-02f | عدم تطبيق ردود طلبات محمية متأخرة بعد تغيير جلسة الواجهة | `src/api/client.ts`, `App.tsx` | رد JSON وblob مؤجلان وواجهة jsdom؛ دورة الحياة ونوافذ جدولة المستهلك والمتصفح والمراجعة مفتوحة | قيد المراجعة | PR #19 / [Issue #25](https://github.com/younestech31/SDC-OPN/issues/25) |
| SEC-02g | كشف انحراف مسارات API العامة والمحميّة عن جرد SEC-02 | `Program.cs`, `docs/SEC-02-ROUTE-INVENTORY.md`, `ProtectedRouteInventoryTests.cs` | إثبات مجموعة `/api` المحمية مرة واحدة؛ تعداد 60 route محمياً (15 GET/43 POST/2 DELETE)، و7 مسارات عامة/دورة حياة (2 GET/5 POST)، ومقارنة جميعها بالوثيقة داخل CI | PR #35 مدمج؛ CI #48108235005 ناجح 3/3؛ drift guard ساكن لا يمثل اختبار مصادقة HTTP شاملاً | PR #35 |
| SEC-02h | عدم تصدير أغلفة تشغيل الخزينة التي لا تتحقق من جلسة HTTP كواجهات عامة | `WorkspaceVaultManager.cs`, `WorkspaceVaultApiVisibilityTests.cs` | خمس واجهات compatibility أصبحت internal؛ اختبار انعكاسي يمنع رجوعها إلى public؛ واجهات session-bound تبقى المسار التشغيلي لـHTTP | PR #37 مدمج؛ CI #48110472422 ناجح 3/3 | PR #37 |
| SEC-02i | تغطية مصادقة Kestrel لمسارات GET المحمية كافة | `SessionLockHttpTests.cs` | لكل أنماط GET الـ15: missing/forged =>401؛ valid token يعبر البوابة إلى handler والنتيجة المتوقعة | PR #41 مدمج؛ لا يغطي POST handlers على نطاق شامل؛ مسارا DELETE لهما اختبارات missing/forged/valid في PR #38، ولا يغطي browser/WebView2 | PR #41 |
| SEC-02j | توسيع اختبارات Kestrel لمجموعة POST الإشعارات وoffice-profile | `SessionLockHttpTests.cs` | #43: office-profile والإشعارات missing/forged/valid؛ #48: missing/forged لكل POST المحمية الـ43؛ #55: valid-token gate لكل POST الـ43 (لا يثبت نجاح business handler) | المصادقة على مستوى البوابة مغطاة؛ browser/WebView2 وpositive workflow لكل handler حسب المخاطر والمراجعة المستقلة مفتوحة | PR #43/#48/#55 |
| SEC-05 | موثوقية التصدير والاستعادة: سلامة الملف، الأحجام، endpoint، الانقطاع والوسيط الخارجي | `SqliteBackupRestoreService`, `WorkspaceVaultManager`, `LargeBackupRestoreHttpRoundTripTests`, `BackupInterruptionAndFilesystemTests`, `BackupResourceMeasurementTests` | #52 SQLCipher round-trip محلي ~60 MiB؛ #53 chunked 413؛ #56 interruption/filesystem/resource؛ #63 HTTP restore ~60 MiB ومرفقات؛ #66 binary export عبر Kestrel مع الحجم وSHA-256 وإعادة فتح SQLCipher/ integrity_check/attachment count | جزئي: قياس الذاكرة/الزمن، انقطاع فعلي، filesystem فعلي Windows، USB وclean install والقبول المستقل مفتوحة | PR #52/#53/#56/#63/#66؛ YOU-103/96 |
| SEC-06 | نظام المرفقات — الخلفية (تخزين مشفّر/تحقق/ربط/نسخ تلقائي) | `attachments` v20 + `AttachmentValidator` + endpoints | `AttachmentSystemTests` + اختبارات مخطط v20 | مكتمل (خلفية) | PR #10 |
| SEC-06b | واجهة رفع/تنزيل المرفقات (وحدة الملفات — لوحات بقية الوحدات تالية) | `AttachmentPanel.tsx` + client | 5 حقائق vitest | مكتمل (واجهة الملفات) | PR #11 / `ec19fb9` |
| SEC-08 | فحص تسرّب عبارات ومحتوى في عينة نسخة مشفرة | `SqliteBackupRestoreService` | فحص بايتات اصطناعية محدودة، ليس برهاناً شاملاً | جزئي | PR #9 / `a5cb0af` |
| SEC-03 / SEC-04 / SEC-07 / SEC-09 | إعادة المفتاح والانقطاع وثبات التدقيق وعدم تسريب الأخطاء | `VaultRekeySecurityTests`, `AuditOutcomeTests`, `ApiExceptionMiddlewareTests` | عينات محدودة؛ إلغاء/تعطل وSHM والتدقيق الذري والسجلات الكاملة مفتوحة | جزئي | PR #12، #15، #17، #18 |
| FIN-R01 | مراجعة الثوابت FIN-01..17 وربط أدلة التنفيذ والاختبار والفجوات | `docs/FINANCIAL-TRACEABILITY.md`; `tests/NotaryPro.Domain.Tests/Acceptance/FinR01CrossWorkflowRegressionTests.cs`; اختبارات Infrastructure/Acceptance وReact المساندة | E2E مالي + اختبارات منفصلة للحسابين والتخصيص والوديعة والشيكات والمطابقة وMoney؛ #51 يضيف عزل تقرير OPN/SDC وثبات مبلغ أصل الوديعة | جزئي — FIN-04 وFIN-15 لهما اختبارات رجوع صريحة؛ قرار FIN-10 عبر العمليات، اعتماد المكتب والمراجعة المستقلة ما زالت مطلوبة | YOU-108 / M12 |
| FIN-R02 | فحص التكرار على كامل سجل الحساب في مسار تسجيل Web | `TreasuryOperationGuard`, مستودع الخزينة | اختبار ما بعد 500 وUnicode والفارغ والحالات والحسابين؛ ضمان عابر للعمليات والأداء مفتوحان | قيد التنفيذ | PR #19 / `ce35042` |
| FIN-R03 | أرصدة حركات الخزينة المعروضة تشمل التاريخ الأقدم | `WorkspaceSnapshotBuilder`, مستودع الخزينة | اختبار حسابين وتساوي الطوابع وحركة معلقة؛ تزامن الكاتب المستقل مفتوح | قيد التنفيذ | PR #19 / `b2bed0d` |
| FIN-R04 | ملخصات كشوف المطابقة تشمل كامل الفترة لا نافذة العرض | `WorkspaceSnapshotBuilder`, مستودع المطابقة | اختبار كشف قديم للحسابين مع قيود مرحلة ومعلقة وربط؛ أداء التاريخ الكبير مفتوح | قيد التنفيذ | PR #19 / `e998264` |
| FIN-R05 | البحث والتصفية والترقيم على كامل تاريخ حساب الخزينة دون الاعتماد على نافذة أحدث 500 حركة | `ITreasuryLedgerRepository.QueryAsync`, `GET /api/ledger/entries`, `LedgerAndReconciliationSection`, `ReportsSection` | تنفيذ البحث بالمرجع والحالة والاتجاه والمبلغ والتاريخ، وترقيم 50 افتراضياً/200 حداً أقصى، totals كاملة، واختبارات تغطي سجلاً أقدم من نافذة 500؛ مراجعة overflow رقم الصفحة تمت (إزاحة `long` وصفحة تتجاوز النهاية = فارغة)؛ حدود الأداء على قواعد كبيرة لازمة | مكتمل ومُدمج في PR #30؛ قياس الأداء على قواعد كبيرة متابعة YOU-109 | `517da582` / PR #30 |
| SEC-05d | حدود أحجام التصدير والاستعادة وتوافق HTTP | `RequestBodySizeLimitMiddleware`, `WorkspaceVaultManager`, `SqliteOfficeDatabase` | حد عام 40 MiB، مرفقات 36 MiB، restore 90 MiB؛ API export 64 MiB؛ #39 Content-Length، #44/#49 chunked، #52 local round-trip، #53 Windows chunked، #63 HTTP restore، #66 binary streamed export مع Content-Length وSHA-256 | المتبقي قياس ذاكرة/زمن وقطع الاتصال/القبول الميداني/USB وWindows clean install | PR #32/#39/#44/#46/#49/#52/#53/#63/#66 |
| SEC-05e | منع اختيار ملف استعادة سابق نتيجة اكتمال قراءة متأخرة | `BackupRestoreModal`, `PassphraseModal` | اختبارات jsdom لترتيب القراءات والإلغاء والفشل والبايتات المرسلة؛ اختبار متصفح/Windows الفعلي مفتوح | قيد التنفيذ | PR #19 / `ea59c55` |
| SEC-05f | تحرير بوابة الاستعادة عند فشل حذف الرفع المؤقت | `WorkspaceVaultManager` | حقن فشل الحذف قبل الاستبدال وبعده على Linux وWindows؛ اختبار النظام الفعلي وسياسة تنظيف الملفات والمراجعة مفتوحة | قيد المراجعة | PR #19 / [Issue #23](https://github.com/younestech31/SDC-OPN/issues/23) |
| SEC-05g | التعامل المتحفظ مع نتيجة استعادة غير مؤكدة في الواجهة | `App.tsx`, `PassphraseModal`, `BackupRestoreModal`, `client.ts` | اختبار رفض اصطناعي واستجابة 2xx ناقصة؛ متصفح فعلي وشبكة ومراجعة مستقلة مفتوحة | قيد المراجعة | PR #19 / [Issue #24](https://github.com/younestech31/SDC-OPN/issues/24) |
| SEC-05h | رفض ملف restore أكبر من الحد قبل قراءته إلى الذاكرة في الواجهة | `BackupRestoreModal.tsx`, `PassphraseModal.tsx`, `backupLimits.ts` | حالات >64 MiB ترفض قبل FileReader، والحد المطابق/اختبارات السباق في الشاشتين | PR #46 مدمج؛ حارس عميل فقط، تحقق الخادم واختبار endpoint round-trip مستقلان | PR #46 / `e088cc8` |
| WIN-01..05 | قبول ويندوز: جهاز نظيف، مثبّت، WebView2، ترقيات، سيناريو كامل | `NotaryPro.Desktop`, `scripts` | قائمة §TEST-STRATEGY-6 | مفتوح | `quality/windows-acceptance` |

### P1 — محرك الوثائق

| ID | الوصف | اختبارات القبول | الحالة | الفرع المقترح |
| --- | --- | --- | --- | --- |
| DOC-01 | Spike QuestPDF (عربي/RTL/جداول/خطوط/ترقيم/رخصة) | تجربة معزولة (`QuestPdfSpikeTests`, `DOC-01-QUESTPDF-SPIKE.md`)؛ المراجعة القانونية/التجارية للترخيص تبقى بوابة توزيع | منجز تقنياً (اعتماد الترخيص للتوزيع مفتوح) | `feature/questpdf-foundation` |
| DOC-02 | تأسيس `DocumentGenerationService` + `QuestPdfDocumentRenderer` + `DocumentValidator` | توليد PDF دون اتصال مع الخطوط المضمّنة وفصل البيانات وبوابات التحقق (`DocumentEngineAndArchiveTests`) | مكتمل (تحقق محلي) | `feature/questpdf-foundation` |
| DOC-03 | محرّر قوالب مكوّنات مقنّن AST + إصدارات (`Draft`/`Approved`/`Retired`) بدون HTML مفتوح | فحص allowlist ورفض XSS واعتماد وتقاعد الإصدارات في واجهة وخلفية (`DocumentEngineAndArchiveTests`) | مكتمل (تحقق محلي) | `feature/document-template-designer` |
| DOC-04 | أرشفة الصادرين (`issued_documents`, `document_events` v21): PDF + SHA-256 + لقطة + تصحيحات مرتبطة | عدم التكرار، محفّزات الثبات SQLite، سلسلة التصحيح، والنسخ الاحتياطي/الاستعادة | مكتمل (تحقق محلي) | `feature/issued-document-archive` |
| DOC-05 | تفعيل القوالب الـ6 الرسمية في QuestPDF مع التوافق البصري والاتجاهي A4/A5 | معاينة وإصدار القوالب الستة وتعدد الصفحات وA5 عرضي (`DocumentEngineAndArchiveTests`) | مكتمل (تحقق محلي) | `feature/document-migration-v19` |
| DOC-06 | إيقاف DOCX والطباعة كمسار إصدار + حذف `DocumentTemplateRenderer` و`MinimalDocxWriter` | استبدال `DocumentStudioSection` بمسار PDF وإرجاع `410 Gone` على `/api/templates/{id}/render` | مكتمل (تحقق محلي) | `feature/document-migration-v19` |
| DOC-07 | اختبارات PDF والشبكة والترقية للوثائق (`DocumentEngineAndArchiveTests`, `SqliteSchemaMigrationTests`) | اختبار وحدة + SQLite v21 + Kestrel HTTP + UI Vitest | مكتمل (تحقق محلي) | `quality/document-pdf-validation` |

| PERF-02 | قياس الأداء الفعلي وPagination والبحث الخادمي | `WorkspaceSnapshotBuilder`, API contracts, React list sections | P50/P95 + payload على 0/1k/10k؛ pagination cursor لا يكرر/يسقط؛ لا تراجع مالي | مفتوح | Linear YOU-109 / M13 |

### P2 — التجربة والجودة

| ID | الوصف | الحالة |
| --- | --- | --- |
| UXQ-01 | تدقيق جرس الإشعارات (شروط، تكرار، اختفاء عند زوال السبب) — كان `UX-01` | جزئي: توقيت إشعار التحقق في PR #13 |
| UXQ-02 | تدقيق Toast (نجاح كاذب، قراءة الأخطاء، تكرار، نص حساس) — كان `UX-02` | مفتوح |
| UXQ-03 | RTL/تأكيدات/منع نقر مزدوج/حالات حفظ/حماية نماذج — كان `UX-03` | جزئي: RTL في PR #2 و#26؛ منع النقر المزدوج في PR #27 |
| QA-01 | سياسة الاختبار الكامل قبل الدمج موثّقة في CI | جزئي (CI موجود — تُوثَّق بوابة الدمج) |
| REL-01 | مراجعة نهائية + جاهزية إصدار (قائمة §14 من الخطة) | مفتوح |

## ج. مهام خطة الواجهة (UX-*) — المصدر: `docs/UI-UX-RESEARCH-PLAN.md`

المعرّفات هنا تطابق الخطة حرفياً؛ التفاصيل ومعايير القبول هناك. لا تُكرَّر المهمة تحت معرّف ثانٍ.

| ID | الأولوية | الوصف المختصر | الملفات | الاختبارات | الحالة | PR |
| --- | --- | --- | --- | --- | --- | --- |
| UX-01 | P0 | قاموس الحالات وselectors المؤشرات | `src/utils/workspaceIndicators.ts` | `workspace-indicators.test.ts` (4) | مكتمل | #27 / `58e0aee` |
| UX-02 | P0 | بطاقات KPI القابلة للنقر والتنقل المفلتر | `src/App.tsx` | `treasury-kpi-navigation.test.tsx` (3)، `worklist-kpi-navigation.test.tsx` (6) | مكتمل | #27 / `58e0aee` |
| UX-03 | P0 | منظومة المكونات المشتركة | `src/components/ui.tsx` | `shared-ui-components.test.tsx` (5) | الأساس مدمج في PR #28؛ الهجرة تدريجية | PR #28 |
| UX-04 | P0 | معالجة العمليات + حارس المدخلات غير المحفوظة | `UnsavedWorkContext.tsx`, `UnsavedChangesDialog.tsx`, `useDirtyForm.ts`, `App.tsx` | `unsaved-form-guard.test.tsx` (4) + اختبارات التزامن والنتيجة غير المؤكدة | جزئي — مدمج PR #27/#28؛ لا حفظ مسودة ولا تغطية لكل النوافذ | PR #27/#28 |
| UX-05 | P0 | مركز الشيكات: سجل الأحداث والانتقالات المسموحة | `ChequesSection.tsx` | `cheque-lifecycle*.test.*` (12) | مكتمل | #27 / `58e0aee` |
| UX-06 | P1 | إعادة تنظيم الودائع ودفعات المرقين | `DepositsAndPromoterSection.tsx` | قائم + اختبارات الأهلية | التالي (لم يبدأ) | — |
| UX-07 | P1 | مطابقة ثنائية اللوحة دون تجاوز | `LedgerAndReconciliationSection.tsx`, `ReportsSection.tsx` | — | مفتوح | — |
| UX-08 | P1 | لوحة أوامر وبحث شامل | `App.tsx` | — | مفتوح | — |
| UX-09 | P1 | الإعداد الأولي وحالات الفراغ؛ فصل UAT | `App.tsx`, `SettingsSecuritySection.tsx` | تغطية جزئية عبر `ConfirmDialog` (يدوي) | جزئي — تأكيد صريح مدمج PR #28؛ فصل التهيئة عن UAT مفتوح | PR #28 |
| UX-10 | P1 | وصول: تسميات، حصر تركيز، لوحة مفاتيح | `useDialogFocus.ts`, `ui.tsx` | `backup-dialog-accessibility.test.tsx` | جزئي | #27 + الفرع الحالي |
| UX-11 | P2 | كثافة/تجاوب/أداء | — | — | مفتوح | — |
| UX-DEP-01 | P1 | ضمانات الوديعة الضريبية في الواجهة | `DepositsAndPromoterSection.tsx` | مرجع الخطة §8 | مفتوح | — |
| UX-PROM-01 | P1 | دفعة مرقٍ مجمّعة في الواجهة | `DepositsAndPromoterSection.tsx` | مرجع الخطة §8 | مفتوح | — |
| UX-USR-01 | P1 | اختبار استخدام عملي قبل/بعد | — | — | مفتوح | — |
| UX-DOC-01 | P2 | استوديو الوثائق (مسار مستقل) | `DocumentStudioSection.tsx` | — | مفتوح | — |

**قاعدة الحالة:** «جزئي» تعني أن جزءاً محدداً منفذ ومختبَر، ولا تعني إغلاق المهمة أو قبولها من المستخدم.


### تحديث التتبع — PR #42–#46 (8 ديسمبر 2026)

- PR #42 (`2d1b0a0`) مزامن الوثائق عند PR #41؛ أصبح مرجعه متقادماً بعد #44–#46.
- PR #43 (`834f84d`) زاد تغطية Kestrel المصادقية لـoffice-profile وثلاثة POST إشعارات. لا تُحوّل بقية POST تلقائياً إلى مكتملة.
- PR #44 (`ea2bbcb`) أرسل جسم JSON chunked حقيقياً لمسار المرفقات وتحقق من 413 عند تجاوز 36 MiB ببایت واحد.
- PR #45 (`c33a40b`) عطل synthetic UAT seed خارج Development ويشترط opt-in صريحاً داخله.
- PR #46 (`e088cc85c6f431de64bf8ddcc426010f3d2e58c7`) وضع حارساً للملفات الأكبر من 64 MiB قبل القراءة في الواجهة. CI الحالي [#48161994480](https://github.com/younestech31/SDC-OPN/actions/runs/48161994480) أخضر 3/3.


| SEC-02k | رفض الجلسة المفقودة والمزورة على جميع POST المحمية الـ43 عبر Kestrel | `SessionLockHttpTests.cs` | لكل path: missing token =>401 وforged token =>401؛ لا يصل الاختبار إلى handler ولا يختبر valid-path لجميع endpoints | PR #48 مدمج؛ CI 3/3؛ valid-path مكتمل منذ #55 وexpiry منذ #57، تبقى browser/WebView2 | PR #48 / `f60d9e3` |
| SEC-02l | إثبات انتهاء الجلسة عبر predicate المرشح ونافذة التمرير واختبار Kestrel حقيقي | `SessionLifetimeConfiguration.cs`, `SessionLifetimeConfigurationTests.cs`, `SessionExpiryPolicyTests.cs`, `SessionExpiryHttpTests.cs` | `COMPTA_SESSION_TTL` قابل للضبط بافتراضي8 ساعات وفشل إقلاع على قيمة فاسدة؛ الجلسة المنتهية تُرفض عند حدّها ويظهر `isUnlocked=false`؛ استخدام نشط يجديد المهلة؛ unlock يبدّل الرمز ويبقى القديم مرفوضاً | PR #57؛ CI أخضر 3/3 على `f415786` ([48295692268](https://github.com/younestech31/SDC-OPN/actions/runs/48295692268))؛ تبقى browser/WebView2 والمراجعة المستقلة | PR #57 |

### تحديث M12 / FIN-R01 — 8 ديسمبر 2026

لا تسجل حزمة `FinR01CrossWorkflowRegressionTests` على أنها وحدها تغطي جميع FIN-01..17؛ تحتوي اختبارين عاليي المستوى (E2E وMoney boundaries)، بينما الأدلة موزعة أيضاً على اختبارات MVP وInfrastructure وWeb وReact. PR #51 أضاف اختباراً سلبياً لتقارير OPN/SDC واختبار SQL مباشراً يمنع تعديل `original_amount_centimes` بعد ربط مصدر قبض SDC. تبقى حدود FIN-10 العابرة للعمليات، اعتماد المكتب في YOU-72، والمراجعة المالية/التشغيلية المستقلة في YOU-108 مفتوحة.


### تحديث M9 — PR #49

اختبار Kestrel يرسل جسم restore حجمه 90 MiB + 1 باستخدام HTTP/1.1 chunked دون Content-Length ويتوقع 413. يثبت هذا تطبيق الحد الفعلي للجسم، ولا يثبت استعادة نسخة سليمة بحجم 64 MiB أو streaming/USB/Windows failure acceptance.


### تحديث M8 / PR #50 — 8 ديسمبر 2026

تم دمج PR #50 (commit `1243fb65`) لإضافة مصفوفة FIN-01..17 وتصحيح تتبع FIN-R01؛ هو تغيير وثائقي فقط. آخر تغيير على سلوك التطبيق PR #46. CI للـPR #50 [48170641905](https://github.com/younestech31/SDC-OPN/actions/runs/48170641905) ناجح 3/3، وCI على main بعد الدمج [48172591351](https://github.com/younestech31/SDC-OPN/actions/runs/48172591351) كان جارياً. لا تُسجل M12 مكتملة بسبب إضافة المصفوفة؛ الأدلة والفجوات موضحة في `docs/FINANCIAL-TRACEABILITY.md`.


### تحديث PR #51 — FIN-04 وFIN-15

- `reports-account-isolation.test.tsx`: يفتح تقرير OPN ويثبت غياب مرجع/إثبات SDC، ثم يفتح تقرير SDC ويثبت العكس.
- `OfficeDepositTests.SdcDeposit_RequiresExactPostedReceipt_AndPreventsReceiptReuse`: يحاول تحديث `original_amount_centimes` مباشرة في SQLite للوديعة المرتبطة بمصدر قبض؛ المحفز يرفض التغيير ويعاد التحقق من بقاء القيمة الأصلية.
- PR #51 مدمج وCI [48172527136](https://github.com/younestech31/SDC-OPN/actions/runs/48172527136) ناجح 3/3. هذان اختباران تقنيان؛ لا يحلان محل قبول المكتب للتقارير والإجراءات المالية.
### تحديث M9 — PR #56 — 9 ديسمبر 2026

- `BackupInterruptionAndFilesystemTests.cs`: بقايا `.partial`/`.restore-partial` وجانبياتها من عملية منتهية تبقى بائتة ولا تعترض نسخاً أو استعادة لاحقة (تخطيط `media/` ← `workspace/`)؛ قفل الوجهة أو المصدر بـ `FileShare.None` يفشل الاستعادة بـ `IOException` دون تغيير بايتات الوجهة أو إنشاء staging أو swap مسبق (Windows sharing violation وLinux flock معاً)؛ WAL sidecar مزروع يوقف الاستعادة برسالة "WAL sidecar" مع بقاء الملفين سليمين؛ رفض overwrite للنسخ الاحتياطي وإلغاء التوكن المسبق يتركان البوابة صالحين للاستخدام التالي.
- `BackupResourceMeasurementTests.cs`: جولة ~32 MiB (مرفقتان 16 MiB) من وسائط افتراضية إلى وجهة موجودة مسبقاً؛ حصيلة ما بعد الاستعادة تشمل `office.db.pre-restore-*.db` ببايتات أصلية ما زالت تفتح، ولا staging ولا جانبيات على الأرشيف؛ تخصيص GC لكل مرحلة يبقى أقل من حجم الأرشيف (نسخ الملف كاملاً في الذاكرة لا يجتاز هذا الحد)، والقياسات الفعلية مطبوعة في سجل CI عبر سلسلة قياس `DisableParallelization`.
- CI أخضر 3/3 على `54eb3b9` ([48280674379](https://github.com/younestech31/SDC-OPN/actions/runs/48280674379)). المتبقي لـ M9: streaming لتصدير القاعدة، اختبار USB فعلي، وقبول جهاز نظيف/Windows (M16).


### تحديث M9 — PR #63 (10 ديسمبر 2026)

دمج PR #63 اختبار HTTP تكاملياً فعلياً لـ`POST /api/backup/restore` بملف SQLCipher اصطناعي قرب 60 MiB، ثم تنزيل المرفقات من endpoint محمي والتحقق من الحجم وSHA-256. اجتاز CI الخاص بالـPR 3/3؛ تشغيل main بعد الدمج [#48647014151](https://github.com/younestech31/SDC-OPN/actions/runs/48647014151) ناجح 3/3. كان streaming للتصدير وUSB والانقطاع الفعلي وWindows clean install مفتوحاً **في وقت PR #63**؛ نفّذ PR #66 لاحقاً التصدير الثنائي. تبقى USB والانقطاع الفعلي وWindows clean install والقبول المستقل مفتوحة.


### SEC-07 — PR #65 (10 ديسمبر 2026)

يضيف PR #65 اختباراً لوسيط API بعد بدء الاستجابة، ويثبت الحفاظ على الجسم الجزئي وإعادة رمي الاستثناء وعدم كشف تفاصيل حساسة. CI [#48652857952](https://github.com/younestech31/SDC-OPN/actions/runs/48652857952) ناجح 3/3. لا يثبت هذا الاختبار تغطية end-to-end لكل مسارات HTTP؛ تبقى مراجعة audit والرسائل والأخطاء والذرية مستقلة ومفتوحة.


### SEC-05 — PR #66 (10 ديسمبر 2026)

دُمج التصدير الثنائي المتدفق؛ لم يعد endpoint ينشئ JSON/Base64. الاختبار الفعلي لـKestrel يثبت Content-Type وContent-Length والحجم وSHA-256، ثم يفتح الملف بعميل SQLCipher read-only ويفحص integrity ووجود المرفقات. CI الخاص بالـPR [#48657147618](https://github.com/younestech31/SDC-OPN/actions/runs/48657147618) ناجح 3/3؛ CI بعد الدمج [#48658963015](https://github.com/younestech31/SDC-OPN/actions/runs/48658963015) كان جارياً عند التحديث. لا تغلق SEC-05: القياسات والانقطاع الفعلي وUSB وWindows clean install والقبول المستقل مفتوحة.


### تحديث M8 — PR #68 (11 ديسمبر 2026)

PR #68 يزامن المراجع الثمانية بعد PR #66، وهو دمج وثائقي فقط. رأس main `b911bcd09336a6100d82b3c3fd64ccb74a5bdeb0`؛ خط الأساس البرمجي/الاختباري `fc90c728a56e0fc4d009a6b6a0d6f3464ed7ae32`؛ Schema v21 و62 PR مدمجة. CI للـPR #68 [#48662604607](https://github.com/younestech31/SDC-OPN/actions/runs/48662604607) ناجح 3/3؛ CI main بعد الدمج [#48682818698](https://github.com/younestech31/SDC-OPN/actions/runs/48682818698) قيد التنفيذ. لا تُغلق YOU-117 قبل نجاحه وفحص المراجع الحالية.