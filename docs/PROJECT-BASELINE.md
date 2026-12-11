# خط الأساس المشروع — SDC-OPN

> **مرجع الحالة الوحيد.** كل وثيقة أخرى تتبع هذا الملف ولا تناقضه.
> **رأس main الحالي:** `b911bcd09336a6100d82b3c3fd64ccb74a5bdeb0` بعد PR #68 (توثيق فقط). **خط الأساس البرمجي/الاختباري:** `fc90c728a56e0fc4d009a6b6a0d6f3464ed7ae32` بعد PR #66؛ Schema v21 و62 PR مدمجة. آخر تغيير سلوكي PR #66. CI PR #66 [#48657147618](https://github.com/younestech31/SDC-OPN/actions/runs/48657147618) وmain بعده [#48658963015](https://github.com/younestech31/SDC-OPN/actions/runs/48658963015) ناجحان 3/3؛ CI PR #68 [#48662604607](https://github.com/younestech31/SDC-OPN/actions/runs/48662604607) ناجح 3/3؛ CI main بعد PR #68 [#48682818698](https://github.com/younestech31/SDC-OPN/actions/runs/48682818698) قيد التنفيذ عند آخر تحقق.
> **المصدر البرمجي الوحيد:** https://github.com/younestech31/SDC-OPN

## 1. الهوية والحالة

| البند | القيمة المتحققة |
| --- | --- |
| المنتج | SDC-OPN |
| المستودع | younestech31/SDC-OPN |
| الفرع | main |
| رأس main الحالي | `b911bcd09336a6100d82b3c3fd64ccb74a5bdeb0` — بعد PR #68 الوثائقي |
| آخر خط أساس برمجي/اختباري | `fc90c728a56e0fc4d009a6b6a0d6f3464ed7ae32` — بعد PR #66؛ آخر تغيير سلوكي واختبار export متدفق |
| عدد PRs المدمجة | 62 — حتى PR #68 |
| CI PR #30 | [#48098113527](https://github.com/younestech31/SDC-OPN/actions/runs/48098113527) — Linux .NET/SQLCipher وWindows وReact: 3/3 ناجحة |
| CI بعد PR #34 على main | [#48104776924](https://github.com/younestech31/SDC-OPN/actions/runs/48104776924) — مكتمل وناجح 3/3 |
| CI بعد PR #35 على main | [#48109957867](https://github.com/younestech31/SDC-OPN/actions/runs/48109957867) — مكتمل وناجح 3/3 |
| CI بعد PR #37 على main | [#48112060087](https://github.com/younestech31/SDC-OPN/actions/runs/48112060087) — مكتمل وناجح 3/3 |
| CI بعد PR #38 على main | [#48113885072](https://github.com/younestech31/SDC-OPN/actions/runs/48113885072) — مكتمل وناجح 3/3 |
| CI بعد PR #39 على main | [#48119770905](https://github.com/younestech31/SDC-OPN/actions/runs/48119770905) — مكتمل وناجح 3/3 |
| CI PR #40 | [#48120680462](https://github.com/younestech31/SDC-OPN/actions/runs/48120680462) — Linux/Windows/React ناجحة 3/3 |
| CI بعد PR #40 على main | [#48122398448](https://github.com/younestech31/SDC-OPN/actions/runs/48122398448) — مكتمل وناجح 3/3 |
| CI PR #41 | [#48124986388](https://github.com/younestech31/SDC-OPN/actions/runs/48124986388) — Linux/Windows/React ناجحة 3/3 |
| CI PR #61 | [#48502262666](https://github.com/younestech31/SDC-OPN/actions/runs/48502262666) — Linux/Windows/React 3/3؛ 400 اختبار .NET ناجح على كل من Linux وWindows |
| CI بعد دمج PR #61 على main | [#48503697253](https://github.com/younestech31/SDC-OPN/actions/runs/48503697253) — ناجح 3/3 |
| CI PR #63 | [#48509726402](https://github.com/younestech31/SDC-OPN/actions/runs/48509726402) — Linux/Windows/React ناجحة 3/3 |
| CI بعد دمج PR #63 على main | [#48647014151](https://github.com/younestech31/SDC-OPN/actions/runs/48647014151) — ناجح 3/3 |
| CI PR #64 النهائي | [#48649118886](https://github.com/younestech31/SDC-OPN/actions/runs/48649118886) — ناجح 3/3 |
| CI بعد دمج PR #64 على main | [#48650801136](https://github.com/younestech31/SDC-OPN/actions/runs/48650801136) — ناجح 3/3 |
| CI PR #65 النهائي | [#48652857952](https://github.com/younestech31/SDC-OPN/actions/runs/48652857952) — ناجح 3/3 |
| CI بعد دمج PR #65 على main | [#48654177258](https://github.com/younestech31/SDC-OPN/actions/runs/48654177258) — ناجح 3/3 (Linux وWindows وReact) |
| CI PR #66 النهائي | [#48657147618](https://github.com/younestech31/SDC-OPN/actions/runs/48657147618) — ناجح 3/3 |
| CI بعد دمج PR #66 على main | [#48658963015](https://github.com/younestech31/SDC-OPN/actions/runs/48658963015) — اكتمل بنجاح 3/3 على Linux وWindows وReact|
| CI بعد PR #67 على main | [#48658273693](https://github.com/younestech31/SDC-OPN/actions/runs/48658273693) — ناجح 3/3 |
| جرد SEC-02 | `docs/SEC-02-ROUTE-INVENTORY.md` — 60 protected route (15 GET/43 POST/2 DELETE)؛ #41 يغطي GET الـ15، #48 missing/forged لكل POST الـ43، #55 valid-token gate لكل POST، #38 يغطي DELETE الاثنين؛ تبقى browser/WebView2 والمراجعة المستقلة |
| Schema | v21 |
| النواة | .NET 10 / ASP.NET Core / SQLite + SQLCipher v4 |
| الواجهة المرجعية | React 19 + Vite |
| تطبيق Windows الحالي | WPF أصلي منفصل؛ WebView2-hosting لم ينفذ بعد (M11 / YOU-107)؛ PR #61 يطبق حواجز العمليات المالية في WPF الحالي كمعالجة انتقالية فقط |

