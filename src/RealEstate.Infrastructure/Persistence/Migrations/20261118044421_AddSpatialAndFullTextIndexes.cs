using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace RealEstate.Infrastructure.Persistence.Migrations
{
    /// <summary>
    /// Hand-written: EF Core Fluent API cannot create SPATIAL or FULL-TEXT indexes.
    /// Full-text statements cannot run inside a transaction => suppressTransaction: true.
    /// REQUIREMENT: the Full-Text Search feature must be installed (not available on LocalDB;
    /// available on SQL Server Developer/Standard/Enterprise, Express with Advanced Services, Azure SQL).
    /// </summary>
    public partial class AddSpatialAndFullTextIndexes : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // ---------- Spatial indexes (radius / "near me" / map bounding-box queries) ----------
            // Idempotent: this migration mixes transactional and non-transactional steps, so it must be safe to re-run.
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'SIX_Listings_Location' AND object_id = OBJECT_ID('dbo.Listings'))
                    CREATE SPATIAL INDEX [SIX_Listings_Location] ON [dbo].[Listings]([Location])
                    USING GEOGRAPHY_AUTO_GRID WITH (CELLS_PER_OBJECT = 12);
                """);
            migrationBuilder.Sql("""
                IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'SIX_Agencies_Location' AND object_id = OBJECT_ID('dbo.Agencies'))
                    CREATE SPATIAL INDEX [SIX_Agencies_Location] ON [dbo].[Agencies]([Location])
                    USING GEOGRAPHY_AUTO_GRID;
                """);

            // ---------- Full-text index on bilingual title/description ----------
            // LANGUAGE 1025 = Arabic word breaker, 1033 = English (stemming + stop words).
            // KEY INDEX = UX_Listings_ReferenceNumber (bigint, unique, non-filtered) — faster than a Guid key.
            // Dynamic SQL (EXEC) on purpose: SQL Server compiles a whole batch first, so a plain CREATE FULLTEXT
            // inside an IF still fails on instances without Full-Text Search (e.g. LocalDB). TRY/CATCH keeps the
            // migration successful there; the app then uses LIKE search (Search:UseFullTextSearch = false).
            migrationBuilder.Sql("""
                BEGIN TRY
                    IF FULLTEXTSERVICEPROPERTY('IsFullTextInstalled') = 1
                    BEGIN
                        IF NOT EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE name = 'ListingsCatalog')
                            EXEC (N'CREATE FULLTEXT CATALOG [ListingsCatalog] WITH ACCENT_SENSITIVITY = OFF;');

                        EXEC (N'CREATE FULLTEXT INDEX ON [dbo].[Listings]
                        (
                            [TitleAr]       LANGUAGE 1025,
                            [DescriptionAr] LANGUAGE 1025,
                            [TitleEn]       LANGUAGE 1033,
                            [DescriptionEn] LANGUAGE 1033
                        )
                        KEY INDEX [UX_Listings_ReferenceNumber]
                        ON [ListingsCatalog]
                        WITH CHANGE_TRACKING = AUTO, STOPLIST = SYSTEM;');
                    END
                    ELSE
                        PRINT 'WARNING: Full-Text Search is not installed - full-text index on Listings was NOT created.';
                END TRY
                BEGIN CATCH
                    PRINT 'WARNING: full-text index not created: ' + ERROR_MESSAGE();
                END CATCH
                """, suppressTransaction: true);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                BEGIN TRY
                    IF EXISTS (SELECT 1 FROM sys.fulltext_indexes WHERE object_id = OBJECT_ID('dbo.Listings'))
                        EXEC (N'DROP FULLTEXT INDEX ON [dbo].[Listings];');
                    IF EXISTS (SELECT 1 FROM sys.fulltext_catalogs WHERE name = 'ListingsCatalog')
                        EXEC (N'DROP FULLTEXT CATALOG [ListingsCatalog];');
                END TRY
                BEGIN CATCH
                    PRINT 'WARNING: ' + ERROR_MESSAGE();
                END CATCH
                """, suppressTransaction: true);

            migrationBuilder.Sql("DROP INDEX IF EXISTS [SIX_Agencies_Location] ON [dbo].[Agencies];");
            migrationBuilder.Sql("DROP INDEX IF EXISTS [SIX_Listings_Location] ON [dbo].[Listings];");
        }
    }
}
