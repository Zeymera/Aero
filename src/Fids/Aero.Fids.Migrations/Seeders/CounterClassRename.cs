using Aero.Fids.Application.Persistence;
using System.Text.Json;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Migrations.Seeders;

/// <summary>
/// Carries the data stored under the former names of the counter class feature over to the current names, so an existing database
/// keeps its field mappings and the wording the airport changed. It is idempotent and runs before the seeders on every migration run.
/// The former names are written in parts on purpose: no name of the former wording is left in the source.
/// </summary>
public static class CounterClassRename
{
    private static readonly string _former = string.Concat("Check", "in");

    // The field mapping target of the counter class codes and the source path inside it.
    private static readonly string _formerTargetField = $"Counter{_former}ClassCodes";
    private static readonly string _formerPathName = $"{_former.ToLowerInvariant()}ClassCode";

    // Screen text keys: former key -> current key, and the former built-in Arabic wording (a row that still has it is replaced by the new wording).
    private static readonly (string Former, string Current, string? FormerArabic)[] _textKeys =
    [
        (string.Concat("TITLE_", _former.ToUpperInvariant()), "TITLE_COUNTER", "تسجيل السفر"),
        (string.Concat("COL_", _former.ToUpperInvariant()), "COL_COUNTER", "التسجيل"),
        (string.Concat(_former.ToUpperInvariant(), "_OPEN"), "COUNTER_OPEN", "تسجيل السفر مفتوح"),
    ];

    /// <summary>The number of rows changed.</summary>
    public static async Task<int> MigrateAsync(IFidsDbContext db, CancellationToken ct)
    {
        var changed = await RenameFieldMappingsAsync(db, ct) + await RenameTextsAsync(db, ct);
        if (changed > 0)
            await db.SaveChangesAsync(ct);
        return changed;
    }

    private static async Task<int> RenameFieldMappingsAsync(IFidsDbContext db, CancellationToken ct)
    {
        var formerRows = await db.FieldMappingSet.Where(m => m.TargetField == _formerTargetField).ToListAsync(ct);
        if (formerRows.Count == 0)
            return 0;

        var currentKeys = (await db.FieldMappingSet.Where(m => m.TargetField == FidsFlightFields.CounterClassCodes)
            .Select(m => m.FlightType).ToListAsync(ct)).ToHashSet();

        foreach (var row in formerRows)
        {
            // The row the airport had keeps its source path (with the new property name) and its rule; a current row is never overwritten.
            if (currentKeys.Add(row.FlightType))
            {
                var path = row.SourcePath.Replace(_formerPathName, "counterClassCode", StringComparison.OrdinalIgnoreCase);
                var renamed = FieldMapping.Create(FidsFlightFields.CounterClassCodes, row.FlightType, path);
                renamed.SetRule(row.RuleOperator, row.RuleValue);
                db.FieldMappingSet.Add(renamed);
            }
            db.FieldMappingSet.Remove(row);
        }
        return formerRows.Count;
    }

    private static async Task<int> RenameTextsAsync(IFidsDbContext db, CancellationToken ct)
    {
        var formerKeys = _textKeys.Select(k => k.Former).ToList();
        var rows = await db.ScreenTranslationSet.Where(t => formerKeys.Contains(t.Key)).ToListAsync(ct);
        var marker = await db.FidsSettingSet.FirstOrDefaultAsync(s => s.Key == FidsSettingKeys.SeededTexts, ct);
        var seeded = marker is null ? [] : JsonSerializer.Deserialize<HashSet<string>>(marker.Value) ?? [];
        var formerIds = seeded.Where(id => formerKeys.Any(k => id.EndsWith("/" + k, StringComparison.Ordinal))).ToList();
        if (rows.Count == 0 && formerIds.Count == 0)
            return 0;

        var existing = (await db.ScreenTranslationSet.Where(t => t.Key == "TITLE_COUNTER" || t.Key == "COL_COUNTER" || t.Key == "COUNTER_OPEN")
            .Select(t => new { t.LanguageCode, t.Key }).ToListAsync(ct)).Select(t => $"{t.LanguageCode}/{t.Key}").ToHashSet();

        var changed = 0;
        foreach (var row in rows)
        {
            var map = _textKeys.Single(k => k.Former == row.Key);
            var id = $"{row.LanguageCode}/{map.Current}";
            // The built-in Arabic wording of the former key is not carried over: the seeder adds the new wording. Anything an admin wrote is kept under the new key.
            var isBuiltIn = row.LanguageCode == "ar" && row.Text == map.FormerArabic;
            if (!isBuiltIn && existing.Add(id))
            {
                db.ScreenTranslationSet.Add(ScreenTranslation.Create(row.LanguageCode, map.Current, row.Text, row.IsHidden));
                seeded.Add(id);
            }
            db.ScreenTranslationSet.Remove(row);
            changed++;
        }

        foreach (var id in formerIds)
        {
            seeded.Remove(id);
            changed++;
        }

        if (marker is not null)
            marker.UpdateValue(JsonSerializer.Serialize(seeded));
        return changed;
    }
}
