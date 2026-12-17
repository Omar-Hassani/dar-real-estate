# تصميم قاعدة البيانات: منصة العقارات السورية

> SQL Server · EF Core 9 · ASP.NET Identity · NetTopologySuite
> الكود: `src/RealEstate.Domain` (الكيانات) و`src/RealEstate.Infrastructure/Persistence` (الإعدادات، الـ Seed، الـ Migrations)

---

## 0. القرارات التصميمية باختصار

| القرار | الاختيار | السبب |
|---|---|---|
| مفاتيح الكيانات التجارية | `Guid` تسلسلي (Sequential) | تظهر في الروابط والـ API، فلا يمكن تخمينها أو سحب البيانات بالتعداد (`/listings/1..N`). يولّدها EF Core بترتيب تسلسلي (`SequentialGuidValueGenerator`) فلا يتجزأ الفهرس العنقودي. تُولَّد على العميل قبل الحفظ، وهذا مفيد للرسائل في الوقت الحقيقي ولرفع الصور قبل حفظ الإعلان |
| مفاتيح الجداول المرجعية | `int` IDENTITY | قيم قليلة وثابتة يديرها الأدمن وتتكرر في كل فهرس بحث (4 بايت مقابل 16). معرّفاتها في الـ Seed ثابتة ومعروفة |
| مفتاح AuditLog | `long` IDENTITY | إدراج فقط، حجم ضخم جداً، ولا يظهر للمستخدم |
| رقم مرجعي مقروء | `ReferenceNumber bigint` من SQL SEQUENCE | للإعلان (#100245) وللدفعة (#500012)، يسهل على المستخدم ذكره عبر الهاتف ويُستخدم مفتاحاً للفهرس النصي |
| جدول الإعلان | جدول واحد عريض (إعلان + تفاصيل العقار) | كل فلاتر البحث في جدول واحد، فتجمع الفهارس المركّبة السعر والمنطقة والنوع والغرف بلا JOIN |
| تخزين السعر | `Price` + `CurrencyId` + **`PriceInUsd`** (قيمة مكررة عن قصد) | البحث والترتيب حسب السعر يمرّان عبر عمود واحد مفهرس مهما كانت عملة الإعلان. يُعاد حسابه عند الحفظ وبمهمة خلفية عند تغيّر سعر الصرف |
| المنطقة في الإعلان | `GovernorateId` + `CityId` + `NeighborhoodId` معاً (قيم مكررة) | الفلترة على أي مستوى بفهرس مباشر بلا JOIN على الهرمية |
| الحذف | Soft Delete مع Global Query Filter، وكل الـ FK بسلوك `Restrict` افتراضياً | الحذف الفعلي نادر (مهمة تنظيف/GDPR فقط)، ونتجنب مشكلة multiple cascade paths في SQL Server |
| الفهارس الفريدة | مفلترة بـ `WHERE [IsDeleted] = 0` | حذف سجل منطقياً لا يمنع إنشاء سجل جديد بنفس القيمة |
| الوقت | `datetime2` بتوقيت UTC دائماً (ValueConverter يضبط `Kind = Utc`) | المستخدمون في سوريا والخارج، والتحويل يتم في الواجهة |
| الأموال | `decimal(18,2)` كـ Convention عام | استثناءات صريحة: سعر الصرف `(18,6)`، النِّسب والدرجات `(5,4)` و`(7,2)`، المساحة `(10,2)` |
| الموقع | `geography` بـ SRID 4326 | حساب المسافات بالأمتار على الكرة الأرضية بدقة. تنبيه: في NTS يكون `X = Longitude` و`Y = Latitude` |

### BaseEntity وأين لا يُستخدم

```
BaseEntity<TKey> : Id, CreatedAt, UpdatedAt, CreatedBy, UpdatedBy, IsDeleted, DeletedAt, DeletedBy
BaseEntity       : BaseEntity<Guid>
LookupEntity     : Id(int), NameAr, NameEn, Slug, SortOrder, IsActive + حقول التدقيق (بلا Soft Delete)
```

أضفت `UpdatedBy` و`DeletedAt` و`DeletedBy` إلى ما طلبته، لأنها ضرورية للمساءلة عند المراجعة. تملأ `AuditableEntityInterceptor` هذه الحقول تلقائياً، وتحوّل كل `Remove()` إلى Soft Delete، وتكتب سجل AuditLog في نفس المعاملة.

| الكيان | لماذا يختلف |
|---|---|
| `LookupEntity` (أنواع، ميزات، جغرافيا، عملات...) | لا Soft Delete، بل `IsActive = false`، كي تبقى إعلانات قديمة تشير إليه دون أن يُخفيها الفلتر |
| `ApplicationUser` | Soft Delete **بدون** Global Filter: الإعلانات والرسائل تحتاج مؤلفها، والتسجيل يجب أن يكتشف حساباً محذوفاً بنفس الرقم |
| `RefreshToken` و`OtpCode` | قصيرة العمر، تُحذف فعلياً بمهمة تنظيف |
| `ListingAmenity` | جدول ربط بمفتاح مركّب، يرث فلتر الإعلان (`!Listing.IsDeleted`) |
| `AuditLog` | إدراج فقط، بلا FK، لا يُعدَّل ولا يُحذف |

### Enum أم جدول Lookup؟

**القاعدة:** إذا كان الكود يعتمد على القيمة (حالات الـ workflow ومنطق العمل) فهي **Enum** مخزّن كـ `tinyint` وتُترجم في ملفات i18n في Angular. وإذا كانت القيمة تحتاج اسماً عربياً وإنجليزياً **ويمكن للأدمن إضافتها أو تعديلها دون نشر نسخة جديدة** فهي **جدول**.

| جداول Lookup | Enums |
|---|---|
| PropertyType، Amenity، OwnershipType (يتغير قانونياً وقد يُضاف "فروغ" مثلاً)، ReportReason، PaymentMethod (تظهر محافظ جديدة مثل شام كاش وتحتاج تعليمات دفع)، Currency، SubscriptionPlan، المحافظة/المدينة/الحي | ListingStatus، OfferType، RentPeriod، AccountType، VerificationStatus، FinishingType (مرتّب، فيدعم فلتر "جيد فما فوق")، FurnishingStatus، PaymentStatus، ReportStatus، ModerationDecision... |
| | **[Flags]**: `Direction` (شمالي شرقي)، `PowerBackup` (شمسية + أمبيرات + مولدة)، `WaterSource` (نظامية + خزان)، لأن العقار يجمع أكثر من قيمة |

---

## 1. مخطط ERD

```mermaid
erDiagram
    Users ||--o| Agencies : "owns (OwnerId)"
    Agencies ||--o{ Users : "agents (AgencyId)"
    Users ||--o{ RefreshTokens : has
    Users ||--o{ OtpCodes : has
    Users ||--o{ VerificationDocuments : uploads
    Agencies ||--o{ VerificationDocuments : uploads
    Users ||--o{ UserRoles : ""
    Roles ||--o{ UserRoles : ""

    Governorates ||--o{ Cities : contains
    Cities ||--o{ Neighborhoods : contains

    Users ||--o{ Listings : publishes
    Agencies ||--o{ Listings : "lists"
    PropertyTypes ||--o{ Listings : classifies
    OwnershipTypes ||--o{ Listings : ""
    Currencies ||--o{ Listings : "priced in"
    Governorates ||--o{ Listings : ""
    Cities ||--o{ Listings : ""
    Neighborhoods ||--o{ Listings : ""
    Listings ||--o{ ListingMedia : has
    Listings ||--o{ ListingAmenities : has
    Amenities ||--o{ ListingAmenities : ""

    Currencies ||--o{ ExchangeRates : history
    Currencies ||--o{ SubscriptionPlans : ""
    SubscriptionPlans ||--o{ UserSubscriptions : ""
    Users ||--o{ UserSubscriptions : ""
    SubscriptionPlans ||--o{ ListingPromotions : ""
    Listings ||--o{ ListingPromotions : featured
    Users ||--o{ Payments : pays
    PaymentMethods ||--o{ Payments : ""
    Payments |o--o| UserSubscriptions : funds
    Payments |o--o| ListingPromotions : funds

    Users ||--o{ Favorites : ""
    Listings ||--o{ Favorites : ""
    Users ||--o{ SavedSearches : ""
    Listings ||--o{ Conversations : about
    Users ||--o{ Conversations : "initiator / recipient"
    Conversations ||--o{ Messages : contains
    Users ||--o{ Notifications : receives
    Users ||--o{ Reviews : "writes / receives"
    Agencies ||--o{ Reviews : receives
    Listings ||--o{ ViewingRequests : ""
    Users ||--o{ ViewingRequests : "requests / assigned"

    Users ||--o{ Reports : files
    Listings ||--o{ Reports : "reported"
    ReportReasons ||--o{ Reports : ""
    Listings ||--o{ ListingModerationLogs : history
    Listings ||--o{ PriceEstimates : AI
    Listings ||--o{ FraudChecks : AI

    Users {
        guid Id PK
        string PhoneNumber UK
        string FullName
        tinyint AccountType
        tinyint VerificationStatus
        guid AgencyId FK
    }
    Agencies {
        guid Id PK
        string NameAr
        string NameEn
        string LicenseNumber UK
        guid OwnerId FK
        int GovernorateId FK
        geography Location
    }
    Governorates {
        int Id PK
        string NameAr
        string NameEn
        string Slug UK
        geography Center
    }
    Cities {
        int Id PK
        int GovernorateId FK
        geography Center
    }
    Neighborhoods {
        int Id PK
        int CityId FK
        geography Center
    }
    Listings {
        guid Id PK
        bigint ReferenceNumber UK
        guid OwnerId FK
        guid AgencyId FK
        int PropertyTypeId FK
        tinyint OfferType
        tinyint Status
        decimal Price
        int CurrencyId FK
        decimal PriceInUsd
        decimal Area
        int GovernorateId FK
        int CityId FK
        int NeighborhoodId FK
        geography Location
    }
    ListingMedia {
        guid Id PK
        guid ListingId FK
        bool IsPrimary
        bigint PerceptualHash
    }
    ListingAmenities {
        guid ListingId PK
        int AmenityId PK
    }
    ExchangeRates {
        int Id PK
        int CurrencyId FK
        decimal Rate
        datetime EffectiveFrom
    }
    Payments {
        guid Id PK
        bigint ReferenceNumber UK
        guid UserId FK
        decimal Amount
        int PaymentMethodId FK
        tinyint Status
    }
    Conversations {
        guid Id PK
        guid ListingId FK
        guid InitiatorId FK
        guid RecipientId FK
    }
    Messages {
        guid Id PK
        guid ConversationId FK
        guid SenderId FK
    }
    PriceEstimates {
        guid Id PK
        guid ListingId FK
        decimal EstimatedPrice
        tinyint Indicator
        bool IsLatest
    }
    FraudChecks {
        guid Id PK
        guid ListingId FK
        decimal RiskScore
        tinyint Decision
        guid DuplicateOfListingId FK
    }
    AuditLogs {
        bigint Id PK
        guid UserId
        string EntityName
        string EntityId
    }
```

---

## 2. جداول الكيانات

> **أعمدة BaseEntity المشتركة** (موجودة في كل جدول يرث `BaseEntity` ولا تتكرر أدناه): `CreatedAt datetime2`، `UpdatedAt datetime2?`، `CreatedBy uniqueidentifier?`، `UpdatedBy uniqueidentifier?`، `IsDeleted bit`، `DeletedAt datetime2?`، `DeletedBy uniqueidentifier?`.
> **أعمدة LookupEntity المشتركة**: `Id int`، `NameAr nvarchar(150)`، `NameEn nvarchar(150)`، `Slug varchar(150)`، `SortOrder int`، `IsActive bit` + حقول التدقيق.
> الرمز ✓ يعني أن العمود يقبل NULL.

### 2.1 المستخدمون والحسابات

**Users** (`ApplicationUser : IdentityUser<Guid>`، مع أعمدة Identity القياسية: UserName، Email، PasswordHash، PhoneNumberConfirmed، LockoutEnd...)

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| PhoneNumber | varchar(20) | ✓ | E.164، **فريد** بين الحسابات غير المحذوفة، والمعرّف الأساسي للدخول |
| FullName | nvarchar(150) | | الاسم |
| WhatsAppNumber | varchar(20) | ✓ | |
| ProfileImageUrl | nvarchar(500) | ✓ | |
| PreferredLanguage | tinyint | | Enum: 1=عربي، 2=إنجليزي |
| AccountType | tinyint | | 1=فرد، 2=مكتب، 3=أدمن |
| VerificationStatus | tinyint | | 0=غير موثق ... 2=موثق |
| CountryOfResidence | char(2) | ✓ | ISO لبلد الإقامة، لتمييز السوريين في الخارج |
| AgencyId | uniqueidentifier | ✓ | FK إلى Agencies (الوكيل التابع لمكتب) |
| RatingAverage | decimal(3,2) | | قيمة مكررة من Reviews |
| RatingCount | int | | |
| LastLoginAt | datetime2 | ✓ | |
| CreatedAt | datetime2 | | **تاريخ التسجيل** |
| + UpdatedAt, CreatedBy, UpdatedBy, IsDeleted, DeletedAt, DeletedBy | | | |

**Agencies**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| NameAr / NameEn | nvarchar(200) | | |
| Slug | varchar(200) | | فريد، لرابط صفحة المكتب |
| DescriptionAr / DescriptionEn | nvarchar(2000) | ✓ | |
| LogoUrl | nvarchar(500) | ✓ | الشعار |
| LicenseNumber | nvarchar(50) | ✓ | رقم الترخيص (فريد) |
| VerificationStatus | tinyint | | |
| VerifiedAt | datetime2 | ✓ | |
| PhoneNumber | varchar(20) | | |
| WhatsAppNumber | varchar(20) | ✓ | |
| Email | nvarchar(256) | ✓ | |
| GovernorateId | int | | FK |
| CityId | int | ✓ | FK |
| AddressDetails | nvarchar(500) | ✓ | العنوان |
| Location | geography | ✓ | |
| RatingAverage / RatingCount | decimal(3,2) / int | | التقييم (قيمة مكررة) |
| OwnerId | uniqueidentifier | | FK إلى Users، فريد (مكتب واحد لكل مالك) |

**VerificationDocuments**: وثائق التوثيق، لمستخدم **أو** لمكتب

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| UserId | uniqueidentifier | ✓ | FK (CHECK: واحد فقط من UserId/AgencyId) |
| AgencyId | uniqueidentifier | ✓ | FK |
| DocumentType | tinyint | | هوية، جواز، ترخيص مكتب، سجل تجاري |
| FileKey | nvarchar(500) | | مفتاح في تخزين **خاص** وليس رابطاً عاماً |
| Status | tinyint | | |
| ReviewedById | uniqueidentifier | ✓ | FK إلى Users |
| ReviewedAt | datetime2 | ✓ | |
| ReviewNote | nvarchar(1000) | ✓ | |

**RefreshTokens** (بدون BaseEntity)

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| UserId | uniqueidentifier | | FK، Cascade |
| TokenHash | varchar(128) | | SHA-256 فريد، **لا نخزّن التوكن نفسه** |
| ExpiresAt / CreatedAt | datetime2 | | |
| CreatedByIp | varchar(45) | ✓ | |
| DeviceInfo | nvarchar(256) | ✓ | |
| RevokedAt | datetime2 | ✓ | |
| RevokedByIp | varchar(45) | ✓ | |
| ReplacedByTokenHash | varchar(128) | ✓ | لتدوير التوكن وكشف إعادة الاستخدام |

**OtpCodes** (بدون BaseEntity)

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| PhoneNumber | varchar(20) | | قد يوجد الرمز قبل وجود المستخدم (عند التسجيل) |
| UserId | uniqueidentifier | ✓ | FK |
| CodeHash | varchar(128) | | تجزئة الرمز |
| Purpose | tinyint | | تسجيل / دخول / استعادة كلمة المرور / تغيير الرقم |
| Channel | tinyint | | SMS / WhatsApp |
| CreatedAt / ExpiresAt | datetime2 | | |
| ConsumedAt | datetime2 | ✓ | |
| AttemptCount | tinyint | | لحماية الرمز من التخمين |
| IpAddress | varchar(45) | ✓ | |

### 2.2 الجغرافيا

| الجدول | الحقول الإضافية على LookupEntity | الفهرس الفريد |
|---|---|---|
| **Governorates** | `Center geography ✓` | Slug |
| **Cities** | `GovernorateId int` FK، `Center geography ✓` | (GovernorateId, Slug) |
| **Neighborhoods** | `CityId int` FK، `Center geography ✓` | (CityId, Slug) |

### 2.3 الجداول المرجعية (Lookups)

| الجدول | الحقول الإضافية |
|---|---|
| **PropertyTypes** | `Icon varchar(50) ✓`، `IsResidential bit`، `SupportsRooms bit` (للأرض = 0 فيُخفى حقل الغرف)، `SupportsFloors bit` |
| **Amenities** | `Icon varchar(50) ✓`، `Category tinyint` |
| **OwnershipTypes** | `DescriptionAr/En nvarchar(1000) ✓` |
| **ReportReasons** | `AppliesToListing bit`، `AppliesToUser bit` |
| **PaymentMethods** | `IsManual bit`، `RequiresReceipt bit`، `InstructionsAr/En nvarchar(1000) ✓` (رقم المحفظة أو الحساب) |
| **Currencies** | `Code char(3)` فريد، `SymbolAr/En nvarchar(10)`، `DecimalPlaces tinyint`، `IsBase bit` (فريد حين = 1) |

### 2.4 الإعلان

**Listings**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ReferenceNumber | bigint | | من SEQUENCE، فريد، ومفتاح الفهرس النصي |
| Slug | varchar(250) | | للـ SEO: `/listings/100245-shqa-lilbay-fi-almazza` |
| OwnerId | uniqueidentifier | | FK إلى Users |
| AgencyId | uniqueidentifier | ✓ | FK إلى Agencies |
| TitleAr / TitleEn | nvarchar(200) | ✓ | CHECK: أحدهما على الأقل |
| DescriptionAr / DescriptionEn | nvarchar(4000) | ✓ | |
| PropertyTypeId | int | | FK |
| OfferType | tinyint | | 1=بيع، 2=إيجار |
| RentPeriod | tinyint | ✓ | CHECK: إلزامي للإيجار وNULL للبيع |
| Price | decimal(18,2) | | CHECK > 0 |
| CurrencyId | int | | FK |
| PriceInUsd | decimal(18,2) | | قيمة مكررة للبحث والترتيب |
| IsNegotiable | bit | | |
| AdvancePaymentMonths | tinyint | ✓ | سلفة الإيجار (3/6/12 شهراً)، عرف سوري شائع |
| Status | tinyint | | 0 مسودة، 1 قيد المراجعة، 2 منشور، 3 مرفوض، 4 مباع، 5 مؤجر، 6 منتهي |
| PublishedAt / ExpiresAt | datetime2 | ✓ | |
| FeaturedUntil | datetime2 | ✓ | |
| ViewCount / FavoriteCount / ContactCount | int | | عدّادات |
| Area | decimal(10,2) | | المساحة م² |
| PlotArea | decimal(12,2) | ✓ | مساحة الأرض (فيلا، منزل عربي، مزرعة) |
| Bedrooms / Bathrooms / LivingRooms | tinyint | ✓ | غرف / حمامات / صالونات |
| Floor | smallint | ✓ | 0 أرضي، والسالب قبو |
| TotalFloors | tinyint | ✓ | |
| BuildYear | smallint | ✓ | |
| Direction | tinyint | | Flags |
| Finishing | tinyint | ✓ | عظم ← سوبر ديلوكس |
| Furnishing | tinyint | | غير مفروش / نصف مفروش / مفروش |
| OwnershipTypeId | int | ✓ | FK |
| ElectricityHours | tinyint | ✓ | 0..24 |
| PowerBackup | tinyint | | Flags: شمسية، أمبيرات، مولدة، UPS |
| WaterSource | tinyint | | Flags: نظامية، خزان، بئر |
| GovernorateId / CityId | int | | FK |
| NeighborhoodId | int | ✓ | FK (الريف قد لا يكون له حي) |
| AddressDetails | nvarchar(500) | ✓ | |
| Location | geography | ✓ | Point بـ SRID 4326 |
| HideExactLocation | bit | | تعيد الـ API عندها نقطة تقريبية |
| VirtualTourUrl | nvarchar(500) | ✓ | جولة 360 |
| PriceIndicator | tinyint | ✓ | آخر مؤشر من الذكاء الاصطناعي، لشارة "سعر ممتاز" |
| FraudRiskLevel | tinyint | ✓ | آخر مستوى خطر |

**ListingMedia**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ListingId | uniqueidentifier | | FK، Cascade |
| MediaType | tinyint | | صورة / فيديو / مخطط |
| StorageKey | nvarchar(500) | | |
| Url / ThumbnailUrl | nvarchar(1000) | / ✓ | |
| SortOrder | int | | الترتيب |
| IsPrimary | bit | | فهرس فريد مفلتر يضمن صورة رئيسية واحدة لكل إعلان |
| PerceptualHash | bigint | ✓ | pHash بطول 64 بت |
| Width / Height | int | ✓ | |
| FileSizeBytes | bigint | ✓ | |
| DurationSeconds | int | ✓ | للفيديو |

**ListingAmenities**: `ListingId uniqueidentifier` + `AmenityId int`، مفتاح أساسي مركّب.

### 2.5 العملات والمدفوعات

**ExchangeRates** (`BaseEntity<int>`): القيم بالليرة **الجديدة** (بعد حذف الصفرين)، لكل 1 USD

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | int | | PK |
| CurrencyId | int | | FK |
| RateType | tinyint | | 1=رسمي (المصرف المركزي)، 2=**السوق الموازية**، وهو المستخدم في كل التحويلات |
| BuyRate / SellRate | decimal(18,6) | | سعر الشراء والمبيع، CHECK: Sell ≥ Buy > 0 |
| MidRate | decimal(18,6) | | المتوسط، وهو قيمة التحويل |
| EffectiveFrom | datetime2 | | وقت الرصد، فريد مع (CurrencyId, RateType) |
| Source | tinyint | | 1=API، 2=يدوي |
| ProviderName | varchar(50) | ✓ | LiraScope / BankSyria |
| LockedUntil | datetime2 | ✓ | تجاوز يدوي من الأدمن: يوقف المزامنة الآلية حتى هذا الوقت |
| Note | nvarchar(500) | ✓ | |

#### مزامنة سعر الصرف الآلية (`Infrastructure/ExchangeRates`)

```
كل 30 دقيقة  ExchangeRateSyncService
  ├─ إذا وُجد سعر يدوي مقفل (LockedUntil > now) → تخطٍّ
  ├─ LiraScope  GET /api/v1/rates/latest?currencies=USD   (المصدر الأساسي، مجاني، بلا مفتاح، 60 طلب/دقيقة)
  │     └─ فشل/قيمة غير صالحة → BankSyria  GET /api/rates   (المصدر الاحتياطي)
  ├─ التحقق: 50 ≤ السعر ≤ 1000 (قيمة > 2000 تعني ليرة قديمة فتُقسم على 100)
  ├─ قفزة > 8% عن آخر سعر → لا تُقبل إلا إذا أكدها المزوّد الثاني (فرق ≤ 2%)
  ├─ يُخزَّن صف جديد فقط إذا تغيّر السعر ≥ 0.1% أو مرّت 6 ساعات
  └─ تغيّر ≥ 0.5% → إعادة حساب PriceInUsd لإعلانات الليرة على دفعات (5000) بـ UPDATE مباشر
```

- `IExchangeRateService.ToUsdAsync()` يُستدعى عند إنشاء أو تعديل الإعلان لملء `PriceInUsd`، مع تخزين السعر في الذاكرة 5 دقائق.
- كل الإعدادات في `appsettings.json` ضمن قسم `ExchangeRates`.
- اختُبر المزوّدان على البيانات الحية في 17-11-2026: LiraScope أعطى 149.50 / 150.00، وBankSyria أعطى 150 / 151، والسعر الرسمي 121.50 / 122.50.

**SubscriptionPlans** (LookupEntity +)

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| DescriptionAr/En | nvarchar(1000) | ✓ | |
| PlanType | tinyint | | اشتراك / إعلان مميز / رفع |
| Price | decimal(18,2) | | |
| CurrencyId | int | | FK |
| DurationDays | int | | |
| MaxActiveListings | int | ✓ | NULL = غير محدود |
| FeaturedListingsQuota | int | | |
| IsForAgenciesOnly | bit | | |

**UserSubscriptions**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| UserId | uniqueidentifier | | FK |
| AgencyId | uniqueidentifier | ✓ | FK (اشتراك مشترك بين وكلاء المكتب) |
| PlanId | int | | FK |
| Status | tinyint | | |
| StartsAt / EndsAt | datetime2 | ✓ | |
| FeaturedQuotaRemaining | int | | |
| AutoRenew | bit | | |
| PaymentId | uniqueidentifier | ✓ | FK |

**ListingPromotions**: سجل تمييز الإعلانات

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ListingId | uniqueidentifier | | FK |
| PlanId | int | | FK |
| StartsAt / EndsAt | datetime2 | | CHECK: EndsAt > StartsAt |
| PaymentId | uniqueidentifier | ✓ | FK (NULL إذا خُصم من رصيد الاشتراك) |
| UserSubscriptionId | uniqueidentifier | ✓ | FK |

**Payments**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ReferenceNumber | bigint | | رقم فاتورة من SEQUENCE، فريد |
| UserId | uniqueidentifier | | FK |
| Purpose | tinyint | | اشتراك / تمييز / خدمة معاينة |
| PlanId | int | ✓ | FK |
| ListingId | uniqueidentifier | ✓ | FK |
| Amount | decimal(18,2) | | CHECK > 0 |
| CurrencyId | int | | FK |
| PaymentMethodId | int | | FK |
| Status | tinyint | | Pending ← AwaitingVerification ← Completed/Rejected... |
| TransactionReference | nvarchar(100) | ✓ | رقم الحوالة، ومفهرس لكشف إيصال مكرر |
| ReceiptImageUrl | nvarchar(1000) | ✓ | صورة الإيصال |
| PayerNote | nvarchar(1000) | ✓ | |
| PaidAt | datetime2 | ✓ | |
| VerifiedById | uniqueidentifier | ✓ | FK إلى Users (الأدمن) |
| VerifiedAt | datetime2 | ✓ | |
| AdminNote | nvarchar(1000) | ✓ | |

### 2.6 التفاعل

**Favorites**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| UserId | uniqueidentifier | | FK، فريد مع ListingId |
| ListingId | uniqueidentifier | | FK |
| PriceAtSave | decimal(18,2) | ✓ | لإشعار "انخفض السعر" |

**SavedSearches**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| UserId | uniqueidentifier | | FK |
| Name | nvarchar(150) | | |
| FiltersJson | nvarchar(max) | | CHECK `ISJSON = 1` |
| OfferType | tinyint | ✓ | نسخة مكررة من أهم الفلاتر |
| PropertyTypeId / GovernorateId / CityId | int | ✓ | FK، كي تصفّي مهمة المطابقة بفهرس |
| NotificationsEnabled | bit | | |
| Frequency | tinyint | | فوري / يومي / أسبوعي |
| LastNotifiedAt | datetime2 | ✓ | |

**Conversations**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ListingId | uniqueidentifier | | FK، فريد مع InitiatorId |
| InitiatorId | uniqueidentifier | | FK (المهتم بالعقار) |
| RecipientId | uniqueidentifier | | FK (المعلن)، CHECK ≠ Initiator |
| LastMessageAt | datetime2 | ✓ | قيمة مكررة لصندوق الوارد |
| LastMessagePreview | nvarchar(200) | ✓ | |
| InitiatorUnreadCount / RecipientUnreadCount | int | | |
| IsBlockedByRecipient | bit | | |

**Messages**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ConversationId | uniqueidentifier | | FK، Cascade |
| SenderId | uniqueidentifier | | FK |
| MessageType | tinyint | | نص / صورة / رسالة نظام |
| Body | nvarchar(4000) | ✓ | CHECK: Body أو Attachment |
| AttachmentUrl | nvarchar(1000) | ✓ | |
| ReadAt | datetime2 | ✓ | |

**Notifications**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| UserId | uniqueidentifier | | FK، Cascade |
| Type | tinyint | | |
| TitleAr / TitleEn | nvarchar(200) | | |
| BodyAr / BodyEn | nvarchar(1000) | ✓ | |
| DataJson | nvarchar(2000) | ✓ | رابط عميق، مثل `{"listingId": "..."}` |
| IsRead | bit | | |
| ReadAt | datetime2 | ✓ | |

**Reviews**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ReviewerId | uniqueidentifier | | FK |
| TargetUserId | uniqueidentifier | ✓ | FK (CHECK: هدف واحد فقط، ولا تقييم للنفس) |
| TargetAgencyId | uniqueidentifier | ✓ | FK |
| ListingId | uniqueidentifier | ✓ | FK للسياق |
| Rating | tinyint | | CHECK بين 1 و5 |
| Comment | nvarchar(2000) | ✓ | |
| Status | tinyint | | بانتظار المراجعة / مقبول / مخفي |
| OwnerReply | nvarchar(2000) | ✓ | |
| OwnerRepliedAt | datetime2 | ✓ | |

**ViewingRequests**: طلبات المعاينة

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ListingId | uniqueidentifier | | FK |
| RequesterId | uniqueidentifier | | FK |
| ViewingType | tinyint | | حضوري / بالوكالة (تقرير من المنصة) / مكالمة فيديو |
| Status | tinyint | | |
| PreferredDate1 / PreferredDate2 / ScheduledAt | datetime2 | ✓ | |
| RequesterTimeZone | varchar(64) | ✓ | IANA، لأن مقدّم الطلب غالباً خارج سوريا |
| ProxyName / ProxyPhone | nvarchar(150) / varchar(20) | ✓ | قريب أو محامٍ يحضر عنه |
| Notes | nvarchar(2000) | ✓ | |
| AssignedToId | uniqueidentifier | ✓ | FK إلى المعاين المكلَّف |
| InspectionReport | nvarchar(4000) | ✓ | تقرير المعاينة |
| InspectionMediaJson | nvarchar(max) | ✓ | صور وفيديو المعاينة |
| CompletedAt | datetime2 | ✓ | |
| Fee | decimal(18,2) | ✓ | |
| FeeCurrencyId | int | ✓ | FK |
| PaymentId | uniqueidentifier | ✓ | FK |

### 2.7 الإدارة والذكاء الاصطناعي

**Reports**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ReporterId | uniqueidentifier | | FK |
| ListingId | uniqueidentifier | ✓ | FK (CHECK: إعلان أو مستخدم على الأقل) |
| ReportedUserId | uniqueidentifier | ✓ | FK |
| ReasonId | int | | FK إلى ReportReasons |
| Details | nvarchar(2000) | ✓ | |
| Status | tinyint | | مفتوح / قيد المراجعة / محلول / مرفوض |
| ActionTaken | tinyint | | لا شيء / تحذير / تعديل / حذف / إيقاف / حظر |
| AdminNote | nvarchar(2000) | ✓ | |
| HandledById | uniqueidentifier | ✓ | FK |
| HandledAt | datetime2 | ✓ | |

**ListingModerationLogs**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ListingId | uniqueidentifier | | FK |
| ReviewerId | uniqueidentifier | ✓ | FK (NULL للقرار الآلي) |
| FromStatus / ToStatus | tinyint | | |
| Decision | tinyint | | قبول / رفض / طلب تعديل / إلغاء نشر |
| Reason | nvarchar(1000) | ✓ | سبب يظهر للمعلن |
| InternalNote | nvarchar(2000) | ✓ | ملاحظة داخلية |

**PriceEstimates**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ListingId | uniqueidentifier | | FK، Cascade |
| EstimatedPrice | decimal(18,2) | | |
| EstimatedPriceLow / High | decimal(18,2) | ✓ | النطاق |
| CurrencyId | int | | FK |
| PricePerSqm | decimal(18,2) | ✓ | |
| Indicator | tinyint | | صفقة ممتازة ← مبالغ فيه |
| DeviationPercent | decimal(7,2) | | |
| ConfidenceScore | decimal(5,4) | | من 0 إلى 1 |
| ComparablesCount | int | | |
| ModelVersion | varchar(50) | | |
| CalculatedAt | datetime2 | | |
| IsLatest | bit | | فهرس فريد مفلتر: تقدير حالي واحد لكل إعلان |

**FraudChecks**

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | uniqueidentifier | | PK |
| ListingId | uniqueidentifier | | FK، Cascade |
| UserId | uniqueidentifier | ✓ | FK |
| RiskScore | decimal(5,4) | | |
| RiskLevel | tinyint | | |
| Decision | tinyint | | قبول آلي / للمراجعة / رفض آلي |
| SignalsJson | nvarchar(max) | | CHECK `ISJSON` |
| DuplicateOfListingId | uniqueidentifier | ✓ | FK إلى Listings |
| ModelVersion | varchar(50) | | |
| CheckedAt | datetime2 | | |
| ReviewOutcome | tinyint | ✓ | احتيال مؤكد / إنذار كاذب، لتحسين النموذج |
| ReviewedById | uniqueidentifier | ✓ | FK |
| ReviewedAt | datetime2 | ✓ | |

**AuditLogs** (بدون BaseEntity وبدون FK)

| الحقل | النوع | Null | الوصف |
|---|---|---|---|
| Id | bigint IDENTITY | | PK |
| UserId | uniqueidentifier | ✓ | |
| Action | tinyint | | إنشاء / تعديل / حذف منطقي / حذف |
| EntityName | varchar(100) | | |
| EntityId | varchar(128) | | يتسع للمفاتيح المركّبة (Guid|Guid) |
| OldValues / NewValues | nvarchar(max) | ✓ | JSON (تُستثنى كلمات المرور والتوكنات) |
| ChangedColumns | varchar(2000) | ✓ | |
| IpAddress | varchar(45) | ✓ | |
| UserAgent | nvarchar(512) | ✓ | |
| Timestamp | datetime2 | | |

---

## 3. العلاقات وسلوك الحذف

**السياسة:** `Restrict` افتراضياً على كل FK، لأن البيانات تُحذف منطقياً ولا يُحذف شيء فعلياً بسلسلة غير مقصودة. أما `Cascade` فهو فقط للأبناء الذين لا معنى لهم دون الأب، ويُفعَّل عند الحذف الفعلي في مهمة التنظيف. الحذف المنطقي لا يسري تلقائياً على الأبناء، وتتولى خدمة التطبيق ذلك عند الحاجة (مثلاً: حذف المستخدم يُخفي إعلاناته).

| العلاقة | النوع | الحذف | ملاحظة |
|---|---|---|---|
| Governorate ← City ← Neighborhood | 1:N | Restrict | لا يُحذف مستوى له أبناء |
| User ← Agency (Owner) | 1:0..1 | Restrict | فهرس فريد على OwnerId |
| Agency ← Users (Agents) | 1:N | Restrict | |
| User/Agency ← VerificationDocuments | 1:N | Restrict | |
| User ← RefreshTokens / OtpCodes / Notifications | 1:N | **Cascade** | بيانات شخصية تُحذف مع الحساب |
| User ← Listings | 1:N | Restrict | |
| Agency ← Listings | 1:N | Restrict | |
| PropertyType / Currency / OwnershipType / Geo ← Listings | 1:N | Restrict | المراجع تُعطَّل ولا تُحذف |
| Listing ← ListingMedia | 1:N | **Cascade** | |
| Listing ↔ Amenity (عبر ListingAmenities) | **M:N** | Cascade من الإعلان، Restrict من الميزة | |
| Listing ← PriceEstimates / FraudChecks | 1:N | **Cascade** | ناتج حسابي قابل لإعادة التوليد |
| Listing ← ModerationLogs / Reports / Favorites / Conversations / ViewingRequests / Promotions / Payments | 1:N | Restrict | سجلات قانونية ومالية تُحفظ |
| Conversation ← Messages | 1:N | **Cascade** | |
| User ← Conversations (Initiator, Recipient) | 1:N ×2 | Restrict | |
| Currency ← ExchangeRates | 1:N | Restrict | |
| Plan ← UserSubscriptions / ListingPromotions | 1:N | Restrict | |
| Payment ← UserSubscription / ListingPromotion / ViewingRequest | 1:0..1 | Restrict | |
| User/Agency ← Reviews (Target) | 1:N | Restrict | CHECK هدف واحد |
| Users ↔ Roles | **M:N** | Cascade (Identity) | |
| AuditLogs | — | — | بلا FK عن قصد |

---

## 4. الفهارس والأداء (مئات آلاف الإعلانات)

### فهارس البحث على Listings (كلها مفلترة بـ `Status = Published AND IsDeleted = 0`)

الفهارس المفلترة تحتوي الإعلانات المنشورة فقط، وهي جزء من الجدول الكلي (مسودات، منتهية، مباعة...)، فتصبح أصغر وأسرع ولا تتأثر بتحديثات المسودات.

| الفهرس | المفاتيح | INCLUDE | يخدم |
|---|---|---|---|
| IX_Listings_Search_City | CityId, OfferType, PropertyTypeId, **PriceInUsd** | NeighborhoodId, Area, Bedrooms, PublishedAt, FeaturedUntil | "شقق للإيجار في حمص بين 200 و400$" (أشيع استعلام) |
| IX_Listings_Search_Governorate | GovernorateId, OfferType, PropertyTypeId, PriceInUsd | CityId, Area, Bedrooms, PublishedAt, FeaturedUntil | البحث على مستوى المحافظة |
| IX_Listings_Search_Neighborhood | NeighborhoodId, OfferType, PriceInUsd | PropertyTypeId, Area, Bedrooms, PublishedAt | صفحة الحي |
| IX_Listings_Search_Type_Newest | OfferType, PropertyTypeId, PublishedAt DESC | PriceInUsd, CityId | التصفح على مستوى البلد، الأحدث أولاً |
| IX_Listings_Featured | FeaturedUntil | | شريط الإعلانات المميزة |
| **SIX_Listings_Location** | Spatial (GEOGRAPHY_AUTO_GRID) | | "بالقرب مني"، البحث بنطاق الخريطة |
| **Full-Text** | TitleAr, DescriptionAr (1025) · TitleEn, DescriptionEn (1033) | | البحث النصي بـ `CONTAINS`/`FREETEXT` |

وفهارس تشغيلية: (OwnerId, Status) لصفحة "إعلاناتي"، و(Status, CreatedAt) لطابور المراجعة، وExpiresAt لمهمة إنهاء الإعلانات، وReferenceNumber فريد.
ولا يُنشأ فهرس للحالة وحدها، فهي ضعيفة الانتقائية.

### توصيات أداء أخرى

1. **العدّادات** (`ViewCount`): لا تُحدَّث مع كل مشاهدة، بل تُجمع في Redis أو في الذاكرة ثم تُكتب دفعة واحدة كل دقيقة. الكتابة الفورية تسبب تنافس أقفال على صف الإعلان الساخن.
2. **صفحات النتائج**: استخدم Keyset Pagination (`WHERE (PublishedAt, Id) < (@last...)`) بدل `OFFSET` للصفحات العميقة.
3. **كشف الصور المكررة**: التطابق التام يمر عبر فهرس `PerceptualHash`. للتشابه (مسافة Hamming ≤ 8) اقسم الـ hash إلى 4 أجزاء × 16 بت في أعمدة مفهرسة (LSH banding): صورتان متشابهتان تتطابقان في جزء واحد على الأقل، فتُجلب المرشحات بفهرس ثم تُحسب المسافة في التطبيق. أُضيف هذا لاحقاً عند الحاجة.
4. **AuditLogs و Messages و Notifications** ستكون الأضخم: سياسة احتفاظ (أرشفة AuditLog بعد 12 شهراً، وحذف الإشعارات المقروءة بعد 90 يوماً)، والتقسيم (Partitioning) حسب الشهر عند تجاوز عشرات الملايين.
5. **PriceInUsd**: عند تغيّر سعر السوق الموازية ≥ 0.5% تحدّث `ExchangeRateSyncService` إعلانات الليرة على دفعات (`ExecuteUpdate` بـ 5000 صف حسب ReferenceNumber).
6. `SplitQuery` مفعّل افتراضياً لتجنب الانفجار الديكارتي عند `Include(Media).Include(Amenities)`.

---

## 5. الـ Seed Data

| البيانات | العدد | المصدر |
|---|---|---|
| المحافظات | 14 مع إحداثيات المركز (تقريبية) | `Seed/SeedData.Geography.cs` |
| المدن والمناطق | 69 (أبرز المدن ومراكز المناطق) | المعرّف = رقم المحافظة×100 + n |
| أحياء دمشق | 12 كعينة (المزة، المالكي، أبو رمانة...) | المعرّف = رقم المدينة×100 + n |
| أنواع العقار | 8 المطلوبة + 2 مقترحة (بناء كامل، مستودع) | `Seed/SeedData.cs` |
| الميزات | 15 (منها مطبخ راكب، خط أرضي، سخان شمسي) | |
| أنواع الملكية | 5 | |
| العملات | USD (الأساسية)، SYP = **الليرة الجديدة** | بلا سعر صرف في الـ Seed: تجلبه المزامنة عند أول إقلاع |
| أسباب البلاغ | 9 | |
| طرق الدفع | 7 (سيريتل كاش، MTN كاش، شام كاش، حوالة...) | بطاقة الدفع معطّلة حتى ربط بوابة |
| الخطط | 4 بأسعار مبدئية | للتأكيد مع الإدارة |
| الأدوار | User, Agency, Moderator, Admin | يُميَّز مالك المكتب عن وكلائه بالحقل Agency.OwnerId |

حساب الأدمن لا يُنشأ بـ HasData لأن كلمة المرور تحتاج تجزئة، بل بـ Seeder يعمل عند الإقلاع (الخطوة التالية).

---

## 6. الـ Migrations

```bash
# مرة واحدة: أداة EF موجودة في .config/dotnet-tools.json
dotnet tool restore

# أُنشئت مسبقاً:
#   InitialCreate                 : 41 جدولاً، فهارس، CHECKs، SEQUENCEs، Seed
#   AddSpatialAndFullTextIndexes  : SQL يدوي للفهارس المكانية والنصية
dotnet ef migrations add InitialCreate \
  --project src/RealEstate.Infrastructure \
  --startup-project src/RealEstate.API \
  --output-dir Persistence/Migrations

# التطبيق على قاعدة البيانات (بعد ضبط ConnectionStrings:DefaultConnection في appsettings.json)
dotnet ef database update --project src/RealEstate.Infrastructure --startup-project src/RealEstate.API

# أو توليد سكربت SQL للمراجعة أو للإنتاج
dotnet ef migrations script --idempotent -o deploy.sql --project src/RealEstate.Infrastructure --startup-project src/RealEstate.API
```

> **Full-Text Search** غير مدعوم في LocalDB. الـ migration تتحقق من `IsFullTextInstalled` وتتخطى الفهرس النصي مع تحذير بدل أن تفشل. استخدم SQL Server Developer Edition (مجانية) أو Docker: `mcr.microsoft.com/mssql/server:2022-latest` (يتطلب تثبيت حزمة FTS في الصورة).
