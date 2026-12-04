using System;
using BepInEx.Configuration;
using SharedUI;
using UnityEngine;

namespace TortalPortal
{
    /// <summary>
    /// Menus schema v2 (1.7.0; libs-Tools/IMPLEMENTATIONS/MENUS-SCHEMA-V2.md, after Njord 2.1.2's HUD/NjordWindow.cs):
    /// the window every TortalPortal menu is drawn in.
    ///
    /// Njord's window lays its body out with GUILayout; TortalPortal's windows were always laid out with explicit rects
    /// (the destination list beside its details column, the PIN row pinned above the Teleport button). So this host hands
    /// the body a window-local RECT instead, plus a fixed button row at the bottom, and keeps the rest of Njord's rules:
    ///   1  a real GUI.Window (GUIContent.none, GUIStyle.none); the shared gilt frame is painted inside the callback;
    ///   2  dragged by any empty part: GUI.DragWindow over the whole window is the LAST call;
    ///   3  where it was left is two LOCAL config entries, written once when the mouse button is let go (and on close),
    ///      only when the rounded value changed; -1 = the window's own default spot;
    ///   4  kept on the screen: clamped every draw;
    ///   5  never taller than the screen: when the body's room is less than the height its layout needs, the body is
    ///      drawn in a scroll view instead of being squashed; the button row stays put under it;
    ///   6  the footer says Esc closes and how to move it (the owner draws its Close / Cancel in the button row);
    ///   7  floating tooltips at the cursor, drawn last before DragWindow, word-wrapped, clamped and flipped;
    ///   10b the body runs AFTER the OnGUI that called GUI.Window returned, so it never changes the window list itself:
    ///      it queues (PortalUIManager.Queue) and the queue runs at the top of the next OnGUI.
    /// A side list that belongs to a window (the configuration window's icon list) uses FollowAnchor: not dragged, not
    /// saved, placed beside its anchor every frame (rule 10).
    /// </summary>
    public sealed class TortalWindow
    {
        private readonly int _id;
        private readonly Func<ConfigEntry<float>> _x, _y;
        private readonly bool _draggable;

        private Rect _rect;
        private bool _positionDirty;
        private Vector2 _bodyScroll;

        private string _title, _footer;
        private float _minBody, _buttonRow;
        private Action<Rect> _body, _buttons;

        private static GUIStyle _tooltipStyle;
        private static Texture2D _tooltipBg;

        public TortalWindow(string name, Func<ConfigEntry<float>> x, Func<ConfigEntry<float>> y)
        {
            _id = ("TortalPortal_" + name).GetStableHashCode();
            _x = x;
            _y = y;
            _draggable = x != null && y != null;
        }

        public int Id => _id;

        /// <summary>The window's rect on screen as last drawn (GUI coordinates, top-left origin).</summary>
        public Rect Rect => _rect;

        /// <summary>Frame on which the window was last drawn: the map-input and centring code ask "is it on screen now".</summary>
        public int DrawnFrame { get; private set; } = -1;

        public bool OnScreen => DrawnFrame >= Time.frameCount - 1;

        /// <summary>Where it was left, or <paramref name="defaultSpot"/> (given the window's size); then onto the screen.</summary>
        public void Open(float width, float designHeight, Func<float, float, Vector2> defaultSpot, string title = null)
        {
            _bodyScroll = Vector2.zero;
            _positionDirty = false;
            Size(Mathf.Max(width, MinWidth(title, TortalText.L("tortal_ui_footer"))), designHeight);

            float x = _x?.Invoke()?.Value ?? -1f;
            float y = _y?.Invoke()?.Value ?? -1f;
            Vector2 d = defaultSpot != null
                ? defaultSpot(_rect.width, _rect.height)
                : new Vector2((Screen.width - _rect.width) * 0.5f, (Screen.height - _rect.height) * 0.5f);
            _rect.x = x >= 0f ? x : Mathf.Round(d.x);
            _rect.y = y >= 0f ? y : Mathf.Round(d.y);
            Fit();
        }

