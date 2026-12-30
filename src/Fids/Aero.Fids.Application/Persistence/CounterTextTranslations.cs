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
        [RemarkCodes.CounterOpen] = "Kontuar açık",
        ["TITLE_COUNTER"] = "Kontuar",
        ["COL_COUNTER"] = "Kontuar",
        ["FOOT_DEPARTURES"] = "Lütfen pasaportunuzu ve biniş kartınızı hazır bulundurun. Kontuar, kalkıştan 60 dakika önce kapanır.",
        ["BELT_FOOT_DEPARTURE"] = "Bagaj yalnızca kontuarda kabul edilir.",
    };

    // The Turkish wording an earlier version of this step wrote (with the other counter word): a row that still has it is replaced.
    private static readonly Dictionary<string, string> _earlierTurkish = new()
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

    /// <summary>What a run did: the Arabic defaults replaced, the Turkish rows added and replaced, and the codes of the Turkish languages found.</summary>
    public sealed record Result(int ArabicReplaced, int TurkishAdded, int TurkishReplaced, IReadOnlyList<string> TurkishCodes)
    {
        public int Total => ArabicReplaced + TurkishAdded + TurkishReplaced;
    }

    /// <summary>A language is Turkish when its code is tr or starts with tr- (codes are stored in lower case), or its name says so.</summary>
    public static bool IsTurkish(ScreenLanguage language) =>
        language.Code == Turkish || language.Code.StartsWith(Turkish + "-", StringComparison.Ordinal)
        || language.Name.StartsWith("turk", StringComparison.OrdinalIgnoreCase) || language.Name.StartsWith("türk", StringComparison.OrdinalIgnoreCase);

    public static async Task<Result> MigrateAsync(IFidsDbContext db, CancellationToken ct)
    {
        var arabic = await ArabicAsync(db, ct);
        var codes = (await db.ScreenLanguageSet.ToListAsync(ct)).Where(IsTurkish).Select(l => l.Code).Order(StringComparer.Ordinal).ToList();
        int added = 0, replaced = 0;
        foreach (var code in codes)
        {
            var (a, r) = await TurkishAsync(db, code, ct);
            added += a;
            replaced += r;
        }

        var result = new Result(arabic, added, replaced, codes);
        if (result.Total > 0)
            await db.SaveChangesAsync(ct);
        return result;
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

    private static async Task<(int Added, int Replaced)> TurkishAsync(IFidsDbContext db, string code, CancellationToken ct)
    {
        var keys = TurkishTexts.Keys.ToList();
        var rows = (await db.ScreenTranslationSet.Where(t => t.LanguageCode == code && keys.Contains(t.Key)).ToListAsync(ct))
            .ToDictionary(t => t.Key);
        var english = ScreenTexts.All.ToDictionary(t => t.Key, t => t.Default);

        int added = 0, replaced = 0;
        foreach (var (key, text) in TurkishTexts)
        {
            if (!rows.TryGetValue(key, out var row))
            {
                db.ScreenTranslationSet.Add(ScreenTranslation.Create(code, key, text));
                added++;
            }
            else if (row.Text != text && IsFormerWording(key, row.Text, english[key]))
            {
                row.Update(text, row.IsHidden);
                replaced++;
            }
        }
        return (added, replaced);
    }

    // Still a former wording: empty, just the English text (never translated), the former word in any spelling, the word for registration,
    // or what an earlier version of this step wrote. Anything else was written by the admin.
    private static bool IsFormerWording(string key, string text, string english) =>
        string.IsNullOrWhiteSpace(text)
        || text.Equals(english, StringComparison.OrdinalIgnoreCase)
        || text.Contains(_former, StringComparison.OrdinalIgnoreCase)
        || text.Contains(_former.Replace("-", string.Empty), StringComparison.OrdinalIgnoreCase)
        || text.Contains(_former.Replace("-", " "), StringComparison.OrdinalIgnoreCase)
        || text.Contains("kayıt", StringComparison.OrdinalIgnoreCase)
        || text.Contains("kayit", StringComparison.OrdinalIgnoreCase)
        || text == _earlierTurkish[key];
}
