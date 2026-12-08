namespace FeatureFlags.Core.Configuration;

/// <summary>Global feature switches, sent to the frontend as camelCase booleans (HANDOFF "Decyzje" 2026-12-06).</summary>
public sealed class FeatureFlagsConfiguration
{
    /// <summary>The whole signed-in panel <c>/app</c>.</summary>
    public bool Dashboard { get; init; }

    /// <summary>The administration panel (also needs the Administrator role).</summary>
    public bool Management { get; init; }

    /// <summary>The "Zbiórka zdjęć" module (docs/archive/DASHBOARD-AND-PHOTO-DROP.md).</summary>
    public bool PhotoDrop { get; init; }
}
