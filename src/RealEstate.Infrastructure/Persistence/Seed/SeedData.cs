using RealEstate.Domain.Entities.Finance;
using RealEstate.Domain.Entities.Identity;
using RealEstate.Domain.Entities.Lookups;
using RealEstate.Domain.Enums;
using Microsoft.EntityFrameworkCore;

namespace RealEstate.Infrastructure.Persistence.Seed;

/// <summary>
/// Static reference data seeded through migrations (HasData).
/// RULES: fixed IDs, fixed dates (never DateTime.UtcNow), never renumber an existing ID.
/// Users (admin) are NOT seeded here (password hashing) => runtime seeder at startup.
/// </summary>
internal static partial class SeedData
{
    internal static readonly DateTime SeedDate = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    public static void Apply(ModelBuilder b)
    {
        SeedGeography(b);
        SeedRoles(b);
        SeedCurrencies(b);
        SeedPropertyTypes(b);
        SeedAmenities(b);
        SeedOwnershipTypes(b);
        SeedReportReasons(b);
        SeedPaymentMethods(b);
        SeedPlans(b);
    }

    private static void SeedRoles(ModelBuilder b)
    {
        b.Entity<ApplicationRole>().HasData(
            Role("a1d7c6f0-0000-4000-8000-000000000001", "Admin"),
            Role("a1d7c6f0-0000-4000-8000-000000000002", "Moderator"),
            Role("a1d7c6f0-0000-4000-8000-000000000003", "Agency"),
            Role("a1d7c6f0-0000-4000-8000-000000000005", "User"));

        static ApplicationRole Role(string id, string name) => new()
        {
            Id = Guid.Parse(id), Name = name, NormalizedName = name.ToUpperInvariant(), ConcurrencyStamp = id
        };
    }

    private static void SeedCurrencies(ModelBuilder b)
    {
        b.Entity<Currency>().HasData(
            new Currency { Id = 1, Code = "USD", NameAr = "دولار أمريكي", NameEn = "US Dollar", Slug = "usd", SymbolAr = "$", SymbolEn = "$", DecimalPlaces = 2, IsBase = true, SortOrder = 1, CreatedAt = SeedDate },
            // SYP = the NEW Syrian pound (100 old = 1 new, since 2026-01-01). Old-pound amounts are never stored.
            new Currency { Id = 2, Code = "SYP", NameAr = "ليرة سورية (الجديدة)", NameEn = "Syrian Pound (new)", Slug = "syp", SymbolAr = "ل.س", SymbolEn = "SYP", DecimalPlaces = 0, IsBase = false, SortOrder = 2, CreatedAt = SeedDate });
        // No ExchangeRate seed on purpose: ExchangeRateSyncService fetches the live parallel-market rate at startup.
    }

    private static void SeedPropertyTypes(ModelBuilder b)
    {
        var i = 0;
        b.Entity<PropertyType>().HasData(
            T("شقة", "Apartment", "apartment", "building", residential: true, rooms: true, floors: true),
            T("منزل عربي", "Arabic House", "arabic-house", "home", residential: true, rooms: true, floors: false),
            T("فيلا", "Villa", "villa", "villa", residential: true, rooms: true, floors: false),
            T("أرض", "Land", "land", "land", residential: false, rooms: false, floors: false),
            T("محل تجاري", "Shop", "shop", "store", residential: false, rooms: false, floors: true),
            T("مكتب", "Office", "office", "briefcase", residential: false, rooms: true, floors: true),
            T("مزرعة", "Farm", "farm", "tree", residential: true, rooms: true, floors: false),
            T("شاليه", "Chalet", "chalet", "umbrella-beach", residential: true, rooms: true, floors: false),
            // Suggested extras (common on the Syrian market):
            T("بناء كامل", "Whole Building", "building", "city", residential: true, rooms: false, floors: false),
            T("مستودع", "Warehouse", "warehouse", "warehouse", residential: false, rooms: false, floors: false));

        PropertyType T(string ar, string en, string slug, string icon, bool residential, bool rooms, bool floors) => new()
        {
            Id = ++i, NameAr = ar, NameEn = en, Slug = slug, Icon = icon, IsResidential = residential,
            SupportsRooms = rooms, SupportsFloors = floors, SortOrder = i, IsActive = true, CreatedAt = SeedDate
        };
    }