        /// <summary>From the owner's close path: keeps a spot that was dragged but not yet written.</summary>
        public void Closing()
        {
            SavePositionIfMoved();
            DrawnFrame = -1;
        }

        /// <summary>For a side list: placed beside its anchor by the owner every frame, never dragged or saved.</summary>
        public void FollowAnchor(Rect r)
        {
            _rect = r;
            Fit();
        }

        /// <summary>
        /// Draws the window. <paramref name="body"/> lays the contents out in the window-local rect it is given (in a scroll
        /// view when the room is under <paramref name="minBodyHeight"/>); <paramref name="buttons"/> (may be null) draws the
        /// bottom row of height <paramref name="buttonRowHeight"/>. Both run inside the window callback: queue anything that
        /// changes which windows are open.
        /// </summary>
        public void Draw(string title, float width, float designHeight, float minBodyHeight,
                         Action<Rect> body, Action<Rect> buttons, float buttonRowHeight, string footer)
        {
            _title = title;
            _footer = footer;
            _body = body;
            _buttons = buttons;
            _buttonRow = buttons != null ? buttonRowHeight : 0f;
            _minBody = minBodyHeight;

            if (_draggable) Size(Mathf.Max(width, MinWidth(title, footer)), designHeight);
            Fit();

            Rect before = _rect;
            _rect = GUI.Window(_id, _rect, DrawWindow, GUIContent.none, GUIStyle.none);
            DrawnFrame = Time.frameCount;

            if (!_draggable) return;
            if (_rect.x != before.x || _rect.y != before.y)
            {
                Fit();
                _positionDirty = true;
            }
            if (_positionDirty && !Input.GetMouseButton(0)) SavePositionIfMoved();
        }

        public void BringToFront() => GUI.BringWindowToFront(_id);

        /// <summary>Rule 13: the narrowest window whose title clears the corner ornament (84 px tiles at each end of the
        /// title band: "PORTAL CONFIGURATION" ran under both corners of the 567-wide configuration window) and whose footer
        /// fits between the frame's bands (the Japanese footer ran past both edges of the PIN window).</summary>
        public static float MinWidth(string title, string footer)
        {
            float w = 0f;
            if (!string.IsNullOrEmpty(title) && GiltFrameTheme.Title != null)
                // GiltFrameTheme.DrawWindow draws the title UPPER-CASED in a rect inset 74 px (CornerExtent) from each side.
                w = Mathf.Max(w, GiltFrameTheme.Title.CalcSize(new GUIContent(title.ToUpperInvariant())).x + 2f * 74f + 12f);
            if (!string.IsNullOrEmpty(footer) && GiltFrameTheme.Footer != null)
                w = Mathf.Max(w, GiltFrameTheme.Footer.CalcSize(new GUIContent(footer)).x + 2f * (GiltFrameTheme.Band + GiltFrameTheme.Pad) + 16f);
            return Mathf.Ceil(w);
        }

        public void Focus() => GUI.FocusWindow(_id);

        private void Size(float width, float designHeight)
        {
            _rect.width = Mathf.Min(width, Mathf.Max(200f, Screen.width));
            _rect.height = Mathf.Min(designHeight, Mathf.Max(200f, Screen.height));
        }

        private void Fit()
        {
            _rect.width = Mathf.Min(_rect.width, Mathf.Max(200f, Screen.width));
            _rect.height = Mathf.Min(_rect.height, Mathf.Max(200f, Screen.height));
            _rect.x = Mathf.Clamp(_rect.x, 0f, Mathf.Max(0f, Screen.width - _rect.width));
            _rect.y = Mathf.Clamp(_rect.y, 0f, Mathf.Max(0f, Screen.height - _rect.height));
        }

        private void SavePositionIfMoved()
        {
            if (!_positionDirty) return;
            _positionDirty = false;

            ConfigEntry<float> x = _x?.Invoke(), y = _y?.Invoke();
            if (x == null || y == null) return;

            float nx = Mathf.Round(_rect.x), ny = Mathf.Round(_rect.y);
            if (x.Value != nx) x.Value = nx;
            if (y.Value != ny) y.Value = ny;
        }

