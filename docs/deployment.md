# نشر منصة دار على الإنتاج

دليل لمن يجهّز الخادم. يغطي ما يلزم لتعمل المنصة كاملة: الموقع، والـ API، والمحادثات اللحظية، والإشعارات، والمهام الخلفية.

الملفات الجاهزة:

- `deploy/api.env.example`: كل متغيرات البيئة للـ API مع قيم بديلة.
- `deploy/nginx.conf.example`: إعداد nginx أمام الخدمتين.

## 1. المكوّنات

| المكوّن | التشغيل | المنفذ الداخلي |
|---|---|---|
| الـ API (.NET 9) | `dotnet RealEstate.API.dll` (أو حاوية) | 8080 |
| الموقع (Angular SSR على Node 20+) | `node dist/realestate-web/server/server.mjs` | 4000 |
| SQL Server | مع Full-Text Search مفعّل | 1433 |
| Redis | اختياري: فقط عند تشغيل أكثر من نسخة من الـ API | 6379 |
| nginx | أمام الجميع، مع شهادة TLS | 443 |

كل شيء يظهر للزائر على أصل واحد (`https://<your-domain>`). يوجّه nginx المسارات `/api` و`/uploads` و`/hubs` و`/hangfire` إلى الـ API، والباقي إلى خادم SSR.

## 2. إعدادات الـ API

انسخ `deploy/api.env.example` إلى مخزن الأسرار لديك واملأ القيم. أهمها:

| الإعداد | لماذا هو ضروري |
|---|---|
| `Jwt__SigningKey` | 64 حرفاً عشوائياً على الأقل. تغييره يُخرج كل المستخدمين. |
| `ForwardedHeaders__Enabled=true` مع `KnownNetworks` أو `KnownProxies` | بدونه يظهر كل الزوار بعنوان IP واحد هو عنوان nginx، فتُطبَّق حدود الطلبات على الجميع معاً ويتعطل تسجيل الدخول. ويتكرر أيضاً التحويل إلى https. |
| `DataProtection__KeysPath` (مجلد على volume دائم) | مفاتيح توقيع روابط صور المحادثات، وكوكي لوحة المهام، وروابط استعادة كلمة المرور. إذا ضاعت عند إعادة التشغيل تتعطل هذه كلها. مع عدة نسخ يكفي ضبط Redis، فالمفاتيح تُخزَّن فيه تلقائياً. |
| `WebPush__PublicKey` / `PrivateKey` / `Subject` | إشعارات المتصفح. بدونها تُعرض للمستخدم "غير متاحة". |
| `Email__*` | بريد الإشعارات والملخص الأسبوعي (SMTP). |
| `Storage__*` | صور الإعلانات وصور المحادثات الخاصة. مع `Local` يجب حفظ `wwwroot/uploads` و`App_Data/private` على volume دائم. |
| `Site__PublicUrl` | تُبنى منه الروابط في البريد والإشعارات وخريطة الموقع. |

### توليد مفاتيح VAPID (مرة واحدة)

```bash
node -e "const e=require('crypto').createECDH('prime256v1');e.generateKeys();const b=x=>x.toString('base64url');console.log('PublicKey='+b(e.getPublicKey()));console.log('PrivateKey='+b(e.getPrivateKey()))"
```

- المفتاح العام يُرسل للمتصفحات، فلا بأس بظهوره.
- المفتاح الخاص سرّي.
- تغيير الزوج لاحقاً يُبطل كل اشتراكات المتصفحات، فيحتاج المستخدمون لإعادة التفعيل.

## 3. قاعدة البيانات

- **التهجيرات خطوة نشر مستقلة**، وليست عند تشغيل الـ API (`Database__MigrateOnStartup=false`). ابنِ حزمة التهجير وشغّلها قبل تشغيل النسخة الجديدة:

  ```bash
  dotnet ef migrations bundle --project src/RealEstate.Infrastructure --startup-project src/RealEstate.API -o efbundle
  ./efbundle --connection "<connection-string>"
  ```

- **Hangfire** ينشئ جداوله في مخطط `hangfire` تلقائياً عند أول تشغيل، خارج تهجيرات EF.
- **Full-Text Search** مطلوب للبحث النصي (`Search__UseFullTextSearch=true`).

## 4. خادم الموقع (SSR)

| المتغير | القيمة |
|---|---|
| `PORT` | `4000` |
| `API_ORIGIN` | عنوان الـ API الداخلي، مثل `http://127.0.0.1:8080` (يُستخدم للعرض على الخادم) |
| `SITE_URL` | `https://<your-domain>` (لملف robots.txt) |
| `NG_ALLOWED_HOSTS` | `<your-domain>`. بدونه يعود العرض للمتصفح فقط ويضيع الـ SEO. |

البناء: `npm ci && npm run build` داخل `web/`.

## 5. nginx

استخدم `deploy/nginx.conf.example`. نقاط لا تُنسى:

- **`/hubs/`**: يحتاج `Upgrade` و`Connection` لترقية WebSocket، ومهلة طويلة، و`proxy_buffering off` لبديل Server-Sent Events.
- **`client_max_body_size 220m`**: رفع 20 صورة إعلان دفعة واحدة.
- **ترويسات `X-Forwarded-*`**: تعمل مع `ForwardedHeaders__Enabled` في الـ API.

## 6. التوسّع إلى أكثر من نسخة من الـ API

1. اضبط `SignalR__Redis__ConnectionString`. يفعّل هذا ثلاثة أشياء: ناقل SignalR بين النسخ، وتتبّع الحضور (متصل الآن) في Redis، وتخزين مفاتيح Data Protection فيه.
2. **فعّل الجلسات اللاصقة** (sticky sessions، مثل `ip_hash` في المثال)، لأن SignalR يفاوض في طلب ثم يتصل في طلب ثانٍ ويجب أن يصلا للنسخة نفسها.
3. Hangfire مشترك عبر SQL Server ولا يحتاج إعداداً إضافياً.
4. حدود إرسال الرسائل في المحادثة محفوظة في ذاكرة كل نسخة، فالحد الفعلي يتضاعف بعدد النسخ. هذا مقبول، ويمكن نقله إلى Redis لاحقاً إن لزم.

## 7. بعد النشر: تحقّق سريع

| الفحص | المتوقع |
|---|---|
| `GET /health/ready` | `Healthy` |
| فتح الموقع وتسجيل الدخول | يعمل، والهيدر يُظهر الجرس |
| أدوات المطوّر ← Network ← `hubs/notifications` | اتصال WebSocket (101) يبقى مفتوحاً |
| إرسال رسالة بين حسابين | تصل فوراً، مع ✓✓ عند القراءة |
| إعدادات الإشعارات ← تفعيل إشعارات المتصفح ← إشعار تجريبي | يظهر إشعار النظام، والضغط عليه يفتح صفحة الإعدادات |
| لوحة الإدارة ← "المهام الخلفية" | تفتح لوحة Hangfire، والمهام الدورية مسجّلة |
| إعادة تشغيل الـ API ثم فتح صورة في محادثة قديمة | تُفتح (المفاتيح محفوظة) |

## 8. قبل الإطلاق: قرارات مفتوحة

- مزوّد SMS (حالياً يُكتب في السجل فقط).
- ترخيص ImageSharp للاستخدام التجاري، أو البديل SkiaSharp.
- مراجعة قائمة الكلمات المحظورة في المحادثات (`Chat__BlockedWords`).
- المراجعة القانونية لنصوص الشروط والخصوصية.
- مفتاح LiraScope لسعر الصرف.
