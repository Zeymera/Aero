using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Application.Persistence;

/// <summary>
/// Writes the counter wording of the screen texts that changed from the former wording into the database: the Turkish texts of an
/// airport that has the language <c>tr</c>, and the built-in Arabic texts whose former default is still stored. A text the admin wrote
/// is never changed; a hidden flag is kept. It is idempotent and runs after <see cref="CounterClassRename"/> and before the seeders.
/// The former wording is written in parts: no source file carries it.
/// </summary>
public static class CounterTextTranslations
{
    public const string Turkish = "tr";

    private static readonly string _former = string.Concat("Check", "-in");

    /// <summary>The Turkish wording of each changed text. Placeholders would stay exactly as in English; these texts have none.</summary>
    public static readonly IReadOnlyDictionary<string, string> TurkishTexts = new Dictionary<string, string>
    {
        [RemarkCodes.CounterOpen] = "Gişe açık",
        ["TITLE_COUNTER"] = "Gişe",
        ["COL_COUNTER"] = "Gişe",
        ["FOOT_DEPARTURES"] = "Lütfen pasaportunuzu ve biniş kartınızı hazır bulundurun. Gişe, kalkıştan 60 dakika önce kapanır.",
        ["BELT_FOOT_DEPARTURE"] = "Bagaj yalnızca gişede kabul edilir.",
    };

    // The former built-in Arabic wording of the two texts the rename left behind (the other three move with their keys in CounterClassRename).
    private static readonly Dictionary<string, string> _formerArabic = new()
    {
        ["FOOT_DEPARTURES"] = "يرجى تجهيز جواز السفر وبطاقة الصعود. يُغلق تسجيل السفر قبل الإقلاع بـ 60 دقيقة.",
        ["BELT_FOOT_DEPARTURE"] = "تُقبل الأمتعة عند تسجيل السفر فقط.",
    };

    /// <summary>The number of rows added or replaced.</summary>
    public static async Task<int> MigrateAsync(IFidsDbContext db, CancellationToken ct)
    {
        var changed = await ArabicAsync(db, ct);
        if (await db.ScreenLanguageSet.AnyAsync(l => l.Code == Turkish, ct))
            changed += await TurkishAsync(db, ct);
        if (changed > 0)
            await db.SaveChangesAsync(ct);
        return changed;
    }

    private static async Task<int> ArabicAsync(IFidsDbContext db, CancellationToken ct)
    {
        var current = BuiltInLanguages.All.Single(l => l.Code == "ar").Texts;
        var keys = _formerArabic.Keys.ToList();
        var rows = await db.ScreenTranslationSet.Where(t => t.LanguageCode == "ar" && keys.Contains(t.Key)).ToListAsync(ct);
        var changed = 0;
        foreach (var row in rows.Where(r => r.Text == _formerArabic[r.Key]))
        {
            row.Update(current[row.Key], row.IsHidden);
            changed++;
        }
        return changed;
    }

    private static async Task<int> TurkishAsync(IFidsDbContext db, CancellationToken ct)
    {
        var keys = TurkishTexts.Keys.ToList();
        var rows = (await db.ScreenTranslationSet.Where(t => t.LanguageCode == Turkish && keys.Contains(t.Key)).ToListAsync(ct))
            .ToDictionary(t => t.Key);
        var english = ScreenTexts.All.ToDictionary(t => t.Key, t => t.Default);

        var changed = 0;
        foreach (var (key, text) in TurkishTexts)
        {
            if (!rows.TryGetValue(key, out var row))
            {
                db.ScreenTranslationSet.Add(ScreenTranslation.Create(Turkish, key, text));
                changed++;
            }
            else if (row.Text != text && IsFormerWording(row.Text, english[key]))
            {
                row.Update(text, row.IsHidden);
                changed++;
            }
        }
        return changed;
    }

    // Still a former wording: it names the former word in any spelling, or it is just the English text (never translated).
    private static bool IsFormerWording(string text, string english) =>
        string.IsNullOrWhiteSpace(text)
        || text.Equals(english, StringComparison.OrdinalIgnoreCase)
        || text.Contains(_former, StringComparison.OrdinalIgnoreCase)
        || text.Contains(_former.Replace("-", string.Empty), StringComparison.OrdinalIgnoreCase)
        || text.Contains(_former.Replace("-", " "), StringComparison.OrdinalIgnoreCase);
}
