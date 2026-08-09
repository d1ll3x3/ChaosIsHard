using UnityEngine;

namespace ChaosIsHard.Menu
{
    /// <summary>
    /// The drawing primitives the menu is built from.
    ///
    /// Only GUI.Label and GUI.DrawTexture: GUI.Box and GUI.Button are stripped in this
    /// IL2CPP build and crash the game, so a panel is a filled rectangle and a button is a
    /// filled rectangle with a label on it and a hit test underneath.
    /// </summary>
    internal static class MenuDraw
    {
        public static readonly Color Backdrop = new(0.04f, 0.04f, 0.06f, 0.93f);
        public static readonly Color Accent = new(1f, 0.55f, 0.2f);
        public static readonly Color Selection = new(1f, 0.45f, 0.15f, 0.22f);
        public static readonly Color Highlight = new(1f, 0.8f, 0.35f);
        public static readonly Color Normal = new(0.78f, 0.78f, 0.8f);
        public static readonly Color Dimmed = new(0.55f, 0.55f, 0.6f);
        public static readonly Color Hint = new(0.82f, 0.84f, 0.9f);

        public static readonly Color ButtonFace = new(0.16f, 0.17f, 0.22f, 0.95f);
        public static readonly Color ButtonHot = new(0.28f, 0.3f, 0.38f, 0.95f);
        public static readonly Color Danger = new(0.45f, 0.16f, 0.14f, 0.95f);
        public static readonly Color DangerHot = new(0.7f, 0.18f, 0.15f, 0.95f);

        public static void Fill(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        /// <summary>
        /// A clickable rectangle. Lights up under the cursor and when the keyboard has it
        /// selected, so both ways of driving the menu look the same.
        /// </summary>
        public static bool Button(Rect rect, string label, GUIStyle style, Color face, bool selected)
        {
            bool hot = selected || MouseInput.Hover(rect);

            Fill(rect, hot ? Lighten(face) : face);

            Color previous = style.normal.textColor;
            style.normal.textColor = hot ? Highlight : Normal;
            GUI.Label(rect, label, style);
            style.normal.textColor = previous;

            return MouseInput.Hit(rect);
        }

        // This interop only exposes GUIStyle's parameterless constructor, so styles are
        // built from scratch instead of copied from GUI.skin.
        public static GUIStyle Style(int fontSize, FontStyle fontStyle, Color color, TextAnchor anchor)
        {
            var style = new GUIStyle
            {
                alignment = anchor,
                fontSize = fontSize,
                fontStyle = fontStyle,
                richText = false,
                wordWrap = false,
            };

            style.font = GUI.skin.label.font;
            style.normal.textColor = color;
            return style;
        }

        /// <summary>Shortens a label to fit, with an ellipsis when it had to cut.</summary>
        public static string Truncate(string text, int max) =>
            string.IsNullOrEmpty(text) || text.Length <= max
                ? text
                : text.Substring(0, max - 1) + "…";

        private static Color Lighten(Color color) =>
            new(Mathf.Min(1f, color.r + 0.12f), Mathf.Min(1f, color.g + 0.12f),
                Mathf.Min(1f, color.b + 0.12f), color.a);
    }
}