اسم الحل ComptaOPN.sln واسم الحزمة compta-opn تاريخيان موروثان، ولا يغيران هوية المستودع المعتمدة SDC-OPN. مستودع ComptaOPN القديم مستقل وليس مصدراً لحالة الشيفرة الحالية.

## 2. المخطط

- الإصدار الحالي: **21** — SqliteOfficeDatabase.CurrentSchemaVersion = 21.
- 20 ترقية مرقمة تغطي v2..v21؛ v1 هي القاعدة الأولية.
- v19: notifications وdocument_templates وستة قوالب عربية.
- v20: attachments، ملفات BLOB داخل قاعدة البيانات المشفرة مع قيود الربط والحجم والبصمة.
- v21: issued_documents وdocument_events لأرشيف PDF الرسمي والوثائق التصحيحية وسجل الأحداث.
- لم يتغير المخطط في PRs #30–#32.

## 3. الاختبارات وCI

| الطبقة | النتيجة المتحققة | الدليل |
| --- | --- | --- |
| Linux .NET + SQLCipher | ناجح؛ 351 اختباراً دون فشل | PR #30 / تشغيل #48098113527 |
| Windows Full Solution | ناجح | PR #30 / تشغيل #48098113527 |
| React/Vitest | ناجح؛ 134 اختباراً عبر 24 ملفاً | PR #30 / تشغيل #48098113527 |
| TypeScript وproduction build | ناجحان | PR #30 / تشغيل #48098113527 |
| CI PR #30 إجمالاً | 3/3 ناجحة | [#48098113527](https://github.com/younestech31/SDC-OPN/actions/runs/48098113527) |
| CI بعد الدمج على main | 3/3 ناجحة | [#48099234366](https://github.com/younestech31/SDC-OPN/actions/runs/48099234366) |

نجاح CI لا يمثل قبولاً على جهاز Windows نظيف، ولا يثبت استعادة مادية من USB أو سلامة الوثائق بصرياً أو مراجعة أمن مستقلة.

## 4. سجل التطورات الحديثة

| PR | الحالة | النطاق |
| --- | --- | --- |
| #27 | مدمج | UX-01/02/05: مؤشرات ولوحة التحكم ومركز الشيكات |
| #28 | مدمج | UX-03/04/09: مكونات UI مشتركة، حارس المدخلات غير المحفوظة، وتأكيد UAT |
| #29 | مدمج | PERF-01: اتصال SQLCipher واحد لكل scope وإزالة N+1 |
| #30 | مدمج — `517da582` | FIN-R05: بحث/تصفية/ترقيم خادمي على كامل تاريخ OPN/SDC |
| #31 | مدمج — `65902f5` | M8: مزامنة الوثائق وخط الأساس وخارطة Linear |
| #32 | مدمج — `a4feafe` | SEC-05 جزئياً: حدود طلب حسب المسار وسقف تصدير API |
| #33 | مدمج — `ae32dd4` | جرد مسارات SEC-02 ودورة حياة الجلسة؛ لا يغير التنفيذ أو المخطط |
| #34 | مدمج — `4d21ee7` | Kestrel HTTP session tests للمسار `GET /api/ledger/entries` وحسابي OPN/SDC |
| #35 | مدمج — `27aa895`؛ CI #48108235005 (run 311) 3/3 | حارس CI لـ60 مساراً محمياً و7 مسارات عامة، ومنع حقن WorkspaceVaultManager الخام داخل المجموعة المحمية |
| #36 | مدمج — `9d43f0c`؛ CI #48110763395 (run 318) 3/3 | مزامنة README وخط الأساس وخارطة التنفيذ والمتتبع وجرد SEC-02 حتى PR #38 |
| #37 | مدمج — `18e2474`؛ CI #48110472422 (run 316) 3/3 | تحويل خمسة wrappers sessionless من public إلى internal واختبار انعكاسي |
| #38 | مدمج — `5a0217e`؛ CI #48112185696 (run 321) 3/3 | توسيع Kestrel session checks لفئات catalog/attachments/download/PDF/DELETE/410 |
| #39 | مدمج — `4fc4c14`؛ CI #48115566234 (run 330) 3/3 | اختبار Content-Length وحدود Kestrel 40/36/90 MiB دون إرسال body كبير |
| #40 | مدمج — `a9933beb`؛ CI #48120680462 (run 335) 3/3 | مزامنة الوثائق بعد PR #39 فقط |
| #41 | مدمج — `24db8209`؛ CI #48124986388 (run 340) 3/3 | اختبارات Kestrel للمصادقة على أنماط GET المحمية الـ15 بحالات missing/forged/valid |
| #42 | مدمج — `2d1b0a0` | مزامنة baseline بعد PR #41؛ أصبح هذا التوثيق متقادماً بعد PR #44–#46 |
| #43 | مدمج — `834f84d`؛ CI PR #43 #48131932527 وmain #48133524227 (3/3) | اختبارات Kestrel لـoffice-profile وثلاثة POST إشعارات؛ تغطية POST أوسع لكنها ليست شاملة |
| #44 | مدمج — `ea2bbcb`؛ CI main #48150864501 (3/3) | جسم JSON chunked فعلي بلا Content-Length يتجاوز حد المرفقات 36 MiB ببایت واحد ويرفضه Kestrel |
| #45 | مدمج — `c33a40b`؛ CI main #48153160568 (3/3) | تعطيل synthetic UAT seed خارج Development، واشتراط opt-in صريح داخله |
| #46 | مدمج — `e088cc85`؛ CI main #48161994480 (3/3) | منع قراءة ملفات restore الأكبر من 64 MiB قبل استهلاك الذاكرة في واجهتي الاستعادة |
| #47 | مدمج — `a5a0959e`؛ CI #48167651563 (3/3) | مزامنة الوثائق المرجعية حتى PR #46؛ دون تغيير مالي أو Schema |
| #48 | مدمج — `f60d9e3a`؛ CI #48167897730 (3/3) | Kestrel: رفض missing/forged tokens على جميع POST المحمية الـ43؛ لا تنفيذ handlers |
| #49 | مدمج — `0cf16c68`؛ CI #48168062977 (3/3) | Kestrel: جسم restore chunked حجمه 90 MiB + 1 دون Content-Length يرجع 413 |
| #50 | مدمج — `1243fb65`؛ CI #48170641905 (3/3) | مصفوفة FIN-01..17 وتصحيح أدلة FIN-R01 والفجوات M12؛ وثائق فقط |
| #51 | مدمج — `89c2a7a5`؛ CI #48172527136 (3/3) | اختبار تقرير عزل OPN/SDC واختبار SQL يثبت immutability لمبلغ أصل الوديعة |
| #51 | مدمج — `89c2a7a5`؛ CI #48172527136 (3/3) | اختبارات تقرير مطبوع تعزل OPN عن SDC، واختبار SQLite يمنع تعديل أصل الوديعة بعد ربط مصدر القبض |
| #52 | مدمج — `4fade79`؛ CI #48173317763 (3/3) | استعادة round-trip لنسخة قرب 64 MiB مع قياس الحمولة والذاكرة |
| #53 | مدمج — `421c7c3`؛ CI #48173904411 (3/3) | حتمية رفض chunked الكبير على Windows عبر TCP HTTP/1.1 حقيقي |
| #54 | مدمج — `dbcb742`؛ CI #48339428088 (3/3) | مزامنة وثائق المرجع بعد #50/#51 وتوثيق دليلي FIN-04/FIN-15 |
| #60 | مدمج — `5193f46`؛ CI #48496888265 (3/3) | مزامنة README وخط الأساس وخارطة الطريق بعد PR #54 ودمجات #55–#59؛ وثائق فقط |
| #55 | مدمج — `5fc7ab8`؛ CI #48175242551 (3/3) | Kestrel: valid-token لا يُرفض لجميع POST المحمية الـ43 |
| #56 | مدمج — `c1b0526`؛ CI #48284761133 (3/3) | اختبارات انقطاع النسخ وأخطاء filesystem وقياسات ذاكرة/قرص |
| #57 | مدمج — `a36ac49`؛ CI #48299618440 (3/3) | `COMPTA_SESSION_TTL` قابل للضبط + اختبارات انتهاء الجلسة (وحدة وKestrel) |
| #58 | مدمج — `dc1d3c6`؛ CI #48303962990 (3/3) | تصحيح أعداد حالات اختبار M10 في الوثائق |
| #59 | مدمج — `f8b5280`؛ CI #48336289142 (3/3) | فتح PR لفرع الجلسة؛ محتوى مدمج مسبقاً (no-op) |

PR #20–#25 ليست PRs مدمجة؛ هذه أرقام Issues أمنية مفتوحة. الإشارات التاريخية إلى PR #30/#31 والالتزام 12819950 في سياق DepositNet تخص مستودع ComptaOPN السابق، ولا تصف PRs الحالية في SDC-OPN.

## 5. الأنظمة الموجودة فعلياً

- دفتر OPN ودفتر SDC منفصلان، والقيود تنتمي إلى حساب واحد فقط.
- الأرصدة تعتمد على القيود المرحلة.
- دفتر فرعي للزبائن، ملفات وأدوار أطراف، تخصيصات وحجوزات وتحريرات.
- دورة حياة شيكات القروض الواردة؛ لا يعد الشيك محصلاً قبل قيد SDC المرحّل.
- الودائع والتحقق الجبائي اليدوي والتسوية بشيك ضريبة وشيك صافٍ حسب المبالغ الموجبة.
- دفعات المرقين، مراجعة الأسطر والحجز ومنع استعمال المصدر مرتين، وشيك مجمع وتقرير مطابق.
- DepositNet: مرشح مستقل مرتبط بالوديعة وشيك الصافي وقيد قبض SDC، ويحجز الشيك الفردي عند اعتماد دفعة المرقي ويثبت الصرف المجمع دون تكرار قيد الدفع.
- إشعارات تشغيلية وتفاعلية، ومرفقات مشفرة داخل قاعدة البيانات.
- محرك الوثائق الرسمي PDF باستخدام QuestPDF مع أرشفة وبصمة SHA-256 وسجل تصحيحات. DOCX endpoint متوقف (410 Gone).

## 6. فجوات العمل المفتوحة — المصدر: خارطة Linear M8–M16

1. **P0 — النسخ والاستعادة SEC-05:** حدود HTTP 40/36/90 MiB وسقف تصدير 64 MiB؛ PR #52 SQLCipher round-trip محلي ~60 MiB؛ #53 رفض chunked 413؛ #56 interruption/filesystem/resource tests؛ #63 HTTP restore ~60 MiB؛ #66 تصدير ثنائي متدفق والتحقق من الملف بعد التنزيل. المتبقي: قياس الذاكرة/الزمن تحت حمل، قطع شبكة/طاقة فعلي، filesystem فعلي Windows، USB وclean install وقبول مستقل (YOU-103/96).
2. **P0 — الجلسات SEC-02:** PR #41 يغطي GET المحمية الـ15، وPR #38 يغطي DELETE الاثنين، وPR #48 يثبت رفض missing/forged لكل POST المحمية الـ43، وPR #55 valid-token gate لجميع POST الـ43 (لا يثبت نجاح كل business handler). PR #57 يثبت expiry/config عبر policy/filter/Kestrel مع `COMPTA_SESSION_TTL` والافتراضي 8 ساعات. تبقى browser/WebView2 وinterleavings واقعية ومراجعة rekey/restore وWAL/SHM وYOU-105/106 والمراجعة المستقلة (YOU-104).
3. **P0 — معمارية Windows:** WPF الحالي واجهة مالية أصلية منفصلة ولا يتضمن WebView2. هدف MVP هو WPF مضيف رقيق لواجهة React نفسها. Linear YOU-107.
4. **P0 — السلامة المالية:** مراجعة مستقلة لـ FIN-01..FIN-17، سجل الأثر والتصحيحات والحجوزات والتكرار، وأي تحويل داخلي معتمد بين الحسابين يجب ألا يصنف إيراداً/مصروفاً أو يدمج الأرصدة. Linear YOU-108 وYOU-94/95.
5. **P1 — الأداء:** PR #30 أزال قيد أحدث 500 من مسار البحث/التصفية الخادمي وأتاح كامل التاريخ مع totals. ما زالت قياسات cold/warm وP50/P95 وأحجام 0/1k/10k مفتوحة. Linear YOU-109.
6. **P1/P2 — UX/UI:** استكمال UX-06..UX-11، ومنها الودائع والمرقون والمطابقة والبحث وإمكانية الوصول والتجاوب. Linear YOU-110..YOU-114.
7. **P1 — PDF/RTL:** القبول البصري للعربية/اللاتينية على Windows وLinux، ومراجعة أهلية QuestPDF Community/Professional قبل التوزيع. Linear YOU-115.
8. **P0 — قبول التشغيل:** تثبيت Windows نظيف، حزم WebView2 وSQLite3MC، ترقية v1..v21، النسخ والاستعادة إلى USB، واختبارات مالية شاملة. Linear YOU-95/96/97/116.

## 7. معمارية المنتج: الواقع مقابل الهدف

**الواقع الحالي:** ASP.NET Core .NET 10 يقدم API وReact SPA، ويحتوي مشروع Windows على واجهة WPF أصلية تبني runtime ومستودعاتها مباشرة.

**الهدف المعتمد:** React/Vite هي الواجهة الوحيدة؛ WPF + WebView2 مضيف رقيق لتلك الواجهة، مع .NET محلي واحد ودورة حياة موحدة للقاعدة والجلسة. لا يجوز حذف الواجهة الحالية قبل إثبات تكافؤ الوظائف وإتمام النقل تدريجياً.

## 8. شرط الاستخدام الفعلي

**لا تدخل بيانات المكتب الحقيقية في النسخة الحالية.** يتطلب السماح بالتشغيل الفعلي إغلاق بوابات الأمن والاستعادة، قبول Windows نظيف وUSB، الاختبارات المالية العابرة للمسارات، مراجعة PDF/RTL والترخيص، ثم مراجعة بشرية وموافقة المستخدم الصريحة.

## 9. المرجع الحاكم

- خارطة Linear SDC-OPN: https://linear.app/younesrahal/project/sdc-opn-alttwyr-walthsyn-b186fab3428f
- خطة UI/UX: UI-UX-RESEARCH-PLAN.md
- المراجعة الأمنية: SECURITY-REVIEW.md
- جرد مسارات SEC-02: SEC-02-ROUTE-INVENTORY.md
- الثوابت المالية: FINANCIAL-INVARIANTS.md
- محرك الوثائق: DOCUMENT-ENGINE.md
- تدقيق الأداء PERF-01: PERF-01-PERFORMANCE-AUDIT.md
- MVP Scope: mvp-scope.md


## سجل تاريخي — تحديث 8 ديسمبر 2026 بعد PR #42–#46

HEAD الحالي `e088cc85c6f431de64bf8ddcc426010f3d2e58c7`، Schema v21. أحدث CI بعد PR #46 هو [#48161994480](https://github.com/younestech31/SDC-OPN/actions/runs/48161994480) ونجح في الوظائف الثلاث Linux/Windows/React. PR #44 يختبر الجسم chunked لمسار المرفقات فوق حد 36 MiB فقط، وليس استعادة نسخة كاملة 64 MiB. PR #45 يحمي بيانات UAT الاصطناعية من التشغيل خارج Development دون opt-in. PR #46 يمنع قراءة ملفات restore التي تتجاوز 64 MiB في العميل قبل FileReader. تبقى M9 وM10 وM11 وM12 وM16 غير مكتملة وفق بواباتها التشغيلية.


## مصالحة بعد PR #47–#49 — 8 ديسمبر 2026

- main عند `0cf16c682dcd05edc0e51c558c7fd22d21474525`؛ 190 commit و43 PR مدمجة (#1–#19 و#26–#49)، Schema v21.
- PR #47 حدّث الوثائق، PR #48 أضاف تغطية رفض الجلسة المفقودة/المزورة لجميع POST الـ43، وPR #49 أثبت حد restore 90 MiB على جسم HTTP/1.1 chunked دون Content-Length.
- PR #44/#49 يثبتان حدود بايتات HTTP للمرفقات والاستعادة؛ لا يثبتان نجاح restore round-trip لنسخة صحيحة قرب 64 MiB.
- CI الخاص بالـPRs الثلاثة 47–49 ناجح 3/3 لكل منها. تشغيل main بعد PR #49 [48170155658](https://github.com/younestech31/SDC-OPN/actions/runs/48170155658) كان جارياً عند تحديث هذا الملف.


## مصالحة بعد PR #50 — 8 ديسمبر 2026

- main عند `1243fb6543ce2e78322d825b3a328a4df2990244`؛ 191 commit و44 PR مدمجة (#1–#19 و#26–#50)، Schema v21.
- PR #50 أضاف مصفوفة FIN-01..17 في `docs/FINANCIAL-TRACEABILITY.md`، وصحح وصف FIN-R01 من «مكتمل شامل» إلى مراجعة أدلة جزئية مع فجوات محددة لـFIN-04 وFIN-10 وFIN-15. لم يغيّر التطبيق أو Schema.
- آخر تغيير على سلوك التطبيق ما زال PR #46؛ PR #47/#50 وثائق، و#48/#49 اختبارات.
- CI للـPR #47–#50 أخضر 3/3 لكل PR؛ CI الرئيسي بعد PR #50 [#48172591351](https://github.com/younestech31/SDC-OPN/actions/runs/48172591351) قيد التنفيذ عند إعداد هذا التحديث.


## تحديث الأدلة بعد PR #51 — 8 ديسمبر 2026

- PR #51 مدمج بالالتزام `89c2a7a5` (اختبارات فقط؛ لا تغيير في التطبيق أو Schema).
- اختبار React `reports-account-isolation.test.tsx` يزرع مرجعاً وإثباتاً اصطناعيين مختلفين لكل حساب ويتحقق أن تقرير OPN لا يعرض بيانات SDC والعكس.
- `OfficeDepositTests.SdcDeposit_RequiresExactPostedReceipt_AndPreventsReceiptReuse` يحاول تعديل `original_amount_centimes` مباشرة في SQLite بعد ربط مصدر قبض SDC؛ يثبت أن trigger يرفض UPDATE وأن القيمة تبقى كما هي.
- CI PR #51 [48172527136](https://github.com/younestech31/SDC-OPN/actions/runs/48172527136) ناجح 3/3. CI على main بعد PR #51 [48174045762](https://github.com/younestech31/SDC-OPN/actions/runs/48174045762) كان جارياً.


## تحديث M12 بعد PR #51

أضيف اختبار تقرير سلبي لمخرجات OPN وSDC ببيانات اصطناعية مميزة، واختبار SQL مباشر يمنع تعديل `original_amount_centimes` بعد ربط مصدر القبض. أصبح FIN-04 وFIN-15 مدعومين باختبارات رجوع، لكن القبول البصري اليدوي للتقارير وقرار FIN-10 حول تعدد العمليات وموافقة المكتب والمراجعة المستقلة ما زالت مفتوحة. هذا لا يغلق M12.
## تحديث بعد PR #56 — 9 ديسمبر 2026

- PR #56 من فرع `arena/21aa8215-sdc-opn` على `5fc7ab8` يضيف اختبارات M9 للانقطاع وأخطاء filesystem وقياسات ذاكرة/قرص؛ لا يغيّر كود الإنتاج أو المخطط أو الاعتمادات.
- اختبارات الفرع نجحت 3/3 في CI [#48280674379](https://github.com/younestech31/SDC-OPN/actions/runs/48280674379) على `54eb3b9` (Linux وWindows والواجهة).
- تبقى M9 غير مكتملة وفق بواباتها: streaming لتصدير القاعدة، USB فعلي، وقبول جهاز نظيف (M16).

## تحديث بعد PR #57 — 9 ديسمبر 2026

- `COMPTA_SESSION_TTL` يضبط مدة جلسة الخمول عند الإقلاع (افتراضي8 ساعات كما روجعت)؛ القيم غير الصالحة أو غير الموجبة توقف الإقلاع برسالة تسمّي المتغيّر بدل تغيير السياسة بصمت.
- انتهاء الجلسة مُثبَت على ثلاث طبقات في `tests/NotaryPro.Domain.Tests/Web/` (16 حالة اختبار عبر 9 طرق): predicate المرشح عند حدّ الانتهاء، نافذة التمرير مع الاستخدام النشط وموت الجلسة عند حدّها المجدّد، وKestrel حقيقي يرفض رمز الخادم بعد المهلة ويعضي بعد unlock.
- تغييرات إنتاج صغيرة: `SessionLifetimeConfiguration.cs` جديد، وسيط اختياري `sessionLifetime` في `WorkspaceVaultManager`، وسطر في `Program.cs`.
- CI أخضر 3/3 على `f415786` ([48295692268](https://github.com/younestech31/SDC-OPN/actions/runs/48295692268)). تبقى بوابات M10 البشرية مفتوحة: browser/WebView2 والمراجعة المستقلة.


## سجل تاريخي — خط الأساس بعد PR #63 (10 ديسمبر 2026)

- رأس main بعد PR #64: `7d67c27b03de7092a71c598241cb9c4a761f7ac9` (توثيق فقط). خط الأساس البرمجي/الاختباري: `38ec3fcc2067fef99f382b95f75aca06fe18f326`؛ Schema v21؛ 58 PR مدمجة. PR #63 اختبار فقط ولا يغير كود الإنتاج أو المخطط.
- CI الخاص بـPR #63 [#48509726402](https://github.com/younestech31/SDC-OPN/actions/runs/48509726402)، وPR #64 [#48649118886](https://github.com/younestech31/SDC-OPN/actions/runs/48649118886)، وmain بعد PR #64 [#48650801136](https://github.com/younestech31/SDC-OPN/actions/runs/48650801136) ناجحة جميعها 3/3.


## سجل تاريخي — تحديث PR #65 (10 ديسمبر 2026)

- رأس main: `f905070aad95d8aad7bd23aae838814705b5fc17`; PR #65 اختبار فقط، لا يغيّر كود الإنتاج أو Schema.
- PR #65 يختبر إعادة رمي الاستثناء عند `Response.HasStarted` مع الحفاظ على الجسم الجزئي وعدم تسريب التفاصيل الحساسة؛ CI [#48652857952](https://github.com/younestech31/SDC-OPN/actions/runs/48652857952) ناجح 3/3.
- خط الأساس البرمجي/الاختباري يبقى `38ec3fcc2067fef99f382b95f75aca06fe18f326` بعد PR #63. CI بعد دمج PR #65 على main [#48654177258](https://github.com/younestech31/SDC-OPN/actions/runs/48654177258) ناجح 3/3 على Linux وWindows وReact.


## تحديث خط الأساس بعد PR #66 — 10 ديسمبر 2026

- رأس main وخط الأساس البرمجي/الاختباري: `fc90c728a56e0fc4d009a6b6a0d6f3464ed7ae32`؛ Schema v21 و61 PR مدمجة. PR #66 آخر تغيير سلوكي.
- CI الخاص بالرأس النهائي [#48657147618](https://github.com/younestech31/SDC-OPN/actions/runs/48657147618) ناجح 3/3. CI بعد الدمج [#48658963015](https://github.com/younestech31/SDC-OPN/actions/runs/48658963015) اكتمل بنجاح 3/3 على Linux وWindows وReact؛ CI بعد PR #67 [#48658273693](https://github.com/younestech31/SDC-OPN/actions/runs/48658273693) ناجح 3/3.
- PR #66 يحول التصدير إلى `application/octet-stream` مع metadata وبصمة SHA-256، والاختبار يتحقق من صلاحية الملف المشفر بعد التنزيل. لا يغلق هذا القبول الميداني أو USB أو الانقطاع الحقيقي.

| CI PR #68 النهائي | [#48662604607](https://github.com/younestech31/SDC-OPN/actions/runs/48662604607) — ناجح 3/3 |
| CI بعد دمج PR #68 على main | [#48682818698](https://github.com/younestech31/SDC-OPN/actions/runs/48682818698) — قيد التنفيذ عند آخر تحقق |

## تحديث خط الأساس بعد PR #68 — 11 ديسمبر 2026

- رأس main الحالي `b911bcd09336a6100d82b3c3fd64ccb74a5bdeb0` بعد PR #68 الوثائقي؛ آخر خط أساس برمجي/اختباري `fc90c728a56e0fc4d009a6b6a0d6f3464ed7ae32` بعد PR #66. Schema v21 و62 PR مدمجة.
- CI PR #68 [#48662604607](https://github.com/younestech31/SDC-OPN/actions/runs/48662604607) ناجح 3/3؛ CI بعد الدمج على main [#48682818698](https://github.com/younestech31/SDC-OPN/actions/runs/48682818698) قيد التنفيذ عند آخر تحقق.