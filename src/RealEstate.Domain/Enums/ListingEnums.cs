namespace RealEstate.Domain.Enums;

public enum OfferType : byte
{
    Sale = 1,
    Rent = 2
}

public enum RentPeriod : byte
{
    Daily = 1,
    Monthly = 2,
    Yearly = 3
}

/// <summary>Workflow state: business logic depends on these values => enum, not lookup table.</summary>
public enum ListingStatus : byte
{
    Draft = 0,
    PendingReview = 1,
    Published = 2,
    Rejected = 3,
    Sold = 4,
    Rented = 5,
    Expired = 6
}

/// <summary>Ordered by quality so range filters work: "Finishing >= Good".</summary>
public enum FinishingType : byte
{
    Shell = 1,        // عظم
    Regular = 2,      // عادي
    Good = 3,         // جيد
    Deluxe = 4,       // ديلوكس
    SuperDeluxe = 5   // سوبر ديلوكس
}

public enum FurnishingStatus : byte
{
    Unfurnished = 0,
    SemiFurnished = 1,
    Furnished = 2
}

/// <summary>A property can face several directions (e.g. شمالي شرقي) => flags.</summary>
[Flags]
public enum Direction : byte
{
    None = 0,
    North = 1,
    South = 2,
    East = 4,
    West = 8
}

/// <summary>Backup power sources available besides state electricity.</summary>
[Flags]
public enum PowerBackup : byte
{
    None = 0,
    Solar = 1,       // طاقة شمسية
    Amperes = 2,     // أمبيرات (اشتراك مولدة الحي)
    Generator = 4,   // مولدة خاصة
    Ups = 8          // بطاريات / UPS
}

[Flags]
public enum WaterSource : byte
{
    None = 0,
    Mains = 1,   // نظامية (مؤسسة المياه)
    Tank = 2,    // خزان
    Well = 4     // بئر
}

public enum MediaType : byte
{
    Image = 1,
    Video = 2,
    FloorPlan = 3
}

/// <summary>Result of the AI price estimate compared with the asking price.</summary>
public enum PriceIndicator : byte
{
    GreatDeal = 1,
    BelowMarket = 2,
    Fair = 3,
    AboveMarket = 4,
    Overpriced = 5
}

public enum AmenityCategory : byte
{
    Interior = 1,
    Building = 2,
    Exterior = 3,
    Security = 4,
    Services = 5
}
