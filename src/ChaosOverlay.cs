using System.Collections.Generic;
using ChaosIsHard.Effects;
using UnityEngine;

namespace ChaosIsHard
{
    /// <summary>
    /// Read-only HUD listing the active effects and their remaining time.
    ///
    /// It is labels and textures only. GUI.Button and GUI.TextField are stripped in this
    /// IL2CPP build and crash the game, so there is deliberately nothing interactive here.
    /// </summary>
    public class ChaosOverlay
    {
        private const float MessageDuration = 2.5f;
        private const float BaseWidth = 300f;

        private static readonly Color BarBackground = new(0f, 0f, 0f, 0.45f);
        private static readonly Color BarFill = new(1f, 0.45f, 0.15f, 0.9f);

        private GUIStyle titleStyle;
        private GUIStyle roleStyle;
        private GUIStyle effectStyle;
        private GUIStyle messageStyle;
        private GUIStyle mirrorStyle;
        private float styledScale;

        // OnGUI runs several times per frame, so the countdown strings are only rebuilt
        // when the displayed tenth of a second actually changes.
        private readonly Dictionary<string, string> labels = new();
        private readonly Dictionary<string, int> labelStamps = new();

        public void Draw(EffectRunner runner, RemoteEffectMirror mirror)
        {
            float scale = Mathf.Clamp(ChaosPlugin.Settings.OverlayScale.Value, 0.5f, 2.5f);
            EnsureStyles(scale);

            float width = BaseWidth * scale;
            float x = Screen.width - width - 16f;
            float y = 16f;
            float lineHeight = 20f * scale;

            GUI.Label(new Rect(x, y, width, lineHeight), "CHAOS IS HARD", titleStyle);
            y += lineHeight;

            // Reads the bind live, so rebinding the menu key in the menu updates this too.
            string mode = ChaosPlugin.Settings.ChallengeMode.Value ? "CHALLENGE   ·   " : string.Empty;
            GUI.Label(new Rect(x, y, width, lineHeight),
                $"{mode}{NetRole.Label}   ·   {ChaosPlugin.Settings.MenuKey.Value} = menu", roleStyle);
            y += lineHeight * 1.1f;

            IReadOnlyList<ActiveEffect> active = runner.Active;

            for (int i = 0; i < active.Count; i++)
            {
                ActiveEffect entry = active[i];

                GUI.Label(new Rect(x, y, width, lineHeight), Label(entry), effectStyle);
                y += lineHeight * 0.85f;

                DrawBar(new Rect(x, y, width, 4f * scale), entry.Progress);
                y += lineHeight * 0.6f;
            }

            // What the host is doing, as far as a client can tell from the synced values.
            IReadOnlyList<MirroredEffect> mirrored = mirror.Active;

            for (int i = 0; i < mirrored.Count; i++)
            {
                MirroredEffect entry = mirrored[i];

                GUI.Label(new Rect(x, y, width, lineHeight),
                    $"~ {entry.Label}   {entry.Remaining:0.0}s", mirrorStyle);
                y += lineHeight * 0.85f;

                DrawBar(new Rect(x, y, width, 4f * scale), entry.Progress);
                y += lineHeight * 0.6f;
            }

            if (Time.unscaledTime - runner.LastMessageAt < MessageDuration)
            {
                GUI.Label(new Rect(x, y, width, lineHeight), runner.LastMessage, messageStyle);
            }
        }

        private string Label(ActiveEffect entry)
        {
            if (entry.IsPermanent)
            {
                return $"{entry.Display}   on";
            }

            int stamp = Mathf.CeilToInt(entry.Remaining * 10f);

            if (!labelStamps.TryGetValue(entry.Id, out int previous) || previous != stamp)
            {
                labelStamps[entry.Id] = stamp;
                labels[entry.Id] = $"{entry.Display}   {entry.Remaining:0.0}s";
            }

            return labels[entry.Id];
        }

        private static void DrawBar(Rect rect, float fill)
        {
            Color previous = GUI.color;

            GUI.color = BarBackground;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);

            GUI.color = BarFill;
            GUI.DrawTexture(new Rect(rect.x + rect.width * (1f - fill), rect.y, rect.width * fill, rect.height),
                Texture2D.whiteTexture);

            GUI.color = previous;
        }

        // Styles cannot be built outside OnGUI because GUI.skin is null there, so they are
        // created on first draw and rebuilt only when the configured scale changes.
        private void EnsureStyles(float scale)
        {
            if (titleStyle != null && Mathf.Approximately(scale, styledScale))
            {
                return;
            }

            styledScale = scale;

            titleStyle = Build(16f * scale, FontStyle.Bold, Color.white);
            roleStyle = Build(11f * scale, FontStyle.Normal, new Color(0.65f, 0.65f, 0.65f));
            effectStyle = Build(13f * scale, FontStyle.Bold, new Color(1f, 0.75f, 0.4f));
            messageStyle = Build(12f * scale, FontStyle.Normal, new Color(0.85f, 0.85f, 0.85f));
            mirrorStyle = Build(13f * scale, FontStyle.Normal, new Color(0.55f, 0.8f, 1f));
        }

        // This interop only exposes GUIStyle's parameterless constructor, so styles are
        // built from scratch instead of copied from GUI.skin.
        private static GUIStyle Build(float fontSize, FontStyle fontStyle, Color color)
        {
            var style = new GUIStyle
            {
                alignment = TextAnchor.UpperRight,
                fontSize = Mathf.RoundToInt(fontSize),
                fontStyle = fontStyle,
                richText = false,
                wordWrap = false,
            };

            style.font = GUI.skin.label.font;
            style.normal.textColor = color;
            return style;
        }
    }
}
