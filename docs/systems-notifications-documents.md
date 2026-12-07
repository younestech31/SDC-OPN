# أنظمة الإشعارات وتوليد الوثائق — دليل النظام

> إضافة ما بعد ميثاق MVP (`docs/mvp-scope.md`) — تنفيذ محل بالكامل دون إنترنت،
> ضمن نفس قاعدة SQLCipher المشفرة (Schema **v19**).

---

## 1. نظام الإشعارات التشغيلية (Notification System)

### الهدف
جرس إشعارات عالمي في ترويسة التطبيق يعرض العمليات التي تستدعي تدخل المستخدم
فوراً، محسوبة **محلياً** من بيانات المساحة الحية — دون أي قناة بيانات خارجية.

### المخزن (`notifications` — schema v19)
| العمود | الوصف |
|---|---|
| `id` | مفتاح أساسي GUID |
| `kind` | نوع القاعدة (مثال: `treasury.negative.SDC`) |
| `severity` | `Info` \| `Warning` \| `Critical` (CHECK) |
| `title` / `body` | نص عربي جاهز للعرض |
| `entity_type` / `entity_id` | الكيان المعني (للتتبع) |
| `dedupe_key` | **UNIQUE** — مفتاح التفرد `kind:entityId` |
| `created_at_utc_unix_ms` | وقت الإنشاء (محسوب عند أول ظهور) |
| `read_at_utc_unix_ms` | حالة القراءة (NULL = غير مقروء) |
| `due_on` | تاريخ استحقاق اختياري |

ضمانات قاعدة البيانات:
- فهرس جزئي على غير المقروء (`WHERE read_at IS NULL`).
- **محفّز `TR_notifications_identity_immutable`**: الهوية ومفتاح التفرد وزمن
  الإنشاء غير قابلة للتعديل — فقط العرض وحالة القراءة.
- الحذف مسموح (لتنقية العناصر التي حلّ شرطها) مع الاحتفاظ بالمقروء 30 يوماً.

### محرك القواعد `NotificationEngine`
يُنفَّذ عند كل «تحديث» ويُعيد قائمة **الشرطية النشطة**، ثم
`INotificationRepository.ReconcileAsync` يوفقها مع المخزن:

1. **أرصدة الخزينة**: رصيد سالب → `Critical`؛ رصيد موجب أقل من 5 000,00 دج → `Warning`.
2. **الودائع**: غير مسوّاة ≥ 7 أيام → `Warning`؛ موثّقة جبائياً ≥ 3 أيام (جاهزة للتسوية) → `Warning`.
3. **شيكات القروض الواردة**: بانتظار التحصيل → `Info`؛ متأخر عن تاريخها → `Warning`.
4. **دفعات المرقّين**: معتمدة بلا شيك صادر → `Warning`.
5. **شيكات المرقّين المفتوحة** (صادرة/مُسلّمة) → `Info`.
6. **شيكات تسوية الودائع المفتوحة** → `Info`.
7. **عمليات فاشلة في سجل التدقيق خلال 24 ساعة** → `Warning`.

semantics:
- **التكرار مستحيل**: `dedupe_key` فريد + upsert يحفظ `created_at` و`read_at`.
- **التحديث الحيّ**: عنصر لم يعد نشطاً ويُقرأ كغير مقروء → يُحذف؛ المقروء يبقى.
- الإشعارات **خارج** سجل التدقيق (فلتر `POST /api/notifications*` مستثناً) لأنها
  حالة واجهة وليست عملية مالية.

### الواجهة البرمجية
| Endpoint | الوصف |
|---|---|
| `GET /api/notifications?unreadOnly=&take=` | القائمة + عدد غير المقروء |
| `POST /api/notifications/refresh` | إعادة حساب القواعد + مواءمة + القائمة |
| `POST /api/notifications/{id}/read` | تعليم كمقروء |
| `POST /api/notifications/read-all` | تعليم الكل كمقروء |

### الواجهة الرسومية
`src/components/NotificationBell.tsx` — جرس في الترويسة مع:
شارة عدّاد غير المقروء، تدرّج لوني بالخطورة (حرج/تنبيه/معلومة)، قراءة بنقرة،
«تعليم الكل»، زر إعادة الحساب، وفرز (غير المقروء ← الخطورة ← الأحدث).

---

## 2. استوديو الوثائق (Document Studio)

### الهدف
توليد وثائق احترافية **قابلة للضبط**: قوالب عربية A4 قابلة للتحرير والمعاينة
والطباعة (PDF عبر المتصفح) و**تصدير DOCX** قابل للتعديل في Word — دون أي حزمة
NuGet خارجية.

