# محرك الوثائق — SDC-OPN

> الحالة الفعلية المنفّذة (المخطط **v21**): **الإصدار الرسمي للوثائق PDF محليًا فقط عبر QuestPDF**، مع أرشفة غير قابلة للتعديل، بصمة SHA-256، لقطة بيانات مجمدة، وسجل أحداث وتصحيحات مرتبطة.

## 1. البنية المنفّذة (المخطط v21)

| المكوّن | الموضع | الدور |
| --- | --- | --- |
| `RegulatedTemplateSchema` | `Web/Documents` | مخطط مكوّنات مقنّن (AST JSON) مع قوائم حقول وجداول مسموحة ورفض أي `<script>` أو `<iframe>` أو معالجات حدث/وسوم HTML غير آمنة |
| `DocumentContextBuilder` | `Web/Services` | 6 سياقات بيانات حية من الحسابات المفصولة والقيود المرحّلة (`client-statement`, `file-statement`, `treasury-statement`, `balance-letter`, `promoter-report`, `deposit-notice`) |
| `DocumentValidator` | `Web/Documents` | بوابة تحقق تمنع الإصدار الرسمي عند غياب ملف المكتب أو الحقول الإلزامية أو القالب المعتمد أو سبب التصحيح |
| `QuestPdfDocumentRenderer` | `Web/Documents` | توليد PDF محلي دون اتصال (`QuestPDF 2026.9.2`، `UseSystemFonts = false`) مع خطوط `IBM Plex Sans Arabic` و`IBM Plex Mono` (`OFL-1.1`) وعزل BiDi `\u2066...\u2069` |
| `DocumentGenerationService` | `Web/Documents` | تنسيق المعاينة (مسودة غير مؤرشفة)، الإصدار الذري مع `idempotencyKey`، وسلسلة التصحيحات المرتبطة |
| `SqliteDocumentArchiveRepository` | `Infrastructure/Persistence` | مستودع الإصدارات المعتمدة والوثائق الصادرة (`issued_documents`) والأحداث (`document_events`) |

### جداول المخطط v21 ومحفّزات الثبات

- `document_templates`: رؤوس القوالب الستة المزروعة (`A4`/`A5`، `Portrait`/`Landscape`).
- `document_template_versions`: إصدارات القوالب (`Draft` / `Approved` / `Retired`) بصيغة AST JSON مع محفّزات منع تعديل/حذف الإصدار المعتمد أو المستبعد (`TR_document_template_versions_*`).
- `issued_documents`: PDF محفوظ كـ `BLOB`، `size_bytes`، `sha256`، `data_snapshot_json`، `idempotency_key` فريد، الحالة (`Issued` / `Superseded`)، و`revises_document_id` + `revision_reason`، مع محفّزات SQLite تمنع الحذف أو أي تعديل باستثناء الانتقال الوحيد `Issued → Superseded`.
- `document_events`: سجل تدقيق append-only (`Issued`, `PdfDownloaded`, `Revised`, `TemplateVersionApproved`) مع محفّز يمنع الحذف (`TR_document_events_no_delete`).

## 2. الواجهة البرمجية وسير العمل

| الطرفية | الوظيفة |
| --- | --- |
| `GET /api/documents/catalog` | كتالوج أنواع الوثائق الستة والحقول والبيانات المسموحة في AST |
| `GET/POST /api/templates/{id}/versions` و`POST /api/templates/versions/{versionId}/approve` | استعراض وإنشاء مسودات AST واعتمادها (مع إحالة الإصدار المعتمد السابق إلى `Retired`) |
| `POST /api/documents/preview` | معاينة PDF حية بعلامة «مسودة معاينة غير رسمية» ودون أرشفة أو تعديل على الأرشيف |
| `POST /api/documents/issue` | إصدار PDF رسمي ذري غير قابل للتعديل مع التحقق الكامل ومفتاح عدم التكرار |
| `GET /api/documents` و`GET /api/documents/{id}/pdf` و`GET /api/documents/{id}/events` | عرض أرشيف الوثائق الصادرة، تنزيل بايتات PDF المؤرشفة وتسجيل `PdfDownloaded`، وعرض الأحداث |
| `POST /api/documents/{id}/revise` | إصدار وثيقة مصحّحة جديدة مرتبطة بالأصلية مع ترقية السابقة إلى `Superseded` وسبب إلزامي |
| `POST /api/templates/{id}/render` | **متوقفة (`410 Gone`)** بعد إزالة `DocumentTemplateRenderer` و`MinimalDocxWriter` واستبدالهما بمحرك PDF المؤرشف |

## 3. الإخراج والسلامة وحدود التحقق

- يستخدم المحرك خطوط العربية وRTL في QuestPDF باستخدام الخطوط المضمّنة `IBM Plex Sans Arabic` و`IBM Plex Mono` (`UseSystemFonts = false`).
- محاولة عزل التواريخ والمبالغ والمراجع المختلطة بعوازل Unicode ثنائية الاتجاه `\u2066...\u2069`.
- جداول متعددة الصفحات بترويسة متكررة، ترقيم صفحات (`صفحة X من Y`)، وحماية الصفوف والملخصات من القص (`ShowEntire`)، ومقاسات A4/A5 طولي وعرضي.
- **حدود قانونية وتشغيلية متبقية:** البصمة `SHA-256` تثبت سلامة البايتات وتطابقها وليست توقيعاً إلكترونياً مشفراً بمفتاح عمومي؛ ويلزم توثيق الأهلية القانونية لترخيص `QuestPDF Community` مقابل `Professional` واختبار حزمة النشر على جهاز Windows نظيف (`WIN-01..05`).

### DOC-RTL-01 — معالجة أولية، غير مكتملة

تحافظ معالجة العزل على العوازل الموجودة وتتابع معالجة المقاطع خارجها، بما فيها بعض الأسماء الفرنسية والمسافات غير القابلة للكسر في الأرقام. تُعرض القيم اللاتينية أو الرقمية المستقلة في الحقول وخلايا الجداول في سياق LTR؛ أما النصوص المختلطة فتبقى بحاجة إلى تحقق. اختبارات `DocumentBidiTests` تفحص النص والتصنيف فقط. ينشئ `DocumentVisualFixtureTests` كشفين اصطناعيين متعددَي الصفحات من المحرك الفعلي؛ يفحص `scripts/audit-rtl-fixture.py` ترتيب مبالغ محددة حسب موضع المحارف ويرسم الصفحات لعرضها في CI. الفحص لا يقارن الصور بمرجع بصري معتمد ولا يثبت اتصال الحروف أو ترتيب جميع النصوص والجداول. يجب مراجعة الصور وتوسيع الاختبارات على Windows وLinux قبل اعتبار دعم RTL مكتملاً أو دمج الإصلاح. لم يثبت أن العوازل مدعومة بصورة صحيحة في جميع إصدارات QuestPDF أو أدوات استخراج النص. لا توجد تغييرات على المخطط أو الوثائق المؤرشفة.

للتشغيل المحلي على جهاز مزود بـ .NET 10 وPython: اضبط `SDC_OPN_RTL_FIXTURES` إلى مجلد مؤقت، وشغّل اختبارات .NET؛ ثم ثبّت `pymupdf==1.26.7` في بيئة اختبار وشغّل `python scripts/audit-rtl-fixture.py <fixture-dir> <image-dir>`. لا تستخدم وثائق حقيقية كعينات CI أو ترفعها كأثر تشغيل.
