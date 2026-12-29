using System.Reflection;

// Shared by the ledger generator and the packaged-assembly audit. These fields
// are rebuilt by the snapshot presentation lifecycle or Actor's derived caches.
internal static class SaveSchemaFields
{
    static readonly Dictionary<string, HashSet<string>> RecreatedFields = new(StringComparer.Ordinal)
    {
        ["OpenRA.Actor"] = new() { "<SyncHashes>k__BackingField", "<EnabledTargetablePositions>k__BackingField", "enabledTargetableWorldPositions" },
        ["OpenRA.Traits.ScreenMap"] = new() { "worldRenderer" },
        ["OpenRA.Traits.ScreenShaker"] = new() { "worldRenderer" },
        ["OpenRA.Mods.Common.Traits.FrozenUnderFog"] = new() { "renderablesCurrent" },
        ["OpenRA.Mods.Common.Traits.GameSaveViewportManager"] = new() { "worldRenderer" },
        ["OpenRA.Mods.Common.Traits.LoadWidgetAtGameStart"] = new() { "root" },
        ["OpenRA.Mods.Common.Traits.TerrainRenderer"] = new() { "spriteLayer", "worldRenderer", "disposed" },
        ["OpenRA.Mods.Common.Traits.ResourceRenderer"] = new() { "spriteLayer", "shadowLayer", "disposed" },
        ["OpenRA.Mods.D2k.Traits.D2kResourceRenderer"] = new() { "spriteLayer", "shadowLayer", "disposed" },
        ["OpenRA.Mods.Cnc.Traits.TSResourceRenderer"] = new() { "spriteLayer", "shadowLayer", "disposed" },
        ["OpenRA.Mods.Common.Traits.SmudgeLayer"] = new() { "render", "paletteReference", "disposed" },
        ["OpenRA.Mods.Common.Traits.ShroudRenderer"] = new() { "shroudLayer", "fogLayer", "shroudPaletteReference", "fogPaletteReference", "cellVisibility", "disposed" },
        ["OpenRA.Mods.Common.Traits.PlayerRadarTerrain"] = new() { "radarTerrainLayers", "CellTerrainColorChanged" },
        ["OpenRA.Mods.Common.Traits.Render.WithResourceAnimation"] = new() { "worldRenderer", "resourceRenderer" },
        ["OpenRA.Mods.RA2.Traits.RetailCampaignRuntime"] = new() { "worldRenderer", "campaignTimerWidget", "veinRenderLayer", "veinPalette", "veinSprites", "veinSourceSprites" },
        ["OpenRA.Mods.Common.Traits.TimeLimitManager"] = new() { "countdownLabel", "countdown" },
        ["OpenRA.Mods.Common.Traits.RenderPostProcessPassBase"] = new() { "renderer", "shader", "buffer" }
    };

    public static bool Include(FieldInfo field) =>
        !field.FieldType.IsPointer && !field.FieldType.IsByRefLike &&
        (!RecreatedFields.TryGetValue(field.DeclaringType!.FullName!, out var fields) || !fields.Contains(field.Name));

    public static FieldInfo[] Enumerate(Type type)
    {
        var fields = new List<FieldInfo>();
        for (var current = type; current != null && current != typeof(object); current = current.BaseType)
            fields.AddRange(current.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                BindingFlags.Instance | BindingFlags.DeclaredOnly).Where(Include));
        return fields.OrderBy(field => field.DeclaringType!.FullName, StringComparer.Ordinal)
            .ThenBy(field => field.Name, StringComparer.Ordinal).ToArray();
    }
}