    private static void SeedAmenities(ModelBuilder b)
    {
        var i = 0;
        b.Entity<Amenity>().HasData(
            A("مصعد", "Elevator", "elevator", "elevator", AmenityCategory.Building),
            A("موقف سيارات", "Parking", "parking", "car", AmenityCategory.Building),
            A("تدفئة مركزية", "Central Heating", "central-heating", "fire", AmenityCategory.Interior),
            A("تكييف", "Air Conditioning", "air-conditioning", "snowflake", AmenityCategory.Interior),
            A("شرفة", "Balcony", "balcony", "balcony", AmenityCategory.Interior),
            A("تراس", "Terrace", "terrace", "terrace", AmenityCategory.Exterior),
            A("حديقة", "Garden", "garden", "leaf", AmenityCategory.Exterior),
            A("مسبح", "Swimming Pool", "swimming-pool", "pool", AmenityCategory.Exterior),
            A("حراسة / أمن", "Security", "security", "shield", AmenityCategory.Security),
            A("كاميرات مراقبة", "CCTV", "cctv", "camera", AmenityCategory.Security),
            A("مطبخ راكب", "Fitted Kitchen", "fitted-kitchen", "kitchen", AmenityCategory.Interior),
            A("خط هاتف أرضي", "Landline", "landline", "phone", AmenityCategory.Services),
            A("إنترنت", "Internet", "internet", "wifi", AmenityCategory.Services),
            A("سخان شمسي", "Solar Water Heater", "solar-water-heater", "sun", AmenityCategory.Services),
            A("قريب من المواصلات", "Near Transport", "near-transport", "bus", AmenityCategory.Services));

        Amenity A(string ar, string en, string slug, string icon, AmenityCategory cat) => new()
        {
            Id = ++i, NameAr = ar, NameEn = en, Slug = slug, Icon = icon, Category = cat,
            SortOrder = i, IsActive = true, CreatedAt = SeedDate
        };
    }

    private static void SeedOwnershipTypes(ModelBuilder b)
    {
        var i = 0;
        b.Entity<OwnershipType>().HasData(
            O("طابو أخضر", "Green Title Deed (Tabu)", "green-tabu", "سند ملكية نهائي مسجل في السجل العقاري", "Final ownership deed registered in the land registry"),
            O("حكم محكمة", "Court Ruling", "court-ruling", "ملكية مثبتة بحكم قضائي مبرم", "Ownership established by a final court judgment"),
            O("وكالة كاتب عدل", "Notary Power of Attorney", "notary-poa", "وكالة غير قابلة للعزل لدى كاتب العدل", "Irrevocable power of attorney at the notary public"),
            O("طابو أسهم", "Shares Title Deed", "shares-tabu", "ملكية حصة سهمية شائعة في العقار", "Undivided share ownership in the property"),
            O("سجل مؤقت", "Temporary Registry", "temporary-registry", "قيد مؤقت بانتظار التسجيل النهائي", "Provisional entry pending final registration"));

        OwnershipType O(string ar, string en, string slug, string dAr, string dEn) => new()
        {
            Id = ++i, NameAr = ar, NameEn = en, Slug = slug, DescriptionAr = dAr, DescriptionEn = dEn,
            SortOrder = i, IsActive = true, CreatedAt = SeedDate
        };
    }

