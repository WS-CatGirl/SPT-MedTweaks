// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 白丝小猫娘 <whitesocks_crs@outlook.com>

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MedTweaks;

/// <summary>
/// Minimal mutable view of a runtime template. The server adapter wraps the real
/// TemplateItem.Properties; tests use in-memory fakes. The engine can only write
/// MaxHpResource and HpResourceRate, never any other template property.
/// </summary>
internal interface IMedTemplate
{
    string Id { get; }
    string Name { get; }
    string ShortName { get; }
    string ItemSound { get; }
    int? MaxHpResource { get; set; }
    double? HpResourceRate { get; set; }
    double? MedUseTime { get; }
}

internal interface IMedTemplateCatalog
{
    IReadOnlyList<IMedTemplate> Templates { get; }
    IReadOnlyList<string> ScanWarnings { get; }
    bool Contains(string id);
    bool TryGetParentId(string id, out string parentId);
}

internal interface IModLog
{
    void Info(string message);
    void Warning(string message);
    void Error(string message);
}

public sealed class EffectiveConfig
{
    public bool Enabled { get; set; }
    public int InjectorUses { get; set; }
    public double MedkitHealFractionPerSecond { get; set; }
    public List<string> ExcludedItemIds { get; set; } = [];
    public bool WriteReport { get; set; }

    internal static EffectiveConfig From(ModConfig config) => new()
    {
        Enabled = config.Enabled,
        InjectorUses = config.InjectorUses,
        MedkitHealFractionPerSecond = config.MedkitHealFractionPerSecond,
        ExcludedItemIds = [.. config.ExcludedItemIds],
        WriteReport = config.WriteReport
    };
}

public sealed class FieldSnapshot
{
    public int? MaxHpResource { get; set; }
    public double? HpResourceRate { get; set; }
    public double? MedUseTime { get; set; }
}

public sealed class ReportItem
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string FullName { get; set; } = "";
    public string Category { get; set; } = "";
    public string Status { get; set; } = "";
    public string Reason { get; set; } = "";
    public FieldSnapshot Before { get; set; }
    public FieldSnapshot After { get; set; }
}

public sealed class CategorySummary
{
    public int Matched { get; set; }
    public int Applied { get; set; }
    public int Unchanged { get; set; }
    public int CustomizedSkipped { get; set; }
    public int Excluded { get; set; }
    public int DisabledBySetting { get; set; }
    public int InvalidSkipped { get; set; }
    public int Failed { get; set; }
}

public sealed class ReportSummary
{
    public int TemplatesScanned { get; set; }
    public int ItemsRecorded { get; set; }
    public int Applied { get; set; }
    public int Unchanged { get; set; }
    public int CustomizedSkipped { get; set; }
    public int Excluded { get; set; }
    public int DisabledBySetting { get; set; }
    public int InvalidSkipped { get; set; }
    public int Failed { get; set; }
    public int NonRecoveryMedkitsIgnored { get; set; }
    public int MissingExcludedIds { get; set; }
    public int Warnings { get; set; }
    public CategorySummary Injectors { get; set; } = new();
    public CategorySummary Medkits { get; set; } = new();
}

public sealed class TweakReport
{
    public string GeneratedAt { get; set; } = "";
    public string Mod { get; set; } = "MedTweaks";
    public string Version { get; set; } = MedTweaksRunner.Version;
    public string Status { get; set; } = "ok";
    public string ConfigSource { get; set; } = "defaults";
    public EffectiveConfig Config { get; set; } = new();
    public List<string> ConfigWarnings { get; set; } = [];
    public List<string> Warnings { get; set; } = [];
    public ReportSummary Summary { get; set; } = new();
    public List<ReportItem> Items { get; set; } = [];
}

internal sealed class RunResult
{
    public ModConfig Config { get; set; }
    public List<string> ConfigWarnings { get; set; } = [];
    public TweakReport Report { get; set; }
    public string ReportPath { get; set; } = "";
    public bool ReportWritten { get; set; }
}

/// <summary>
/// Pure server-side in-memory template adjustment. No disk database is read or written:
/// the loaded TemplateTable is the only input and report.json is the only output file.
/// </summary>
internal static class MedTweaksRunner
{
    internal const string Version = "0.1.0";
    internal const string InjectorSound = "med_stimulator";
    internal const string MedkitSound = "med_medkit";
    internal const string MedkitBaseId = "5448f39d4bdc2d0a728b4568";
    internal const string EmptyMongoId = "000000000000000000000000";
    internal const int MaxAncestorDepth = 24;