### القوالب (`document_templates` — schema v19)
| العمود | الوصف |
|---|---|
| `code` | رمز فريد (لا يعتمد على حالة الأحرف) |
| `name` | الاسم العربي المعروض |
| `category` | `Statement` \| `Letter` \| `Report` \| `Notice` \| `Form` |
| `paper_size` | `A4` \| `A5` |
| `orientation` | `Portrait` \| `Landscape` |
| `body_html` | محتوى القالب (HTML مبسّط + متغيرات) |
| `is_active` | معطّل = لا يُولَّد منه |
| `version` | يزيد تلقائياً مع كل حفظ |

**6 قوالب مبذورة**: `client-statement`, `file-statement`, `treasury-statement`,
`balance-letter`, `promoter-report`, `deposit-notice`.

#### مخطط المكوّنات المقنّن وإصداراتها (`RegulatedTemplateSchema` — v21)
- استُبدل تحرير HTML المفتوح وتصدير DOCX (`MinimalDocxWriter` و`DocumentTemplateRenderer` محذوفان) بمخطط مكوّنات مقنّن (AST JSON: `Header`, `Paragraph`, `Field`, `Dataset` / `Table`, `List`, `Divider`, `SignatureBlock`, `Footer`) مع قوائم بيضاء للحقول ومجموعات البيانات ورفض أي `<script>` أو `<iframe>` أو معالجات حدث.
- كل قالب يحفظ إصداراته في `document_template_versions` بحالات `Draft` / `Approved` / `Retired` مع حماية الإصدارات المعتمدة بمحفّزات SQLite.

### سياقات البيانات (`DocumentContextBuilder`)
القالب **ينسّق فقط**؛ كل القيم (مبالغ مفصولة، تواريخ `dd/MM/yyyy`, تسميات عربية)
تُبنى في الخادم من البيانات الحيّة — مع ربط كل نوع وثيقة بسياقه المحدّد:

| السياق | الهدف | المحتوى |
|---|---|---|
| `client-statement` | زبون | قيود الدفتر + إجماليات |
| `balance-letter` | زبون | خطاب رصيد + إجماليات |
| `file-statement` | ملف | قيود الملف + إجماليات |
| `treasury-statement` | حساب OPN/SDC | قيود مرحلة + رصيد جارٍ |
| `promoter-report` | دفعة | بنود + بيانات الشيك |
| `deposit-notice` | وديعة | أصل/ضريبة/صافي + حالة |

ترويسة كل وثيقة: اسم المكتب والموثق والولاية والعنوان والرقم الجبائي من **إعدادات المكتب** (مطلوب للإصدار الرسمي عبر `DocumentValidator`).

### محرّك التوليد والأرشفة (`QuestPdfDocumentRenderer` + `DocumentGenerationService`)
- توليد PDF محلي دون اتصال عبر `QuestPDF 2026.9.2` وخطوط `IBM Plex Sans Arabic / Mono` المضمّنة (`OFL-1.1`).
- عزل BiDi (`\u2066...\u2069`)، مقاسات `A4`/`A5` طولي وعرضي، وتكرار رؤوس الجداول متعددة الصفحات.
- كل إصدار رسمي يحفظ في `issued_documents` كـ BLOB مع بصمة `SHA-256`، `data_snapshot_json`، `idempotency_key` فريد، وسلسلة تصحيحات مرتبطة (`Superseded` + `revises_document_id`) وسجل `document_events`.

### الواجهة البرمجية
| Endpoint | الوصف |
|---|---|
| `GET /api/documents/catalog` | كتالوج القوالب الـ6 والحقول المسموحة في AST |
| `GET /api/templates` و`GET/POST /api/templates/{id}/versions` و`POST /api/templates/versions/{versionId}/approve` | استعراض القوالب وإدارة مسودات AST واعتمادها |
| `POST /api/documents/preview` | معاينة PDF حية غير رسمية (`pdfBase64`) |
| `POST /api/documents/issue` | إصدار PDF رسمي ذري مع `idempotencyKey` وأرشفة |
| `GET /api/documents` و`GET /api/documents/{id}/pdf` و`GET /api/documents/{id}/events` | الأرشيف، تنزيل PDF الرسمي، وسجل الأحداث |
| `POST /api/documents/{id}/revise` | إصدار نسخة مصحّحة مرتبطة بالسابقة مع سبب إلزامي |
| `POST /api/templates/{id}/render` | متوقفة — تعيد `410 Gone` |

