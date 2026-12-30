extern alias MigrationsProject;

using System.Text.Json;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain.Settings;
using Microsoft.EntityFrameworkCore;
using MigrationsProject::Aero.Fids.Migrations.Seeders;

namespace Aero.Fids.Tests;

// The built-in languages live in the migration project: their data, what a new database gets, and the kit files that mirror them.
public class BuiltInLanguageDataTests
{
    private static readonly CancellationToken _ct = TestContext.Current.CancellationToken;

    // The former counter word and the other Turkish counter word are written in parts: no source file but the step that replaces them carries them.
    private static readonly string[] _forbidden = [string.Concat("check", "-in"), string.Concat("check", "in"), string.Concat("check", " in"), string.Concat("Gi", "şe"), string.Concat("gi", "şe")];

    public static TheoryData<string> Codes => ["tr", "ar"];

    [Theory]
    [MemberData(nameof(Codes))]
    public void A_built_in_language_has_a_text_for_every_key_and_no_other(string code)
    {
        var texts = BuiltInLanguages.All.Single(l => l.Code == code).Texts;

        Assert.Equal(ScreenTexts.All.Select(t => t.Key).Order(), texts.Keys.Order());
        Assert.All(texts.Values, text => Assert.False(string.IsNullOrWhiteSpace(text)));
    }

    [Theory]
    [MemberData(nameof(Codes))]
    public void The_placeholders_are_the_same_in_every_language(string code)
    {
        var texts = BuiltInLanguages.All.Single(l => l.Code == code).Texts;

        Assert.All(ScreenTexts.All, entry => Assert.Equal(
            ScreenTexts.PlaceholdersOf(entry.Default).Order(), ScreenTexts.PlaceholdersOf(texts[entry.Key]).Order()));
    }

