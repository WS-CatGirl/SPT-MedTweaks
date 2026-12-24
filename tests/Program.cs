using System.Globalization;
using System.Text.Json;
using MedTweaks;

namespace MedTweaks.Tests;

internal static class Program
{
    private const string MedkitBase = "5448f39d4bdc2d0a728b4568";
    private const string SurgicalBase = "5448f3ac4bdc2dce718b4569";
    private const string InjectorCaseParent = "5795f317245977243854e041";
    private const string MorphineId = "544fb3f34bdc2d03748b456a";
    private const string AfakId = "60098ad7c2240c0fe85c570a";
    private const string SurgicalId = "5e99735686f7744bfc4af32c";
    private const string InjectorCaseId = "619cbf7d23893217ec30b689";
    private const string VaccineCaseId = "6acc4ab371e6deed2d0e5afa";
    private const string VaccineCaseParent = "6a96adbd3d3dd4f0d102a724";

    // Read-only snapshot of the local SPT 5.0.0 / Tarkov 1.3.5.1.48982 templates.
    // These fixtures are test data only; the engine always reads the runtime catalog.
    private static readonly string[] Spt500StimulatorIds =
    [
        "5c10c8fd86f7743d7d706df3",
        "5ed515f6915ec335206e4152",
        "66507eabf5ddb0818b085b68",
        "5ed515c8d380ab312177c0fa",
        "5c0e534186f7747fa1419867",
        "5ed515e03a40a50460332579",
        "5ed5160a87bb8443d10680b5",
        "544fb3f34bdc2d03748b456a",
        "5ed51652f6c34d2cc26336a1",
        "5ed5166ad380ab312177c100",
        "637b60c3b7afa97bfc3d7001",
        "5ed515ece452db0eb56fc028",
        "637b6251104668754b72f8f9",
        "637b6179104668754b72f8f5",
        "5c0e530286f7747fa1419862",
        "5c0e531286f7747fa54205c2",
        "5c0e531d86f7747fa23f4d42",
        "5fca13ca637ee0341a484f46",
        "637b612fb7afa97bfc3d7005",
        "637b620db7afa97bfc3d7009",
        "5fca138c2a7b221b2852a5c6",
        "5c0e533786f7747fa23f4d47",
    ];

    private static readonly (string Id, string ShortName, int Max, double Rate, double Use, double Target)[] Spt500MedkitRows =
    [
        ("60098ad7c2240c0fe85c570a", "AFAK", 400, 60d, 3d, 420d),
        ("590c678286f77426c9660122", "IFAK", 300, 50d, 3d, 315d),
        ("544fb45d4bdc2dee738b4568", "Salewa", 400, 85d, 3d, 420d),
        ("590c657e86f77412b013051d", "Grizzly", 1800, 175d, 5d, 3150d),
        ("5755356824597772cb798962", "AI-2", 100, 50d, 2d, 70d),
        ("590c661e86f7741e566b646a", "Automedkit", 220, 70d, 3d, 231d),
        ("5e99711486f7744bfc4af328", "Sanitar IFAK", 3000, 1d, 2d, 2100d),
    ];

    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        var tests = new (string Name, Action Test)[]
        {
            ("shipped config.jsonc parses with comments", TestShippedDefaultConfig),
            ("JSONC comments/trailing commas, config.json fallback and precedence", TestConfigFilesAndJsonc),
            ("defaults: 50 uses, rate=0, formula, surgical guard, report and logs", TestDefaultsAndReport),
            ("SPT 5.0.0 snapshot: 22 injectors, 7 medkits, surgical/vaccine guards", TestSpt500Snapshot),
            ("custom runtime values, 0.45 formula and idempotence", TestFormulaAndIdempotence),
            ("excluded IDs, missing excluded ID warning and manual medkit rate", TestExcludedIds),
            ("invalid config values fall back with warnings", TestInvalidConfig),
            ("invalid/abnormal templates skipped without crash", TestMalformedTemplates),
            ("zero settings disable adjustments", TestZeroSettings),
            ("writeReport=false applies but writes no report", TestWriteReportFalse),
            ("enabled=false modifies nothing and writes no report", TestDisabledByConfig),
        };

        foreach (var test in tests)
        {
            try
            {
                test.Test();
                _passed++;
                Console.WriteLine($"PASS {test.Name}");
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine($"FAIL {test.Name}: {ex.Message}");
            }
        }

