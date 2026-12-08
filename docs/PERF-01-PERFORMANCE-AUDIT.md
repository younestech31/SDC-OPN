# PERF-01 — تدقيق أداء SDC-OPN ومعالجة عنق الزجاجة في الوصول إلى البيانات

- **الحالة:** منفَّذ ومُتحقَّق منه بـ CI كامل (Windows + Linux .NET/SQLCipher + React) عند الالتزام `54e39f3`؛ لا يوجد بيان أداء رقمي زمني مُدَّعى قبل تشغيل قياس §4.
- **التاريخ:** 8 ديسمبر 2026
- **الفرع:** `arena/c9b22c17-sdc-opn` (من `main` عند `e2b3e72`)
- **النطاق:** أداء القراءة فقط. **لم يُغيَّر أي منطق مالي أو ضمان تشفير أو مخطط قاعدة بيانات** (`user_version` يبقى **21**).

## 1. المشكلة المُتحقَّق منها في الشيفرة

| # | العنق | الدليل في الشيفرة | الأثر |
| --- | --- | --- | --- |
| 1 | فتح اتصال SQLCipher جديد لكل استدعاء مستودع | `SqliteOfficeDatabase.WithContextAsync` كانت تفتح اتصالاً لكل عملية؛ `SqlCipherRuntimeGuard.CreateConnectionString` تستخدم `Pooling = false`؛ وكل فتح ينفّذ `sqlite3mc_version()` + `PRAGMA cipher` + `PRAGMA legacy` + `SELECT count(*) FROM sqlite_master` + `PRAGMA foreign_keys/recursive_triggers/synchronous` + `PRAGMA journal_mode = WAL` | حلقة مفتاح/تشفير لكل قراءة؛ بناء لقطة واحدة = عشرات عمليات الفتح المتتابعة |
| 2 | `WorkspaceSnapshotBuilder.BuildAsync` تنفّذ ~30 قراءة مستقلة | 33 استدعاء `await runtime.*` في الملف | تراكم التكلفة في (1) داخل الطلب الأساسي للدخول وكل عملية مالية |
| 3 | N+1 لأحداث شيكات التسوية داخل اللقطة | استدعاء `ListChequeEventsAsync` و`ListChequeBatchEventsAsync` داخل حلقة `foreach (var chSnap in settlementSnap.Cheques)` | استعلامان إضافيان لكل شيك تسوية في كل لقطة |
| 4 | جرس الإشعارات يعيد حساب كل القواعد عند كل تحميل | `NotificationBell` كان يستدعي `POST /api/notifications/refresh` عند التركيب، وهذا يشغّل `NotificationEngine` (أرصدة، ودائع، شيكات، مرقّون، سجل تدقيق) | عمل ثقيل متزامن مع تحميل مساحة العمل عند كل دخول/تحديث |

**ما لم يكن المشكلة:** .NET نفسه، أو SQLCipher، أو المعمارية. القياس المتاح على عنوان المعاينة السابق (302 من بوابة Google AI Studio) لا يقيس الخادم ولا يصلح دليلاً؛ لذلك لم يُبنَ عليه أي استنتاج.

## 2. ما تغيّر

### 2.1 اتصال مشترك واحد لكل نطاق قراءة/كتابة (P0)

`SqliteOfficeDatabase`:

