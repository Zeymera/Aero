extern alias MigrationsProject;

using MigrationsProject::Aero.Fids.Migrations.Seeders;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Tests;

// The counter wording is written to the database: Turkish for an airport that has it, and the Arabic defaults that still have the former wording.
// The former wording is written in parts so that no source file carries it.
public class CounterTextTranslationsTests
{
    private static readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private static readonly string _former = string.Concat("Check", "-in");

    private static async Task<IFidsDbContext> DatabaseAsync(bool turkish = true, string turkishCode = "tr")
    {
        var db = new InMemoryFidsFactory().Create(InMemoryFidsFactory.ConnectionString);
        db.ScreenLanguageSet.Add(ScreenLanguage.Create("ar", "العربية", true));
        if (turkish)
            db.ScreenLanguageSet.Add(ScreenLanguage.Create(turkishCode, "Türkçe", false));
        await db.SaveChangesAsync(_ct);
        return db;
    }

    private static async Task<Dictionary<string, ScreenTranslation>> RowsAsync(IFidsDbContext db, string language) =>
        (await db.ScreenTranslationSet.Where(t => t.LanguageCode == language).ToListAsync(_ct)).ToDictionary(t => t.Key);

    [Fact]
    public async Task A_missing_Turkish_row_is_added_for_every_changed_text()
    {
        using var db = await DatabaseAsync();

        await CounterTextTranslations.MigrateAsync(db, _ct);

        var rows = await RowsAsync(db, "tr");
        Assert.Equal(CounterTextTranslations.ChangedKeys.Count, rows.Count);
        Assert.Equal("Kontuar açık", rows["COUNTER_OPEN"].Text);
        Assert.Equal("Kontuar", rows["TITLE_COUNTER"].Text);
        Assert.Equal("Bagaj yalnızca kontuarda kabul edilir.", rows["BELT_FOOT_DEPARTURE"].Text);
        Assert.Contains("Kontuar, kalkıştan 60 dakika önce kapanır.", rows["FOOT_DEPARTURES"].Text);
    }

