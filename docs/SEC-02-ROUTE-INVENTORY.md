# SEC-02 — جرد مسارات HTTP والجلسات ودورة حياة الخزينة

**الحالة:** جرد ساكن لمسارات `Program.cs` مع أدلة Kestrel حتى 10 ديسمبر 2026؛ ليس قبولاً أمنياً مستقلاً.  
**رأس main الحالي:** `f905070aad95d8aad7bd23aae838814705b5fc17` بعد PR #65 (اختبار فقط)؛ **خط الأساس البرمجي/الاختباري:** `38ec3fcc2067fef99f382b95f75aca06fe18f326` بعد PR #63، Schema v21. 59 PR مدمجة. تعريفات المسارات لا تزال 60 محمياً (15 GET و43 POST و2 DELETE) و7 عامة/دورة حياة. الأدلة: PR #41 يغطي GET الـ15، PR #38 يغطي DELETE الاثنين، PR #48 missing/forged لكل POST الـ43، PR #55 valid-token gate لكل POST الـ43 (الـpayload غير مكتمل عمداً، فلا يثبت نجاح business handler)، وPR #57 يختبر انتهاء الجلسة عند policy/filter/Kestrel. PR #61 لا يغيّر المسارات؛ يوحّد سياسة حواجز FIN-10 في Application ويطبقها على Web وWPF الحالي. PR #63 اختبار restore تكاملي فقط ولا يغيّر المسارات. CI PR #61 #48502262666 وCI PR #63 #48509726402 ناجحان 3/3 لكل منهما؛ CI بعد دمج #63 على main [#48647014151](https://github.com/younestech31/SDC-OPN/actions/runs/48647014151)، وCI PR #64 النهائي [#48649118886](https://github.com/younestech31/SDC-OPN/actions/runs/48649118886)، وCI PR #65 [#48652857952](https://github.com/younestech31/SDC-OPN/actions/runs/48652857952) ناجح 3/3؛ CI main بعد PR #65 [#48654177258](https://github.com/younestech31/SDC-OPN/actions/runs/48654177258) قيد التنفيذ عند آخر تحقق. يبقى هذا جرداً واختبارات بوابة مصادقة؛ browser/WebView2 والمراجعة المستقلة واختبارات الأعمال الإيجابية حسب المخاطر مفتوحة. 
**المستودع:** https://github.com/younestech31/SDC-OPN  
**Linear:** M10 / YOU-104.

## 1. ملخص السطح

| الفئة | العدد | السياسة الحالية |
|---|---:|---|
| مسارات عامة/دورة حياة تحت /api | 7 | بيانات حالة عامة أو عمليات تملك تحققاً مستقلاً بكلمة المرور/رمز الجلسة |
| مسارات المجموعة المحمية /api | 60 | Endpoint filter يتحقق من الجلسة، والمعالجات التي تصل إلى runtime تستخدم SessionBoundWorkspace لإعادة التحقق داخل lifecycle gate |
| الصفحة الرئيسية / | 1 | تسليم واجهة التطبيق؛ ليست API مالية |
| مجموع المجموعة المحمية | 60 | 15 GET، و43 POST، و2 DELETE |

الأعداد مستخرجة من تعريفات MapGet/MapPost/MapDelete في `Program.cs`: 60 route محمياً (15 GET و43 POST و2 DELETE)، و7 مسارات عامة/دورة حياة (2 GET و5 POST). يحرس PR #35 هذا الجرد ساكناً داخل CI. اختبارات Kestrel: #41 يغطي GET الـ15، #38 يغطي DELETE الاثنين، #48 يرفض missing/forged على POST الـ43، و#55 يثبت أن valid token لا يُرفض عند بوابة المصادقة على POST الـ43. في #55 payload غير مكتمل عمداً؛ لا يثبت نجاح handler أو صحة contract الأعمال ولا يستبدل tests متخصصة لكل workflow. لا تثبت هذه الاختبارات browser/WebView2 أو مراجعة مستقلة.

## 2. مسارات عامة ودورة الحياة