    private static void SeedReportReasons(ModelBuilder b)
    {
        var i = 0;
        b.Entity<ReportReason>().HasData(
            R("إعلان وهمي / العقار غير موجود", "Fake listing", "fake-listing", true, false),
            R("السعر مضلل", "Misleading price", "misleading-price", true, false),
            R("الصور لا تطابق العقار", "Photos don't match", "wrong-photos", true, false),
            R("العقار مباع أو مؤجر", "Already sold or rented", "unavailable", true, false),
            R("إعلان مكرر", "Duplicate listing", "duplicate", true, false),
            R("محاولة احتيال", "Scam attempt", "scam", true, true),
            R("محتوى مسيء", "Offensive content", "offensive", true, true),
            R("معلومات اتصال خاطئة", "Wrong contact info", "wrong-contact", true, true),
            R("أخرى", "Other", "other", true, true));

        ReportReason R(string ar, string en, string slug, bool listing, bool user) => new()
        {
            Id = ++i, NameAr = ar, NameEn = en, Slug = slug, AppliesToListing = listing, AppliesToUser = user,
            SortOrder = i, IsActive = true, CreatedAt = SeedDate
        };
    }

    private static void SeedPaymentMethods(ModelBuilder b)
    {
        var i = 0;
        b.Entity<PaymentMethod>().HasData(
            M("نقداً في مكتب المنصة", "Cash at our office", "cash", manual: true, receipt: false),
            M("سيريتل كاش", "Syriatel Cash", "syriatel-cash", manual: true, receipt: true),
            M("MTN كاش", "MTN Cash", "mtn-cash", manual: true, receipt: true),
            M("شام كاش", "Sham Cash", "sham-cash", manual: true, receipt: true),
            M("حوالة بنكية", "Bank transfer", "bank-transfer", manual: true, receipt: true),
            M("حوالة عبر شركة صرافة", "Money transfer company", "money-transfer", manual: true, receipt: true),
            M("بطاقة دفع إلكتروني", "Card (online)", "card", manual: false, receipt: false));

        PaymentMethod M(string ar, string en, string slug, bool manual, bool receipt) => new()
        {
            Id = ++i, NameAr = ar, NameEn = en, Slug = slug, IsManual = manual, RequiresReceipt = receipt,
            // The card gateway is inactive until a provider is integrated.
            IsActive = manual, SortOrder = i, CreatedAt = SeedDate
        };
    }

    private static void SeedPlans(ModelBuilder b)
    {
        b.Entity<SubscriptionPlan>().HasData(
            new SubscriptionPlan { Id = 1, NameAr = "مميز 7 أيام", NameEn = "Featured – 7 days", Slug = "featured-7", PlanType = PlanType.FeaturedListing, Price = 5, CurrencyId = 1, DurationDays = 7, SortOrder = 1, IsActive = true, CreatedAt = SeedDate },
            new SubscriptionPlan { Id = 2, NameAr = "مميز 30 يوماً", NameEn = "Featured – 30 days", Slug = "featured-30", PlanType = PlanType.FeaturedListing, Price = 15, CurrencyId = 1, DurationDays = 30, SortOrder = 2, IsActive = true, CreatedAt = SeedDate },
            new SubscriptionPlan { Id = 3, NameAr = "باقة المكاتب الأساسية", NameEn = "Agency Basic", Slug = "agency-basic", PlanType = PlanType.Subscription, Price = 30, CurrencyId = 1, DurationDays = 30, MaxActiveListings = 50, FeaturedListingsQuota = 5, IsForAgenciesOnly = true, SortOrder = 3, IsActive = true, CreatedAt = SeedDate },
            new SubscriptionPlan { Id = 4, NameAr = "باقة المكاتب الاحترافية", NameEn = "Agency Pro", Slug = "agency-pro", PlanType = PlanType.Subscription, Price = 75, CurrencyId = 1, DurationDays = 30, MaxActiveListings = null, FeaturedListingsQuota = 20, IsForAgenciesOnly = true, SortOrder = 4, IsActive = true, CreatedAt = SeedDate });
        // Prices are placeholders — confirm with the business before production.
    }
}
