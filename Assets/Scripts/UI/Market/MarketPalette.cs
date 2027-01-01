using UnityEngine;

// Painter2D cannot read USS variables: these mirror DesignTokens.uss.
public static class MarketPalette
{
    // --ravine-ink-primary
    public static readonly Color Price = new(0.918f, 0.902f, 0.855f, 1f);
    // --ravine-ink-muted
    public static readonly Color Range = new(0.478f, 0.471f, 0.431f, 1f);
    // --ravine-zone-craft
    public static readonly Color Volume = new(0.384f, 0.6f, 0.639f, 1f);
    // --ravine-border-subtle
    public static readonly Color Grid = new(0.839f, 0.824f, 0.769f, 0.16f);
}
