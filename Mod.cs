// SPDX-License-Identifier: MIT
// SPDX-FileCopyrightText: 2026 WS-CatGirl（路边一只萝莉控芙芙）

using SPTarkov.Common.Models.Logging;
using SPTarkov.DI.Annotations;
using SPTarkov.Server.Core.DI;
using SPTarkov.Server.Core.Models.Eft.Common.Tables;
using SPTarkov.Server.Core.Models.Spt.Mod;
using SPTarkov.Server.Core.Models.Spt.Tables;

namespace MedTweaks;

/// <summary>
/// SPT 4.1.6 does not read package.json for metadata: ModLoader instantiates the single
/// IModMetadata implementation in the assembly and validates ModGuid/Name/Author/License.
/// </summary>
public sealed class MedTweaksMetadata : IModMetadata
{
    public string ModGuid { get; init; } = "com.work.medtweaks";
    public string Name { get; init; } = "Med Tweaks";
    public string Author { get; init; } = "WS-CatGirl（路边一只萝莉控芙芙）<whitesocks_crs@outlook.com>";
    public List<string> Contributors { get; init; } = [];
    public SemanticVersioning.Version Version { get; init; } = SemanticVersioning.Version.Parse("0.1.0");
    public SemanticVersioning.Range SptVersion { get; init; } = new("~4.1.0");
    public bool HasPrepatcher { get; init; }
    public List<string> Incompatibilities { get; init; } = [];
    public Dictionary<string, SemanticVersioning.Range> ModDependencies { get; init; } = [];
    public string Url { get; init; } = "https://github.com/WS-CatGirl/SPT-MedTweaks";
    public string License { get; init; } = "MIT";
}

/// <summary>
/// Reads only the already-loaded in-memory TemplateTable. It never opens or writes any game
/// database file. The DI container supplies the same TemplateTable used by DataCallbacks.
/// </summary>
[Injectable(InjectionType.Singleton, OnLoadOrder.PostLoad)]
public sealed class MedTweaksMod : IOnLoad
{
    private readonly TemplateTable _templateTable;
    private readonly ISptLogger<MedTweaksMod> _logger;
    private readonly string _modDir;

    public MedTweaksMod(TemplateTable templateTable, ISptLogger<MedTweaksMod> logger)
    {
        _templateTable = templateTable;
        _logger = logger;
        _modDir = System.IO.Path.GetDirectoryName(typeof(MedTweaksMod).Assembly.Location) ?? AppContext.BaseDirectory;
    }

    /// <summary>
    /// One pass in OnLoadOrder.PostLoad. There is deliberately no IOnUpdate guard: another mod
    /// that writes the same fields later owns the final runtime value (last writer wins).
    /// </summary>
    public Task OnLoadAsync(CancellationToken cancellationToken)
    {
        try
        {
            var catalog = new SptTemplateCatalog(_templateTable, []);
            var log = new SptLogAdapter<MedTweaksMod>(_logger);
            MedTweaksRunner.Run(_modDir, catalog, log);
        }
        catch (Exception ex)
        {
            // A broken optional template or report write must not take down the SPT server.
            try
            {
                _logger.Error($"[MedTweaks] unexpected error; no further templates changed: {ex}", null);
            }
            catch
            {
                // Logging failures must not escape the mod load hook either.
            }
        }

        return Task.CompletedTask;
    }
}

internal sealed class SptLogAdapter<T> : IModLog
{
    private readonly ISptLogger<T> _logger;

    public SptLogAdapter(ISptLogger<T> logger)
    {
        _logger = logger;
    }

    public void Info(string message) => _logger.Info(message, null);

    public void Warning(string message) => _logger.Warning(message, null);

    public void Error(string message) => _logger.Error(message, null);
}

internal sealed class SptTemplateCatalog : IMedTemplateCatalog
{
    private readonly List<IMedTemplate> _templates = [];
    private readonly Dictionary<string, TemplateItem> _byId = new(StringComparer.OrdinalIgnoreCase);
    private readonly List<string> _warnings;

    public SptTemplateCatalog(TemplateTable templateTable, List<string> warnings)
    {
        _warnings = warnings;

        if (templateTable is null)
        {
            _warnings.Add("TemplateTable is null; no templates scanned");
            return;
        }

        var items = templateTable.Items;
        if (items is null)
        {
            _warnings.Add("TemplateTable.Items is null; no templates scanned");
            return;
        }

        foreach (var entry in items)
        {
            var id = entry.Key.ToString();
            if (string.IsNullOrWhiteSpace(id))
            {
                _warnings.Add("TemplateTable.Items contains an entry with an empty key; skipped");
                continue;
            }

            var item = entry.Value;
            if (item is null)
            {
                _warnings.Add($"TemplateTable.Items['{id}'] is null; skipped");
                continue;
            }

            if (!_byId.TryAdd(id, item))
            {
                _warnings.Add($"TemplateTable.Items contains duplicate ID '{id}'; later entry skipped");
                continue;
            }

            if (item.Properties is null)
            {
                _warnings.Add($"Template '{id}' has null Properties; skipped as a no-op template");
                continue;
            }

            _templates.Add(new TemplateAdapter(item, id));
        }
    }

    public IReadOnlyList<IMedTemplate> Templates => _templates;

    public IReadOnlyList<string> ScanWarnings => _warnings;

    public bool Contains(string id) => !string.IsNullOrWhiteSpace(id) && _byId.ContainsKey(id.Trim());

    public bool TryGetParentId(string id, out string parentId)
    {
        parentId = "";
        if (string.IsNullOrWhiteSpace(id) || !_byId.TryGetValue(id, out var item))
        {
            return false;
        }

        try
        {
            if (item.Parent.IsEmpty)
            {
                return false;
            }

            parentId = item.Parent.ToString();
            return !string.IsNullOrWhiteSpace(parentId);
        }
        catch
        {
            return false;
        }
    }

    private sealed class TemplateAdapter : IMedTemplate
    {
        private readonly TemplateItem _item;
        private readonly string _id;

        public TemplateAdapter(TemplateItem item, string id)
        {
            _item = item;
            _id = id;
        }

        public string Id => _id;

        public string Name => _item.Name ?? "";

        public string ShortName => _item.Properties?.ShortName ?? "";

        public string ItemSound => _item.Properties?.ItemSound ?? "";

        public int? MaxHpResource
        {
            get => _item.Properties?.MaxHpResource;
            set
            {
                var properties = _item.Properties ?? throw new InvalidOperationException("TemplateItem.Properties is null");
                properties.MaxHpResource = value;
            }
        }

        public double? HpResourceRate
        {
            get => _item.Properties?.HpResourceRate;
            set
            {
                var properties = _item.Properties ?? throw new InvalidOperationException("TemplateItem.Properties is null");
                properties.HpResourceRate = value;
            }
        }

        public double? MedUseTime => _item.Properties?.MedUseTime;
    }
}
