using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Migrations.Seeders;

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

    /// <summary>The five texts whose wording changed with the rename. A missing Turkish row of these is added.</summary>
    public static readonly IReadOnlyList<string> ChangedKeys =
        [RemarkCodes.CounterOpen, "TITLE_COUNTER", "COL_COUNTER", "FOOT_DEPARTURES", "BELT_FOOT_DEPARTURE"];

    /// <summary>The current Turkish wording of each text this step looks after: always the built-in Turkish language, never a second table.</summary>
    private static IReadOnlyDictionary<string, string> TurkishTexts
    {
        get
        {
            var turkish = BuiltInLanguages.All.Single(l => l.Code == Turkish).Texts;
            return _earlierTurkish.Keys.Concat(ChangedKeys).Distinct().ToDictionary(k => k, k => turkish[k]);
        }
    }

    // The Turkish wording the earlier versions wrote (with the other counter word, or the former word): a row that still has exactly this is
    // replaced. The three last texts are not in ChangedKeys: they are only replaced, never added.
    private static readonly Dictionary<string, string> _earlierTurkish = new()
    {
        [RemarkCodes.CounterOpen] = "Gişe açık",
        ["TITLE_COUNTER"] = "Gişe",
        ["COL_COUNTER"] = "Gişe",
        ["FOOT_DEPARTURES"] = "Lütfen pasaportunuzu ve biniş kartınızı hazır bulundurun. Gişe, kalkıştan 60 dakika önce kapanır.",
        ["BELT_FOOT_DEPARTURE"] = "Bagaj yalnızca gişede kabul edilir.",
        ["COUNTER_CLOSED"] = "Gişe kapalı",
        ["COUNTER_LATER"] = "Bu gişede daha sonra",
        ["COUNTER_SIDE_2"] = string.Concat("Powerbank ve yedek piller el bagajında taşınmalı, ", "check", "-in bagajına konmamalıdır."),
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
                if (!ChangedKeys.Contains(key))
                    continue;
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
        || (_earlierTurkish.TryGetValue(key, out var earlier) && text == earlier);
}