- `WithContextAsync` (كل المستودعات) صارت تعمل على **اتصال مشترك واحد لكل نطاق** (`WithSharedConnectionAsync`) يُفتح مرة واحدة عند بداية النطاق ويُغلق عند نهايته، بدل اتصال جديد لكل استدعاء.
- **لا يُحتجز أي مقبض ملف أثناء الخمول**: الاتصال لا يعيش أبعد من النطاق، فلا يتعارض مع النسخ الاحتياطي أو الاستعادة أو إعادة المفتاح أو نقل الملفات. هذا شرط تشغيلي متحقَّق باختبار `ScopeConnection_IsClosedWhenTheScopeEnds`.
- **لم يُخفَّف أي تحقق أمني**: الاتصال المشترك نفسه يمر بـ`SqlCipherRuntimeGuard.OpenExistingEncryptedDatabase` (نفس فحص المكتبة والصيغة و`legacy=4` والتحقق من قاعدة موجودة). فقط عدد مرات إعادة الفحص يتقلص، لا وجوده.
- `Pooling = false` باقٍ كما هو، و`SqliteConnection.ClearAllPools()` باقٍ في مسارات القفل/الاستعادة/إعادة المفتاح.
- **السلامة البنيوية:** الاتصال المشترك لا يُستخدم إلا و`_gate` محتجز للطلب الخارجي بأكمله، فلا يستطيع طلبان استخدامه معاً. التداخل داخلياً مدعوم بـ`AsyncLocal<int>` (نطاقات متداخلة في نفس التدفق تُعيد استخدام النطاق الخارجي بدل الانتظار على البوابة → لا ذاتية القفل).
- **حدود معروفة:** نطاق قراءة طويل واحد (لقطة كاملة) يحجز البوابة طوال مدته؛ هذا **غير أسوأ من الوضع السابق** (القراءات الثلاثين كانت تحجز البوابة بالتتابع بنفس الطريقة) لكنه مطروح كبند متابعة لاحق إن ظهرت حاجة لتزامن أعلى.
- **التشخيص:** `OpenedQueryConnectionSites` يُسجّل عدد الاتصالات المفتوحة لكل مكوّن مستدعٍ، فيسمّي الاختبار الفاشل مصدره بدل مجرد رقم.

`WorkspaceSnapshotBuilder.BuildAsync` صارت تُنفّذ كل قراءاتها داخل نطاق اتصال مشترك واحد.

### 2.2 إزالة N+1 في اللقطة (P0)

- `IDepositSettlementRepository` يحصل على قراءتين كجماعتين:
  `ListAllChequeEventsByChequeAsync` و`ListAllChequeBatchEventsByChequeAsync` (استعلام واحد لكل جدول، مُجمَّع حسب الشيك).
- `WorkspaceSnapshotBuilder` يحمّل الخريطتين مرة واحدة ويستبدل استعلامين لكل شيك بنظرة قاموس.

### 2.3 تحميل الإشعارات دون إعادة حساب عند الدخول (P1)

- `NotificationBell` يقرأ القائمة المخزّنة عبر `GET /api/notifications` عند التركيب (قراءة خفيفة) بدل `POST /api/notifications/refresh` (حساب كل القواعد).
- يُعاد الحساب فقط: (أ) يدوياً بزر «إعادة حساب القواعد» الموجود، (ب) تلقائياً بعد تغيير بيانات مُعلن من `App` عبر `refreshToken` (بعد أي عملية تُرجع لقطة محدّثة، وبعد فتح القاعدة).
- لا يُعرض حالة إشعار خاطئة: القائمة المخزّنة هي نفسها التي كان آخر `refresh` قد كتبها؛ التحديث السياسي لا يُختمن.

## 3. الاختبارات المضافة

