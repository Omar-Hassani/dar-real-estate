# بنية الـ Backend: منصة العقارات السورية

> ASP.NET Core 9 Web API · Clean Architecture · EF Core 9 + SQL Server · ASP.NET Identity + JWT

## 1. التشغيل محلياً

```bash
dotnet tool restore                       # dotnet-ef
dotnet user-secrets set "Jwt:SigningKey" "<64 حرفاً عشوائياً>" --project src/RealEstate.API
dotnet user-secrets set "Seed:AdminPhone" "09xxxxxxxx"         --project src/RealEstate.API
dotnet user-secrets set "Seed:AdminPassword" "<كلمة مرور قوية>" --project src/RealEstate.API
# اضبط ConnectionStrings:DefaultConnection (user-secrets أو appsettings.Development.json)، مثال للنسخة المحلية:
#   Server=.\SQLEXPRESS;Database=RealEstate;Trusted_Connection=True;TrustServerCertificate=True
dotnet run --project src/RealEstate.API --launch-profile https
# Swagger: https://localhost:7080/swagger   ·   Health: /health/live , /health/ready
```

- في بيئة **Development** تُطبَّق الـ Migrations تلقائياً (`Database:MigrateOnStartup`)، ويُنشأ حساب الأدمن الأول من الـ Seed.
- رمز الـ **OTP** يظهر في الـ Log (`[DEV Sms] To +963...`) لأن مزوّد SMS الحقيقي لم يُربط بعد.
- **Full-Text Search**: مفعّل افتراضياً في `appsettings.json` ومعطّل في Development، لأن LocalDB لا يدعمه. نسخة SQL Server كاملة تدعمه (مع خدمة MSSQLFDLauncher)، فيمكن تفعيله فيها.

### الاختبارات

```bash
dotnet test                                          # 80 Unit Test، وتُتخطّى Integration Tests
# Integration Tests على SQL Server حقيقي (Docker مع Testcontainers، أو خادم موجود):
$env:RUN_INTEGRATION_TESTS="1"
$env:TEST_SQL_CONNECTION="Server=(localdb)\MSSQLLocalDB;Trusted_Connection=True;TrustServerCertificate=True"
dotnet test tests/RealEstate.IntegrationTests        # تُنشأ قاعدة مؤقتة وتُحذف بعد الانتهاء
```

## 2. الطبقات

```
API ──► Application ──► Domain
 └────► Infrastructure ──► Application
```

| المشروع | المسؤولية | لا يعرف عن |
|---|---|---|
| **Domain** | الكيانات، الـ Enums، Value Objects (`PhoneNumber`, `GeoCoordinate`, `Slug`)، آلة حالات الإعلان (`ListingStateMachine` + `Listing.Behavior`)، Domain Exceptions | أي إطار عمل |
| **Application** | الخدمات حسب الميزة (Feature folders)، DTOs، Validators (FluentValidation)، Mapster، الواجهات، ملفات الترجمة (`Resources/messages.tsv` ← `.resx`) | SQL Server، HTTP، ImageSharp |
| **Infrastructure** | `ApplicationDbContext` (يطبّق `IApplicationDbContext`)، Interceptor للتدقيق والـ Soft Delete، Identity (JWT، Refresh Rotation، OTP)، التخزين (Local / S3)، الصور (ImageSharp)، SMS/Email، Nominatim، أسعار الصرف، Background Jobs | HTTP |
| **API** | Controllers رقيقة، `GlobalExceptionHandler`، `FluentValidationFilter`، Policies، Rate Limiting، CORS، Versioning، Swagger، Serilog، Health Checks | منطق الأعمال |

## 3. قرارات مطبّقة

| القرار | السبب |
|---|---|
| Services عادية بدل MediatR | MediatR وAutoMapper وFluentAssertions أصبحت تجارية (2025). الخدمات أبسط للفريق وأسهل في التتبع |
| `IApplicationDbContext` بدل Generic Repository | EF Core يطبّق النمطين أصلاً. نحتفظ بقوة `IQueryable` (Projection، المكانية، AsNoTracking) |
| Mapster للبسيط، وProjection يدوي للبحث | الاستعلام الأهم أداءً يبقى تحت السيطرة الكاملة |
| قواعد ملكية الإعلان في طبقة Application (`ListingAccess`) | تُطبَّق نفسها من أي نقطة دخول (API، Jobs، الاختبارات) |
| Refresh Token في Cookie من نوع HttpOnly للويب، وفي الـ body للموبايل (`X-Client-Type: mobile`) | حماية من سرقة التوكن عبر XSS |
| تعديل نص أو موقع أو صور إعلان منشور يعيده للمراجعة، أما السعر فلا | منع التلاعب بعد الموافقة دون إزعاج المعلن |
| رقم المعلن يُكشف فقط عبر `POST /listings/{id}/contact` لمستخدم مسجل | حماية من سحب الأرقام آلياً، وإحصائية تواصل |
| مدة الإعلان 60 يوماً، وحد 5 إعلانات نشطة مجاناً | قابلة للتعديل في `Listings` ضمن appsettings |
| Culture الطلب: الواجهة (UI) فقط هي التي تتغير (ar/en)، والتنسيق ثابت | تواريخ ميلادية وأرقام لاتينية دائماً، دون تقويم هجري غير مقصود |
| ImageSharp **4.1** | النسخة 3.1.12 عليها ثغرات أمنية معروفة (NU1903). ترخيصها مجاني للشركات التي تقل إيراداتها عن مليون دولار سنوياً |
| حذف EXIF و GPS من الصور | خصوصية: صور الهاتف تحمل موقع المنزل الدقيق |

