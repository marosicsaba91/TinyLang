using UnityEditor;
using UnityEditorInternal;

namespace Tiny.Editor
{
    /// <summary>When a code font (JetBrainsMono-*.ttf) is reimported, the code box drops its cached font and line height.</summary>
    class CodeFontReimport : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            foreach (string path in imported)
            {
                if (!path.EndsWith(".ttf") || !System.IO.Path.GetFileName(path).StartsWith("JetBrainsMono")) continue;
                CodeStyles.Reload();
                InternalEditorUtility.RepaintAllViews();
                return;
            }
        }
    }
}
