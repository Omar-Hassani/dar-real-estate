using RealEstate.Domain.Entities.Geography;
using Microsoft.EntityFrameworkCore;
using NetTopologySuite;
using NetTopologySuite.Geometries;

namespace RealEstate.Infrastructure.Persistence.Seed;

/// <summary>
/// The 14 Syrian governorates, their main cities and sample Damascus neighborhoods.
/// ID scheme: Governorate = 1..14, City = GovernorateId*100 + n, Neighborhood = CityId*100 + n.
/// Coordinates are APPROXIMATE centers (good for map centering, not for boundaries).
/// </summary>
internal static partial class SeedData
{
    private static readonly GeometryFactory Geo = NtsGeometryServices.Instance.CreateGeometryFactory(srid: 4326);

    /// <summary>NTS uses (X = longitude, Y = latitude).</summary>
    private static Point P(double lat, double lon) => Geo.CreatePoint(new Coordinate(lon, lat));

    private record G(int Id, string Ar, string En, string Slug, double Lat, double Lon, (string Ar, string En, string Slug, double Lat, double Lon)[] Cities);

    private static readonly G[] Governorates =
    [
        new(1, "دمشق", "Damascus", "damascus", 33.5138, 36.2765,
        [
            ("دمشق", "Damascus", "damascus", 33.5138, 36.2765)
        ]),
        new(2, "ريف دمشق", "Rif Dimashq", "rif-dimashq", 33.5700, 36.4000,
        [
            ("دوما", "Douma", "douma", 33.5711, 36.4027),
            ("جرمانا", "Jaramana", "jaramana", 33.4861, 36.3461),
            ("صحنايا", "Sahnaya", "sahnaya", 33.4344, 36.2328),
            ("قدسيا", "Qudsaya", "qudsaya", 33.5436, 36.2297),
            ("داريا", "Darayya", "darayya", 33.4581, 36.2356),
            ("التل", "Al-Tall", "al-tall", 33.6103, 36.3106),
            ("الزبداني", "Zabadani", "zabadani", 33.7247, 36.1003),
            ("بلودان", "Bloudan", "bloudan", 33.7286, 36.1306),
            ("يبرود", "Yabroud", "yabroud", 33.9672, 36.6575),
            ("النبك", "An-Nabk", "an-nabk", 34.0236, 36.7281),
            ("قطنا", "Qatana", "qatana", 33.4386, 36.0794),
            ("الكسوة", "Al-Kiswah", "al-kiswah", 33.3586, 36.2419),
            ("صيدنايا", "Saydnaya", "saydnaya", 33.6958, 36.3767)
        ]),
        new(3, "حلب", "Aleppo", "aleppo", 36.2021, 37.1343,
        [
            ("حلب", "Aleppo", "aleppo", 36.2021, 37.1343),
            ("منبج", "Manbij", "manbij", 36.5281, 37.9549),
            ("الباب", "Al-Bab", "al-bab", 36.3708, 37.5156),
            ("عفرين", "Afrin", "afrin", 36.5119, 36.8697),
            ("اعزاز", "Azaz", "azaz", 36.5864, 37.0478),
            ("السفيرة", "As-Safira", "as-safira", 36.0772, 37.3725),
            ("جرابلس", "Jarabulus", "jarabulus", 36.8175, 38.0114),
            ("عين العرب", "Ayn al-Arab (Kobani)", "ayn-al-arab", 36.8906, 38.3536)
        ]),
        new(4, "حمص", "Homs", "homs", 34.7324, 36.7137,
        [
            ("حمص", "Homs", "homs", 34.7324, 36.7137),
            ("تدمر", "Palmyra", "palmyra", 34.5561, 38.2694),
            ("القصير", "Al-Qusayr", "al-qusayr", 34.5089, 36.5797),
            ("الرستن", "Ar-Rastan", "ar-rastan", 34.9267, 36.7325),
            ("تلكلخ", "Tell Kalakh", "tell-kalakh", 34.6694, 36.2597),
            ("تلبيسة", "Talbiseh", "talbiseh", 34.8406, 36.7306)
        ]),
        new(5, "حماة", "Hama", "hama", 35.1318, 36.7578,
        [
            ("حماة", "Hama", "hama", 35.1318, 36.7578),
            ("سلمية", "Salamiyah", "salamiyah", 35.0113, 37.0532),
            ("مصياف", "Masyaf", "masyaf", 35.0653, 36.3422),
            ("السقيلبية", "Al-Suqaylabiyah", "al-suqaylabiyah", 35.3697, 36.3856),
            ("محردة", "Muhradah", "muhradah", 35.2481, 36.5736)
        ]),
        new(6, "اللاذقية", "Latakia", "latakia", 35.5317, 35.7915,
        [
            ("اللاذقية", "Latakia", "latakia", 35.5317, 35.7915),
            ("جبلة", "Jableh", "jableh", 35.3611, 35.9256),
            ("القرداحة", "Qardaha", "qardaha", 35.4572, 36.0603),
            ("الحفة", "Al-Haffah", "al-haffah", 35.5994, 36.0339),
            ("كسب", "Kessab", "kessab", 35.9269, 35.9881)
        ]),
        new(7, "طرطوس", "Tartus", "tartus", 34.8890, 35.8866,
        [
            ("طرطوس", "Tartus", "tartus", 34.8890, 35.8866),
            ("بانياس", "Baniyas", "baniyas", 35.1825, 35.9486),
            ("صافيتا", "Safita", "safita", 34.8203, 36.1172),
            ("الدريكيش", "Duraykish", "duraykish", 34.8964, 36.1347),
            ("الشيخ بدر", "Ash-Shaykh Badr", "ash-shaykh-badr", 34.9886, 36.0811)
        ]),
        new(8, "إدلب", "Idlib", "idlib", 35.9306, 36.6339,
        [
            ("إدلب", "Idlib", "idlib", 35.9306, 36.6339),
            ("معرة النعمان", "Maarat al-Numan", "maarat-al-numan", 35.6439, 36.6764),
            ("جسر الشغور", "Jisr al-Shughur", "jisr-al-shughur", 35.8125, 36.3194),
            ("أريحا", "Ariha", "ariha", 35.8136, 36.6094),
            ("حارم", "Harem", "harem", 36.2072, 36.5197),
            ("سراقب", "Saraqib", "saraqib", 35.8644, 36.8006)
        ]),
        new(9, "دير الزور", "Deir ez-Zor", "deir-ez-zor", 35.3359, 40.1408,
        [
            ("دير الزور", "Deir ez-Zor", "deir-ez-zor", 35.3359, 40.1408),
            ("الميادين", "Al-Mayadin", "al-mayadin", 35.0197, 40.4511),
            ("البوكمال", "Abu Kamal", "abu-kamal", 34.4536, 40.9183)
        ]),
        new(10, "الرقة", "Raqqa", "raqqa", 35.9594, 39.0079,
        [
            ("الرقة", "Raqqa", "raqqa", 35.9594, 39.0079),
            ("الطبقة", "Al-Tabqa", "al-tabqa", 35.8378, 38.5481),
            ("تل أبيض", "Tell Abyad", "tell-abyad", 36.6975, 38.9567)
        ]),
        new(11, "الحسكة", "Al-Hasakah", "al-hasakah", 36.5024, 40.7477,
        [
            ("الحسكة", "Al-Hasakah", "al-hasakah", 36.5024, 40.7477),
            ("القامشلي", "Qamishli", "qamishli", 37.0517, 41.2306),
            ("رأس العين", "Ras al-Ayn", "ras-al-ayn", 36.8503, 40.0706),
            ("المالكية", "Al-Malikiyah", "al-malikiyah", 37.1750, 42.1361)
        ]),
        new(12, "درعا", "Daraa", "daraa", 32.6189, 36.1021,
        [
            ("درعا", "Daraa", "daraa", 32.6189, 36.1021),
            ("إزرع", "Izra", "izra", 32.8569, 36.2522),
            ("الصنمين", "As-Sanamayn", "as-sanamayn", 33.0711, 36.1844),
            ("نوى", "Nawa", "nawa", 32.8906, 36.0431),
            ("بصرى الشام", "Bosra", "bosra", 32.5175, 36.4817)
        ]),
        new(13, "السويداء", "As-Suwayda", "as-suwayda", 32.7090, 36.5695,
        [
            ("السويداء", "As-Suwayda", "as-suwayda", 32.7090, 36.5695),
            ("شهبا", "Shahba", "shahba", 32.8547, 36.6294),
            ("صلخد", "Salkhad", "salkhad", 32.4925, 36.7111)
        ]),
        new(14, "القنيطرة", "Quneitra", "quneitra", 33.1258, 35.8236,
        [
            ("القنيطرة", "Quneitra", "quneitra", 33.1258, 35.8236),
            ("خان أرنبة", "Khan Arnabah", "khan-arnabah", 33.1833, 35.8833)
        ])
    ];