        Console.WriteLine($"RESULT passed={_passed} failed={_failed}");
        return _failed == 0 ? 0 : 1;
    }

    // ------------------------------------------------------------------ tests

    private static void TestShippedDefaultConfig()
    {
        var path = Path.Combine(FindRepositoryRoot(), "config.jsonc");
        var config = ModConfigParser.Parse(File.ReadAllText(path), out var warnings);

        AssertEqual(0, warnings.Count, "shipped config.jsonc warnings: " + string.Join("; ", warnings));
        AssertEqual(true, config.Enabled, "shipped enabled");
        AssertEqual(50, config.InjectorUses, "shipped injectorUses");
        AssertEqual(0.35d, config.MedkitHealFractionPerSecond, "shipped medkitHealFractionPerSecond");
        AssertEqual(0, config.ExcludedItemIds.Count, "shipped excludedItemIds");
        AssertEqual(true, config.WriteReport, "shipped writeReport");
    }

    private static void TestConfigFilesAndJsonc()
    {
        const string jsonc = """
        /* block comment */
        {
          // line comment
          "enabled": true,
          "injectorUses": 50, // trailing comment
          "medkitHealFractionPerSecond": 0.45,
          "excludedItemIds": [
            "60098ad7c2240c0fe85c570a", // keep AFAK manual
          ],
          "writeReport": true,
        }
        """;

        var parsed = ModConfigParser.Parse(jsonc, out var parseWarnings);
        AssertEqual(0, parseWarnings.Count, "JSONC comments/trailing commas warnings: " + string.Join("; ", parseWarnings));
        AssertEqual(50, parsed.InjectorUses, "JSONC injectorUses");
        AssertEqual(0.45d, parsed.MedkitHealFractionPerSecond, "JSONC medkitHealFractionPerSecond");
        AssertEqual(1, parsed.ExcludedItemIds.Count, "JSONC excludedItemIds count");
        AssertEqual(AfakId, parsed.ExcludedItemIds[0], "JSONC excludedItemIds[0]");
        AssertEqual(true, parsed.WriteReport, "JSONC writeReport");

        WithWorkDir("config-json-fallback", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.json"),
                """{"injectorUses": 3, "medkitHealFractionPerSecond": 0.5}""");
            var catalog = new FakeCatalog();
            var injector = Injector(MorphineId, "Morphine");
            var afak = Medkit(AfakId, "AFAK", 400, 60d, 3d);
            catalog.Add(injector);
            catalog.Add(afak, MedkitBase);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual("config.json", result.Report.ConfigSource, "config.json fallback source");
            AssertEqual(0, result.Report.ConfigWarnings.Count, "config.json fallback warnings");
            AssertEqual(3, injector.MaxHpResource, "config.json fallback injectorUses");
            AssertClose(0.5d * 400d * 3d, afak.HpResourceRate, "config.json fallback formula");
            AssertEqual(2, result.Report.Summary.Applied, "config.json fallback applied total");
        });

        WithWorkDir("config-jsonc-precedence", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.json"),
                """{"injectorUses": 999, "medkitHealFractionPerSecond": 0.9}""");
            File.WriteAllText(Path.Combine(dir, "config.jsonc"),
                """{"injectorUses": 7, "medkitHealFractionPerSecond": 0.1}""");
            var catalog = new FakeCatalog();
            var injector = Injector(MorphineId, "Morphine");
            var afak = Medkit(AfakId, "AFAK", 400, 60d, 3d);
            catalog.Add(injector);
            catalog.Add(afak, MedkitBase);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual("config.jsonc", result.Report.ConfigSource, "config.jsonc precedence source");
            Assert(result.Report.ConfigWarnings.Any(w => w.Contains("both config.jsonc and config.json exist")),
                "config.jsonc precedence warning expected");
            AssertEqual(7, injector.MaxHpResource, "config.jsonc precedence injectorUses");
            AssertClose(0.1d * 400d * 3d, afak.HpResourceRate, "config.jsonc precedence formula");
            Assert(log.Warnings.Any(w => w.Contains("both config.jsonc and config.json exist")),
                "precedence warning should be logged");
        });
    }

    private static void TestDefaultsAndReport()
    {
        WithWorkDir("defaults-report", dir =>
        {
            var catalog = new FakeCatalog();
            var injectorA = Injector(MorphineId, "Morphine");
            var injectorB = Injector("111111111111111111111111", "Propital");
            var customizedMax = Injector("222222222222222222222222", "Customized max", 12, 0d);
            var customizedRate = Injector("333333333333333333333333", "Customized rate", 0, 0.2d);
            var afak = Medkit(AfakId, "AFAK", 400, 60d, 3d);
            var surgical = Medkit(SurgicalId, "Sanitar surgical kit", 3000, 1d, 16d);
            var injectorCase = new FakeTemplate
            {
                Id = InjectorCaseId,
                Name = "Injector case full",
                ShortName = "Injector case",
                ItemSound = "med_medkit",
                MedUseTime = null,
                MaxHpResource = null,
                HpResourceRate = null
            };
            var vaccineCase = new FakeTemplate
            {
                Id = VaccineCaseId,
                Name = "Vaccine case",
                ShortName = "Vaccine case",
                ItemSound = "med_medkit",
                MedUseTime = null,
                MaxHpResource = null,
                HpResourceRate = null
            };
            var generic = new FakeTemplate
            {
                Id = "444444444444444444444444",
                Name = "Unrelated item full",
                ShortName = "Unrelated",
                ItemSound = "generic",
                MedUseTime = 1d,
                MaxHpResource = 100,
                HpResourceRate = 5d
            };

            catalog.Add(injectorA);
            catalog.Add(injectorB);
            catalog.Add(customizedMax);
            catalog.Add(customizedRate);
            catalog.Add(afak, MedkitBase);
            catalog.Add(surgical, SurgicalBase);
            catalog.Add(injectorCase, InjectorCaseParent);
            catalog.Add(vaccineCase, VaccineCaseParent);
            catalog.Add(generic);

            var extrasBefore = SnapshotExtras(catalog);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            Assert(result.ReportWritten, "default run should write report");
            var reportPath = Path.Combine(dir, "report.json");
            Assert(File.Exists(reportPath), "report.json should exist");
            AssertEqual("defaults", result.Report.ConfigSource, "no config source");
            Assert(result.Report.ConfigWarnings.Any(w => w.Contains("neither config.jsonc nor config.json")),
                "missing config warning expected");
            AssertEqual(9, result.Report.Summary.TemplatesScanned, "templates scanned");
            AssertEqual(1, result.Report.Summary.Warnings, "one missing-config warning");
            AssertEqual(4, result.Report.Summary.Injectors.Matched, "injectors matched");
            AssertEqual(2, result.Report.Summary.Injectors.Applied, "injectors applied");
            AssertEqual(2, result.Report.Summary.Injectors.CustomizedSkipped, "injectors customized-skipped");
            AssertEqual(1, result.Report.Summary.Medkits.Matched, "medkits matched");
            AssertEqual(1, result.Report.Summary.Medkits.Applied, "medkits applied");
            AssertEqual(3, result.Report.Summary.NonRecoveryMedkitsIgnored,
                "surgical kit, injector case and vaccine case ignored");
            AssertEqual(0, result.Report.Summary.Failed, "no failures");
            AssertEqual(0, result.Report.Summary.MissingExcludedIds, "no missing excluded ids");
            AssertEqual(5, result.Report.Items.Count, "report item count");

            AssertEqual(50, injectorA.MaxHpResource, "Morphine MaxHpResource");
            AssertEqual(0d, injectorA.HpResourceRate, "Morphine HpResourceRate");
            AssertEqual(50, injectorB.MaxHpResource, "Propital MaxHpResource");
            AssertEqual(0d, injectorB.HpResourceRate, "Propital HpResourceRate");
            AssertEqual(12, customizedMax.MaxHpResource, "customized max preserved");
            AssertEqual(0d, customizedMax.HpResourceRate, "customized max rate preserved");
            AssertEqual(0, customizedRate.MaxHpResource, "customized rate max preserved");
            AssertEqual(0.2d, customizedRate.HpResourceRate, "customized rate preserved");
            AssertClose(420d, afak.HpResourceRate, "AFAK default formula");
            AssertEqual(400, afak.MaxHpResource, "AFAK max preserved");
            AssertEqual(3d, afak.MedUseTime, "AFAK use time preserved");
            AssertEqual(1d, surgical.HpResourceRate, "surgical kit rate untouched");
            AssertEqual(3000, surgical.MaxHpResource, "surgical kit max untouched");
            Assert(injectorCase.MaxHpResource is null && injectorCase.HpResourceRate is null,
                "injector case untouched");
            Assert(vaccineCase.MaxHpResource is null && vaccineCase.HpResourceRate is null,
                "vaccine case untouched");
            AssertEqual(100, generic.MaxHpResource, "generic untouched");
            AssertEqual(5d, generic.HpResourceRate, "generic rate untouched");
            AssertExtrasUnchanged(catalog, extrasBefore);

            var injectorItem = FindItem(result.Report, MorphineId);
            AssertEqual("injector", injectorItem.Category, "Morphine category");
            AssertEqual("applied", injectorItem.Status, "Morphine status");
            AssertEqual("Morphine", injectorItem.Name, "Morphine short name");
            AssertEqual("Morphine full", injectorItem.FullName, "Morphine full name");
            AssertEqual(0, injectorItem.Before.MaxHpResource, "Morphine before max");
            AssertEqual(0d, injectorItem.Before.HpResourceRate, "Morphine before rate");
            AssertEqual(2d, injectorItem.Before.MedUseTime, "Morphine before use");
            AssertEqual(50, injectorItem.After.MaxHpResource, "Morphine after max");
            AssertEqual(0d, injectorItem.After.HpResourceRate, "Morphine after rate");
            AssertEqual(2d, injectorItem.After.MedUseTime, "Morphine after use");
            AssertEqual("customized-skipped", FindItem(result.Report, customizedMax.Id).Status,
                "customizedMax status");
            AssertEqual("customized-skipped", FindItem(result.Report, customizedRate.Id).Status,
                "customizedRate status");
            var afakItem = FindItem(result.Report, AfakId);
            AssertEqual("applied", afakItem.Status, "AFAK status");
            AssertEqual("medkit", afakItem.Category, "AFAK category");
            AssertEqual(60d, afakItem.Before.HpResourceRate, "AFAK before rate");
            AssertEqual(420d, afakItem.After.HpResourceRate, "AFAK after rate");
            AssertEqual(400, afakItem.After.MaxHpResource, "AFAK after max same");
            AssertEqual(3d, afakItem.After.MedUseTime, "AFAK after use same");
            Assert(result.Report.Items.All(i => i.Id != SurgicalId && i.Id != InjectorCaseId && i.Id != VaccineCaseId),
                "surgical kit, injector case and vaccine case should not be report items");

            Assert(log.Infos.Any(m => m.Contains(MorphineId) && m.Contains("MaxHpResource 0 -> 50") && m.Contains("HpResourceRate 0 -> 0")),
                "injector before/after should be logged");
            Assert(log.Infos.Any(m => m.Contains(AfakId) && m.Contains("HpResourceRate 60 -> 420")),
                "medkit before/after should be logged");
            Assert(log.Infos.Any(m => m.Contains("load order/coexistence") && m.Contains("last writer wins")),
                "load order/coexistence note should be logged");
            Assert(log.Warnings.Any(m => m.Contains("customized-skipped") && m.Contains(customizedMax.Id)),
                "customizedMax warning expected");
            Assert(log.Warnings.Any(m => m.Contains("customized-skipped") && m.Contains(customizedRate.Id)),
                "customizedRate warning expected");
            AssertEqual(0, log.Errors.Count, "no error logs in default run");

            using var document = JsonDocument.Parse(File.ReadAllText(reportPath));
            var root = document.RootElement;
            AssertEqual("ok", root.GetProperty("status").GetString(), "JSON report status");
            AssertEqual("defaults", root.GetProperty("configSource").GetString(), "JSON report configSource");
            AssertEqual(50, root.GetProperty("config").GetProperty("injectorUses").GetInt32(), "JSON report config");
            AssertEqual(1, root.GetProperty("summary").GetProperty("medkits").GetProperty("applied").GetInt32(),
                "JSON report medkit applied");
            AssertEqual(3, root.GetProperty("summary").GetProperty("nonRecoveryMedkitsIgnored").GetInt32(),
                "JSON report nonRecoveryMedkitsIgnored");
            var injectorJson = root.GetProperty("items").EnumerateArray()
                .Single(e => e.GetProperty("id").GetString() == MorphineId);
            AssertEqual("applied", injectorJson.GetProperty("status").GetString(), "JSON injector status");
            AssertEqual(0, injectorJson.GetProperty("before").GetProperty("maxHpResource").GetInt32(),
                "JSON injector before max");
            AssertEqual(50, injectorJson.GetProperty("after").GetProperty("maxHpResource").GetInt32(),
                "JSON injector after max");
            AssertEqual(0d, injectorJson.GetProperty("after").GetProperty("hpResourceRate").GetDouble(),
                "JSON injector after rate");
            var afakJson = root.GetProperty("items").EnumerateArray()
                .Single(e => e.GetProperty("id").GetString() == AfakId);
            AssertEqual(420d, afakJson.GetProperty("after").GetProperty("hpResourceRate").GetDouble(),
                "JSON AFAK after rate");
            AssertEqual(60d, afakJson.GetProperty("before").GetProperty("hpResourceRate").GetDouble(),
                "JSON AFAK before rate");
            AssertEqual(400, afakJson.GetProperty("after").GetProperty("maxHpResource").GetInt32(),
                "JSON AFAK after max");
            AssertEqual(3d, afakJson.GetProperty("after").GetProperty("medUseTime").GetDouble(),
                "JSON AFAK after use time");
        });
    }

    private static void TestSpt500Snapshot()
    {
        WithWorkDir("spt500-snapshot", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.jsonc"), "{}");
            var catalog = new FakeCatalog();
            foreach (var id in Spt500StimulatorIds)
            {
                catalog.Add(Injector(id, id));
            }

            foreach (var row in Spt500MedkitRows)
            {
                catalog.Add(Medkit(row.Id, row.ShortName, row.Max, row.Rate, row.Use), MedkitBase);
            }

            var cms = Medkit("5d02778e86f774203e7dedbe", "CMS", 3, 0d, 16d);
            var sanitarSurgical = Medkit(SurgicalId, "Sanitar surgical kit", 3000, 1d, 16d);
            var surv12 = Medkit("5d02797c86f774203f38e30a", "Surv12", 9, 0d, 20d);
            var injectorCase = new FakeTemplate
            {
                Id = InjectorCaseId,
                Name = "Injector case",
                ShortName = "Injector case",
                ItemSound = "med_medkit",
                MedUseTime = null,
                MaxHpResource = null,
                HpResourceRate = null
            };
            var vaccineCase = new FakeTemplate
            {
                Id = VaccineCaseId,
                Name = "Vaccine case",
                ShortName = "Vaccine case",
                ItemSound = "med_medkit",
                MedUseTime = null,
                MaxHpResource = null,
                HpResourceRate = null
            };

            catalog.Add(cms, SurgicalBase);
            catalog.Add(sanitarSurgical, SurgicalBase);
            catalog.Add(surv12, SurgicalBase);
            catalog.Add(injectorCase, InjectorCaseParent);
            catalog.Add(vaccineCase, VaccineCaseParent);
            var extrasBefore = SnapshotExtras(catalog);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual(34, result.Report.Summary.TemplatesScanned, "SPT 5.0.0 snapshot templates");
            AssertEqual(22, result.Report.Summary.Injectors.Matched, "SPT 5.0.0 injector count");
            AssertEqual(22, result.Report.Summary.Injectors.Applied, "SPT 5.0.0 injectors applied");
            AssertEqual(7, result.Report.Summary.Medkits.Matched, "SPT 5.0.0 medkit count");
            AssertEqual(7, result.Report.Summary.Medkits.Applied, "SPT 5.0.0 medkits applied");
            AssertEqual(5, result.Report.Summary.NonRecoveryMedkitsIgnored,
                "SPT 5.0.0 surgical kits, injector case and vaccine case ignored");
            AssertEqual(29, result.Report.Summary.Applied, "SPT 5.0.0 total applied");
            AssertEqual(29, result.Report.Summary.ItemsRecorded, "SPT 5.0.0 recorded items");
            AssertEqual(0, result.Report.Summary.Failed, "SPT 5.0.0 snapshot failures");
            AssertEqual(0, result.Report.Summary.Warnings, "SPT 5.0.0 snapshot warnings");
            AssertEqual(0, log.Warnings.Count, "SPT 5.0.0 snapshot warning logs");
            AssertEqual(0, log.Errors.Count, "SPT 5.0.0 snapshot error logs");

            foreach (var id in Spt500StimulatorIds)
            {
                var injector = catalog.Items.OfType<FakeTemplate>().Single(t => t.Id == id);
                AssertEqual(50, injector.MaxHpResource, "SPT 5.0.0 injector MaxHpResource " + id);
                AssertEqual(0d, injector.HpResourceRate, "SPT 5.0.0 injector HpResourceRate " + id);
                AssertEqual("applied", FindItem(result.Report, id).Status, "SPT 5.0.0 injector status " + id);
            }

            foreach (var row in Spt500MedkitRows)
            {
                var medkit = catalog.Items.OfType<FakeTemplate>().Single(t => t.Id == row.Id);
                AssertEqual(row.Max, medkit.MaxHpResource, "SPT 5.0.0 medkit max preserved " + row.Id);
                AssertEqual(row.Use, medkit.MedUseTime, "SPT 5.0.0 medkit use time preserved " + row.Id);
                AssertClose(row.Target, medkit.HpResourceRate, "SPT 5.0.0 medkit formula " + row.Id);
                var item = FindItem(result.Report, row.Id);
                AssertEqual("applied", item.Status, "SPT 5.0.0 medkit status " + row.Id);
                AssertEqual(row.Max, item.Before.MaxHpResource, "SPT 5.0.0 medkit before max " + row.Id);
                AssertEqual(row.Max, item.After.MaxHpResource, "SPT 5.0.0 medkit after max " + row.Id);
                AssertEqual(row.Use, item.After.MedUseTime, "SPT 5.0.0 medkit after use " + row.Id);
                AssertClose(row.Rate, item.Before.HpResourceRate, "SPT 5.0.0 medkit before rate " + row.Id);
                AssertClose(row.Target, item.After.HpResourceRate, "SPT 5.0.0 medkit after rate " + row.Id);
            }

            AssertEqual(0d, cms.HpResourceRate, "SPT 5.0.0 CMS untouched");
            AssertEqual(3, cms.MaxHpResource, "SPT 5.0.0 CMS max untouched");
            AssertEqual(1d, sanitarSurgical.HpResourceRate, "SPT 5.0.0 Sanitar surgical rate untouched");
            AssertEqual(3000, sanitarSurgical.MaxHpResource, "SPT 5.0.0 Sanitar surgical max untouched");
            AssertEqual(0d, surv12.HpResourceRate, "SPT 5.0.0 Surv12 untouched");
            AssertEqual(9, surv12.MaxHpResource, "SPT 5.0.0 Surv12 max untouched");
            Assert(injectorCase.MaxHpResource is null && injectorCase.HpResourceRate is null,
                "SPT 5.0.0 injector case untouched");
            Assert(vaccineCase.MaxHpResource is null && vaccineCase.HpResourceRate is null,
                "SPT 5.0.0 vaccine case untouched");
            Assert(result.Report.Items.All(i => i.Id != SurgicalId
                                                && i.Id != InjectorCaseId
                                                && i.Id != VaccineCaseId
                                                && i.Id != "5d02778e86f774203e7dedbe"
                                                && i.Id != "5d02797c86f774203f38e30a"),
                "SPT 5.0.0 non-recovery med_medkit templates must not be report items");
            AssertExtrasUnchanged(catalog, extrasBefore);
        });
    }

    private static void TestFormulaAndIdempotence()
    {
        WithWorkDir("formula-idempotence", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.jsonc"),
                """{"medkitHealFractionPerSecond": 0.45, "injectorUses": 50}""");
            var catalog = new FakeCatalog();
            var injector = Injector(MorphineId, "Morphine");
            var medkit = Medkit("555555555555555555555555", "Grizzly-like custom", 12345, 100d, 7.5d);
            catalog.Add(injector);
            catalog.Add(medkit, MedkitBase);
            var extrasBefore = SnapshotExtras(catalog);
            var log = new FakeLog();
            var expected = 0.45d * 12345d * 7.5d;

            var first = MedTweaksRunner.Run(dir, catalog, log);
            AssertClose(expected, medkit.HpResourceRate, "0.45 formula with current runtime values");
            AssertEqual(12345, medkit.MaxHpResource, "custom max preserved");
            AssertEqual(7.5d, medkit.MedUseTime, "custom MedUseTime preserved");
            AssertExtrasUnchanged(catalog, extrasBefore);
            var firstItem = FindItem(first.Report, medkit.Id);
            AssertEqual("applied", firstItem.Status, "first medkit status");
            AssertEqual(100d, firstItem.Before.HpResourceRate, "first before rate");
            AssertEqual(expected, firstItem.After.HpResourceRate, "first after rate");
            AssertEqual(12345, firstItem.Before.MaxHpResource, "first before max");
            AssertEqual(12345, firstItem.After.MaxHpResource, "first after max");
            AssertEqual(7.5d, firstItem.After.MedUseTime, "first after use time");
            AssertEqual("applied", FindItem(first.Report, MorphineId).Status, "first injector status");

            var second = MedTweaksRunner.Run(dir, catalog, log);
            AssertEqual(50, injector.MaxHpResource, "injector stays 50 after second pass");
            AssertEqual(0d, injector.HpResourceRate, "injector rate stays 0 after second pass");
            AssertClose(expected, medkit.HpResourceRate, "medkit rate stable after second pass");
            AssertExtrasUnchanged(catalog, extrasBefore);
            AssertEqual("unchanged", FindItem(second.Report, MorphineId).Status, "second injector status");
            AssertEqual("unchanged", FindItem(second.Report, medkit.Id).Status, "second medkit status");
            AssertEqual(0, second.Report.Summary.Applied, "second pass applied zero");
            AssertEqual(2, second.Report.Summary.Unchanged, "second pass unchanged two");
            AssertEqual(0, second.Report.Summary.CustomizedSkipped, "second pass customized-skipped zero");
            Assert(second.Report.Items.All(i => i.Status == "unchanged"), "second report all unchanged");
            Assert(log.Infos.Any(m => m.Contains(MorphineId) && m.Contains("unchanged")),
                "unchanged idempotent pass should be logged");

            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "report.json")));
            var root = document.RootElement;
            AssertEqual(0, root.GetProperty("summary").GetProperty("applied").GetInt32(),
                "JSON second-pass applied zero");
            AssertEqual(2, root.GetProperty("summary").GetProperty("unchanged").GetInt32(),
                "JSON second-pass unchanged two");
            Assert(root.GetProperty("items").EnumerateArray().All(e => e.GetProperty("status").GetString() == "unchanged"),
                "JSON second-pass items all unchanged");
        });
    }

    private static void TestExcludedIds()
    {
        WithWorkDir("excluded", dir =>
        {
            const string missingId = "fdfdfdfdfdfdfdfdfdfdfdfd";
            File.WriteAllText(Path.Combine(dir, "config.jsonc"),
                "{\"excludedItemIds\":[\"" + AfakId + "\",\"" + MorphineId + "\",\"" + missingId + "\"]}");
            var catalog = new FakeCatalog();
            var excludedInjector = Injector(MorphineId, "Morphine");
            var normalInjector = Injector("666666666666666666666666", "Propital");
            var excludedMedkit = Medkit(AfakId, "AFAK", 400, 60d, 3d);
            var manualMedkit = Medkit("777777777777777777777777", "Manual-rate kit", 1000, 20d, 3d);
            catalog.Add(excludedInjector);
            catalog.Add(normalInjector);
            catalog.Add(excludedMedkit, MedkitBase);
            catalog.Add(manualMedkit, MedkitBase);
            var extrasBefore = SnapshotExtras(catalog);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual(0, excludedInjector.MaxHpResource, "excluded injector max unchanged");
            AssertEqual(0d, excludedInjector.HpResourceRate, "excluded injector rate unchanged");
            AssertEqual(60d, excludedMedkit.HpResourceRate, "excluded medkit rate unchanged");
            AssertEqual(400, excludedMedkit.MaxHpResource, "excluded medkit max unchanged");
            AssertEqual(50, normalInjector.MaxHpResource, "non-excluded injector applied");
            AssertClose(0.35d * 1000d * 3d, manualMedkit.HpResourceRate,
                "non-excluded manual-rate medkit should be recomputed by formula");
            AssertExtrasUnchanged(catalog, extrasBefore);

            AssertEqual("excluded", FindItem(result.Report, MorphineId).Status, "excluded injector status");
            AssertEqual("excluded", FindItem(result.Report, AfakId).Status, "excluded medkit status");
            AssertEqual("applied", FindItem(result.Report, normalInjector.Id).Status, "normal injector status");
            AssertEqual("applied", FindItem(result.Report, manualMedkit.Id).Status, "manual medkit status");
            AssertEqual(1, result.Report.Summary.MissingExcludedIds, "missing excluded id count");
            Assert(result.Report.Warnings.Any(w => w.Contains(missingId) && w.Contains("does not exist")),
                "report missing excluded id warning");
            Assert(log.Warnings.Any(w => w.Contains(missingId) && w.Contains("does not exist")),
                "log missing excluded id warning");
            Assert(log.Infos.Any(m => m.Contains(MorphineId) && m.Contains("excluded by excludedItemIds")),
                "excluded injector log");
            Assert(log.Infos.Any(m => m.Contains(AfakId) && m.Contains("excluded by excludedItemIds")),
                "excluded medkit log");
            AssertEqual(0, log.Errors.Count, "no errors for excluded/missing IDs");
        });
    }

    private static void TestInvalidConfig()
    {
        const string invalidObject = """
        {
          "enabled": "yes",
          "injectorUses": -1,
          "medkitHealFractionPerSecond": 2,
          "excludedItemIds": ["abc", 42],
          "writeReport": "true",
          "unknownSetting": 1
        }
        """;
        var config = ModConfigParser.Parse(invalidObject, out var warnings);
        AssertEqual(6, warnings.Count, "invalid object warning count: " + string.Join(" | ", warnings));
        Assert(warnings.Any(w => w.Contains("enabled")), "enabled warning");
        Assert(warnings.Any(w => w.Contains("injectorUses")), "injectorUses warning");
        Assert(warnings.Any(w => w.Contains("medkitHealFractionPerSecond")), "fraction warning");
        Assert(warnings.Any(w => w.Contains("excludedItemIds")), "excludedItemIds warning");
        Assert(warnings.Any(w => w.Contains("writeReport")), "writeReport warning");
        Assert(warnings.Any(w => w.Contains("unknownSetting")), "unknown key warning");
        AssertEqual(true, config.Enabled, "invalid enabled fallback");
        AssertEqual(50, config.InjectorUses, "invalid injectorUses fallback");
        AssertEqual(0.35d, config.MedkitHealFractionPerSecond, "invalid fraction fallback");
        AssertEqual(0, config.ExcludedItemIds.Count, "invalid excludedItemIds fallback");
        AssertEqual(true, config.WriteReport, "invalid writeReport fallback");

        var validBoundaries = ModConfigParser.Parse(
            """{"enabled": false, "injectorUses": 999, "medkitHealFractionPerSecond": 1, "excludedItemIds": [], "writeReport": false}""",
            out var boundaryWarnings);
        AssertEqual(0, boundaryWarnings.Count, "boundary values should be valid");
        AssertEqual(false, validBoundaries.Enabled, "boundary enabled false");
        AssertEqual(999, validBoundaries.InjectorUses, "boundary injectorUses 999");
        AssertEqual(1d, validBoundaries.MedkitHealFractionPerSecond, "boundary fraction 1");
        AssertEqual(false, validBoundaries.WriteReport, "boundary writeReport false");

        var zeroValues = ModConfigParser.Parse(
            """{"injectorUses": 0, "medkitHealFractionPerSecond": 0}""", out var zeroWarnings);
        AssertEqual(0, zeroWarnings.Count, "zero values should be valid");
        AssertEqual(0, zeroValues.InjectorUses, "zero injectorUses valid");
        AssertEqual(0d, zeroValues.MedkitHealFractionPerSecond, "zero fraction valid");

        var invalidInts = new[] { "-1", "1000", "\"50\"", "50.5", "true", "null", "[]", "{}" };
        foreach (var literal in invalidInts)
        {
            var parsed = ModConfigParser.Parse("{\"injectorUses\":" + literal + "}", out var w);
            AssertEqual(50, parsed.InjectorUses, "invalid injectorUses literal " + literal);
            AssertEqual(1, w.Count, "six invalid-value warning count for " + literal);
            Assert(w[0].Contains("injectorUses"), "warning mentions injectorUses for " + literal);
        }

        var invalidFractions = new[] { "-0.01", "1.0001", "\"0.35\"", "true", "null", "[]", "{}" };
        foreach (var literal in invalidFractions)
        {
            var parsed = ModConfigParser.Parse("{\"medkitHealFractionPerSecond\":" + literal + "}", out var w);
            AssertEqual(0.35d, parsed.MedkitHealFractionPerSecond, "invalid fraction literal " + literal);
            Assert(w.Count == 1 && w[0].Contains("medkitHealFractionPerSecond"),
                "fraction warning for " + literal);
        }

        foreach (var literal in new[] { "\"not-an-array\"", "[\"valid\", 5]", "[123]", "[\"\"]", "[null]" })
        {
            var parsed = ModConfigParser.Parse("{\"excludedItemIds\":" + literal + "}", out var w);
            AssertEqual(0, parsed.ExcludedItemIds.Count, "invalid excluded array fallback " + literal);
            Assert(w.Count == 1 && w[0].Contains("excludedItemIds"), "excluded array warning " + literal);
        }

        var syntaxBad = ModConfigParser.Parse("{ not json", out var syntaxWarnings);
        AssertEqual(1, syntaxWarnings.Count, "invalid JSON syntax warning");
        AssertEqual(50, syntaxBad.InjectorUses, "invalid JSON syntax defaults");
        var arrayRoot = ModConfigParser.Parse("[]", out var rootWarnings);
        AssertEqual(1, rootWarnings.Count, "non-object JSON root warning");
        AssertEqual(0.35d, arrayRoot.MedkitHealFractionPerSecond, "non-object JSON defaults");

        WithWorkDir("invalid-config-e2e", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.jsonc"),
                """{"injectorUses": 1000, "medkitHealFractionPerSecond": -1, "excludedItemIds": "bad"}""");
            var catalog = new FakeCatalog();
            var injector = Injector(MorphineId, "Morphine");
            var afak = Medkit(AfakId, "AFAK", 400, 60d, 3d);
            catalog.Add(injector);
            catalog.Add(afak, MedkitBase);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual(50, injector.MaxHpResource, "E2E invalid config injector fallback 50");
            AssertEqual(0d, injector.HpResourceRate, "E2E invalid config injector rate");
            AssertClose(420d, afak.HpResourceRate, "E2E invalid config medkit fallback 0.35");
            AssertEqual(50, result.Report.Config.InjectorUses, "report fallback injectorUses");
            AssertEqual(0.35d, result.Report.Config.MedkitHealFractionPerSecond, "report fallback fraction");
            AssertEqual(0, result.Report.Config.ExcludedItemIds.Count, "report fallback excluded");
            AssertEqual(3, result.Report.ConfigWarnings.Count, "E2E invalid config warning count");
            AssertEqual(3, result.Report.Warnings.Count, "E2E invalid config warnings in report");
            AssertEqual(3, log.Warnings.Count, "E2E invalid config warnings in log");
            Assert(log.Warnings.All(w => w.StartsWith("[MedTweaks] config:")), "E2E config warnings prefixed");
            Assert(File.Exists(Path.Combine(dir, "report.json")), "E2E report written");
        });
    }

    private static void TestMalformedTemplates()
    {
        WithWorkDir("malformed-templates", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.jsonc"), "{}");
            var catalog = new FakeCatalog();
            var zeroUse = Medkit("888888888888888888888888", "Zero use", 700, 70d, 0d);
            var negativeUse = Medkit("999999999999999999999999", "Negative use", 700, 70d, -1d);
            var nanUse = Medkit("aaaaaaaaaaaaaaaaaaaaaaaa", "NaN use", 700, 70d, double.NaN);
            var zeroMax = Medkit("bbbbbbbbbbbbbbbbbbbbbbbb", "Zero max", 0, 70d, 3d);
            var cycleA = Medkit("cccccccccccccccccccccccc", "Cycle A", 100, 10d, 2d);
            var cycleB = new FakeTemplate
            {
                Id = "dddddddddddddddddddddddd",
                Name = "Cycle B",
                ShortName = "Cycle B",
                ItemSound = "generic",
                MedUseTime = 1d,
                MaxHpResource = 1,
                HpResourceRate = 1d
            };
            var throwing = new ThrowingTemplate("badbadbadbadbadbadbadbad");
            var good = Injector(MorphineId, "Morphine");

            catalog.Add(zeroUse, MedkitBase);
            catalog.Add(negativeUse, MedkitBase);
            catalog.Add(nanUse, MedkitBase);
            catalog.Add(zeroMax, MedkitBase);
            catalog.Add(cycleA, cycleB.Id);
            catalog.Add(cycleB, cycleA.Id);
            catalog.Add(throwing);
            catalog.Add(good);
            var extrasBefore = SnapshotExtras(catalog);
            var log = new FakeLog();

            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual(50, good.MaxHpResource, "good injector still applied after malformed templates");
            AssertEqual(0d, good.HpResourceRate, "good injector rate after malformed templates");
            AssertEqual(70d, zeroUse.HpResourceRate, "zero MedUseTime untouched");
            AssertEqual(700, zeroUse.MaxHpResource, "zero MedUseTime max untouched");
            AssertEqual(70d, negativeUse.HpResourceRate, "negative MedUseTime untouched");
            AssertEqual(70d, nanUse.HpResourceRate, "NaN MedUseTime untouched");
            AssertEqual(70d, zeroMax.HpResourceRate, "zero MaxHpResource untouched");
            AssertEqual(0, zeroMax.MaxHpResource, "zero MaxHpResource unchanged");
            AssertEqual(10d, cycleA.HpResourceRate, "cyclic parent medkit untouched");
            AssertEqual(100, cycleA.MaxHpResource, "cyclic parent max untouched");
            AssertExtrasUnchanged(catalog, extrasBefore);

            AssertEqual("invalid-skipped", FindItem(result.Report, zeroUse.Id).Status, "zero use status");
            Assert(FindItem(result.Report, zeroUse.Id).Reason.Contains("MedUseTime"), "zero use reason");
            AssertEqual("invalid-skipped", FindItem(result.Report, negativeUse.Id).Status, "negative use status");
            AssertEqual("invalid-skipped", FindItem(result.Report, nanUse.Id).Status, "NaN use status");
            AssertEqual("invalid-skipped", FindItem(result.Report, zeroMax.Id).Status, "zero max status");
            AssertEqual(4, result.Report.Summary.InvalidSkipped, "invalid-skipped count");
            AssertEqual(1, result.Report.Summary.NonRecoveryMedkitsIgnored, "cyclic medkit ignored count");
            AssertEqual(1, result.Report.Summary.Failed, "throwing template failure count");
            AssertEqual("failed", FindItem(result.Report, throwing.Id).Status, "throwing template report status");
            Assert(FindItem(result.Report, throwing.Id).Reason.Contains("boom"), "throwing template reason");
            AssertEqual("applied", FindItem(result.Report, MorphineId).Status, "good injector applied status");
            AssertEqual(1, result.Report.Summary.Applied, "only good injector applied");
            AssertEqual("completed-with-errors", result.Report.Status, "report status completed-with-errors");
            AssertEqual(1, log.Errors.Count, "one error log for throwing template");
            Assert(log.Errors[0].Contains(throwing.Id) && log.Errors[0].Contains("boom"), "throwing error logged");
            Assert(log.Warnings.Count == 4, "four invalid-medkit warnings logged");
            foreach (var id in new[] { zeroUse.Id, negativeUse.Id, nanUse.Id, zeroMax.Id })
            {
                Assert(log.Warnings.Any(w => w.Contains(id) && w.Contains("invalid-skipped")),
                    "invalid-skipped warning for " + id);
            }

            Assert(result.ReportWritten, "report written despite invalid template fields");
            using var document = JsonDocument.Parse(File.ReadAllText(Path.Combine(dir, "report.json")));
            AssertEqual(4, document.RootElement.GetProperty("summary").GetProperty("invalidSkipped").GetInt32(),
                "JSON invalidSkipped count");
        });
    }

    private static void TestZeroSettings()
    {
        WithWorkDir("zero-settings", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.jsonc"),
                """{"injectorUses": 0, "medkitHealFractionPerSecond": 0}""");
            var catalog = new FakeCatalog();
            var injector = Injector(MorphineId, "Morphine");
            var afak = Medkit(AfakId, "AFAK", 400, 60d, 3d);
            catalog.Add(injector);
            catalog.Add(afak, MedkitBase);
            var extrasBefore = SnapshotExtras(catalog);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual(0, injector.MaxHpResource, "injectorUses=0 leaves injector max");
            AssertEqual(0d, injector.HpResourceRate, "injectorUses=0 leaves injector rate");
            AssertEqual(60d, afak.HpResourceRate, "fraction=0 leaves medkit rate");
            AssertExtrasUnchanged(catalog, extrasBefore);
            AssertEqual("disabled-setting", FindItem(result.Report, MorphineId).Status, "injector disabled status");
            AssertEqual("disabled-setting", FindItem(result.Report, AfakId).Status, "medkit disabled status");
            AssertEqual(2, result.Report.Summary.DisabledBySetting, "disabled-by-setting total");
            AssertEqual(0, result.Report.Summary.Applied, "disabled-by-setting applied zero");
            AssertEqual(true, result.ReportWritten, "zero settings still writes report when enabled");
            Assert(File.Exists(Path.Combine(dir, "report.json")), "zero settings report exists");
            AssertEqual(0, log.Errors.Count, "zero settings no errors");
        });
    }

    private static void TestWriteReportFalse()
    {
        WithWorkDir("write-report-false", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.jsonc"), """{"writeReport": false}""");
            var catalog = new FakeCatalog();
            var injector = Injector(MorphineId, "Morphine");
            catalog.Add(injector);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual(50, injector.MaxHpResource, "writeReport=false still applies");
            AssertEqual(0d, injector.HpResourceRate, "writeReport=false rate zero");
            AssertEqual(false, result.ReportWritten, "writeReport=false result flag");
            Assert(!File.Exists(Path.Combine(dir, "report.json")), "writeReport=false no report file");
            AssertEqual("applied", FindItem(result.Report, MorphineId).Status, "in-memory report still has status");
            AssertEqual(1, result.Report.Summary.Applied, "writeReport=false summary applied");
            AssertEqual(0, result.Report.ConfigWarnings.Count, "writeReport=false no config warnings");
            AssertEqual(0, log.Errors.Count, "writeReport=false no errors");
        });
    }

    private static void TestDisabledByConfig()
    {
        WithWorkDir("disabled", dir =>
        {
            File.WriteAllText(Path.Combine(dir, "config.jsonc"), """{"enabled": false}""");
            var catalog = new FakeCatalog();
            var injector = Injector(MorphineId, "Morphine");
            var afak = Medkit(AfakId, "AFAK", 400, 60d, 3d);
            catalog.Add(injector);
            catalog.Add(afak, MedkitBase);
            var extrasBefore = SnapshotExtras(catalog);
            var log = new FakeLog();
            var result = MedTweaksRunner.Run(dir, catalog, log);

            AssertEqual(0, injector.MaxHpResource, "enabled=false injector untouched");
            AssertEqual(0d, injector.HpResourceRate, "enabled=false injector rate untouched");
            AssertEqual(60d, afak.HpResourceRate, "enabled=false medkit untouched");
            AssertEqual(400, afak.MaxHpResource, "enabled=false medkit max untouched");
            AssertExtrasUnchanged(catalog, extrasBefore);
            AssertEqual(false, result.ReportWritten, "enabled=false reportWritten false");
            Assert(!File.Exists(Path.Combine(dir, "report.json")), "enabled=false no report file");
            AssertEqual("disabled", result.Report.Status, "enabled=false report status");
            AssertEqual(false, result.Report.Config.Enabled, "enabled=false report config");
            AssertEqual(0, result.Report.Items.Count, "enabled=false report items empty");
            AssertEqual(0, result.Report.Summary.Applied, "enabled=false report applied zero");
            Assert(log.Infos.Any(m => m.Contains("disabled by config")), "disabled log");
            AssertEqual(0, log.Errors.Count, "enabled=false no errors");
        });
    }

    // --------------------------------------------------------------- helpers

    private static string FindRepositoryRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "MedTweaks.csproj")))
            {
                return directory.FullName;
            }

            directory = directory.Parent;
        }

        throw new InvalidOperationException("cannot locate repository root from " + AppContext.BaseDirectory);
    }

    private static void WithWorkDir(string label, Action<string> body)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "test-work");
        var dir = Path.Combine(root, label + "-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            body(dir);
        }
        finally
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch
            {
                // Leftover test output is under tests/bin (ignored); do not mask the real failure.
            }
        }
    }

    private static FakeCatalog CreateEmptyCatalog() => new();

    private static FakeTemplate Injector(string id, string shortName, int? max = 0, double? rate = 0d, double? use = 2d) => new()
    {
        Id = id,
        Name = shortName + " full",
        ShortName = shortName,
        ItemSound = "med_stimulator",
        MedUseTime = use,
        MaxHpResource = max,
        HpResourceRate = rate,
        StimulatorBuffs = "",
        Extra = "sentinel-" + id
    };

    private static FakeTemplate Medkit(string id, string shortName, int? max, double? rate, double? use) => new()
    {
        Id = id,
        Name = shortName + " full",
        ShortName = shortName,
        ItemSound = "med_medkit",
        MedUseTime = use,
        MaxHpResource = max,
        HpResourceRate = rate,
        StimulatorBuffs = "custom-stim",
        Extra = "sentinel-" + id
    };

    private static Dictionary<string, ExtraState> SnapshotExtras(FakeCatalog catalog) =>
        catalog.Items.OfType<FakeTemplate>().ToDictionary(t => t.Id, Extras, StringComparer.OrdinalIgnoreCase);

    private static ExtraState Extras(FakeTemplate template) => new(
        template.Name,
        template.ShortName,
        template.ItemSound,
        template.MedUseTime,
        template.BodyPartTimeMults,
        template.Buff,
        template.Effects,
        template.StimulatorBuffs,
        template.Extra);

    private static void AssertExtrasUnchanged(FakeCatalog catalog, Dictionary<string, ExtraState> before)
    {
        foreach (var template in catalog.Items.OfType<FakeTemplate>())
        {
            AssertEqual(before[template.Id], Extras(template), "non-target fields of " + template.Id);
        }
    }

    private static ReportItem FindItem(TweakReport report, string id) =>
        report.Items.SingleOrDefault(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase))
        ?? throw new Exception("report item not found: " + id);

    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new Exception("Assertion failed: " + message);
        }
    }

    private static void AssertEqual<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new Exception($"Assertion failed: {what}: expected <{expected}> actual <{actual}>");
        }
    }

    private static void AssertClose(double expected, double? actual, string what)
    {
        if (!actual.HasValue)
        {
            throw new Exception($"Assertion failed: {what}: expected <{expected}> actual <null>");
        }

        var tolerance = 1e-9d * Math.Max(1d, Math.Abs(expected));
        if (Math.Abs(expected - actual.Value) > tolerance)
        {
            throw new Exception($"Assertion failed: {what}: expected <{expected.ToString("R", CultureInfo.InvariantCulture)}> actual <{actual.Value.ToString("R", CultureInfo.InvariantCulture)}>");
        }
    }

    // --------------------------------------------------------------- fakes

    private sealed class FakeLog : IModLog
    {
        public List<string> Infos { get; } = [];
        public List<string> Warnings { get; } = [];
        public List<string> Errors { get; } = [];

        public void Info(string message) => Infos.Add(message);
        public void Warning(string message) => Warnings.Add(message);
        public void Error(string message) => Errors.Add(message);
    }

    private sealed class FakeCatalog : IMedTemplateCatalog
    {
        public List<IMedTemplate> Items { get; } = [];
        public Dictionary<string, string> Parents { get; } = new(StringComparer.OrdinalIgnoreCase);
        public IReadOnlyList<string> ScanWarnings { get; } = Array.Empty<string>();
        public IReadOnlyList<IMedTemplate> Templates => Items;

        public void Add(IMedTemplate template, string parent = "")
        {
            Items.Add(template);
            if (!string.IsNullOrEmpty(parent))
            {
                Parents[template.Id] = parent;
            }
        }

        public bool Contains(string id) =>
            Items.Any(item => string.Equals(item.Id, id, StringComparison.OrdinalIgnoreCase));

        public bool TryGetParentId(string id, out string parentId)
        {
            if (Parents.TryGetValue(id, out var parent) && !string.IsNullOrWhiteSpace(parent))
            {
                parentId = parent;
                return true;
            }

            parentId = "";
            return false;
        }
    }

    private sealed class FakeTemplate : IMedTemplate
    {
        private int? _maxHpResource;
        private double? _hpResourceRate;

        public string Id { get; init; } = "";
        public string Name { get; set; } = "";
        public string ShortName { get; set; } = "";
        public string ItemSound { get; set; } = "";
        public double? MedUseTime { get; set; }

        public int? MaxHpResource
        {
            get => _maxHpResource;
            set => _maxHpResource = value;
        }

        public double? HpResourceRate
        {
            get => _hpResourceRate;
            set => _hpResourceRate = value;
        }

        // Deliberately exposed extra fields: the engine must never touch these.
        public string BodyPartTimeMults { get; set; } = "[\"Head\"]";
        public string Buff { get; set; } = "custom-buff";
        public string Effects { get; set; } = "custom-effects";
        public string StimulatorBuffs { get; set; } = "";
        public string Extra { get; set; } = "sentinel";
    }

    private sealed class ThrowingTemplate : IMedTemplate
    {
        public ThrowingTemplate(string id)
        {
            Id = id;
        }

        public string Id { get; }
        public string Name => "Exploding template";
        public string ShortName => "Exploding";
        public string ItemSound => throw new InvalidOperationException("boom");
        public int? MaxHpResource { get; set; }
        public double? HpResourceRate { get; set; }
        public double? MedUseTime => 2d;
    }

    private sealed record ExtraState(
        string Name,
        string ShortName,
        string ItemSound,
        double? MedUseTime,
        string BodyPartTimeMults,
        string Buff,
        string Effects,
        string StimulatorBuffs,
        string Extra);
}