        private void DrawWindow(int id)
        {
            Rect win = new Rect(0f, 0f, _rect.width, _rect.height);
            GiltFrameTheme.DrawWindow(win, _title);

            Rect body = GiltFrameTheme.Body(win);
            Rect buttons = new Rect(body.x, body.yMax - _buttonRow, body.width, _buttonRow);
            Rect content = new Rect(body.x, body.y, body.width, body.height - (_buttonRow > 0f ? _buttonRow + 10f : 0f));

            try
            {
                if (content.height + 0.5f < _minBody)
                {
                    // Rule 5: a short screen scrolls the body rather than running the window off the bottom.
                    const float bar = 16f;
                    Rect inner = new Rect(0f, 0f, Mathf.Max(40f, content.width - bar - 4f), _minBody);
                    _bodyScroll = GUI.BeginScrollView(content, _bodyScroll, inner, false, true);
                    try { _body?.Invoke(inner); }
                    finally { GUI.EndScrollView(); }
                }
                else
                {
                    _body?.Invoke(content);
                }
            }
            catch (Exception e)
            {
                if (!(e is ExitGUIException)) Plugin.Log.LogWarning($"TortalPortal: [Window {_title}] {e.Message}");
                else throw;
            }

            if (_buttonRow > 0f)
            {
                try { _buttons?.Invoke(buttons); }
                catch (Exception e)
                {
                    if (!(e is ExitGUIException)) Plugin.Log.LogWarning($"TortalPortal: [Window {_title}] buttons: {e.Message}");
                    else throw;
                }
            }

            if (!string.IsNullOrEmpty(_footer))
                GUI.Label(GiltFrameTheme.FooterLine(win), _footer, GiltFrameTheme.Footer);

            DrawFloatingTooltip(win);

            // LAST, over the whole window: only a press on empty panel (title, frame, labels, gaps) starts a drag.
            if (_draggable) GUI.DragWindow(new Rect(0f, 0f, win.width, win.height));
        }

        // GUI.tooltip is only filled in the repaint pass AFTER the hovered control drew, so this runs last in the window.
        // Window-local coordinates, clamped inside the window, flipped above the cursor when there is no room below.
        private static void DrawFloatingTooltip(Rect win)
        {
            if (string.IsNullOrEmpty(GUI.tooltip) || Event.current == null) return;

            if (_tooltipStyle == null || _tooltipBg == null || _tooltipStyle.font != GiltFrameTheme.Note.font ||
                _tooltipStyle.fontSize != GiltFrameTheme.Note.fontSize)
            {
                if (_tooltipBg == null)
                {
                    _tooltipBg = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
                    _tooltipBg.SetPixel(0, 0, new Color(0.10f, 0.08f, 0.05f, 0.97f));
                    _tooltipBg.Apply();
                }
                _tooltipStyle = new GUIStyle(GiltFrameTheme.Note)
                {
                    wordWrap = true,
                    alignment = TextAnchor.UpperLeft,
                    padding = new RectOffset(9, 9, 7, 7),
                    normal = { background = _tooltipBg, textColor = new Color(0.92f, 0.87f, 0.74f, 1f) },
                };
            }

            var content = new GUIContent(GUI.tooltip);
            float width = Mathf.Min(GiltFrameTheme.S(320f), win.width - 24f);
            float height = _tooltipStyle.CalcHeight(content, width);
            Vector2 mouse = Event.current.mousePosition;

            var box = new Rect(mouse.x + 16f, mouse.y + 24f, width, height);
            if (box.xMax > win.width - 8f) box.x = Mathf.Max(8f, win.width - 8f - width);
            if (box.yMax > win.height - 8f) box.y = Mathf.Max(8f, mouse.y - height - 10f);

            GUI.Label(box, content, _tooltipStyle);
        }

        /// <summary>A button width that fits <paramref name="label"/> in the current language (rule 13), never under the design width.</summary>
        public static float FitWidth(string label, GUIStyle style, float designWidth)
        {
            float w = style != null ? style.CalcSize(new GUIContent(label)).x + 16f : 0f;
            return Mathf.Max(designWidth, Mathf.Ceil(w));
        }
    }
}
