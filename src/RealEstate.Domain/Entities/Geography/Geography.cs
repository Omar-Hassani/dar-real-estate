using RealEstate.Domain.Common;
using RealEstate.Domain.Entities.Listings;
using NetTopologySuite.Geometries;

namespace RealEstate.Domain.Entities.Geography;

// Hierarchy: Governorate (محافظة) -> City (مدينة/منطقة) -> Neighborhood (حي).
// int keys: small, stable, admin-managed reference data heavily used in filters/joins.
// Center points use SRID 4326 (WGS84). NTS Point is (X = Longitude, Y = Latitude)!

public class Governorate : LookupEntity
{
    public Point? Center { get; set; }

    public ICollection<City> Cities { get; set; } = new List<City>();
}

public class City : LookupEntity
{
    public int GovernorateId { get; set; }
    public Governorate Governorate { get; set; } = default!;
    public Point? Center { get; set; }

    public ICollection<Neighborhood> Neighborhoods { get; set; } = new List<Neighborhood>();
}

public class Neighborhood : LookupEntity
{
    public int CityId { get; set; }
    public City City { get; set; } = default!;
    public Point? Center { get; set; }

    public ICollection<Listing> Listings { get; set; } = new List<Listing>();
}