| Method | المسار | المصادقة/الضابط | ملاحظات مراجعة |
|---|---|---|---|
| GET | /api/health | لا bearer token | يعرض اسم المحرك/التشفير/Schema ووجود القاعدة وحالة unlocked فقط؛ راجع أقل قدر من معلومات الاستضافة المكشوفة |
| GET | /api/auth/status | لا bearer token | حالة وجود القاعدة وفتحها |
| POST | /api/auth/init | عبارة مرور + rate limit 8/دقيقة/IP | يبني audit وsnapshot ضمن callback محمي بنفس lifecycle gate |
| POST | /api/auth/unlock | عبارة مرور + rate limit 8/دقيقة/IP | callback يبني snapshot قبل تحرير gate |
| POST | /api/auth/lock | bearer token الحالي | يعيد التحقق داخل gate، يضيف audit ثم يمسح الجلسة |
| POST | /api/auth/rekey | عبارة المرور الحالية والجديدة + rate limit | RekeyWithActiveSessionAsync يعقد العمل تحت gate ويعيد فتح runtime إن كانت جلسة نشطة؛ endpoint لا يمرر bearer token إلى هذه الدالة صراحةً. يجب حسم هل معرفة كلمة المرور وحدها هي التفويض المقصود أم أن ربط الطلب بالجلسة مطلوب |
| POST | /api/backup/restore | عبارة مرور قاعدة الوجهة + rate limit | مسار دورة حياة منفصل، لا يقبل bearer token كوسيط للدالة؛ يحتاج قبولاً مستقلاً لنتيجة القاعدة بعد فقد الرد |

**التمييز المقصود:** init/unlock/restore هي طرق فتح/تهيئة مستقلة، لذا لا ينبغي فرض نمط التوكن العادي عليها دون تصميم. أما rekey فتحتاج قراراً أمنياً واضحاً حول إثبات الجلسة النشطة إلى جانب عبارة المرور الحالية. لا يوصي هذا الجرد بتغيير السلوك قبل مراجعة سيناريوهات الاستخدام/القفل.

## 3. مجموعة API المحمية

كل هذه المسارات معرفة عبر var api = app.MapGroup("/api") مع endpoint filter يتحقق من bearer token قبل تنفيذ endpoint. عندما تصل المعالجة إلى بيانات runtime، ينبغي أن تستعمل SessionBoundWorkspace.ExecuteWithRuntimeAsync أو ExportBackupAsync، وهما يعيدان التحقق من token بعد الحصول على _lifecycleGate.

| المجال | المسارات |
|---|---|
| مساحة العمل والنسخ | POST /api/backup/export · GET /api/workspace · POST /api/workspace/seed-synthetic |
| ملف المكتب | GET /api/settings/office-profile · POST /api/settings/office-profile |
| التدقيق والإشعارات | GET /api/audit-log · GET /api/notifications · POST /api/notifications/refresh · POST /api/notifications/{id}/read · POST /api/notifications/read-all |
| القوالب | GET /api/templates · GET /api/templates/{id} · POST /api/templates · DELETE /api/templates/{id} · GET /api/templates/{id}/versions · POST /api/templates/{id}/versions · POST /api/templates/versions/{versionId}/approve · POST /api/templates/{id}/render (410 Gone) |
| الوثائق | GET /api/documents/catalog · POST /api/documents/preview · POST /api/documents/issue · GET /api/documents/{id}/pdf · POST /api/documents/{id}/revise · GET /api/documents/{id}/events · GET /api/documents |
| المرفقات | POST /api/attachments · GET /api/attachments · GET /api/attachments/{id}/content · DELETE /api/attachments/{id} |
| دفاتر الخزينة والمطابقة | GET /api/ledger/entries (بحث/تصفية/ترقيم كامل التاريخ) · POST /api/ledger/entries · POST /api/ledger/entries/{entryId}/post · POST /api/reconciliation/statements · POST /api/reconciliation/statements/{statementId}/lines · POST /api/reconciliation/lines/{statementLineId}/match |
| الأطراف والدفتر الفرعي | POST /api/parties · POST /api/party-file-roles · POST /api/subledger/entries · POST /api/subledger/entries/{originalEntryId}/reverse · POST /api/subledger/holds · POST /api/subledger/holds/{holdId}/release |
| شيكات القروض والودائع | POST /api/loan-cheques · POST /api/loan-cheques/{chequeId}/events · POST /api/deposits · POST /api/deposits/{depositId}/verify-tax · POST /api/deposits/{depositId}/prepare-settlement · POST /api/settlement-cheques/{chequeId}/events |
| المرقّون | POST /api/promoter/eligibility · POST /api/promoter/batches · POST /api/promoter/batches/{batchId}/review-line · POST /api/promoter/batches/{batchId}/approve · POST /api/promoter/batches/{batchId}/cancel · POST /api/promoter/batches/{batchId}/issue-cheque · POST /api/promoter/cheques/{chequeId}/events · GET /api/promoter/batches/{batchId}/report |
| الملفات والحركات القديمة | POST /api/files · POST /api/files/{fileId}/status · POST /api/movements · POST /api/movements/{movementId}/settle · POST /api/legacy-parties |

