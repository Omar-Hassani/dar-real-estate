using System.Linq.Expressions;
using RealEstate.Domain.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace RealEstate.Infrastructure.Persistence.Extensions;

internal static class ConfigurationExtensions
{
    /// <summary>Filter appended to every unique index on a soft-deletable table, so a deleted row doesn't block a new one.</summary>
    public const string NotDeleted = "[IsDeleted] = 0";

    /// <summary>Common mapping for bilingual lookup tables.</summary>
    public static EntityTypeBuilder<T> ConfigureLookup<T>(this EntityTypeBuilder<T> b, bool uniqueSlug = true)
        where T : LookupEntity
    {
        b.HasKey(x => x.Id);
        b.Property(x => x.NameAr).HasMaxLength(150).IsRequired();
        b.Property(x => x.NameEn).HasMaxLength(150).IsRequired();
        b.Property(x => x.Slug).HasMaxLength(150).IsUnicode(false).IsRequired();
        b.Property(x => x.IsActive).HasDefaultValue(true).HasSentinel(true);
        if (uniqueSlug)
            b.HasIndex(x => x.Slug).IsUnique();
        return b;
    }

    public static PropertyBuilder<TProperty> AsGeography<TProperty>(this PropertyBuilder<TProperty> p)
        => p.HasColumnType("geography");

    /// <summary>Builds e => !e.IsDeleted for any ISoftDeletable entity type (used by the global query filter loop).</summary>
    public static LambdaExpression BuildSoftDeleteFilter(Type entityType)
    {
        var parameter = Expression.Parameter(entityType, "e");
        var property = Expression.Property(parameter, nameof(ISoftDeletable.IsDeleted));
        return Expression.Lambda(Expression.Not(property), parameter);
    }
}