    [Fact]
    public void No_text_in_any_language_has_the_former_counter_word_or_the_other_Turkish_one()
    {
        foreach (var language in BuiltInLanguages.All)
            foreach (var text in language.Texts.Values.Concat(ScreenTexts.All.Select(t => t.Default)))
                Assert.DoesNotContain(_forbidden, word => text.Contains(word, StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_Turkish_counter_texts_use_Kontuar()
    {
        var tr = BuiltInLanguages.All.Single(l => l.Code == "tr").Texts;

        Assert.Equal(("Kontuar açık", "Kontuar", "Kontuar"), (tr["COUNTER_OPEN"], tr["TITLE_COUNTER"], tr["COL_COUNTER"]));
        Assert.Equal("Bagaj yalnızca kontuarda kabul edilir.", tr["BELT_FOOT_DEPARTURE"]);
        Assert.EndsWith("Kontuar, kalkıştan 60 dakika önce kapanır.", tr["FOOT_DEPARTURES"]);
    }

    [Fact]
    public void The_languages_are_English_Turkish_and_Arabic_with_their_directions()
    {
        Assert.Equal([("en", false), ("tr", false), ("ar", true)], BuiltInLanguages.All.Select(l => (l.Code, l.IsRightToLeft)));
        Assert.Equal("Türkçe", BuiltInLanguages.All.Single(l => l.Code == "tr").Name);
    }

    private static IFidsDbContext Database() => new InMemoryFidsFactory().Create(InMemoryFidsFactory.ConnectionString);

    [Fact]
    public async Task The_seeder_adds_Turkish_and_Arabic_to_an_empty_database_and_is_idempotent()
    {
        using var db = Database();

        var added = await ScreenLanguageSeeder.SeedAsync(db, _ct);

        Assert.Equal(["ar", "en", "tr"], (await db.ScreenLanguageSet.ToListAsync(_ct)).Select(l => l.Code).Order());
        var rows = await db.ScreenTranslationSet.ToListAsync(_ct);
        Assert.Equal(ScreenTexts.All.Count, rows.Count(r => r.LanguageCode == "tr"));
        Assert.Equal(ScreenTexts.All.Count, rows.Count(r => r.LanguageCode == "ar"));
        Assert.Equal(3 + 2 * ScreenTexts.All.Count, added);
        Assert.Equal(0, await ScreenLanguageSeeder.SeedAsync(db, _ct));
    }

    [Fact]
    public async Task An_existing_Turkish_text_of_an_admin_is_kept_and_a_deleted_one_is_not_added_again()
    {
        using var db = Database();
        await ScreenLanguageSeeder.SeedAsync(db, _ct);
        var mine = await db.ScreenTranslationSet.SingleAsync(t => t.LanguageCode == "tr" && t.Key == "TITLE_GATE", _ct);
        mine.Update("Çıkış kapısı", false);
        db.ScreenTranslationSet.Remove(await db.ScreenTranslationSet.SingleAsync(t => t.LanguageCode == "tr" && t.Key == "COL_TIME", _ct));
        await db.SaveChangesAsync(_ct);

        await ScreenLanguageSeeder.SeedAsync(db, _ct);

        Assert.Equal("Çıkış kapısı", (await db.ScreenTranslationSet.SingleAsync(t => t.LanguageCode == "tr" && t.Key == "TITLE_GATE", _ct)).Text);
        Assert.False(await db.ScreenTranslationSet.AnyAsync(t => t.LanguageCode == "tr" && t.Key == "COL_TIME", _ct));
    }

    [Fact]
    public async Task A_Turkish_language_that_already_exists_gets_only_its_missing_texts()
    {
        using var db = Database();
        db.ScreenLanguageSet.Add(ScreenLanguage.Create("tr", "Türkçe", false));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "COL_TIME", "Saat (benim)"));
        await db.SaveChangesAsync(_ct);

        await ScreenLanguageSeeder.SeedAsync(db, _ct);

        var rows = await db.ScreenTranslationSet.Where(t => t.LanguageCode == "tr").ToListAsync(_ct);
        Assert.Equal(ScreenTexts.All.Count, rows.Count);
        Assert.Equal("Saat (benim)", rows.Single(r => r.Key == "COL_TIME").Text);
    }

    // sample-data/texts-<lang>.json of the kit: what the SDK reads in sample mode (&lang=tr). The web project cannot reference the migration
    // project, so the files are shipped and this test keeps them equal to the built-in data. Set AERO_WRITE_KIT_TEXTS=1 to write them again.
    private static string KitFolder => Path.Combine(RepositoryRoot.Path, "src/Fids/Aero.Fids.Web/ScreenDesignKit/sample-data");

    private static object KitFile(BuiltInLanguage language)
    {
        var languages = new TenantScreenLanguages(
            BuiltInLanguages.All.Select(l => ScreenLanguage.Create(l.Code, l.Name, l.IsRightToLeft)),
            BuiltInLanguages.All.SelectMany(l => l.Texts.Select(t => ScreenTranslation.Create(l.Code, t.Key, t.Value))),
            null, LanguageRotation.Off);
        return new { language = language.Code, rightToLeft = language.IsRightToLeft, texts = languages.TextsFor(language.Code) };
    }

    [Fact]
    public void The_kit_ships_the_texts_of_every_built_in_language_and_they_match_the_built_in_data()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web) { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        foreach (var language in BuiltInLanguages.All)
        {
            var path = Path.Combine(KitFolder, $"texts-{language.Code}.json");
            var expected = JsonSerializer.Serialize(KitFile(language), web);
            if (Environment.GetEnvironmentVariable("AERO_WRITE_KIT_TEXTS") == "1")
                File.WriteAllText(path, expected + "\n", new System.Text.UTF8Encoding(false));

            Assert.True(File.Exists(path), $"{path} is missing: run the tests once with AERO_WRITE_KIT_TEXTS=1.");
            Assert.Equal(Normalize(expected), Normalize(File.ReadAllText(path)));
        }
    }

    private static string Normalize(string json) => json.ReplaceLineEndings("\n").Trim();
}