**ملاحظة التوثيق:** كل المسارات في هذه القائمة تحت المجموعة التي تتحقق من الجلسة حتى لو كان رد المسار ثابتاً (مثل catalog أو 410 Gone). لا تصنف route محمياً بالاعتماد على وجود وسيط SessionBoundWorkspace في توقيع handler وحده؛ المجموعة هي حارس المصادقة الأول.

## 4. ترتيب تنفيذ الضوابط

1. **Origin/CSRF:** OriginGuardMiddleware يطبق على طرق التغيير تحت /api عندما توجد ترويسة Origin، ويتحقق من البروتوكول والمضيف والمنفذ. غياب Origin مسموح حالياً للعملاء غير المتصفحين؛ يجب أن تبقى مصادقة bearer مطلوبة لمسارات المجموعة المحمية.
2. **مصادقة المجموعة:** endpoint filter يستدعي SessionBoundWorkspace.ValidateSessionTokenAsync؛ هذا ينتظر lifecycle gate ثم يتحقق.
3. **إعادة التحقق قبل runtime:** SessionBoundWorkspace.ExecuteWithRuntimeAsync يمرر token إلى WorkspaceVaultManager.ExecuteWithSessionAsync الذي يعيد التحقق داخل gate قبل تشغيل callback. كذلك تصدير النسخ عبر ExportBackupWithSessionAsync.
4. **استجابات العميل:** bearer token محفوظ في متغير ذاكرة فقط، لا LocalStorage/SessionStorage. sessionGeneration يرفض ردود JSON القديمة بعد تبديل الجلسة للمسارات المربوطة. الرفض لا يلغي عملاً قد يكون اكتمل في الخادم ولا يثبت rollback.
5. **السجل:** فلتر المجموعة يسجل عمليات التغيير بعد النتيجة/الاستثناء، ويستثني notification state؛ السجل best-effort وغير ذري مع العملية. مسارات init/unlock/lock/rekey/restore لها إجراءات audit منفصلة.
6. **Rate limit:** سياسة vault-auth ثابتة النافذة 8 طلبات/دقيقة لكل IP مطبقة على init/unlock/rekey/restore؛ lock لا يحمل نفس policy حالياً ويجب أن يُراجع مع threat model.

## 5. أسطح API داخلية غير مربوطة بتوكن HTTP — مراجعة مطلوبة

قبل PR #37 كانت توجد في WorkspaceVaultManager طرق عامة/legacy لا تحمل bearer token في توقيعها. PR #37 حوّل خمسة wrappers منها إلى `internal`، وهي:
- `ExecuteWithRuntimeAsync`
- `InitOrUnlockAsync` (tuple-returning compatibility API)
- `RestoreFromBase64Async` (tuple-returning compatibility API)
- `ExportBackupAsync`
- `RekeyAsync`

أصبحت هذه الخمس `internal` في PR #37 (CI 3/3)، مع الاحتفاظ بها لاختبارات التجميعة عبر `InternalsVisibleTo`. يستمر HTTP في استخدام `SessionBoundWorkspace` والواجهات المقيدة بالجلسة. لا نحذف wrappers حتى لا نكسر اختبارات lifecycle/restore؛ يبقى فحص أي APIs أخرى عامة وتقييم التهديدات المنفصلة لـ rekey/restore.

اختبارات Kestrel في `SessionLockHttpTests.cs`: GET المحمية الـ15 بحالات missing/forged/valid؛ PDF وattachment content/list وledger OPN/SDC و410. PR #41 CI 3/3. DELETE الاثنان بحالات missing/forged/valid في PR #38. POST المحمية الـ43: PR #48 يثبت 401 للـmissing/forged، وPR #55 يثبت أن valid token يتجاوز auth gate دون 401 باستخدام JSON ناقص عمداً؛ لذلك لا يثبت تنفيذ handler أو نجاح العملية. PR #57 يختبر expired token عبر configuration/policy/HTTP. تبقى اختبارات business workflow الإيجابية بحسب المخاطر، browser/network/WebView2، races واقعية والمراجعة المستقلة.

## 6. نقاط مراجعة مفتوحة