    private static readonly JsonSerializerOptions ReportJsonOptions = new()
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    internal static RunResult Run(string modDir, IMedTemplateCatalog catalog, IModLog log)
    {
        var config = ConfigLoader.Load(modDir, out var configSource, out var configWarnings);
        foreach (var warning in configWarnings)
        {
            log.Warning($"[MedTweaks] config: {warning}");
        }

        var report = new TweakReport
        {
            GeneratedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture),
            ConfigSource = configSource,
            Config = EffectiveConfig.From(config),
            ConfigWarnings = [.. configWarnings],
            Warnings = [.. configWarnings]
        };
        var result = new RunResult
        {
            Config = config,
            ConfigWarnings = configWarnings,
            Report = report,
            ReportPath = Path.Combine(modDir, "report.json")
        };

        if (!config.Enabled)
        {
            report.Status = "disabled";
            log.Info("[MedTweaks] disabled by config (enabled=false); no templates modified and report.json not written.");
            return result;
        }

        log.Info(
            "[MedTweaks] load order/coexistence: this single pass runs in OnLoadOrder.PostLoad; another mod loading after MedTweaks or writing these fields later (including in OnUpdate) wins because last writer wins. No OnUpdate guard is installed; check report.json and runtime values if another template mod is installed.");

        if (catalog is null)
        {
            AddWarning(report, log, "TemplateTable is unavailable (null); no templates modified");
        }
        else
        {
            foreach (var scanWarning in catalog.ScanWarnings)
            {
                AddWarning(report, log, scanWarning);
            }

            var templates = catalog.Templates
                .OrderBy(template => template.Id, StringComparer.OrdinalIgnoreCase)
                .ToList();
            report.Summary.TemplatesScanned = templates.Count;

            var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var id in config.ExcludedItemIds)
            {
                excluded.Add(id);
                if (!catalog.Contains(id))
                {
                    report.Summary.MissingExcludedIds++;
                    AddWarning(report, log, $"excludedItemIds entry '{id}' does not exist in TemplateTable.Items; ignored");
                }
            }