    /// <summary>Sample neighborhoods for Damascus city (Id 101). Extend per city later (admin panel or CSV import).</summary>
    private static readonly (string Ar, string En, string Slug, double Lat, double Lon)[] DamascusNeighborhoods =
    [
        ("المزة", "Mezzeh", "mezzeh", 33.5000, 36.2500),
        ("المالكي", "Al-Malki", "al-malki", 33.5200, 36.2780),
        ("أبو رمانة", "Abu Rummaneh", "abu-rummaneh", 33.5170, 36.2850),
        ("كفرسوسة", "Kafr Sousa", "kafr-sousa", 33.4990, 36.2700),
        ("الشعلان", "Al-Shaalan", "al-shaalan", 33.5150, 36.2900),
        ("المهاجرين", "Al-Muhajirin", "al-muhajirin", 33.5300, 36.2800),
        ("مشروع دمر", "Mashrou Dummar", "mashrou-dummar", 33.5280, 36.2300),
        ("ركن الدين", "Rukn al-Din", "rukn-al-din", 33.5380, 36.2970),
        ("برزة", "Barzeh", "barzeh", 33.5560, 36.3150),
        ("باب توما", "Bab Touma", "bab-touma", 33.5130, 36.3170),
        ("القصاع", "Al-Qassaa", "al-qassaa", 33.5180, 36.3160),
        ("الميدان", "Al-Midan", "al-midan", 33.4960, 36.2990)
    ];

