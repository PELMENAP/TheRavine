using UnityEngine;

namespace TheRavine.Base
{
    // Painter2D cannot read USS variables: these mirror DesignTokens.uss.
    public static class RiveEditorPalette
    {
        // --ravine-rive-line-active (mirror of --ravine-crystal at alpha 38/255)
        public static readonly Color ActiveLine = new Color32(145, 187, 208, 38);
        // --ravine-rive-line-comment (mirror of --ravine-sprout at alpha 32/255)
        public static readonly Color CommentLine = new Color32(145, 175, 114, 32);
        // --ravine-rive-line-keyword (mirror of --ravine-flower at alpha 18/255)
        public static readonly Color KeywordLine = new Color32(217, 180, 88, 18);

        // Gutter rich-text hex constants mirroring DesignTokens.uss.
        public const string GutterActiveHex = "#F4EFE2";  // --ravine-reticle-active
        public const string GutterCommentHex = "#91AF72"; // --ravine-sprout
        public const string GutterKeywordHex = "#D9B458"; // --ravine-flower
        public const string GutterDefaultHex = "#91BBD0"; // --ravine-crystal
    }
}