| ID | الملاحظة الساكنة | المطلوب قبل الإغلاق |
|---|---|---|
| SEC-02a | جرد المسارات أعلاه لم يختبر كل route عبر HTTP حقيقي | اختبارات Kestrel لكل فئة، بما في ذلك static/410/file/blob endpoints |
| SEC-02b | يجب إثبات عدم وجود handler داخل المجموعة يستخدم runtime من دون SessionBoundWorkspace أو مسار معتمد | تحليل call-site واختبارات token قديم/فارغ/منتهي/صحيح لكل route |
| SEC-02c | rekey يعتمد current passphrase ويعمل تحت lifecycle gate، لكن لا يمرر bearer token إلى الدالة من endpoint | قرار threat model: هل كلمة المرور الحالية تكفي، أم يجب اشتراط token الجلسة النشطة؟ ثم اختبار قرار واضح |
| SEC-02d | restore مصمم كمسار فتح/استعادة بعبارة المرور ولا يحمل token | اختبار الاستعادة من شاشة مغلقة/مفتوحة والتزامن مع requests قديمة وتأكيد نتيجة الخادم |
| SEC-02e | خمسة wrappers sessionless أصبحت internal في PR #37؛ تبقى APIs دورة الحياة الأخرى العامة بحاجة إلى threat-model ومراجعة references | اختبار الظهور العام + مراجعة ما تبقى من APIs والسيناريوهات |
| SEC-02f | انتهاء صلاحية الجلسة أثناء عمل بدأ تحت gate لا يوقف العملية؛ وإرسال الرد عبر شبكة لاحقاً ليس ذرياً مع lifecycle gate | توثيق هذه الحدود واختبارها؛ لا ادعاء بإلغاء عمليات الخادم أو تصفير الذاكرة |
| SEC-02g | sessionGeneration يرفض استجابة protected قديمة، لكنه لا يلغي طلباً جارياً ولا يضمن ترتيب الردود من الجلسة نفسها | اختبارات browser/network فعلية وreview لكل state consumer |
| SEC-02h | عملية audit best-effort؛ فقد الرد أو فشل audit لا يعني rollback للعملية | اختبارات result/audit منفصلة وتوثيق الدلالات |
| SEC-02i | ترويسة Origin الغائبة مسموحة؛ اعتماد bearer token في التطبيقات غير المتصفحة يجب اختباره، وProxy trust يجب ضبطه صراحةً خلف TLS termination | اختبارات origin/proxy من بيئة الاستضافة الفعلية |

## 7. خطة القبول المطلوبة لإغلاق SEC-02

- توليد قائمة آلية بكل route (method + pattern + metadata) ومقارنتها بهذا الجرد في CI؛ drift guard ساكن مدمج في PR #35، ويلزم إبقاؤه متزامناً مع أي تغيير.
- Kestrel integration tests: كل فئة route مع bearer token صحيح، غائب، خاطئ، قديم، منتهي، واستبدال الجلسة بين الفحص والتنفيذ.
- اختبار GET وPOST وDELETE وdownload/blob وstatic/catalog و410 endpoints.
- interleavings على lock/unlock/restore/rekey أثناء read/write/export؛ لا callback على runtime مستبدل أو متخلص منه.
- اختبارات مفقود الرد أو delayed body، session UI switch، toast، workspace snapshot وblob؛ لا استجابة قديمة تحدث جلسة جديدة.
- اختبار browser/network فعلي على Windows/WebView2 وعلى إعداد proxy/TLS مقصود، مع مراجعة مستقلة.
- تحديث issues #20/#22/#25 وإغلاق كل واحدة فقط بعد دليل قبولها.

## 8. مراجع التنفيذ الحالية

- src/NotaryPro.Web/Program.cs
- src/NotaryPro.Web/Services/SessionBoundWorkspace.cs
- src/NotaryPro.Web/Services/WorkspaceVaultManager.cs
- src/NotaryPro.Web/Hosting/OriginGuardMiddleware.cs
- src/NotaryPro.Web/Hosting/OriginGuard.cs
- src/api/client.ts
- docs/SECURITY-REVIEW.md
- GitHub #20: https://github.com/younestech31/SDC-OPN/issues/20
- GitHub #22: https://github.com/younestech31/SDC-OPN/issues/22
- GitHub #25: https://github.com/younestech31/SDC-OPN/issues/25

**النتيجة:** هناك ضوابط جيدة موجودة في المصدر (تحقق بعد gate وإعادة التحقق قبل runtime)، لكن هذا الجرد ساكن ولا يغلق SEC-02. المطلوب التالي اختبار route inventory فعلياً وإكمال مراجعة العمليات الداخلية القديمة والنتائج غير المؤكدة.