            foreach (var template in templates)
            {
                try
                {
                    if (string.Equals(template.ItemSound, InjectorSound, StringComparison.Ordinal))
                    {
                        ProcessInjector(template, config, excluded, log, report);
                    }
                    else if (string.Equals(template.ItemSound, MedkitSound, StringComparison.Ordinal))
                    {
                        if (!IsDescendantOf(catalog, template.Id, MedkitBaseId))
                        {
                            // Surgical kits, the injector case and unrelated med_medkit-sounding
                            // objects must never receive a recovery HpResourceRate.
                            report.Summary.NonRecoveryMedkitsIgnored++;
                            continue;
                        }

                        ProcessMedkit(template, config, excluded, log, report);
                    }
                }
                catch (Exception ex)
                {
                    var item = new ReportItem
                    {
                        Id = SafeId(template),
                        Name = SafeName(template),
                        FullName = SafeFullName(template),
                        Category = "unknown",
                        Status = "failed",
                        Reason = $"{ex.GetType().Name}: {ex.Message}",
                        Before = TrySnapshot(template),
                        After = TrySnapshot(template)
                    };
                    report.Items.Add(item);
                    report.Summary.Failed++;
                    log.Error($"[MedTweaks] failed while inspecting template {item.Id}: {item.Reason}");
                }
            }
        }

        report.Summary.ItemsRecorded = report.Items.Count;
        report.Summary.Warnings = report.Warnings.Count;
        report.Status = report.Summary.Failed > 0 ? "completed-with-errors" : "ok";

        if (config.WriteReport)
        {
            result.ReportWritten = TryWriteReport(result.ReportPath, report, log);
        }

        log.Info(
            $"[MedTweaks] summary: templatesScanned={report.Summary.TemplatesScanned}, "
            + $"injectors(matched={report.Summary.Injectors.Matched}, applied={report.Summary.Injectors.Applied}, unchanged={report.Summary.Injectors.Unchanged}, customizedSkipped={report.Summary.Injectors.CustomizedSkipped}, excluded={report.Summary.Injectors.Excluded}, disabledBySetting={report.Summary.Injectors.DisabledBySetting}, failed={report.Summary.Injectors.Failed}), "
            + $"medkits(matched={report.Summary.Medkits.Matched}, applied={report.Summary.Medkits.Applied}, unchanged={report.Summary.Medkits.Unchanged}, excluded={report.Summary.Medkits.Excluded}, disabledBySetting={report.Summary.Medkits.DisabledBySetting}, invalidSkipped={report.Summary.Medkits.InvalidSkipped}, failed={report.Summary.Medkits.Failed}), "
            + $"nonRecoveryMedkitsIgnored={report.Summary.NonRecoveryMedkitsIgnored}, missingExcludedIds={report.Summary.MissingExcludedIds}, warnings={report.Summary.Warnings}, report={(result.ReportWritten ? result.ReportPath : "not-written")}; "
            + "coexistence reminder: single PostLoad pass, no update guard, last writer wins.");
        return result;
    }

    private static void ProcessInjector(
        IMedTemplate template,
        ModConfig config,
        HashSet<string> excluded,
        IModLog log,
        TweakReport report)
    {
        var before = Snapshot(template);
        var id = template.Id;
        var name = DisplayName(template);

        if (excluded.Contains(id))
        {
            Record(report, template, "injector", "excluded", before, before, "listed in excludedItemIds");
            log.Info($"[MedTweaks] injector {id} ({name}): excluded by excludedItemIds; left unchanged");
            return;
        }

        if (config.InjectorUses == 0)
        {
            Record(report, template, "injector", "disabled-setting", before, before, "injectorUses=0; injector adjustment disabled");
            return;
        }

        var maxBefore = template.MaxHpResource ?? 0;
        var rateBefore = template.HpResourceRate ?? 0d;

        if (maxBefore == config.InjectorUses && rateBefore == 0d)
        {
            var reason = $"already matches target: MaxHpResource={FormatInt(before.MaxHpResource)}, HpResourceRate={FormatNumber(before.HpResourceRate)} (injectorUses={config.InjectorUses})";
            Record(report, template, "injector", "unchanged", before, before, reason);
            log.Info($"[MedTweaks] injector {id} ({name}): unchanged; {reason}; other properties untouched");
            return;
        }

        if (maxBefore != 0 || rateBefore != 0d)
        {
            var reason = $"existing non-zero runtime value (MaxHpResource={FormatInt(before.MaxHpResource)}, HpResourceRate={FormatNumber(before.HpResourceRate)}); treated as customized";
            Record(report, template, "injector", "customized-skipped", before, Snapshot(template), reason);
            log.Warning(
                $"[MedTweaks] injector {id} ({name}): customized-skipped; MaxHpResource={FormatInt(before.MaxHpResource)}, HpResourceRate={FormatNumber(before.HpResourceRate)}; left unchanged (injectorUses target was {config.InjectorUses}).");
            return;
        }

        try
        {
            template.MaxHpResource = config.InjectorUses;
            template.HpResourceRate = 0d;
            var after = Snapshot(template);
            if (after.MaxHpResource != config.InjectorUses || !after.HpResourceRate.HasValue || after.HpResourceRate.Value != 0d)
            {
                var reason = $"readback mismatch after assignment: MaxHpResource={FormatInt(after.MaxHpResource)}, HpResourceRate={FormatNumber(after.HpResourceRate)}";
                Record(report, template, "injector", "failed", before, after, reason);
                log.Error($"[MedTweaks] injector {id} ({name}): {reason}");
                return;
            }

            var detail = $"MaxHpResource {FormatInt(before.MaxHpResource)} -> {FormatInt(after.MaxHpResource)}; HpResourceRate {FormatNumber(before.HpResourceRate)} -> {FormatNumber(after.HpResourceRate)} (MedKitComponent resource, rate kept at 0)";
            Record(report, template, "injector", "applied", before, after, detail);
            log.Info($"[MedTweaks] injector {id} ({name}): {detail}; other properties untouched");
        }
        catch (Exception ex)
        {
            var reason = $"{ex.GetType().Name}: {ex.Message}";
            Record(report, template, "injector", "failed", before, TrySnapshot(template), reason);
            log.Error($"[MedTweaks] injector {id} ({name}): failed: {reason}");
        }
    }

    private static void ProcessMedkit(
        IMedTemplate template,
        ModConfig config,
        HashSet<string> excluded,
        IModLog log,
        TweakReport report)
    {
        var before = Snapshot(template);
        var id = template.Id;
        var name = DisplayName(template);

        if (excluded.Contains(id))
        {
            Record(report, template, "medkit", "excluded", before, before, "listed in excludedItemIds; formula not applied");
            log.Info($"[MedTweaks] medkit {id} ({name}): excluded by excludedItemIds; HpResourceRate left unchanged at {FormatNumber(before.HpResourceRate)}");
            return;
        }

        if (config.MedkitHealFractionPerSecond == 0d)
        {
            Record(report, template, "medkit", "disabled-setting", before, before, "medkitHealFractionPerSecond=0; medkit adjustment disabled");
            return;
        }

        string invalidReason = null;
        int? maxHp = template.MaxHpResource;
        double? currentRate = template.HpResourceRate;
        double? medUseTime = template.MedUseTime;
        double target = 0d;

        if (maxHp is null || maxHp.Value <= 0)
        {
            invalidReason = $"MaxHpResource must be > 0 for a recoverable medkit (current {FormatInt(maxHp)})";
        }
        else if (currentRate is null || !double.IsFinite(currentRate.Value) || currentRate.Value <= 0d)
        {
            invalidReason = $"HpResourceRate must be a finite number > 0 for a recoverable medkit (current {FormatNumber(currentRate)})";
        }
        else if (medUseTime is null || !double.IsFinite(medUseTime.Value) || medUseTime.Value <= 0d)
        {
            invalidReason = $"MedUseTime must be a finite number > 0 (current {FormatNumber(medUseTime)})";
        }
        else
        {
            target = config.MedkitHealFractionPerSecond * maxHp.Value * medUseTime.Value;
            if (!double.IsFinite(target) || target <= 0d)
            {
                invalidReason = $"computed HpResourceRate is not a finite positive number (formula {FormatNumber(config.MedkitHealFractionPerSecond)} * {maxHp.Value} * {FormatNumber(medUseTime)} = {FormatNumber(target)})";
            }
        }

        if (invalidReason is not null)
        {
            Record(report, template, "medkit", "invalid-skipped", before, before, invalidReason);
            log.Warning($"[MedTweaks] medkit {id} ({name}): invalid-skipped; {invalidReason}; left unchanged");
            return;
        }

        if (currentRate.Value == target)
        {
            Record(report, template, "medkit", "unchanged", before, before, $"HpResourceRate already equals {FormatNumber(target)}; formula inputs MaxHpResource={maxHp.Value}, MedUseTime={FormatNumber(medUseTime)}");
            log.Info($"[MedTweaks] medkit {id} ({name}): unchanged; HpResourceRate already {FormatNumber(target)} (MaxHpResource={maxHp.Value}, MedUseTime={FormatNumber(medUseTime)})");
            return;
        }

        try
        {
            template.HpResourceRate = target;
            var after = Snapshot(template);
            if (!after.HpResourceRate.HasValue || after.HpResourceRate.Value != target)
            {
                var reason = $"readback mismatch after assignment: HpResourceRate={FormatNumber(after.HpResourceRate)}, expected {FormatNumber(target)}";
                Record(report, template, "medkit", "failed", before, after, reason);
                log.Error($"[MedTweaks] medkit {id} ({name}): {reason}");
                return;
            }

            var detail = $"HpResourceRate {FormatNumber(before.HpResourceRate)} -> {FormatNumber(after.HpResourceRate)} = {FormatNumber(config.MedkitHealFractionPerSecond)} * MaxHpResource {maxHp.Value} * MedUseTime {FormatNumber(medUseTime)}; MaxHpResource and MedUseTime kept unchanged";
            Record(report, template, "medkit", "applied", before, after, detail);
            log.Info($"[MedTweaks] medkit {id} ({name}): {detail}; other properties untouched");
        }
        catch (Exception ex)
        {
            var reason = $"{ex.GetType().Name}: {ex.Message}";
            Record(report, template, "medkit", "failed", before, TrySnapshot(template), reason);
            log.Error($"[MedTweaks] medkit {id} ({name}): failed: {reason}");
        }
    }

    private static bool IsDescendantOf(IMedTemplateCatalog catalog, string id, string ancestorId)
    {
        var current = id;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (var depth = 0; depth < MaxAncestorDepth; depth++)
        {
            if (string.IsNullOrWhiteSpace(current) || current == EmptyMongoId)
            {
                return false;
            }

            if (string.Equals(current, ancestorId, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            if (!seen.Add(current))
            {
                return false;
            }

            if (!catalog.TryGetParentId(current, out var parentId)
                || string.IsNullOrWhiteSpace(parentId)
                || parentId == EmptyMongoId)
            {
                return false;
            }

            current = parentId;
        }

        return false;
    }

    private static void Record(
        TweakReport report,
        IMedTemplate template,
        string category,
        string status,
        FieldSnapshot before,
        FieldSnapshot after,
        string reason)
    {
        report.Items.Add(new ReportItem
        {
            Id = template.Id,
            Name = DisplayName(template),
            FullName = template.Name ?? "",
            Category = category,
            Status = status,
            Reason = reason,
            Before = before,
            After = after
        });

        var categorySummary = category == "injector" ? report.Summary.Injectors : report.Summary.Medkits;
        categorySummary.Matched++;
        Increment(categorySummary, status);
        Increment(report.Summary, status);
    }

    private static void Increment(CategorySummary summary, string status)
    {
        switch (status)
        {
            case "applied": summary.Applied++; break;
            case "unchanged": summary.Unchanged++; break;
            case "customized-skipped": summary.CustomizedSkipped++; break;
            case "excluded": summary.Excluded++; break;
            case "disabled-setting": summary.DisabledBySetting++; break;
            case "invalid-skipped": summary.InvalidSkipped++; break;
            case "failed": summary.Failed++; break;
        }
    }

    private static void Increment(ReportSummary summary, string status)
    {
        switch (status)
        {
            case "applied": summary.Applied++; break;
            case "unchanged": summary.Unchanged++; break;
            case "customized-skipped": summary.CustomizedSkipped++; break;
            case "excluded": summary.Excluded++; break;
            case "disabled-setting": summary.DisabledBySetting++; break;
            case "invalid-skipped": summary.InvalidSkipped++; break;
            case "failed": summary.Failed++; break;
        }
    }

    private static void AddWarning(TweakReport report, IModLog log, string message)
    {
        report.Warnings.Add(message);
        log.Warning($"[MedTweaks] {message}");
    }

    private static FieldSnapshot Snapshot(IMedTemplate template) => new()
    {
        MaxHpResource = template.MaxHpResource,
        HpResourceRate = template.HpResourceRate,
        MedUseTime = template.MedUseTime
    };

    private static FieldSnapshot TrySnapshot(IMedTemplate template)
    {
        try
        {
            return Snapshot(template);
        }
        catch
        {
            return null;
        }
    }

    private static string DisplayName(IMedTemplate template)
    {
        var shortName = template.ShortName?.Trim();
        if (!string.IsNullOrWhiteSpace(shortName))
        {
            return shortName;
        }

        var fullName = template.Name?.Trim();
        return string.IsNullOrWhiteSpace(fullName) ? template.Id : fullName;
    }

    private static string SafeId(IMedTemplate template)
    {
        try { return template.Id ?? ""; } catch { return ""; }
    }

    private static string SafeName(IMedTemplate template)
    {
        try { return DisplayName(template); } catch { return SafeId(template); }
    }

    private static string SafeFullName(IMedTemplate template)
    {
        try { return template.Name ?? ""; } catch { return ""; }
    }

    private static string FormatInt(int? value) => value.HasValue ? value.Value.ToString(CultureInfo.InvariantCulture) : "null";

    private static string FormatNumber(double? value)
    {
        if (!value.HasValue)
        {
            return "null";
        }

        return value.Value == 0d ? "0" : value.Value.ToString("R", CultureInfo.InvariantCulture);
    }

    private static bool TryWriteReport(string reportPath, TweakReport report, IModLog log)
    {
        try
        {
            var json = JsonSerializer.Serialize(report, ReportJsonOptions);
            File.WriteAllText(reportPath, json + Environment.NewLine);
            return true;
        }
        catch (Exception ex)
        {
            log.Warning($"[MedTweaks] could not write report.json: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }
}