جميعها خضراء في تشغيل CI الكامل [48030739832](https://github.com/younestech31/SDC-OPN/actions/runs/48030739832) (Windows + Linux/SQLCipher + React)، بما فيها اختبارات الصور الاصطناعية وترقية المخطط.

| الاختبار | ماذا يُثبت |
| --- | --- |
| `PerformanceBaselineTests.Snapshot_UsesOneAuthenticatedConnection_InsteadOfOnePerRepositoryRead` | لقطة كاملة تفتح **اتصالاً واحداً** (كانت ~30)، والمصدر المُسجَّل هو باني اللقطة |
| `PerformanceBaselineTests.ManyRepositoryReads_InsideOneScope_OpenTheEncryptedDatabaseOnce` | 25 قراءة مستودع داخل نطاق واحد = فتح واحد |
| `PerformanceBaselineTests.ScopeConnection_IsClosedWhenTheScopeEnds` | لا يبقى مقبض ملف بعد النطاق (فتح حصري للملف ينجح) |
| `PerformanceBaselineTests.VaultLockAndReopen_StillRefusesTheWrongKey_AfterConnectionReuse` | إعادة الاستعمال لا تُضعف رفض المفتاح الخاطئ بعد القفل |
| `PerformanceBaselineTests.BulkChequeEventReaders_MatchThePerChequeReads_ForTheWholeSnapshot` | القراءة الجماعية تُرجع نفس أحداث/summary كل شيك مثل القراءة الفردية |
| `src/__tests__/notification-bell-load.test.tsx` | عند التركيب: قراءة مخزّنة واحدة و**لا** `refresh`؛ وبعد `refreshToken` يتغيّر: `refresh` واحد |

## 4. كيف يُقاس الأداء فعلاً (غير منفَّذ بعد)

هذه القائمة **مخطَّطة، ليست نتائج**. تُنفَّذ على بيانات اصطناعية فقط، وبعد نجاح CI:

1. تشغيل بارد: تجهيز .NET SDK + `restore` + `build` + إقلاع الخادم.
2. تشغيل دافئ: إقلاع ثانٍ مع SDK والحزم والبناء موجودة.
3. فتح القاعدة وتسجيل الدخول.
4. تحميل اللوحة لأول مرة.
5. `GET /api/workspace` على قواعد: فارغة، 1,000 حركة، 10,000 حركة — يُقاس المتوسط وP95 وحجم الاستجابة.
6. تسجيل حركة مالية ثم لقطة محدثة.
7. تسوية وديعة ثم إصدار شيكاتها.
8. استخراج أهلية مرقٍ وإنشاء دفعة.
9. تحديث الإشعارات يدوياً.
10. البحث بين آلاف الحركات والملفات.

**معيار قبول PERF-01:** عدد اتصالات SQLCipher لكل لقطة = 1 (مُثبَت باختبار)، وزمن `GET /api/workspace` عند 10,000 حركة لا يتدهور خطياً مع عدد شيكات التسوية، ولا تراجع في أي ثابت مالي — تُثبته حزمة `FIN-R01` واختبارات الشيكات والودائع.

## 5. ما لم يُنفَّذ (بصراحة)

- **لا تحسين على تحميل البرنامج (.NET)**: تهيئة SDK/restore/build في `scripts/run-dotnet.mjs` لم تُمسّ؛ يحتاج قياساً على بيئة Cloud Run/AI Studio قبل أي تعديل.
- **لا Pagination على مستوى الوحدات**: نافذة 500 حركة لكل حساب باقية كما هي (معروفة ومُعلنة في `implementation-status.md`)، وتحتاج تعديل عقود API وواجهة — خارج نطاق هذه المهمة.
- **لا تخفيف لـ`Pooling=false`**: قصداً، لأنه مرتبط بضمانات مسح الاتصالات عند القفل/الاستعادة؛ بديله المعتمد هو إعادة استعمال اتصال واحد تحت البوابة.
- **لا قياس أداء رقمي**: لا يوجد SDK .NET في بيئة العمل الحالية ولا وصول لشبكة NuGet/dot.net لتثبيته، فلم يُشغَّل أي اختبار .NET هنا. النتيجة النهائية = CI.

## 6. المخاطر والكبح

| الخطر | الكبح |
| --- | --- |
| تسرب معاملة (`DbTransaction`) إلى العملية التالية على الاتصال المشترك | `ExecuteOperationAsync` يُلزم المستودع بإنهاء معاملته: يُرجع تراجعاً صريحاً ويُطلق استثناءً إن أُغلقت العملية ومعاملة مفتوحة |
| فتح اتخاذ القرار في نافذة قراءة متسقة | أحداث الشيكات تُقرأ بنفس النطاق قبل بناء DTOs؛ لا تُكتب بيانات داخل لقطات |
| استعادة/إعادة مفتاح أو نقل ملف القاعدة أثناء نطاق مفتوح | الاتصال لا يعيش أبعد من النطاق، ويُغلق قبل كل عملية file-level |
| إشعارات قديمة بعد تغيير بيانات | `refreshToken` يرتفع مع كل لقطة محدّثة ومع فتح القاعدة، فيُعاد الحساب |

## 7. المراجع

- `src/NotaryPro.Infrastructure/Persistence/SqliteOfficeDatabase.cs`
- `src/NotaryPro.Infrastructure/Persistence/SqlCipherRuntimeGuard.cs` (بدون تغيير)
- `src/NotaryPro.Web/Services/WorkspaceSnapshotBuilder.cs`
- `src/NotaryPro.Application/Abstractions/IDepositSettlementRepository.cs` + `SqliteDepositSettlementRepository.cs`
- `src/components/NotificationBell.tsx`, `src/App.tsx`
- `tests/NotaryPro.Domain.Tests/Web/PerformanceBaselineTests.cs`, `src/__tests__/notification-bell-load.test.tsx`
