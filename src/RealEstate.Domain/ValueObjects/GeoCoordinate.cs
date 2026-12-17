using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace RealEstate.Domain.ValueObjects;

/// <summary>Latitude/longitude pair (WGS84) with conversion to an NTS Point (X = Longitude, Y = Latitude).</summary>
public readonly record struct GeoCoordinate
{
    public const int Srid = 4326;
    private static readonly GeometryFactory Factory = NtsGeometryServices.Instance.CreateGeometryFactory(Srid);

    // Approximate bounding box of Syria (coast starts ~35.7°E). A box cannot exclude all of Lebanon/Turkey — coarse sanity check only.
    public const double SyriaMinLat = 32.2, SyriaMaxLat = 37.5, SyriaMinLng = 35.6, SyriaMaxLng = 42.5;

    public double Latitude { get; }
    public double Longitude { get; }

    public GeoCoordinate(double latitude, double longitude)
    {
        if (latitude is < -90 or > 90) throw new ArgumentOutOfRangeException(nameof(latitude));
        if (longitude is < -180 or > 180) throw new ArgumentOutOfRangeException(nameof(longitude));
        Latitude = latitude;
        Longitude = longitude;
    }

    public bool IsInsideSyria =>
        Latitude is >= SyriaMinLat and <= SyriaMaxLat && Longitude is >= SyriaMinLng and <= SyriaMaxLng;

    public Point ToPoint() => Factory.CreatePoint(new Coordinate(Longitude, Latitude));

    public static GeoCoordinate FromPoint(Point p) => new(p.Y, p.X);

    /// <summary>
    /// Counter-clockwise rectangle (required orientation for SQL Server geography).
    /// </summary>
    public static Polygon BoundingBox(double minLat, double minLng, double maxLat, double maxLng) =>
        Factory.CreatePolygon(
        [
            new Coordinate(minLng, minLat), new Coordinate(maxLng, minLat),
            new Coordinate(maxLng, maxLat), new Coordinate(minLng, maxLat),
            new Coordinate(minLng, minLat)
        ]);

    /// <summary>
    /// Deterministic offset of 300-500 m derived from a seed (listing id): hides the exact address
    /// while staying stable across requests (so averaging repeated requests reveals nothing).
    /// </summary>
    public GeoCoordinate Fuzz(Guid seed)
    {
        var bytes = seed.ToByteArray();
        var angle = BitConverter.ToUInt16(bytes, 0) / (double)ushort.MaxValue * 2 * Math.PI;
        var distanceMeters = 300 + BitConverter.ToUInt16(bytes, 2) / (double)ushort.MaxValue * 200;

        var dLat = distanceMeters * Math.Cos(angle) / 111_320d;
        var dLng = distanceMeters * Math.Sin(angle) / (111_320d * Math.Cos(Latitude * Math.PI / 180));
        return new GeoCoordinate(Latitude + dLat, Longitude + dLng);
    }
}
