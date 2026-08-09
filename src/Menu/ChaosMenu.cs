using System;
using System.Collections.Generic;
using ChaosIsHard.Tuning;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ChaosIsHard.Menu
{
    /// <summary>
    /// In-game settings menu, split into pages: the effects, one page per group of player
    /// tunables, the global options, and the preset browser.
    ///
    /// Driven by keyboard and mouse alike. Neither is the real one: hovering a row selects
    /// it and clicking a field runs the very same Adjust/Reset/Bind the arrow keys run, so
    /// there is one path through the model however you got there.
    ///
    /// Drawing goes through MenuDraw for a reason: GUI.Button and GUI.TextField are stripped
    /// in this IL2CPP build and crash the game, so everything is labels and filled rectangles
    /// with hit tests underneath, and keys are read through the Input System in Update like
    /// the rest of the mod rather than from the IMGUI event pipeline.
    ///
    /// Everything it edits is a BepInEx ConfigEntry, so changes apply immediately and are
    /// written to ChaosIsHard.cfg like any other setting.
    /// </summary>
    internal sealed class ChaosMenu
    {
        private const float RowHeight = 22f;
        private const float LabelWidth = 230f;
        private const float Padding = 22f;
        private const float TabWidth = 104f;
        private const float ArrowWidth = 18f;
        private const int VisibleRows = 18;

        private readonly ChaosSettings settings;
        private readonly PlayerTuning tuning;
        private readonly PresetHub presets;

        private List<MenuTab> tabs;
        private int catalogVersion = -1;

        private int tab;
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
        private GUIStyle tabStyle;

        // Blocker token for the game's own jump block list, created on first use.
        private Il2CppSystem.Object jumpToken;

        private bool blockingGameInput;

        public bool IsOpen { get; private set; }

        /// <summary>True while a text field is eating keystrokes and the menu key must not close it.</summary>
        public bool IsCapturingText => IsOpen && presets.IsTyping;

        private string closeKeyLabel => settings.MenuKey.Value.ToString();

        private MenuTab Current => tabs[Mathf.Clamp(tab, 0, tabs.Count - 1)];

        public ChaosMenu(ChaosSettings settings, PlayerTuning tuning)
        {
            this.settings = settings;
            this.tuning = tuning;

            presets = new PresetHub(settings, tuning);
            Rebuild();
        }

        public void Toggle()
        {
            IsOpen = !IsOpen;
            capturingKey = false;

            if (IsOpen)
            {
                presets.Refresh();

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

            // The spin-to-torque rows only exist once a live asset has been seen, which can
            // happen long after the menu was first built.
            if (catalogVersion != TuningCatalog.Version)
            {
                Rebuild();
            }

            if (capturingKey)
            {
                CaptureKey();
                return;
            }

            if (Current.IsPresets)
            {
                if (!presets.IsTyping)
                {
                    SwitchTabs();
                }

                presets.Tick();
                return;
            }

            // A page can be shorter than the one it was left on, and Rebuild can shrink the
            // one being looked at, so the cursor is pinned back inside before it is used.
            row = Mathf.Clamp(row, 0, Mathf.Max(0, Current.Rows.Count - 1));

            SwitchTabs();
            MoveSelection();
            EditSelection();
        }

        private void SwitchTabs()
        {
            if (InputReader.WasPressedThisFrame(Key.Q))
            {
                SelectTab(tab - 1);
            }

            if (InputReader.WasPressedThisFrame(Key.E))
            {
                SelectTab(tab + 1);
            }
        }

        private void SelectTab(int index)
        {
            tab = (index % tabs.Count + tabs.Count) % tabs.Count;
            row = FirstSelectable();
            field = 0;
            scroll = 0;

            if (Current.IsPresets)
            {
                presets.Refresh();
            }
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
                int count = Current.Rows[row].Fields.Length;
                if (count > 0)
                {
                    field = (field + (InputReader.ShiftHeld ? -1 : 1) + count) % count;
                }
            }
        }

        private void EditSelection()
        {
            MenuRow current = Current.Rows[row];
            if (current.Fields.Length == 0)
            {
                return;
            }

            field = Mathf.Clamp(field, 0, current.Fields.Length - 1);
            MenuField target = current.Fields[field];

            if (InputReader.WasPressedThisFrame(Key.Enter) || InputReader.WasPressedThisFrame(Key.NumpadEnter))
            {
                Activate(current, target);
            }

            if (InputReader.WasPressedThisFrame(Key.Delete) || InputReader.WasPressedThisFrame(Key.Backspace))
            {
                if (!IsDisabled(current, target))
                {
                    target.Reset?.Invoke();
                }
            }

            bool fast = InputReader.ShiftHeld;

            if (target.Kind != FieldKind.Key)
            {
                if (InputReader.WasPressedOrRepeating(Key.LeftArrow, ref leftRepeat))
                {
                    Adjust(current, target, -1, fast);
                }

                if (InputReader.WasPressedOrRepeating(Key.RightArrow, ref rightRepeat))
                {
                    Adjust(current, target, 1, fast);
                }
            }
        }

        /// <summary>Enter, or a click on a field that has no direction to it.</summary>
        private void Activate(MenuRow entry, MenuField target)
        {
            if (IsDisabled(entry, target))
            {
                return;
            }

            if (target.Kind == FieldKind.Key)
            {
                capturingKey = true;
                return;
            }

            target.Adjust(1, false);
        }

        private void Adjust(MenuRow entry, MenuField target, int direction, bool fast)
        {
            if (!IsDisabled(entry, target))
            {
                target.Adjust(direction, fast);
            }
        }

        /// <summary>A row can be off for its own reasons, and a field can be the host's call.</summary>
        private static bool IsDisabled(MenuRow entry, MenuField target) =>
            entry.DisabledReason?.Invoke() != null || target?.LockedReason?.Invoke() != null;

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

            Current.Rows[row].Fields[field].Bind?.Invoke(pressed);
            settings.Validate();
        }

        private void Rebuild()
        {
            tabs = MenuModel.Build(settings, tuning);
            catalogVersion = TuningCatalog.Version;

            tab = Mathf.Clamp(tab, 0, tabs.Count - 1);
            row = FirstSelectable();
            field = 0;
            scroll = 0;
        }

        private void Step(int direction)
        {
            List<MenuRow> rows = Current.Rows;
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

            scroll = Mathf.Clamp(scroll, 0, Mathf.Max(0, Current.Rows.Count - VisibleRows));
        }

        private int FirstSelectable()
        {
            List<MenuRow> rows = Current.Rows;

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

            float width = LabelWidth + 108f * 4f + Padding * 2f;
            float height = (VisibleRows + 7) * RowHeight;
            float x = (Screen.width - width) * 0.5f;
            float y = (Screen.height - height) * 0.5f;

            MenuDraw.Fill(new Rect(x, y, width, height), MenuDraw.Backdrop);

            float cursorY = y + 10f;
            float inner = width - Padding * 2f;

            GUI.Label(new Rect(x + Padding, cursorY, inner, RowHeight),
                "CHAOS IS HARD  ·  SETTINGS", headerStyle);
            GUI.Label(new Rect(x + Padding, cursorY, inner, RowHeight), NetRole.Label, roleStyle);
            cursorY += RowHeight * 1.2f;

            DrawTabs(x + Padding, cursorY, inner);
            cursorY += RowHeight * 1.6f;

            var body = new Rect(x + Padding, cursorY, inner, y + height - cursorY - RowHeight * 0.6f);

            if (Current.IsPresets)
            {
                presets.Draw(body);
                return;
            }

            DrawHints(body);
            cursorY += capturingKey ? RowHeight * 1.6f : RowHeight * 1.95f;

            List<MenuRow> rows = Current.Rows;
            int last = Mathf.Min(rows.Count, scroll + VisibleRows);

            var list = new Rect(x, cursorY, width, (last - scroll) * RowHeight);

            for (int i = scroll; i < last; i++)
            {
                DrawRow(rows[i], i, x, cursorY, width);
                cursorY += RowHeight;
            }

            // After the rows, not before: a value field under the cursor gets the wheel
            // first, and the list only scrolls with what none of them took.
            HandleListScroll(list, rows.Count);

            if (rows.Count > VisibleRows)
            {
                GUI.Label(new Rect(x + Padding, y + height - RowHeight * 1.2f, inner, RowHeight),
                    $"{row + 1} / {rows.Count}", footerStyle);
            }
        }

        private void DrawTabs(float x, float y, float width)
        {
            for (int i = 0; i < tabs.Count; i++)
            {
                var rect = new Rect(x + i * (TabWidth + 4f), y, TabWidth, RowHeight * 1.2f);

                if (MenuDraw.Button(rect, tabs[i].Title, tabStyle,
                        i == tab ? MenuDraw.ButtonHot : MenuDraw.ButtonFace, false) && i != tab)
                {
                    SelectTab(i);
                }
            }
        }

        private void DrawHints(Rect body)
        {
            if (capturingKey)
            {
                GUI.Label(new Rect(body.x, body.y, body.width, RowHeight),
                    "press a key to bind it   ·   Esc cancels", hintStyle);
                return;
            }

            // Two short lines rather than one long one: at this width a single line ran off
            // the panel.
            GUI.Label(new Rect(body.x, body.y, body.width, RowHeight),
                "↑↓ row   Tab field   ←→ change (Shift = bigger)   Q/E page", hintStyle);

            GUI.Label(new Rect(body.x, body.y + RowHeight * 0.85f, body.width, RowHeight),
                $"Wheel over a value changes it    Del default    {closeKeyLabel} close", hintStyle);
        }

        private void HandleListScroll(Rect list, int rowCount)
        {
            float wheel = MouseInput.ScrollOver(list);
            if (wheel == 0f)
            {
                return;
            }

            scroll = Mathf.Clamp(scroll - (int)wheel * 2, 0, Mathf.Max(0, rowCount - VisibleRows));
        }

        private void DrawRow(MenuRow entry, int index, float x, float y, float width)
        {
            if (entry.IsHeader)
            {
                GUI.Label(new Rect(x + 16f, y, width, RowHeight), entry.Label, headerStyle);
                return;
            }

            var rowRect = new Rect(x + 8f, y, width - 16f, RowHeight);

            // Hovering picks the row up, so the arrow keys carry on from wherever the mouse
            // left off instead of from a selection the player can no longer see. Only while
            // the cursor is moving, or a cursor parked over the list would undo every
            // keypress.
            if (index != row && MouseInput.Moved && MouseInput.Hover(rowRect))
            {
                row = index;
                field = 0;
            }

            bool selected = index == row;
            if (selected)
            {
                MenuDraw.Fill(rowRect, MenuDraw.Selection);
            }

            string reason = entry.DisabledReason?.Invoke();
            bool dimmed = reason != null;

            labelStyle.normal.textColor = dimmed ? MenuDraw.Dimmed : (selected ? MenuDraw.Highlight : Color.white);
            GUI.Label(new Rect(x + 20f, y, LabelWidth, RowHeight), entry.Label, labelStyle);

            float fieldX = x + 20f + LabelWidth;

            for (int i = 0; i < entry.Fields.Length; i++)
            {
                MenuField target = entry.Fields[i];
                var rect = new Rect(fieldX, y, target.Width, RowHeight);
                string locked = target.LockedReason?.Invoke();

                DrawField(entry, index, i, target, rect, dimmed || locked != null, selected && i == field);
                fieldX += target.Width;

                reason ??= locked;
            }

            if (reason != null && selected)
            {
                GUI.Label(new Rect(fieldX, y, 220f, RowHeight), reason, hintStyle);
            }
        }

        private void DrawField(MenuRow entry, int rowIndex, int fieldIndex, MenuField target,
            Rect rect, bool dimmed, bool active)
        {
            string text = capturingKey && active ? "[ ... ]" : target.Text();

            if (target.Kind == FieldKind.Button)
            {
                if (MenuDraw.Button(rect, text, fieldStyle, MenuDraw.ButtonFace, active) && !dimmed)
                {
                    row = rowIndex;
                    field = fieldIndex;
                    target.Adjust(1, false);
                }

                return;
            }

            fieldStyle.normal.textColor = dimmed
                ? MenuDraw.Dimmed
                : active ? MenuDraw.Highlight : MenuDraw.Normal;

            bool stepper = target.Kind == FieldKind.Value && !dimmed;
            var valueRect = rect;

            // The wheel over a number changes it. Quicker than aiming at an 18px arrow, and
            // it works whether or not the row is the selected one.
            if (stepper)
            {
                float wheel = MouseInput.ScrollOver(rect);
                if (wheel != 0f)
                {
                    row = rowIndex;
                    field = fieldIndex;
                    Adjust(entry, target, (int)wheel, InputReader.ShiftHeld);
                }
            }

            // Arrows appear on the selected row, for anyone who would rather click than roll.

            if (stepper && active)
            {
                valueRect = new Rect(rect.x + ArrowWidth, rect.y, rect.width - ArrowWidth * 2f, rect.height);

                if (MenuDraw.Button(new Rect(rect.x, rect.y, ArrowWidth, rect.height), "‹",
                        fieldStyle, MenuDraw.ButtonFace, false))
                {
                    Adjust(entry, target, -1, InputReader.ShiftHeld);
                }

                if (MenuDraw.Button(new Rect(rect.xMax - ArrowWidth, rect.y, ArrowWidth, rect.height), "›",
                        fieldStyle, MenuDraw.ButtonFace, false))
                {
                    Adjust(entry, target, 1, InputReader.ShiftHeld);
                }
            }

            GUI.Label(valueRect, active && !stepper ? $"‹{text}›" : text, fieldStyle);

            if (!MouseInput.Hit(valueRect))
            {
                return;
            }

            row = rowIndex;
            field = fieldIndex;

            // Clicking a number only picks it, so the arrows appear under the cursor and the
            // second click is the one that moves it. Anything else has no direction, so the
            // first click may as well do the thing.
            if (!stepper)
            {
                Activate(entry, target);
            }
        }

        private void EnsureStyles()
        {
            if (labelStyle != null)
            {
                return;
            }

            labelStyle = MenuDraw.Style(14, FontStyle.Normal, Color.white, TextAnchor.MiddleLeft);
            headerStyle = MenuDraw.Style(15, FontStyle.Bold, MenuDraw.Accent, TextAnchor.MiddleLeft);
            fieldStyle = MenuDraw.Style(13, FontStyle.Normal, MenuDraw.Normal, TextAnchor.MiddleCenter);
            hintStyle = MenuDraw.Style(12, FontStyle.Normal, MenuDraw.Hint, TextAnchor.MiddleLeft);
            roleStyle = MenuDraw.Style(12, FontStyle.Bold, MenuDraw.Accent, TextAnchor.MiddleRight);
            footerStyle = MenuDraw.Style(11, FontStyle.Normal, MenuDraw.Dimmed, TextAnchor.MiddleRight);
            tabStyle = MenuDraw.Style(12, FontStyle.Bold, MenuDraw.Normal, TextAnchor.MiddleCenter);
        }
    }
}
