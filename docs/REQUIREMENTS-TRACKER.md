# سجل المتطلبات — SDC-OPN

> سجل التتبع الإلزامي (المرحلة 1.3): معرف فريد · أولوية · وصف · ملفات · اختبارات · حالة · PR/التزام.
> **لا يُسجَّل «مكتمل» بكتابة الكود وحدها.** التواريخ: 5 ديسمبر 2026.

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
| DOCST-02 | P2 | معاينة A4/A5 + طباعة + DOCX انتقالي (يُزال لاحقًا) | `MinimalDocxWriter` | صلاحية ZIP | مكتمل (انتقالي) | PR #4 / `ef3cff6` |
| TOAST-01 | P1 | إشعارات تفاعلية: مخزن + مضيف + ربط API تلقائي | `toastStore.ts`, `ToastHost.tsx`, `client.ts` | 6 حقائق (13/13) | مكتمل | PR #5 / `2679d29` |
| DOC-ENG-01 | P0 | توثيق مواصفة محرك الوثائق وسياسة الترحيل | `docs/DOCUMENT-ENGINE.md` | — (توثيقي) | مكتمل | PR #6 |
| DOCS-01 | P0 | توحيد الوثائق: خط أساس + معمارية + أمن + ثوابت + استراتيجية + خريطة + متتبع | `docs/*.md` + README + implementation-status | مطابقة v19 مُتحقَّق | مكتمل | PR #6 |

## ب. المتطلبات المفتوحة (مرتبة بالأولوية)

### P0 — سلامة المشروع

| ID | الوصف | الملفات/الطبقات | اختبارات القبول | الحالة | الفرع المقترح |
| --- | --- | --- | --- | --- | --- |
| SEC-01 | ربط loopback افتراضي + وضع شبكي صريح موثّق | `Hosting/ListenConfiguration.cs`, `Program.cs`, `run-dotnet.mjs`, `vite.config.ts` | `ListenConfigurationTests` (18 حالة) | مكتمل | PR #7 / `d85a03c` |
| SEC-02 | اختبارات Origin/CSRF/الجلسات/مقاومة التخمين | `Hosting/OriginGuard.cs` + `OriginGuardTests` + `SessionSecurityTests` | 8 قواعد أصلية + حقائق جلسات | مكتمل | PR #9 / `a5cb0af` |
| SEC-05 | تحقق النسخ/الاستعادة: تلف، نقص، مخطط قديم، جهاز نظيف | `SqliteBackupRestoreService` | `BackupRestoreValidationTests` (10 سيناريوهات) — جهاز نظيف في WIN-* | مكتمل (جزئي) | PR #8 / `704dee8` |
| SEC-06 | نظام المرفقات — الخلفية (تخزين مشفّر/تحقق/ربط/نسخ تلقائي) | `attachments` v20 + `AttachmentValidator` + endpoints | `AttachmentSystemTests` + ك objs v20 | مكتمل (خلفية) | PR #10 |
| SEC-06b | واجهة رفع/تنزيل المرفقات (وحدة الملفات — لوحات بقية الوحدات تالية) | `AttachmentPanel.tsx` + client | 5 حقائق vitest | مكتمل (جدا) | PR #11 / `ec19fb9` |
| SEC-08 | إثبات خلو النسخة من مفاتيح/عبارات قابلة للاستخراج | `SqliteBackupRestoreService` | فحص بايتات النسخة | مكتمل | PR #9 / `a5cb0af` |
| FIN-R01 | حزمة تراجع مالية تكاملية عابرة للمسارات | `tests/Acceptance` | تغطية FIN-01..17 | مفتوح | `quality/financial-regression-suite` |
| WIN-01..05 | قبول ويندوز: جهاز نظيف، مثبّت، WebView2، ترقيات، سيناريو كامل | `NotaryPro.Desktop`, `scripts` | قائمة §TEST-STRATEGY-6 | مفتوح | `quality/windows-acceptance` |

### P1 — محرك الوثائق والقبول

| ID | الوصف | اختبارات القبول | الحالة | الفرع المقترح |
| --- | --- | --- | --- | --- |
| DOC-01 | Spike QuestPDF (عربي/RTL/جداول/خطوط/ترقيم/رخصة) | ملف PDF نموذجي مُتحقَّق منه بصريًا | مفتوح | `feature/questpdf-foundation` |
| DOC-02 | تأسيس `IDocumentGenerationService` + `QuestPdfRenderer` | بناء + اختبار توليد | مفتوح | `feature/questpdf-foundation` |
| DOC-03 | محرّر قوالب مكوّنات مقنّن + إصدارات (لا HTML مفتوح) | إصدار بلا تنفيذ برمجي | مفتوح | `feature/document-template-designer` |
| DOC-04 | أرشفة الصادرين: PDF + SHA-256 + لقطة + تدقيق + تصحيحات مرتبطة | بصمة + سلسلة تصحيح | مفتوح | `feature/issued-document-archive` |
| DOC-05 | نقل القوالب 6 إلى PDF تدريجيًا مع مقارنة | مطابقة بصرية+حسابية لكل قالب | مفتوح | `feature/document-migration-v19` |
| DOC-06 | إيقاف DOCX والطباعة كمسار إصدار + تنظيف الميت | لا زر DOCX نهائي | مفتوح | `feature/document-migration-v19` |
| DOC-07 | اختبارات PDF البصرية والحسابية (بيانات §TEST-STRATEGY-3) | قائمة التحقق كاملة | مفتوح | `quality/document-pdf-validation` |

### P2 — التجربة والجودة

| ID | الوصف | الحالة |
| --- | --- | --- |
| UX-01 | تدقيق جرس الإشعارات (شروط، تكرار، اختفاء عند زوال السبب) | مفتوح |
| UX-02 | تدقيق Toast (نجاح كاذب، قراءة الأخطاء، تكرار، نص حساس) | مفتوح |
| UX-03 | RTL/تأكيدات/منع نقر مزدوج/حالات حفظ/حماية نماذج | مفتوح |
| QA-01 | سياسة الاختبار الكامل قبل الدمج موثّقة في CI | جزئي (CI موجود — تُوثَّق بوابة الدمج) |
| REL-01 | مراجعة نهائية + جاهزية إصدار (قائمة §14 من الخطة) | مفتوح |