### الواجهة الرسومية — الوحدة الثامنة «الوثائق»
`src/components/sections/DocumentStudioSection.tsx`:
- مكتبة القوالب الستة + محرر AST مقنّن مع أزرار إدراج المكوّنات والحقول والبيانات وإدارة مسودات/اعتماد الإصدارات.
- اختيار نوع الوثيقة والهدف من لقطة المساحة.
- معاينة PDF رسمية/مسودة داخل `iframe` عبر Blob URL، إصدار رسمي غير قابل للتعديل مع `idempotencyKey`، وجدول أرشيف الصادرين مع تنزيل PDF وعرض الأحداث وإصدار تصحيح مرتبط.

---

## 3. الاختبارات

- `tests/NotaryPro.Domain.Tests/Acceptance/NotificationAndDocumentSystemTests.cs`: محرك الإشعارات الـ12 وبذر القوالب الستة وإصداراتها الأولية.
- `tests/NotaryPro.Domain.Tests/Documents/DocumentEngineAndArchiveTests.cs`: أمان AST، التوليد المضمّن لجميع الأنواع الستة، المقاسات وتعدد الصفحات، بوابات المدقّق، عدم التكرار، التصحيحات، محفّزات الثبات، النسخ/الاستعادة، واختبارات HTTP الكاملة متضمنة `410 Gone`.
- `tests/NotaryPro.Domain.Tests/Acceptance/FinR01CrossWorkflowRegressionTests.cs`: حزمة التراجع المالية العابرة للمسارات (`FIN-01..17`).
- `SqliteSchemaMigrationTests` مثبتة على المخطط **v21** (متضمنة جداول ومحفّزات الوثائق والمرفقات والترقيات).

---

## 4. حدود معروفة (مقصودة)

- قواعد الإشعارات ثابتة في الكود (`NotificationEngine`) — لا واجهة تحرير قواعد بعد.
- بصمة `SHA-256` تثبت تطابق ملف PDF ولا تغني عن التوقيع الرقمي بشهادة قانونية مستقلة.
- إشعارات الجلسة (اقتراب الانتهاء) مسؤولية العميل ولم تُربط بعد بالجرس.

---

## 5. الإشعارات التفاعلية (Interactive Toasts)

نظام مستقل **للواجهة فقط** (بدون خادم) يعطي تغذية راجعة فورية لأفعال المستخدم:
حفظ/حذف/اعتماد/أخطاء الأزرار — ولا يخلط بجرس الإشعارات التشغيلية (§1).

- **المخزن** `src/toast/toastStore.ts`: مخزّن خارج React (قابل للاختبار في Node):
  أنواع `success | error | warning | info`، حد أقصى **4** ظاهرة (الأقدم يسقط)،
  مدد افتراضية (نجاح/معطى 4s، تحذير 6s، خطأ 8s، `durationMs: 0` = لاصق)،
  **إيقاف العدّاد عند المرور** (يُرجّأ الانتهاء بمدة التوقف)، و`sweep` دوري.
- **المضيف** `src/components/ToastHost.tsx`: مثبّت أعلى الشاشة في المنتصف (آمن RTL)،
  أيقونة + عنوان + رسالة + زر إغلاق، `aria-live` (`alert` للأخطاء)، دخول متحرك CSS.
- **الربط التلقائي** في `src/api/client.ts` (`request`):
  - كل **mutation ناجح** (POST/PUT/DELETE) → toast نجاح بعنوان مشتق من الطرفية
    (`تم الحفظ/الحذف/التحديث/الاعتماد/الإصدار/إصدار التصحيح…`).
  - كل **فشل mutation** → `toast.error('تعذّرت العملية', رسالة الخادم)` ثم يُرمى الاستثناء
    كسابق (معالجات `onError` في الأقسام تعمل كما كانت).
  - **كتم** (`isSilentUrl`): `auth/init` و`auth/unlock` (النوافذ تعرض أخطاءها)،
    كل `/notifications` (الجرس يعرض نتيجته)، وطلب `/api/documents/preview` (معاينة PDF حية).
  - الاستعلامات GET صامتة دائمًا.
- **API برمجي** للأزرار: `toast.success/error/warning/info(title, message?)`.
- **الاختبارات** `src/__tests__/interactive-toasts.test.ts`: الطابور + حد 4،
  الانتهاء/التوقف-الترجيع، نجاح الحفظ والإصدار، عنوان الحذف، خطأ الخادم، وصمت GET/الجرس/`/api/documents/preview`/unlock.