## 4. الـ Endpoints (المسارات كلها تبدأ بـ `/api/v1`)

| المجموعة | المسارات |
|---|---|
| Auth | `POST auth/otp/send` · `otp/verify` · `register` · `login` · `refresh` · `logout` · `password/forgot` · `password/reset` · `password/change` · `GET auth/me` |
| Users | `GET/PUT users/me` · `PUT/DELETE users/me/avatar` · `GET users/{id}` · `GET users/{id}/listings` · `POST users/{id}/reports` |
| Agencies | `POST agencies` · `GET/PUT agencies/me` · `PUT agencies/me/logo` · `POST agencies/me/documents` · `GET agencies/{slug}` · `GET agencies/{slug}/listings` |
| Locations | `GET locations/governorates` · `governorates/{id}/cities` · `cities/{id}/neighborhoods` · `search?q=` · `resolve?lat=&lng=` |
| Lookups | `GET lookups` · `lookups/property-types` · `amenities` · `ownership-types` · `currencies` · `report-reasons` |
| Exchange rates | `GET exchange-rates/current` · `exchange-rates/history?days=` |
| Listings | `POST listings` · `PUT/DELETE listings/{id}` · `GET listings/{id}` · `GET listings/{id}/edit` · `GET listings/slug/{slug}` · `POST listings/{id}/submit` · `PATCH listings/{id}/status` · `POST listings/{id}/renew` · `GET listings/mine` · `GET listings/mine/summary` · `GET listings/{id}/similar` · `POST listings/{id}/contact` · `POST listings/{id}/reports` |
| Media | `POST listings/{id}/media` · `PUT listings/{id}/media/order` · `PUT listings/{id}/media/{mediaId}/primary` · `DELETE listings/{id}/media/{mediaId}` |
| Search | `GET search/listings` · `search/listings/count` · `search/listings/map` |
| Favorites | `GET favorites` · `GET favorites/ids` · `POST/DELETE favorites/{listingId}` |
| Saved searches | `GET/POST saved-searches` · `PATCH/DELETE saved-searches/{id}` |
| Admin | `admin/listings/pending` · `admin/listings/{id}` (+ `approve`, `reject`, `unpublish`) · `admin/reports` · `admin/users` (+ `ban`, `unban`, `roles`) · `admin/agencies` (+ `documents/{docId}`, `verify`, `reject`) · `admin/exchange-rates` (+ `lock`, `sync`) · `admin/stats/overview` |

تفاصيل كل Endpoint (الطلب والاستجابة والصلاحية) موجودة في Swagger، وتُولَّد من تعليقات XML.

## 5. شكل الاستجابة الموحد

```json
{ "success": false, "message": "لا يمكن تنفيذ هذا الإجراء والإعلان في حالة منشور.",
  "errors": [{ "field": "", "message": "", "code": "Listing.InvalidStatusTransition" }], "traceId": "..." }
```

| الحالة | المعنى |
|---|---|
| 400 | فشل التحقق، و`errors[].field` بصيغة camelCase |
| 401 / 403 | غير مسجل / لا يملك الصلاحية |
| 404 | غير موجود |
| 409 | تعارض (مكرر) |
| 422 | قاعدة عمل، و`errors[0].code` ثابت يمكن للواجهة الاعتماد عليه |
| 429 | تجاوز حد الطلبات (مع ترويسة Retry-After) |
| 500 | خطأ داخلي |

## 6. التحقق المنجز

- **اختبار شامل عبر HTTP** على LocalDB: 67 فحصاً ناجحاً. تشمل التسجيل بـ OTP، تدوير التوكن، رفع الصور وتحويلها إلى WebP، دورة المراجعة، البحث بالليرة، البحث بنصف القطر وبالـ Bounding Box، المفضلة والبلاغات، وسعر الصرف اليدوي.
- **80 Unit Test** و**4 Integration Tests** على SQL Server حقيقي.
- أخطاء اكتُشفت وأُصلحت خلال التحقق:
  1. فهرس Full-Text داخل `IF` يفشل عند الترجمة، فاستُبدل بـ `EXEC` داخل TRY/CATCH.
  2. الـ Migration لم يكن قابلاً لإعادة التشغيل، فصار Idempotent.
  3. `AuditLogs.EntityId` كان أقصر من المفاتيح المركّبة.
  4. تسلسل `geography` كان يكسر الـ AuditLog، فصار يُكتب بصيغة WKT.
  5. تعديل السعر وحده كان يعيد الإعلان للمراجعة (150 مقابل 150.00).
  6. استعلام الإحصائيات لم يكن قابلاً للترجمة إلى SQL.
  7. رسائل الأخطاء الإنجليزية كانت تظهر بالعربية بسبب ترتيب الـ Middleware.
  8. إرسال إعلان منشور للمراجعة كان مسموحاً.
  9. حدود سوريا الجغرافية كانت تقبل بيروت.
