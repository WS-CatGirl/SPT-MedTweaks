// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 白丝小猫娘 <whitesocks_crs@outlook.com>

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace MedTweaks;

/// <summary>
/// User-editable settings (mod root: config.jsonc; fallback: config.json).
/// Values here are the documented defaults. Parsing is strict per field: invalid values
/// fall back to the default and produce a warning instead of partially applying.
/// </summary>
public sealed class ModConfig
{
    public const int DefaultInjectorUses = 50;
    public const double DefaultMedkitHealFractionPerSecond = 0.35d;

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; } = true;

    [JsonPropertyName("injectorUses")]
    public int InjectorUses { get; set; } = DefaultInjectorUses;

    [JsonPropertyName("medkitHealFractionPerSecond")]
    public double MedkitHealFractionPerSecond { get; set; } = DefaultMedkitHealFractionPerSecond;

    [JsonPropertyName("excludedItemIds")]
    public List<string> ExcludedItemIds { get; set; } = [];

    [JsonPropertyName("writeReport")]
    public bool WriteReport { get; set; } = true;
}

internal static class ConfigLoader
{
    internal static ModConfig Load(string modDir, out string configSource, out List<string> warnings)
    {
        warnings = [];
        var jsoncPath = Path.Combine(modDir, "config.jsonc");
        var legacyPath = Path.Combine(modDir, "config.json");

        string path;
        if (File.Exists(jsoncPath))
        {
            path = jsoncPath;
            if (File.Exists(legacyPath))
            {
                warnings.Add("both config.jsonc and config.json exist; using config.jsonc and ignoring config.json");
            }
        }
        else if (File.Exists(legacyPath))
        {
            path = legacyPath;
        }
        else
        {
            configSource = "defaults";
            warnings.Add($"neither config.jsonc nor config.json was found in '{modDir}'; using defaults");
            return new ModConfig();
        }

        configSource = Path.GetFileName(path);
        try
        {
            var text = File.ReadAllText(path);
            var config = ModConfigParser.Parse(text, out var parseWarnings);
            warnings.AddRange(parseWarnings);
            return config;
        }
        catch (Exception ex)
        {
            warnings.Add($"could not read {configSource} ({ex.GetType().Name}: {ex.Message}); using defaults");
            return new ModConfig();
        }
    }
}

internal static class ModConfigParser
{
    internal const int MinInjectorUses = 0;
    internal const int MaxInjectorUses = 999;
    internal const double MinMedkitFraction = 0d;
    internal const double MaxMedkitFraction = 1d;

    internal static ModConfig Parse(string json, out List<string> warnings)
    {
        var config = new ModConfig();
        warnings = [];

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions
            {
                CommentHandling = JsonCommentHandling.Skip,
                AllowTrailingCommas = true
            });
        }
        catch (JsonException ex)
        {
            warnings.Add($"configuration is not valid JSON ({ex.Message}); all settings fall back to defaults");
            return config;
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                warnings.Add("configuration root must be a JSON object; all settings fall back to defaults");
                return config;
            }

            foreach (var property in root.EnumerateObject())
            {
                switch (property.Name.ToLowerInvariant())
                {
                    case "enabled":
                        config.Enabled = ReadBool(property, "enabled", config.Enabled, warnings);
                        break;
                    case "injectoruses":
                        config.InjectorUses = ReadInjectorUses(property, warnings);
                        break;
                    case "medkithealfractionpersecond":
                        config.MedkitHealFractionPerSecond = ReadMedkitFraction(property, warnings);
                        break;
                    case "excludeditemids":
                        config.ExcludedItemIds = ReadExcludedItemIds(property, warnings);
                        break;
                    case "writereport":
                        config.WriteReport = ReadBool(property, "writeReport", config.WriteReport, warnings);
                        break;
                    default:
                        warnings.Add($"unknown config key '{property.Name}' was ignored");
                        break;
                }
            }
        }

        return config;
    }

    private static bool ReadBool(JsonProperty property, string name, bool fallback, List<string> warnings)
    {
        if (property.Value.ValueKind is JsonValueKind.True or JsonValueKind.False)
        {
            return property.Value.GetBoolean();
        }

        warnings.Add($"{name} must be true or false; using default {fallback.ToString().ToLowerInvariant()}");
        return fallback;
    }

    private static int ReadInjectorUses(JsonProperty property, List<string> warnings)
    {
        if (property.Value.ValueKind == JsonValueKind.Number
            && property.Value.TryGetInt32(out var value)
            && value >= MinInjectorUses
            && value <= MaxInjectorUses)
        {
            return value;
        }

        warnings.Add(
            $"injectorUses must be an integer in [0, {MaxInjectorUses}]; using default "
            + ModConfig.DefaultInjectorUses.ToString(CultureInfo.InvariantCulture));
        return ModConfig.DefaultInjectorUses;
    }

    private static double ReadMedkitFraction(JsonProperty property, List<string> warnings)
    {
        if (property.Value.ValueKind == JsonValueKind.Number
            && property.Value.TryGetDouble(out var value)
            && double.IsFinite(value)
            && value >= MinMedkitFraction
            && value <= MaxMedkitFraction)
        {
            // Normalise negative zero so logs/reports always read "0".
            return value == 0d ? 0d : value;
        }

        warnings.Add(
            "medkitHealFractionPerSecond must be a finite number in [0, 1]; using default "
            + ModConfig.DefaultMedkitHealFractionPerSecond.ToString("R", CultureInfo.InvariantCulture));
        return ModConfig.DefaultMedkitHealFractionPerSecond;
    }

    private static List<string> ReadExcludedItemIds(JsonProperty property, List<string> warnings)
    {
        if (property.Value.ValueKind != JsonValueKind.Array)
        {
            warnings.Add("excludedItemIds must be an array of non-empty template ID strings; using default []");
            return [];
        }

        var result = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var valid = true;

        foreach (var element in property.Value.EnumerateArray())
        {
            if (element.ValueKind != JsonValueKind.String)
            {
                valid = false;
                break;
            }

            var id = element.GetString();
            if (string.IsNullOrWhiteSpace(id))
            {
                valid = false;
                break;
            }

            id = id.Trim();
            if (seen.Add(id))
            {
                result.Add(id);
            }
        }

        if (!valid)
        {
            warnings.Add("excludedItemIds must be an array of non-empty template ID strings; using default []");
            return [];
        }

        return result;
    }
}
