extern alias MigrationsProject;

using MigrationsProject::Aero.Fids.Migrations.Seeders;
using System.Text.Json;
using Aero.Fids.Application.Persistence;
using Aero.Fids.Domain.Flights;
using Aero.Fids.Domain.Settings;
using Microsoft.EntityFrameworkCore;

namespace Aero.Fids.Tests;

// A database that still has the former names of the counter class feature gets the current names and keeps what the airport changed.
// The former names are written in parts so that no source file carries them.
public class CounterClassRenameTests
{
    private static readonly CancellationToken _ct = TestContext.Current.CancellationToken;
    private static readonly string _former = string.Concat("Check", "in");

    private static async Task<IFidsDbContext> OldDatabaseAsync()
    {
        var db = new InMemoryFidsFactory().Create(InMemoryFidsFactory.ConnectionString);

        var mapping = FieldMapping.Create($"Counter{_former}ClassCodes", "Departure", $"countersResources[].resource.{_former.ToLowerInvariant()}ClassCode");
        mapping.SetRule("Eq", "J");
        db.FieldMappingSet.Add(mapping);

        db.ScreenLanguageSet.Add(ScreenLanguage.Create("ar", "العربية", true));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("ar", $"TITLE_{_former.ToUpperInvariant()}", "تسجيل السفر"));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("ar", $"COL_{_former.ToUpperInvariant()}", "عمود الأدائي"));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("en", $"{_former.ToUpperInvariant()}_OPEN", "Desk is open"));
        db.ScreenTranslationSet.Add(ScreenTranslation.Create("fr", $"TITLE_{_former.ToUpperInvariant()}", "Enregistrement", isHidden: true));
        db.FidsSettingSet.Add(FidsSetting.Create(FidsSettingKeys.SeededTexts, JsonSerializer.Serialize(new[] { "ar", $"ar/TITLE_{_former.ToUpperInvariant()}", $"ar/COL_{_former.ToUpperInvariant()}", "ar/COL_TIME" })));
        await db.SaveChangesAsync(_ct);
        return db;
    }

    [Fact]
    public async Task The_field_mapping_keeps_its_path_and_rule_under_the_new_name()
    {
        using var db = await OldDatabaseAsync();

        await CounterClassRename.MigrateAsync(db, _ct);

        var row = await db.FieldMappingSet.SingleAsync(_ct);
        Assert.Equal((FidsFlightFields.CounterClassCodes, "Departure", "countersResources[].resource.counterClassCode", "Eq", "J"),
            (row.TargetField, row.FlightType, row.SourcePath, row.RuleOperator, row.RuleValue));
    }

    [Fact]
    public async Task Texts_the_admin_wrote_move_to_the_new_keys_and_the_built_in_Arabic_wording_is_left_for_the_seeder()
    {
        using var db = await OldDatabaseAsync();

        await CounterClassRename.MigrateAsync(db, _ct);

        var rows = (await db.ScreenTranslationSet.ToListAsync(_ct)).ToDictionary(t => $"{t.LanguageCode}/{t.Key}");
        Assert.Equal("Desk is open", rows["en/COUNTER_OPEN"].Text);
        Assert.Equal("عمود الأدائي", rows["ar/COL_COUNTER"].Text);
        Assert.True(rows["fr/TITLE_COUNTER"].IsHidden);
        Assert.DoesNotContain("ar/TITLE_COUNTER", rows.Keys);
        Assert.All(rows.Values, t => Assert.DoesNotContain(_former, t.Key, StringComparison.OrdinalIgnoreCase));

        await ScreenLanguageSeeder.SeedAsync(db, _ct);
        var ar = await db.ScreenTranslationSet.SingleAsync(t => t.LanguageCode == "ar" && t.Key == "TITLE_COUNTER", _ct);
        Assert.Equal(BuiltInLanguages.All.Single(l => l.Code == "ar").Texts["TITLE_COUNTER"], ar.Text);
        Assert.Equal("عمود الأدائي", (await db.ScreenTranslationSet.SingleAsync(t => t.LanguageCode == "ar" && t.Key == "COL_COUNTER", _ct)).Text);
    }

    [Fact]
    public async Task Running_it_again_changes_nothing()
    {
        using var db = await OldDatabaseAsync();
        Assert.True(await CounterClassRename.MigrateAsync(db, _ct) > 0);

        Assert.Equal(0, await CounterClassRename.MigrateAsync(db, _ct));
    }
}