    [Fact]
    public async Task A_Turkish_row_with_the_former_wording_is_replaced_and_stays_hidden()
    {
        using var db = await DatabaseAsync();
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "TITLE_COUNTER", _former));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "COL_COUNTER", _former.Replace("-", string.Empty).ToUpperInvariant()));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "BELT_FOOT_DEPARTURE", "Bagaj yalnızca check in kontuarında kabul edilir.", isHidden: true));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "COUNTER_OPEN", "Counter open"));
        await db.SaveChangesAsync(_ct);

        await CounterTextTranslations.MigrateAsync(db, _ct);

        var rows = await RowsAsync(db, "tr");
        Assert.Equal("Kontuar", rows["TITLE_COUNTER"].Text);
        Assert.Equal("Kontuar", rows["COL_COUNTER"].Text);
        Assert.Equal("Kontuar açık", rows["COUNTER_OPEN"].Text);
        Assert.Equal(("Bagaj yalnızca kontuarda kabul edilir.", true), (rows["BELT_FOOT_DEPARTURE"].Text, rows["BELT_FOOT_DEPARTURE"].IsHidden));
    }

    [Fact]
    public async Task A_Turkish_text_the_admin_wrote_is_kept()
    {
        using var db = await DatabaseAsync();
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "TITLE_COUNTER", "Kontuar"));
        await db.SaveChangesAsync(_ct);

        await CounterTextTranslations.MigrateAsync(db, _ct);

        Assert.Equal("Kontuar", (await RowsAsync(db, "tr"))["TITLE_COUNTER"].Text);
    }

    [Fact]
    public async Task Without_Turkish_nothing_is_created()
    {
        using var db = await DatabaseAsync(turkish: false);

        Assert.Equal(0, (await CounterTextTranslations.MigrateAsync(db, _ct)).Total);

        Assert.Empty(await db.ScreenTranslationSet.ToListAsync(_ct));
        Assert.DoesNotContain(await db.ScreenLanguageSet.ToListAsync(_ct), l => l.Code == "tr");
    }

    [Fact]
    public async Task Running_it_again_changes_nothing()
    {
        using var db = await DatabaseAsync();
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "TITLE_COUNTER", _former));
        await db.SaveChangesAsync(_ct);
        Assert.True((await CounterTextTranslations.MigrateAsync(db, _ct)).Total > 0);

        Assert.Equal(0, (await CounterTextTranslations.MigrateAsync(db, _ct)).Total);
    }

    [Fact]
    public async Task The_former_Arabic_defaults_are_replaced_and_an_admin_text_is_kept()
    {
        using var db = await DatabaseAsync();
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("ar", "FOOT_DEPARTURES", "يرجى تجهيز جواز السفر وبطاقة الصعود. يُغلق تسجيل السفر قبل الإقلاع بـ 60 دقيقة."));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("ar", "BELT_FOOT_DEPARTURE", "نص كتبه المسؤول", isHidden: true));
        await db.SaveChangesAsync(_ct);

        await CounterTextTranslations.MigrateAsync(db, _ct);

        var arabic = BuiltInLanguages.All.Single(l => l.Code == "ar").Texts;
        var rows = await RowsAsync(db, "ar");
        Assert.Equal(arabic["FOOT_DEPARTURES"], rows["FOOT_DEPARTURES"].Text);
        Assert.Contains("الكاونتر", rows["FOOT_DEPARTURES"].Text);
        Assert.Equal(("نص كتبه المسؤول", true), (rows["BELT_FOOT_DEPARTURE"].Text, rows["BELT_FOOT_DEPARTURE"].IsHidden));
    }

    [Fact]
    public async Task A_language_code_with_a_region_counts_as_Turkish_and_the_counts_are_returned()
    {
        using var db = await DatabaseAsync(turkishCode: "tr-tr");
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr-tr", "TITLE_COUNTER", _former));
        await db.SaveChangesAsync(_ct);

        var result = await CounterTextTranslations.MigrateAsync(db, _ct);

        Assert.Equal((0, 4, 1), (result.ArabicReplaced, result.TurkishAdded, result.TurkishReplaced));
        Assert.Equal(["tr-tr"], result.TurkishCodes);
        Assert.Equal("Kontuar", (await RowsAsync(db, "tr-tr"))["TITLE_COUNTER"].Text);
    }

    [Fact]
    public async Task The_earlier_Gise_wording_and_the_word_for_registration_become_Kontuar()
    {
        using var db = await DatabaseAsync();
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "TITLE_COUNTER", "Gişe"));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "COUNTER_OPEN", "Gişe açık"));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "COL_COUNTER", "Kayıt"));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "BELT_FOOT_DEPARTURE", "Bagaj yalnızca gişede kabul edilir.", isHidden: true));
        await db.SaveChangesAsync(_ct);

        var result = await CounterTextTranslations.MigrateAsync(db, _ct);

        var rows = await RowsAsync(db, "tr");
        Assert.Equal(("Kontuar", "Kontuar açık", "Kontuar"), (rows["TITLE_COUNTER"].Text, rows["COUNTER_OPEN"].Text, rows["COL_COUNTER"].Text));
        Assert.Equal(("Bagaj yalnızca kontuarda kabul edilir.", true), (rows["BELT_FOOT_DEPARTURE"].Text, rows["BELT_FOOT_DEPARTURE"].IsHidden));
        Assert.Equal((1, 4), (result.TurkishAdded, result.TurkishReplaced));
    }

    [Fact]
    public async Task The_other_Turkish_counter_texts_with_the_earlier_wording_are_replaced_but_never_added()
    {
        using var db = await DatabaseAsync();
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "COUNTER_CLOSED", "Gişe kapalı"));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("tr", "COUNTER_LATER", "Bizim yazdığımız metin"));
        await db.SaveChangesAsync(_ct);

        await CounterTextTranslations.MigrateAsync(db, _ct);

        var rows = await RowsAsync(db, "tr");
        Assert.Equal("Kontuar kapalı", rows["COUNTER_CLOSED"].Text);
        Assert.Equal("Bizim yazdığımız metin", rows["COUNTER_LATER"].Text);
        Assert.DoesNotContain("COUNTER_SIDE_2", rows.Keys);
    }
}
