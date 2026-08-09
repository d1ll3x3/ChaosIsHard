using System.Collections.Generic;
using BepInEx.Configuration;
using ChaosIsHard.Presets;
using ChaosIsHard.Tuning;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChaosIsHard.Menu
{
    /// <summary>
    /// The preset browser: the PRESETS page of the menu.
    ///
    /// Two independent lists, parameters and binds, because they are shared for different
    /// reasons - a set of parameters describes how the game should feel and travels between
    /// people, binds are personal. Saving one does not touch the other.
    ///
    /// Scrolling is a first-visible index and a bounded loop rather than GUI.BeginScrollView,
    /// which is one more IMGUI feature that cannot be relied on here.
    /// </summary>
    internal sealed class PresetHub
    {
        private const float RowHeight = 44f;
        private const float ButtonWidth = 84f;
        private const float ButtonHeight = 26f;
        private const float ConfirmSeconds = 3f;
        private const int MaxNameLength = 40;

        /// <summary>Index of the name field, which sits above the list in the same selection.</summary>
        private const int NameRow = -1;

        private readonly ChaosSettings settings;
        private readonly PlayerTuning tuning;

        private List<PresetInfo> presets = new();
        private PresetKind kind = PresetKind.Params;

        private int top;
        private int selected = NameRow;
        private int visibleRows = 1;

        private bool typing;
        private string nameBuffer = "";

        private string deleteConfirm;
        private float deleteConfirmUntil;

        private string status;
        private float statusUntil;

        private GUIStyle rowStyle;
        private GUIStyle smallStyle;
        private GUIStyle buttonStyle;
        private GUIStyle hintStyle;

        public PresetHub(ChaosSettings settings, PlayerTuning tuning)
        {
            this.settings = settings;
            this.tuning = tuning;
        }

        /// <summary>True while the name field is eating keystrokes.</summary>
        public bool IsTyping => typing;

        public void Refresh()
        {
            // Snapshot rather than a live enumeration: the list is walked while drawing and
            // the folder can change underneath it.
            presets = PresetStore.List(kind);
            top = 0;
            selected = presets.Count > 0 ? 0 : NameRow;
            deleteConfirm = null;
        }

        public void Tick()
        {
            if (typing)
            {
                TypeName();
                return;
            }

            if (InputReader.WasPressedThisFrame(Key.Tab))
            {
                SwitchKind();
            }

            if (InputReader.WasPressedThisFrame(Key.UpArrow))
            {
                Move(-1);
            }

            if (InputReader.WasPressedThisFrame(Key.DownArrow))
            {
                Move(1);
            }

            if (InputReader.WasPressedThisFrame(Key.Enter) || InputReader.WasPressedThisFrame(Key.NumpadEnter))
            {
                if (selected == NameRow)
                {
                    typing = true;
                }
                else if (Current != null)
                {
                    Load(Current);
                }
            }

            if (InputReader.WasPressedThisFrame(Key.Delete) && Current != null)
            {
                RequestDelete(Current);
            }
        }

        public void Draw(Rect area)
        {
            EnsureStyles();

            float y = area.y;
            float right = area.x + area.width;

            // Which half of the settings this page is showing.
            var paramsRect = new Rect(area.x, y, 110f, ButtonHeight);
            var bindsRect = new Rect(area.x + 116f, y, 110f, ButtonHeight);

            if (MenuDraw.Button(paramsRect, "PARAMETERS", buttonStyle,
                    kind == PresetKind.Params ? MenuDraw.ButtonHot : MenuDraw.ButtonFace, false) &&
                kind != PresetKind.Params)
            {
                SetKind(PresetKind.Params);
            }

            if (MenuDraw.Button(bindsRect, "KEY BINDS", buttonStyle,
                    kind == PresetKind.Binds ? MenuDraw.ButtonHot : MenuDraw.ButtonFace, false) &&
                kind != PresetKind.Binds)
            {
                SetKind(PresetKind.Binds);
            }

            GUI.Label(new Rect(area.x + 240f, y, area.width - 240f, ButtonHeight),
                kind == PresetKind.Params
                    ? "every setting except the key binds"
                    : "the key binds only",
                hintStyle);

            y += ButtonHeight + 10f;

            DrawNameRow(area, y, right);
            y += ButtonHeight + 12f;

            float listHeight = area.y + area.height - y - 24f;
            visibleRows = Mathf.Max(1, Mathf.FloorToInt(listHeight / RowHeight));

            DrawList(new Rect(area.x, y, area.width, visibleRows * RowHeight));

            string footer = status != null && Time.unscaledTime < statusUntil
                ? status
                : "↑↓ pick   Enter load   Del delete   Tab switch list";

            GUI.Label(new Rect(area.x, area.y + area.height - 20f, area.width, 20f), footer, hintStyle);
        }

        private PresetInfo Current =>
            selected >= 0 && selected < presets.Count ? presets[selected] : null;

        private void DrawNameRow(Rect area, float y, float right)
        {
            var fieldRect = new Rect(area.x, y, area.width - ButtonWidth - 8f, ButtonHeight);
            bool active = typing || selected == NameRow;

            MenuDraw.Fill(fieldRect, active ? MenuDraw.ButtonHot : MenuDraw.ButtonFace);

            string shown = typing
                ? nameBuffer + "_"
                : nameBuffer.Length > 0 ? nameBuffer : "click here to name a new preset";

            rowStyle.normal.textColor = nameBuffer.Length > 0 || typing
                ? MenuDraw.Highlight
                : MenuDraw.Dimmed;

            GUI.Label(new Rect(fieldRect.x + 8f, fieldRect.y, fieldRect.width - 16f, fieldRect.height),
                shown, rowStyle);

            rowStyle.normal.textColor = Color.white;

            if (MouseInput.Hit(fieldRect))
            {
                selected = NameRow;
                typing = true;
            }

            var saveRect = new Rect(right - ButtonWidth, y, ButtonWidth, ButtonHeight);
            if (MenuDraw.Button(saveRect, "SAVE", buttonStyle, MenuDraw.ButtonFace, false))
            {
                Save();
            }
        }

        private void DrawList(Rect listRect)
        {
            MenuDraw.Fill(listRect, new Color(0f, 0f, 0f, 0.25f));

            float scroll = MouseInput.ScrollOver(listRect);
            if (scroll != 0f)
            {
                top = Mathf.Clamp(top - (int)scroll, 0, Mathf.Max(0, presets.Count - visibleRows));
            }

            if (presets.Count == 0)
            {
                GUI.Label(new Rect(listRect.x + 14f, listRect.y + 12f, listRect.width, 22f),
                    "No presets saved yet.", rowStyle);
                return;
            }

            int last = Mathf.Min(presets.Count, top + visibleRows);
            float y = listRect.y;

            for (int i = top; i < last; i++)
            {
                DrawRow(presets[i], i, new Rect(listRect.x, y, listRect.width, RowHeight));
                y += RowHeight;
            }
        }

        private void DrawRow(PresetInfo preset, int index, Rect rect)
        {
            if (index == selected)
            {
                MenuDraw.Fill(rect, MenuDraw.Selection);
            }

            if (MouseInput.Moved && MouseInput.Hover(rect))
            {
                selected = index;
            }

            rowStyle.normal.textColor = preset.Readable ? Color.white : MenuDraw.Dimmed;
            GUI.Label(new Rect(rect.x + 14f, rect.y + 4f, rect.width - 200f, 20f),
                MenuDraw.Truncate(preset.Name, 46), rowStyle);
            rowStyle.normal.textColor = Color.white;

            string detail = preset.Readable
                ? $"{preset.ValueCount} values — {preset.LastWrite:dd/MM/yyyy HH:mm}"
                : $"unreadable file — {preset.LastWrite:dd/MM/yyyy HH:mm}";

            GUI.Label(new Rect(rect.x + 14f, rect.y + 22f, rect.width - 200f, 18f), detail, smallStyle);

            float buttonY = rect.y + (RowHeight - ButtonHeight) * 0.5f;
            float deleteX = rect.x + rect.width - ButtonWidth - 8f;

            // A file that will not parse has nothing to load, but it still has to be
            // deletable or the list stays broken with no way out from in-game.
            if (preset.Readable)
            {
                var loadRect = new Rect(deleteX - ButtonWidth - 8f, buttonY, ButtonWidth, ButtonHeight);
                if (MenuDraw.Button(loadRect, "LOAD", buttonStyle, MenuDraw.ButtonFace, false))
                {
                    Load(preset);
                }
            }

            bool confirming = deleteConfirm == preset.FileName && Time.unscaledTime < deleteConfirmUntil;

            var deleteRect = new Rect(deleteX, buttonY, ButtonWidth, ButtonHeight);
            if (MenuDraw.Button(deleteRect, confirming ? "SURE?" : "DELETE", buttonStyle,
                    confirming ? MenuDraw.DangerHot : MenuDraw.Danger, false))
            {
                RequestDelete(preset);
            }
        }

        private void Move(int direction)
        {
            int lowest = NameRow;
            selected = Mathf.Clamp(selected + direction, lowest, presets.Count - 1);
            deleteConfirm = null;

            if (selected >= 0)
            {
                if (selected < top)
                {
                    top = selected;
                }
                else if (selected >= top + visibleRows)
                {
                    top = selected - visibleRows + 1;
                }
            }
        }

        private void TypeName()
        {
            Key pressed = InputReader.ReadAnyKey();
            if (pressed == Key.None)
            {
                return;
            }

            switch (pressed)
            {
                case Key.Enter:
                case Key.NumpadEnter:
                    typing = false;
                    Save();
                    return;

                case Key.Escape:
                    typing = false;
                    return;

                case Key.Backspace:
                    if (nameBuffer.Length > 0)
                    {
                        nameBuffer = nameBuffer.Substring(0, nameBuffer.Length - 1);
                    }

                    return;
            }

            char typed = InputReader.TypedChar(pressed, InputReader.ShiftHeld);
            if (typed != '\0' && nameBuffer.Length < MaxNameLength)
            {
                nameBuffer += typed;
            }
        }

        private void SwitchKind() =>
            SetKind(kind == PresetKind.Params ? PresetKind.Binds : PresetKind.Params);

        private void SetKind(PresetKind next)
        {
            kind = next;
            Refresh();
        }

        private void Save()
        {
            if (nameBuffer.Trim().Length == 0)
            {
                Report("Type a name first.");
                return;
            }

            IEnumerable<ConfigEntryBase> entries =
                kind == PresetKind.Binds ? settings.BindEntries() : settings.ParamEntries();

            string saved = PresetStore.Save(kind, nameBuffer, entries);

            Report(saved == null ? "Could not save, see the log." : $"Saved '{saved}'.");
            Refresh();
        }

        private void Load(PresetInfo preset)
        {
            IEnumerable<ConfigEntryBase> entries =
                kind == PresetKind.Binds ? settings.BindEntries() : settings.ParamEntries();

            int applied = PresetStore.Load(kind, preset.FileName, entries);

            if (applied < 0)
            {
                Report("Could not load, see the log.");
                return;
            }

            if (kind == PresetKind.Binds)
            {
                settings.Validate();
            }
            else
            {
                // The player tunables live in that half, and nothing else would push them
                // into the shared asset until the player instance changed.
                tuning.ApplyAll();
                tuning.Invalidate();
            }

            settings.Save();
            Report($"Loaded '{preset.Name}' ({applied} values).");
        }

        /// <summary>
        /// First press arms the button, second one within a few seconds does it. Cheaper
        /// than a modal dialog and impossible to trigger by a stray click.
        /// </summary>
        private void RequestDelete(PresetInfo preset)
        {
            if (deleteConfirm == preset.FileName && Time.unscaledTime < deleteConfirmUntil)
            {
                deleteConfirm = null;

                Report(PresetStore.Delete(kind, preset.FileName)
                    ? $"Deleted '{preset.Name}'."
                    : "Could not delete, see the log.");

                Refresh();
                return;
            }

            deleteConfirm = preset.FileName;
            deleteConfirmUntil = Time.unscaledTime + ConfirmSeconds;
        }

        private void Report(string message)
        {
            status = message;
            statusUntil = Time.unscaledTime + 4f;
        }

        private void EnsureStyles()
        {
            if (rowStyle != null)
            {
                return;
            }

            rowStyle = MenuDraw.Style(14, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            smallStyle = MenuDraw.Style(12, FontStyle.Normal, MenuDraw.Dimmed, TextAnchor.MiddleLeft);
            buttonStyle = MenuDraw.Style(12, FontStyle.Bold, MenuDraw.Normal, TextAnchor.MiddleCenter);
            hintStyle = MenuDraw.Style(12, FontStyle.Normal, MenuDraw.Hint, TextAnchor.MiddleLeft);
        }
    }
}