    private static void SeedGeography(ModelBuilder b)
    {
        var governorates = new List<Governorate>();
        var cities = new List<City>();

        foreach (var g in Governorates)
        {
            governorates.Add(new Governorate
            {
                Id = g.Id, NameAr = g.Ar, NameEn = g.En, Slug = g.Slug, Center = P(g.Lat, g.Lon),
                SortOrder = g.Id, IsActive = true, CreatedAt = SeedDate
            });

            for (var n = 0; n < g.Cities.Length; n++)
            {
                var c = g.Cities[n];
                cities.Add(new City
                {
                    Id = g.Id * 100 + n + 1, GovernorateId = g.Id, NameAr = c.Ar, NameEn = c.En, Slug = c.Slug,
                    Center = P(c.Lat, c.Lon), SortOrder = n + 1, IsActive = true, CreatedAt = SeedDate
                });
            }
        }

        const int damascusCityId = 101;
        var neighborhoods = DamascusNeighborhoods.Select((x, n) => new Neighborhood
        {
            Id = damascusCityId * 100 + n + 1, CityId = damascusCityId, NameAr = x.Ar, NameEn = x.En, Slug = x.Slug,
            Center = P(x.Lat, x.Lon), SortOrder = n + 1, IsActive = true, CreatedAt = SeedDate
        });

        b.Entity<Governorate>().HasData(governorates);
        b.Entity<City>().HasData(cities);
        b.Entity<Neighborhood>().HasData(neighborhoods);
    }
}
