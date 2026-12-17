using RealEstate.Domain.Common;
using RealEstate.Domain.Enums;

namespace RealEstate.Domain.Entities.Lookups;

// Lookup TABLES (not enums) because: they need AR/EN names shown in the UI AND the admin
// may add/rename/deactivate values without a deployment.

/// <summary>شقة، منزل عربي، فيلا، أرض ... — the flags drive which form fields apply.</summary>
public class PropertyType : LookupEntity
{
    public string? Icon { get; set; }
    public bool IsResidential { get; set; }
    /// <summary>False for land: hides bedrooms/bathrooms/living rooms.</summary>
    public bool SupportsRooms { get; set; } = true;
    /// <summary>True for apartments/offices: shows Floor / TotalFloors.</summary>
    public bool SupportsFloors { get; set; }
}

public class Amenity : LookupEntity
{
    public string? Icon { get; set; }
    public AmenityCategory Category { get; set; }
}

/// <summary>نوع الملكية: طابو أخضر، حكم محكمة، وكالة كاتب عدل ...</summary>
public class OwnershipType : LookupEntity
{
    public string? DescriptionAr { get; set; }
    public string? DescriptionEn { get; set; }
}

public class ReportReason : LookupEntity
{
    /// <summary>Applies to listings, users, or both.</summary>
    public bool AppliesToListing { get; set; } = true;
    public bool AppliesToUser { get; set; } = true;
}

/// <summary>Manual (cash, Syriatel Cash, Sham Cash, transfer) or online gateway.</summary>
public class PaymentMethod : LookupEntity
{
    public bool IsManual { get; set; } = true;
    public bool RequiresReceipt { get; set; } = true;
    /// <summary>Where to pay: account number, wallet number, office address...</summary>
    public string? InstructionsAr { get; set; }
    public string? InstructionsEn { get; set; }
}

public class Currency : LookupEntity
{
    /// <summary>ISO 4217: USD, SYP.</summary>
    public string Code { get; set; } = default!;
    public string SymbolAr { get; set; } = default!;
    public string SymbolEn { get; set; } = default!;
    public byte DecimalPlaces { get; set; } = 2;
    /// <summary>Exactly one base currency (USD): all rates are expressed against it.</summary>
    public bool IsBase { get; set; }

    public ICollection<Finance.ExchangeRate> ExchangeRates { get; set; } = new List<Finance.ExchangeRate>();
}
