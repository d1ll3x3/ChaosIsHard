using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChaosIsHard.Menu
{
    /// <summary>
    /// In-game settings menu.
    ///
    /// Navigated entirely by keyboard, on purpose. GUI.Button and GUI.TextField are
    /// stripped in this IL2CPP build and crash the game, and the IMGUI event pipeline is
    /// unreliable here, so the menu reads input through the Input System in Update like
    /// the rest of the mod and OnGUI only ever draws labels and rectangles.
    ///
    /// Everything it edits is a BepInEx ConfigEntry, so changes apply immediately and are
    /// written to com.dani.chaosishard.cfg like any other setting.
    /// </summary>
    internal sealed class ChaosMenu
    {
        private const float RowHeight = 22f;
        private const float LabelWidth = 210f;
        private const float FieldWidth = 108f;
        private const float Padding = 22f;
        private const int VisibleRows = 18;

        private static readonly Color Backdrop = new(0.04f, 0.04f, 0.06f, 0.93f);
        private static readonly Color HeaderColor = new(1f, 0.55f, 0.2f);
        private static readonly Color SelectionColor = new(1f, 0.45f, 0.15f, 0.22f);
        private static readonly Color FieldSelected = new(1f, 0.8f, 0.35f);
        private static readonly Color FieldNormal = new(0.78f, 0.78f, 0.8f);
        private static readonly Color Dimmed = new(0.55f, 0.55f, 0.6f);
        private static readonly Color HintColor = new(0.82f, 0.84f, 0.9f);

        private readonly ChaosSettings settings;
        private readonly List<MenuRow> rows;

        private int row;
        private int field;
        private int scroll;
        private bool capturingKey;

        private CursorLockMode savedLockState = CursorLockMode.Locked;
        private bool savedCursorVisible;

        private float upRepeat;
        private float downRepeat;
        private float leftRepeat;
        private float rightRepeat;

        private GUIStyle labelStyle;
        private GUIStyle headerStyle;
        private GUIStyle fieldStyle;
        private GUIStyle hintStyle;
        private GUIStyle roleStyle;
        private GUIStyle footerStyle;

        // Blocker token for the game's own jump block list, created on first use.
        private Il2CppSystem.Object jumpToken;

        private bool blockingGameInput;

        public bool IsOpen { get; private set; }

        private string closeKeyLabel => settings.MenuKey.Value.ToString();

        public ChaosMenu(ChaosSettings settings)
        {
            this.settings = settings;
            rows = MenuModel.Build(settings);
            row = FirstSelectable();
        }

        public void Toggle()
        {
            IsOpen = !IsOpen;
            capturingKey = false;

            if (IsOpen)
            {
                // Remembered rather than assumed, so closing the menu from a screen that
                // already had a free cursor does not lock it away.
                savedLockState = Cursor.lockState;
                savedCursorVisible = Cursor.visible;
                Cursor.lockState = CursorLockMode.None;
                Cursor.visible = true;
            }
            else
            {
                // Saves whatever was edited without waiting for the game to close.
                settings.Save();
                SetGameInputBlocked(false);
                Cursor.lockState = savedLockState;
                Cursor.visible = savedCursorVisible;
            }
        }

        public void Tick()
        {
            if (!IsOpen)
            {
                return;
            }

            // The game grabs the cursor back every frame, so it has to be re-released.
            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            // Re-asserted every frame rather than only on open: the player can respawn into
            // a fresh instance while the menu is up, and the block lives on the instance.
            SetGameInputBlocked(true);

            if (capturingKey)
            {
                CaptureKey();
                return;
            }

            MoveSelection();
            EditSelection();
        }

        private void MoveSelection()
        {
            if (InputReader.WasPressedOrRepeating(Key.UpArrow, ref upRepeat))
            {
                Step(-1);
            }

            if (InputReader.WasPressedOrRepeating(Key.DownArrow, ref downRepeat))
            {
                Step(1);
            }

            if (InputReader.WasPressedThisFrame(Key.PageUp))
            {
                for (int i = 0; i < VisibleRows - 2; i++) Step(-1);
            }

            if (InputReader.WasPressedThisFrame(Key.PageDown))
            {
                for (int i = 0; i < VisibleRows - 2; i++) Step(1);
            }

            if (InputReader.WasPressedThisFrame(Key.Tab))
            {
                int count = rows[row].Fields.Length;
                if (count > 0)
                {
                    field = (field + (InputReader.ShiftHeld ? -1 : 1) + count) % count;
                }
            }
        }

        private void EditSelection()
        {
            MenuRow current = rows[row];
            if (current.Fields.Length == 0)
            {
                return;
            }

            field = Mathf.Clamp(field, 0, current.Fields.Length - 1);
            MenuField target = current.Fields[field];

            if (InputReader.WasPressedThisFrame(Key.Enter) || InputReader.WasPressedThisFrame(Key.NumpadEnter))
            {
                if (target.IsKey)
                {
                    capturingKey = true;
                    return;
                }

                target.Adjust(1, false);
            }

            if (InputReader.WasPressedThisFrame(Key.Delete) || InputReader.WasPressedThisFrame(Key.Backspace))
            {
                target.Reset?.Invoke();
            }

            bool fast = InputReader.ShiftHeld;

            if (!target.IsKey)
            {
                if (InputReader.WasPressedOrRepeating(Key.LeftArrow, ref leftRepeat))
                {
                    target.Adjust(-1, fast);
                }

                if (InputReader.WasPressedOrRepeating(Key.RightArrow, ref rightRepeat))
                {
                    target.Adjust(1, fast);
                }
            }
        }

        /// <summary>
        /// Stops the game from reacting to the keys used to drive the menu. It goes through
        /// the game's own BlockInput and jump-block list rather than disabling the keyboard
        /// device, because disabling the device would also cut off the menu's own input.
        /// </summary>
        private void SetGameInputBlocked(bool blocked)
        {
            if (!blocked && !blockingGameInput)
            {
                return;
            }

            try
            {
                EHS.PlayerRef player = GameRefs.LocalPlayer;

                if (player?.Movement != null)
                {
                    player.Movement.BlockInput = blocked;
                }

                if (player?.MovementJump != null)
                {
                    jumpToken ??= new Il2CppSystem.Object();

                    if (blocked)
                    {
                        player.MovementJump.AddJumpBlock(jumpToken);
                    }
                    else
                    {
                        player.MovementJump.RemoveJumpBlock(jumpToken);
                    }
                }

                blockingGameInput = blocked;
            }
            catch (Exception ex)
            {
                ChaosPlugin.Logger.LogError($"Could not {(blocked ? "block" : "restore")} game input: {ex}");
            }
        }

        private void CaptureKey()
        {
            Key pressed = InputReader.ReadAnyKey();
            if (pressed == Key.None)
            {
                return;
            }

            capturingKey = false;

            if (pressed == Key.Escape)
            {
                return;
            }

            rows[row].Fields[field].Bind?.Invoke(pressed);
            settings.Validate();
        }

        private void Step(int direction)
        {
            int next = row;

            for (int i = 0; i < rows.Count; i++)
            {
                next += direction;

                if (next < 0 || next >= rows.Count)
                {
                    return;
                }

                if (!rows[next].IsHeader)
                {
                    row = next;
                    field = 0;
                    KeepVisible();
                    return;
                }
            }
        }

        private void KeepVisible()
        {
            if (row < scroll + 1)
            {
                scroll = Mathf.Max(0, row - 1);
            }
            else if (row >= scroll + VisibleRows - 1)
            {
                scroll = row - VisibleRows + 2;
            }

            scroll = Mathf.Clamp(scroll, 0, Mathf.Max(0, rows.Count - VisibleRows));
        }

        private int FirstSelectable()
        {
            for (int i = 0; i < rows.Count; i++)
            {
                if (!rows[i].IsHeader)
                {
                    return i;
                }
            }

            return 0;
        }

        public void Draw()
        {
            EnsureStyles();

            float width = LabelWidth + FieldWidth * 4f + Padding * 2f;
            float height = (VisibleRows + 5) * RowHeight;
            float x = (Screen.width - width) * 0.5f;
            float y = (Screen.height - height) * 0.5f;

            Fill(new Rect(x, y, width, height), Backdrop);

            float cursorY = y + 10f;
            float inner = width - Padding * 2f;

            GUI.Label(new Rect(x + Padding, cursorY, inner, RowHeight),
                "CHAOS IS HARD  ·  SETTINGS", headerStyle);
            GUI.Label(new Rect(x + Padding, cursorY, inner, RowHeight), NetRole.Label, roleStyle);
            cursorY += RowHeight;

            // Two short lines rather than one long one: at this width a single line ran off
            // the panel.
            if (capturingKey)
            {
                GUI.Label(new Rect(x + Padding, cursorY, inner, RowHeight),
                    "press a key to bind it   ·   Esc cancels", hintStyle);
                cursorY += RowHeight * 1.6f;
            }
            else
            {
                GUI.Label(new Rect(x + Padding, cursorY, inner, RowHeight),
                    "↑↓ row    Tab field    ←→ change  (Shift = bigger steps)", hintStyle);
                cursorY += RowHeight * 0.85f;

                GUI.Label(new Rect(x + Padding, cursorY, inner, RowHeight),
                    $"Enter toggle / rebind    Del default    {closeKeyLabel} close", hintStyle);
                cursorY += RowHeight * 1.1f;
            }

            int last = Mathf.Min(rows.Count, scroll + VisibleRows);

            for (int i = scroll; i < last; i++)
            {
                DrawRow(rows[i], i, x, cursorY, width);
                cursorY += RowHeight;
            }

            if (rows.Count > VisibleRows)
            {
                GUI.Label(new Rect(x + Padding, y + height - RowHeight * 1.2f, inner, RowHeight),
                    $"{row + 1} / {rows.Count}", footerStyle);
            }
        }

        private void DrawRow(MenuRow entry, int index, float x, float y, float width)
        {
            if (entry.IsHeader)
            {
                GUI.Label(new Rect(x + 16f, y, width, RowHeight), entry.Label, headerStyle);
                return;
            }

            bool selected = index == row;
            if (selected)
            {
                Fill(new Rect(x + 8f, y, width - 16f, RowHeight), SelectionColor);
            }

            string reason = entry.DisabledReason?.Invoke();
            bool dimmed = reason != null;

            labelStyle.normal.textColor = dimmed ? Dimmed : (selected ? FieldSelected : Color.white);
            GUI.Label(new Rect(x + 20f, y, LabelWidth, RowHeight), entry.Label, labelStyle);

            float fieldX = x + 20f + LabelWidth;

            for (int i = 0; i < entry.Fields.Length; i++)
            {
                MenuField target = entry.Fields[i];
                bool active = selected && i == field;

                fieldStyle.normal.textColor = dimmed ? Dimmed : (active ? FieldSelected : FieldNormal);

                string text = capturingKey && active ? "[ ... ]" : target.Text();
                GUI.Label(new Rect(fieldX, y, FieldWidth, RowHeight),
                    active ? $"‹{text}›" : text, fieldStyle);

                fieldX += FieldWidth;
            }

            if (dimmed && selected)
            {
                GUI.Label(new Rect(fieldX, y, 200f, RowHeight), reason, hintStyle);
            }
        }

        private static void Fill(Rect rect, Color color)
        {
            Color previous = GUI.color;
            GUI.color = color;
            GUI.DrawTexture(rect, Texture2D.whiteTexture);
            GUI.color = previous;
        }

        // This interop only exposes GUIStyle's parameterless constructor, so styles are
        // built from scratch instead of copied from GUI.skin.
        private void EnsureStyles()
        {
            if (labelStyle != null)
            {
                return;
            }

            labelStyle = Build(14, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            headerStyle = Build(15, FontStyle.Bold, HeaderColor, TextAnchor.MiddleLeft);
            fieldStyle = Build(13, FontStyle.Normal, FieldNormal, TextAnchor.MiddleCenter);
            hintStyle = Build(12, FontStyle.Normal, HintColor, TextAnchor.MiddleLeft);
            roleStyle = Build(12, FontStyle.Bold, HeaderColor, TextAnchor.MiddleRight);
            footerStyle = Build(11, FontStyle.Normal, Dimmed, TextAnchor.MiddleRight);
        }

        private static GUIStyle Build(int fontSize, FontStyle fontStyle, Color color, TextAnchor anchor)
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
    }
}
