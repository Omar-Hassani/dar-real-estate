using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using RealEstate.Application.Common.Options;
using RealEstate.Application.Features.Search;
using RealEstate.Domain.Entities.Listings;

namespace RealEstate.Infrastructure.Search;

/// <summary>
/// Free-text search on title/description.
/// Full-Text mode: CONTAINS with prefix terms ("شقة*" AND "مزة*") on the 4 indexed columns (Arabic + English word breakers).
/// LIKE mode: fallback for environments without Full-Text Search (LocalDB).
/// </summary>
public sealed class SqlServerListingTextSearch(IOptions<SearchOptions> options) : IListingTextSearch
{
    private const int MaxTerms = 6;

    public IQueryable<Listing> Apply(IQueryable<Listing> query, string text)
    {
        if (!options.Value.UseFullTextSearch)
        {
            var like = text.Length > 100 ? text[..100] : text;
            return query.Where(x => (x.TitleAr != null && x.TitleAr.Contains(like)) || (x.TitleEn != null && x.TitleEn.Contains(like)) ||
                                    (x.DescriptionAr != null && x.DescriptionAr.Contains(like)) ||
                                    (x.DescriptionEn != null && x.DescriptionEn.Contains(like)));
        }

        var condition = BuildContainsCondition(text);
        if (condition is null) return query;

        return query.Where(x => EF.Functions.Contains(x.TitleAr!, condition) || EF.Functions.Contains(x.DescriptionAr!, condition) ||
                                EF.Functions.Contains(x.TitleEn!, condition) || EF.Functions.Contains(x.DescriptionEn!, condition));
    }

    /// <summary>
    /// Sanitizes user input into a safe CONTAINS condition: letters/digits only, each word as a quoted prefix term, AND-ed.
    /// Prevents full-text syntax errors/injection ("NEAR", quotes, parentheses...).
    /// </summary>
    internal static string? BuildContainsCondition(string text)
    {
        var terms = text
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(word => new string(word.Where(char.IsLetterOrDigit).ToArray()))
            .Where(word => word.Length >= 2)
            .Distinct()
            .Take(MaxTerms)
            .ToList();
        if (terms.Count == 0) return null;

        var sb = new StringBuilder();
        foreach (var term in terms)
        {
            if (sb.Length > 0) sb.Append(" AND ");
            sb.Append('"').Append(term).Append("*\"");
        }
        return sb.ToString();
    }
}
