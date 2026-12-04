using UnityEngine;
using System.Collections;
using System.Collections.Generic;
using System;
using System.Reflection;
using System.Text;
using SharedUI;

namespace TortalPortal
{
    public class PortalUIManager : MonoBehaviour
    {
        private static PortalUIManager _instance;
        public static TeleportWorld CurrentSourcePortal { get; private set; }

        private bool _isVisible;
        private bool _isConfigMode;

        // The slender favorites-only strip. Opens that way when the player has favorites in this world (and
        // has not turned OpenFavoritesView off); the arrow on the strip expands to the full window and back.
        private bool _slim;

        // Everything the destination list needs to draw a row, resolved once when the window opens. Biome in
        // particular has to be precomputed: WorldGenerator.GetBiome samples world noise, and OnGUI runs at
        // least twice a frame for every row on screen.
        //
        // The row is built entirely from the server's index - no ZDO. A client does not hold the ZDO of a
        // portal on the far side of the map, so the snapshot and the PIN are fetched separately when the row
        // is actually selected.
        private sealed class PortalEntry
        {
            public ZDOID Id;
            public string Tag;
            public string Pin;
            public string Creator;
            public Vector3 Pos;
            public Quaternion Rot;
            public Heightmap.Biome Biome;
            public float Distance;
            public string Label;
            public string SearchKey;
            public bool Locked;
            public bool Fav;
            public string Icon;
            public bool Concealed;
            public bool IsSource;
            public PortalAccessProfile Access;
            public string GuildName;
            public DetailState Details;
            public Minimap.PinData MapPin;
        }

        private enum DetailState { Pending, Resolved, Unavailable }

        private readonly List<PortalEntry> _entries = new List<PortalEntry>();
        private readonly List<Minimap.PinData> _pins = new List<Minimap.PinData>();
        private PortalEntry _selected;
        private Coroutine _detailFetch;

        private string _searchFilter = "";
        private Vector2 _scrollPos;
        private string _pinInput = "";
        private bool _showPinPrompt;
        private Texture2D _previewTex;
        private bool _previewExpanded;

        private string _configName = "";
        private string _configPin = "";
        private bool _configHasPin;

        // Set when the configuration window was opened from the destination window rather than by pressing
        // E at the gate, so Save and Cancel can put the player back where they came from.
        private bool _returnToSelect;

        // Whether this portal should be starred. Staged rather than applied on click, because this window
        // has a Cancel button and a favorite toggled from here must obey it like everything else does.
        //
        // It lives here at all because the destination list deliberately omits the portal you are standing
        // at - correctly, since you cannot travel to where you already are - which left the one gate you use
        // most as the one gate you could not star without walking to another portal first.
        private bool _configFavorite;

        // The portal's own map icon, as a name in TortalPinIcon's library. Empty means "leave it to whoever is
        // looking at the map", which is what every portal holds until somebody picks one.
        private string _configIcon = "";

        // 1.7.0: who may use this portal (PortalAccess), staged like everything else until Save.
        private PortalAccessProfile _configAccess;
        private int _configGuildId;
        private string _configGuildName = "";

        // The quick PIN modal: the small "PIN, Enter, gone" window that locked portals get when launched
        // from the favorites strip or a map marker, instead of hauling the full window out. While it is up
        // the map is closed and the keyboard is ours outright, like the configuration window.
        private PortalEntry _pinTarget;
        private string _pinModalInput = "";
        private bool _focusPinModalPending;
        private bool _pinReturnSlim;

        // ---- menus schema v2 (1.7.0) -----------------------------------------------------------------------
        // Every window is a real GUI.Window now (UI/TortalWindow.cs): dragged by any empty part, its spot kept in two
        // local config entries ([7 - Windows]), clamped to the screen, scrolling rather than running off a short one.
        // The destination window keeps both of its shapes (full list and favorites strip) in ONE window, so the strip
        // opens where the list was left. The icon list follows the configuration window (rule 10). The full-size
        // picture stays a full-screen view: it is sized to the screen, so there is nothing to drag or remember.
        private readonly TortalWindow _destWin =
            new TortalWindow("Destinations", () => Configuration.windowDestinationX, () => Configuration.windowDestinationY);
        private readonly TortalWindow _pinWin =
            new TortalWindow("PinPrompt", () => Configuration.windowPinX, () => Configuration.windowPinY);
        private readonly TortalWindow _configWin =
            new TortalWindow("Configure", () => Configuration.windowConfigX, () => Configuration.windowConfigY);
        private readonly TortalWindow _iconWin = new TortalWindow("MapIcons", null, null);

        // Rule 10b / 11: a window's callback runs AFTER the OnGUI that called GUI.Window has returned, and anything that
        // changes which windows are open (teleport, close, the configuration window, the PIN window, the strip/list
        // switch) would change the control list between a Layout and its Repaint. So the callbacks queue those, and the
        // queue runs at the top of the next OnGUI, on whatever event that is (never Repaint-only).
        private Action _queued;

        private void Queue(Action action) => _queued += action;

        // Rebuilt when the language changes under an open window, so a row never shows half one language.
        private int _labelsRevision = -1;

        // IMGUI control names, so we can tell whether the player is typing into one of our fields rather
        // than steering their character. See InputFocusPatch.
        private const string SearchFieldName = "TortalPortal.Search";
        private const string PinFieldName = "TortalPortal.Pin";
        private const string ConfigNameFieldName = "TortalPortal.ConfigName";
        private const string ConfigPinFieldName = "TortalPortal.ConfigPin";
        private const string PinModalFieldName = "TortalPortal.PinModal";

        private static bool _fieldFocused;

        // Set by HideUI, acted on in OnGUI: dropping IMGUI focus has to happen inside OnGUI, and HideUI is
        // called from the portal update tick.
        private bool _releaseFocus;

        // Focus the search box as the window opens, so you can start typing a portal's name the moment it
        // appears instead of hunting for the field with the mouse.
        private bool _focusSearchPending;

        // "The mod has the keyboard." True while one of our fields is focused, and unconditionally while the
        // configuration window is up - that one is a modal opened deliberately with E, so nothing else should
        // be listening. The destination window is deliberately NOT included: it opens over the large map and
        // the player still needs the map's own pan and zoom keys while choosing where to go.
        public static bool IsTextInputActive()
        {
            if (_fieldFocused) return true;
            return IsModalOpen();
        }

        // The windows that close the map and own the player outright while up (rule 8): the configuration window, the
        // PIN window and the full-size picture. The destination window is deliberately not one of them - it opens by
        // itself as the player walks up, lives beside the large map (which already stops attacks, the hotbar, looking
        // and the camera zoom), and closes by itself as the player walks away, so walking has to keep working.
        public static bool IsModalOpen()
        {
            return _instance != null && _instance._isVisible &&
                   (_instance._isConfigMode || _instance._pinTarget != null || _instance._previewExpanded);
        }

        // "The mod needs the mouse." Either window, both modes - see InputFocusPatch.
        public static bool WantsCursor() => _instance != null && _instance._isVisible;

        // "The cursor is on the mod, not the map." The large map's own mouse handling stands down inside
        // this - see MapInputPatch. ZInput.pointerPosition is bottom-left origin and GUI rects are top-left,
        // hence the flip.
        public static bool IsPointerOverWindow()
        {
            if (_instance == null || !_instance._isVisible) return false;

            // The configuration window, the PIN modal and the lightbox are all modal - centred over a closed
            // map or covering the whole screen. Nothing behind any of them should hear the mouse.
            if (_instance._isConfigMode) return true;
            if (_instance._pinTarget != null) return true;
            if (_instance._previewExpanded) return true;

            Vector3 mouse = ZInput.pointerPosition; // 1.0 renamed mousePosition; also covers the primary touch
            Vector2 gui = new Vector2(mouse.x, Screen.height - mouse.y);
            return SelectWindowRect().Contains(gui);
        }

        // ---- for the in-game test and the patches ----------------------------------------------------------------
        public static Rect DestinationWindowRect => _instance != null ? _instance._destWin.Rect : default;
        public static Rect PinWindowRect => _instance != null ? _instance._pinWin.Rect : default;
        public static Rect ConfigWindowRect => _instance != null ? _instance._configWin.Rect : default;
        public static Rect IconWindowRect => _instance != null ? _instance._iconWin.Rect : default;
        public static bool IsPinPromptVisible() => _instance != null && _instance._isVisible && _instance._pinTarget != null;
        public static bool IsAlbumVisible() => _instance != null && _instance._isVisible && _instance._previewExpanded;
        public static bool IsSlim() => _instance != null && _instance._slim;

        // Frame on which Esc closed one of our windows: the pause menu must not open on that same key press (rule 8b).
        public static int ClosedByEscFrame = -1;

        // The destination picker specifically - the mode where map clicks can mean "go there".
        public static bool IsSelectUIVisible()
        {
            return _instance != null && _instance._isVisible && !_instance._isConfigMode &&
                   _instance._pinTarget == null && !_instance._previewExpanded;
        }

        // ---- click-n-go (called from MapInputPatch) ----------------------------------------------------------

        public static bool HasEntryNear(Vector3 world, float radius)
        {
            return _instance != null && _instance.FindEntryNear(world, radius) != null;
        }

        // A map click near one of our markers: first click selects the portal (same as clicking its row),
        // a click on the already-selected marker travels. Returns true when the click was ours, so vanilla
        // does not also toggle a checkmark onto the pin.
        public static bool HandleMapClick(Vector3 world, float radius)
        {
            if (!IsSelectUIVisible()) return false;

            PortalEntry e = _instance.FindEntryNear(world, radius);
            if (e == null) return false;

            // Vanilla turns two quick clicks into OnMapLeftClick, OnMapLeftClick, OnMapDblClick - so the
            // second click of a click-n-go arrives here and travels, and then a double-click follows it in
            // asking to open the pin-name box. This is the window in which that gets refused.
            _suppressDblClickUntil = Time.unscaledTime + 0.6f;

            if (_instance._selected == e) _instance.GoOrPrompt(e);
            else
            {
                // Selecting from the map while in the slim strip expands to the full window - the strip has
                // no details panel, so a selection there would land nowhere visible.
                _instance._slim = false;
                _instance.Select(e, recentreMap: false);
            }
            return true;
        }

        private static float _suppressDblClickUntil;

        // True for a moment after a marker click was acted on. The double-click that trails a click-n-go must
        // not reach vanilla: by then the window has closed and IsSelectUIVisible is false, so the ordinary
        // guard has already stopped applying and the pin-name box would open over the arrival.
        public static bool SuppressMapDblClick() => Time.unscaledTime < _suppressDblClickUntil;

        // Nearest portal marker to a map click, same distance rule as vanilla uses for its own pins.
        private PortalEntry FindEntryNear(Vector3 world, float radius)
        {
            if (!Configuration.showPortalPinsOnMap.Value) return null; // no markers, nothing to click

            PortalEntry best = null;
            float bestDist = radius;
            foreach (PortalEntry e in _entries)
            {
                float dx = e.Pos.x - world.x;
                float dz = e.Pos.z - world.z;
                float d = Mathf.Sqrt(dx * dx + dz * dz);
                if (d <= bestDist)
                {
                    bestDist = d;
                    best = e;
                }
            }
            return best;
        }

        // The one gate every "just go" action funnels through. A locked portal cannot be quick-launched -
        // but it should not haul the whole window out either. It gets the small PIN modal: map closes,
        // keyboard locks straight to the field, Enter fires it in.
        private void GoOrPrompt(PortalEntry e)
        {
            if (e.Locked && !Configuration.IsAdmin())
            {
                OpenPinModal(e);
                return;
            }

            ExecuteTeleport(e);
        }

        // ---- quick PIN modal ---------------------------------------------------------------------------

        private void OpenPinModal(PortalEntry e)
        {
            _pinTarget = e;
            _pinModalInput = "";
            _focusPinModalPending = true;
            _pinReturnSlim = _slim;

            // The PIN lives on the portal's own ZDO - start it travelling now so it is usually here before
            // the player finishes typing.
            _selected = e;
            StopDetailFetch();
            e.Details = DetailState.Pending;
            _detailFetch = StartCoroutine(ResolveDetails(e));

            // Rule 10: one window at a time - the destination window gives way to this one.
            _destWin.Closing();
            _pinWin.Open(PinWindowWidth(), GiltFrameTheme.S(300f), null, TortalText.L("tortal_pin_title"));

            // A modal over a live map reads as part of the map; over nothing it reads as a question.
            if (Minimap.instance != null) Minimap.instance.SetMapMode(Minimap.MapMode.None);
        }

        private static float PinWindowWidth() => Mathf.Min(Screen.width - 40f, GiltFrameTheme.S(440f));

        // Cancel path: back to exactly where the player was - map up, same window shape.
        private void ClosePinModal()
        {
            _pinWin.Closing();
            _pinTarget = null;
            _pinModalInput = "";
            _releaseFocus = true;
            _slim = _pinReturnSlim;
            if (Minimap.instance != null) Minimap.instance.SetMapMode(Minimap.MapMode.Large);
            _destWin.Open(DestinationWidth(), DestinationDesignHeight(), DestinationDefaultSpot);
        }

        private void SubmitPinModal()
        {
            PortalEntry e = _pinTarget;
            if (e == null) return;

            if (e.Details == DetailState.Pending)
            {
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, TortalText.L("tortal_msg_still_reading"));
                return;
            }
            if (e.Details == DetailState.Unavailable)
            {
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, TortalText.L("tortal_msg_unreachable"));
                return;
            }

            if (_pinModalInput == e.Pin)
            {
                _pinWin.Closing();
                _pinTarget = null;
                _pinModalInput = "";
                ExecuteTeleport(e);
            }
            else
            {
                // Stay up for another try - the wrong guess is announced, the field is cleared, and the
                // focus never left it.
                Player.m_localPlayer.Message(MessageHud.MessageType.Center, TortalText.L("tortal_msg_wrong_pin"));
                _pinModalInput = "";
            }
        }

        private void DrawPinModal()
        {
            PortalEntry target = _pinTarget;
            if (_focusPinModalPending) _pinWin.Focus();

            _pinWin.Draw(TortalText.L("tortal_pin_title"), PinWindowWidth(), GiltFrameTheme.S(300f),
                minBodyHeight: GiltFrameTheme.S(24f) + 10f + GiltFrameTheme.S(30f) + 8f + GiltFrameTheme.S(40f),
                body: r =>
                {
                    // Enter submits from anywhere in the window. Read BEFORE the field is drawn, because a focused
                    // IMGUI field swallows the KeyDown once it has seen it. Queued: a right PIN closes the window.
                    Event ev = Event.current;
                    if (ev != null && ev.type == EventType.KeyDown &&
                        (ev.keyCode == KeyCode.Return || ev.keyCode == KeyCode.KeypadEnter))
                    {
                        ev.Use();
                        Queue(SubmitPinModal);
                    }

                    float y = r.y;
                    float lineH = GiltFrameTheme.S(24f);
                    float fieldH = GiltFrameTheme.S(30f);

                    GUI.Label(new Rect(r.x, y, r.width, lineH), target.Tag, GiltFrameTheme.SubTitle);
                    y += lineH + 10f;

                    GUI.SetNextControlName(PinModalFieldName);
                    _pinModalInput = GUI.PasswordField(new Rect(r.x, y, r.width, fieldH), _pinModalInput, '*', 10, GiltFrameTheme.Field);
                    y += fieldH + 8f;

                    if (_focusPinModalPending)
                    {
                        _focusPinModalPending = false;
                        GUI.FocusControl(PinModalFieldName);
                    }

                    // The status line: word-wrapped, so a long translation stays inside (rule 13).
                    string status = target.Details == DetailState.Pending ? TortalText.L("tortal_pin_reading") : TortalText.L("tortal_pin_hint");
                    GUI.Label(new Rect(r.x, y, r.width, Mathf.Max(lineH, r.yMax - y)), status, WrapNote);
                },
                buttons: r =>
                {
                    Rect unlock = new Rect(r.x, r.y, r.width * 0.5f - 8f, r.height);
                    Rect cancel = new Rect(unlock.xMax + 16f, r.y, unlock.width, r.height);

                    if (GUI.Button(unlock, new GUIContent(TortalText.L("tortal_pin_unlock"), TortalText.L("tortal_pin_unlock_tip")), GiltFrameTheme.Primary))
                        Queue(SubmitPinModal);
                    if (GUI.Button(cancel, new GUIContent(TortalText.L("tortal_ui_cancel"), TortalText.L("tortal_pin_cancel_tip")), GiltFrameTheme.Primary))
                        Queue(ClosePinModal);
                },
                buttonRowHeight: GiltFrameTheme.S(40f),
                footer: TortalText.L("tortal_ui_footer"));
        }

        // Notes and status lines that must wrap rather than run past the frame in a long language (rule 13).
        private static GUIStyle _wrapNote;
        private static GUIStyle WrapNote
        {
            get
            {
                if (_wrapNote == null || _wrapNote.font != GiltFrameTheme.Note.font || _wrapNote.fontSize != GiltFrameTheme.Note.fontSize)
                    _wrapNote = new GUIStyle(GiltFrameTheme.Note) { wordWrap = true };
                return _wrapNote;
            }
        }

        public static void Init()
        {
            if (_instance == null)
            {
                GameObject go = new GameObject("PortalUIManager");
                _instance = go.AddComponent<PortalUIManager>();
                DontDestroyOnLoad(go);
            }
        }

        public static bool IsUIVisible() => _instance != null && _instance._isVisible;

        // The configuration window specifically. It is opened DELIBERATELY - by pressing E at the gate, or
        // by the Configure button - so it must not be governed by the same proximity rule as the destination
        // window, which opens by itself and so is fair to close by itself.
        public static bool IsConfigUIVisible() => _instance != null && _instance._isVisible && _instance._isConfigMode;

        public static void ShowUI(TeleportWorld sourcePortal)
        {
            Configuration.LogDebug("PortalUIManager.ShowUI called.");
            if (_instance == null) Init();

            // 1.7.0: a portal this player may not use cannot be left by either (PortalAccess). Say why, once per
            // walk-up (the auto-open asks once per approach), instead of opening the window.
            if (sourcePortal != null && !PortalAccess.LocalMayUse(sourcePortal))
            {
                ZNetView snv = sourcePortal.GetComponent<ZNetView>();
                string what = snv != null && snv.IsValid() ? PortalAccess.Describe(snv.GetZDO()) : "";
                Configuration.LogDebug($"Portal is restricted to this player ({what}); not opening the window.");
                if (Player.m_localPlayer != null)
                    Player.m_localPlayer.Message(MessageHud.MessageType.Center, TortalText.L("tortal_msg_restricted", what));
                return;
            }

            CurrentSourcePortal = sourcePortal;
            _instance._isConfigMode = false;
            _instance._isVisible = true;
            _instance._searchFilter = "";
            _instance.BuildEntries();
            Configuration.LogDebug($"Found {_instance._entries.Count} destination portals.");

            // Favorites strip when there is anything in it to show, full window otherwise. The strip has no
            // search box, so the auto-focus only applies to the full window - and only when it is asked for.
            //
            // It used to be unconditional, which meant the window took the keyboard the instant it appeared.
            // Since the window opens as you walk up to a portal, the rest of the run-up went into the filter
            // as "wwwww" instead of into moving the player. Off by default now; see FocusSearchOnOpen.
            _instance._slim = Configuration.openFavoritesView.Value && _instance._entries.Exists(e => e.Fav);
            _instance._focusSearchPending = !_instance._slim &&
                                            Configuration.focusSearchOnOpen != null &&
                                            Configuration.focusSearchOnOpen.Value;

            if (Minimap.instance != null)
            {
                Configuration.LogDebug("Opening Large Minimap.");
                Minimap.instance.SetMapMode(Minimap.MapMode.Large);
            }

            // Rule 10: one window at a time. Reached from the configuration window's Save/Cancel too.
            _instance._pinWin.Closing();
            _instance._configWin.Closing();
            _instance._iconWin.Closing();
            _instance._destWin.Open(DestinationWidth(), DestinationDesignHeight(), DestinationDefaultSpot);

            _instance.AddMapPins();
        }

        public static void ShowConfigUI(TeleportWorld targetPortal)
        {
            Configuration.LogDebug("PortalUIManager.ShowConfigUI called.");
            if (_instance == null) Init();

            ZNetView nview = targetPortal != null ? targetPortal.GetComponent<ZNetView>() : null;
            if (nview == null || !nview.IsValid())
            {
                Configuration.LogDebug("ShowConfigUI called for a portal with no valid ZNetView. Ignoring.");
                return;
            }

            // Reachable from the destination window's "Name & PIN" button as well as from Interact, so the
            // select-mode state has to be torn down here rather than assumed absent. The map pins matter
            // most: they are added to the shared Minimap pin list, so leaving them behind would strand them
            // on the small minimap for as long as the configuration window is up.
            _instance.StopDetailFetch();
            _instance.ClearMapPins();
            _instance.ClearPreview();
            _instance._selected = null;
            _instance._previewExpanded = false;
            _instance._showPinPrompt = false;
            _instance._pinInput = "";
            _instance._focusSearchPending = false;
            _instance._pinTarget = null;
            _instance._pinModalInput = "";

            // Where to go when this window closes. Reached from the destination window's Configure button,
            // it should hand you back to the list you were reading - closing out entirely meant walking
            // away from the gate and back again just to see the change you had made.
            _instance._returnToSelect = _instance._isVisible && !_instance._isConfigMode;

            CurrentSourcePortal = targetPortal;
            _instance._isConfigMode = true;
            _instance._isVisible = true;

            ZDO zdo = nview.GetZDO();
            _instance._configName = zdo.GetString(ZDOVars.s_tag);
            _instance._configPin = zdo.GetString("PortalPIN");
            _instance._configHasPin = !string.IsNullOrEmpty(_instance._configPin);
            _instance._configIcon = zdo.GetString(TortalPinIcon.ZdoKey) ?? "";
            _instance._configFavorite = Favorites.IsFavorite(zdo.GetPosition());
            _instance._configAccess = PortalAccess.Read(zdo);
            _instance._configGuildId = zdo.GetInt(PortalAccess.GuildIdKey, 0);
            _instance._configGuildName = zdo.GetString(PortalAccess.GuildNameKey) ?? "";
            _instance._iconPulloutOpen = false;
            _instance._iconScroll = Vector2.zero;

            // Rule 10: one window at a time.
            _instance._destWin.Closing();
            _instance._pinWin.Closing();
            _instance._configWin.Open(ConfigWindowWidth(), GiltFrameTheme.S(560f), null, TortalText.L("tortal_cfg_title"));

            if (Minimap.instance != null) Minimap.instance.SetMapMode(Minimap.MapMode.None);
        }

        public static void HideUI()
        {
            Configuration.LogDebug("PortalUIManager.HideUI called.");
            if (_instance != null)
            {
                // Rule 3: a spot dragged but not yet written is kept as the window goes.
                _instance._destWin.Closing();
                _instance._pinWin.Closing();
                _instance._configWin.Closing();
                _instance._iconWin.Closing();
                _instance._queued = null;

                _instance._isVisible = false;
                _instance._isConfigMode = false;
                _instance._iconPulloutOpen = false;
                _instance._selected = null;
                _instance._showPinPrompt = false;
                _instance._pinInput = "";
                _instance._previewExpanded = false;
                _instance._focusSearchPending = false;
                _instance._pinTarget = null;
                _instance._pinModalInput = "";
                _instance._focusPinModalPending = false;
                _instance.StopDetailFetch();
                _instance.ClearMapPins();
                _instance.ClearPreview();

                // The window is done with the map, so the permanent markers come back.
                PortalMapPins.Resume();

                // Hand the keyboard straight back rather than waiting for the next OnGUI, so the player is
                // never left standing still for a frame after the window closes.
                _fieldFocused = false;
                _instance._releaseFocus = true;
            }

            CurrentSourcePortal = null;
            if (Minimap.instance != null && Minimap.instance.m_mode == Minimap.MapMode.Large)
            {
                Configuration.LogDebug("Closing Large Minimap.");
                Minimap.instance.SetMapMode(Minimap.MapMode.None);
            }
        }

        // ---- data ------------------------------------------------------------------------------------------

        // The portal being stood at: marked on the map, never listed as somewhere to go. Kept out of
        // _entries entirely so nothing that walks the destination list can ever select or travel to it.
        private PortalEntry _sourceEntry;

        private void BuildEntries()
        {
            _entries.Clear();
            _selected = null;
            _showPinPrompt = false;
            _pinInput = "";
            _previewExpanded = false;
            StopDetailFetch();
            ClearPreview();

            ZDOID sourceId = ZDOID.None;
            if (CurrentSourcePortal != null)
            {
                ZNetView nview = CurrentSourcePortal.GetComponent<ZNetView>();
                if (nview != null && nview.IsValid()) sourceId = nview.GetZDO().m_uid;
            }

            Vector3 origin = Player.m_localPlayer != null ? Player.m_localPlayer.transform.position : Vector3.zero;

            _sourceEntry = null;

            foreach (PortalRegistry.Entry src in PortalRegistry.GetEntries())
            {
                // Portal names and owners are the players' own words: never translated. Only the stand-ins are.
                string tag = Sanitise(src.Tag);
                if (string.IsNullOrEmpty(tag)) tag = TortalText.L("tortal_ui_unnamed");
                string creator = Sanitise(src.Creator);
                if (string.IsNullOrEmpty(creator)) creator = TortalText.L("tortal_ui_unknown");

                Vector3 pos = src.Pos;

                PortalEntry e = new PortalEntry
                {
                    Id = src.Id,
                    Tag = tag,
                    Creator = creator,
                    Pos = pos,
                    Rot = src.Rot,
                    Biome = WorldGenerator.instance != null ? WorldGenerator.instance.GetBiome(pos) : Heightmap.Biome.None,
                    Distance = Vector3.Distance(origin, pos),
                    Locked = src.Locked,
                    Fav = Favorites.IsFavorite(pos),
                    Icon = src.Icon,
                    Concealed = src.Concealed,
                    Access = src.Access,
                    GuildName = src.GuildName ?? ""
                };

                // 1.7.0: a portal this player may not use is not a destination for them, nor a marker (PortalAccess).
                if (src.Id != sourceId && !PortalRegistry.LocalMay(src)) continue;

                e.SearchKey = tag.ToLowerInvariant();
                e.Label = BuildLabel(e);

                // The gate you are standing at is deliberately not a destination - you cannot travel to where
                // you already are - but it still belongs ON THE MAP. Leaving it off meant the one portal you
                // had just given an icon to was the one portal that never showed it, which read exactly like
                // the icon not working. Held aside rather than listed, so it is drawn and never selectable.
                if (src.Id == sourceId)
                {
                    e.IsSource = true;
                    e.Tag = TortalText.L("tortal_ui_here", tag);
                    // Read straight off the portal in front of us rather than out of the index, so an icon
                    // set moments ago shows immediately instead of waiting on the server's next publish.
                    e.Icon = LiveIconOf(CurrentSourcePortal) ?? src.Icon;
                    _sourceEntry = e;
                    continue;
                }

                _entries.Add(e);
            }

            SortEntries();
            _labelsRevision = TortalText.Revision;
        }

        // [FOUND] on a concealed gate: it reached this list through the player's own discovery rather than the server's
        // index, and that is worth saying on the row - it is the one destination nobody else on the server can
        // necessarily see. The bracketed words and the second line are the player's language; the name is not.
        private static string BuildLabel(PortalEntry e)
        {
            return $"<b>{e.Tag}</b>{(e.Locked ? $"   <color={GiltFrameTheme.HexLocked}>[{TortalText.L("tortal_ui_tag_locked")}]</color>" : "")}" +
                   (e.Concealed ? $"   <color={GiltFrameTheme.HexMuted}>[{TortalText.L("tortal_ui_tag_found")}]</color>" : "") +
                   $"\n<size={RowSubSize()}><color={GiltFrameTheme.HexMuted}>{TortalText.Biome(e.Biome)}   ·   " +
                   $"{TortalText.L("tortal_ui_distance_m", Mathf.RoundToInt(e.Distance))}   ·   {e.Creator}</color></size>";
        }

        // The row's second line, a little under the row's own size whatever UIFontSizeDelta says.
        private static int RowSubSize() => Mathf.Max(11, (GiltFrameTheme.Row != null ? GiltFrameTheme.Row.fontSize : 14) - 4);

        // The language or the text size changed under an open window (or the rows were built before the theme existed,
        // as they are on the first open): rebuild the rows' text, nothing else.
        private int _labelsFont = -1;

        private void RelabelIfStale()
        {
            int font = GiltFrameTheme.Row != null ? GiltFrameTheme.Row.fontSize : -1;
            if (_labelsRevision == TortalText.Revision && _labelsFont == font) return;
            _labelsRevision = TortalText.Revision;
            _labelsFont = font;
            foreach (PortalEntry e in _entries) e.Label = BuildLabel(e);
        }

        // Heights measured from the live font, never under the design size: a two-line row (name, then biome, distance,
        // owner) and the top row's buttons and field. Fixed design heights clipped the text at the default
        // UIFontSizeDelta of +6 (1.7.0 in-game test screenshots).
        private static int _rowHeightFont = -1;
        private static float _rowHeight, _topRowHeight;

        private static void MeasureRows()
        {
            int font = GiltFrameTheme.Row != null ? GiltFrameTheme.Row.fontSize : -1;
            if (font == _rowHeightFont) return;
            _rowHeightFont = font;
            _rowHeight = GiltFrameTheme.S(44f);
            _topRowHeight = GiltFrameTheme.S(26f);
            if (GiltFrameTheme.Row != null)
            {
                var sample = new GUIContent($"<b>Ág</b>\n<size={RowSubSize()}>Ág</size>");
                _rowHeight = Mathf.Max(_rowHeight, Mathf.Ceil(GiltFrameTheme.Row.CalcHeight(sample, 400f)) + 4f);
            }
            if (GiltFrameTheme.Button != null)
                _topRowHeight = Mathf.Max(_topRowHeight, Mathf.Ceil(GiltFrameTheme.Button.CalcSize(new GUIContent("Ág")).y));
            if (GiltFrameTheme.Field != null)
                _topRowHeight = Mathf.Max(_topRowHeight, Mathf.Ceil(GiltFrameTheme.Field.CalcSize(new GUIContent("Ág")).y));
        }

        internal static float RowHeight() { MeasureRows(); return _rowHeight; }

        internal static float TopRowH() { MeasureRows(); return _topRowHeight; }

        // The icon currently written on a portal's own ZDO, or null when it cannot be read. Only used for
        // the portal being stood at, which is the one case where this client has the ZDO to hand.
        private static string LiveIconOf(TeleportWorld portal)
        {
            try
            {
                if (portal == null) return null;
                ZNetView nview = portal.GetComponent<ZNetView>();
                if (nview == null || !nview.IsValid()) return null;
                return nview.GetZDO().GetString(TortalPinIcon.ZdoKey) ?? "";
            }
            catch
            {
                return null;
            }
        }

        // Favorites first, then alphabetical - one order shared by the full list and the strip, so a portal
        // never appears to move when the window changes shape.
        private void SortEntries()
        {
            _entries.Sort((a, b) => a.Fav != b.Fav
                ? (a.Fav ? -1 : 1)
                : string.Compare(a.Tag, b.Tag, StringComparison.OrdinalIgnoreCase));
        }

        // Portal tags are player-entered, and every label we build is rich text. An unescaped '<' would eat
        // the rest of the row.
        private static string Sanitise(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return s.Replace('<', '(').Replace('>', ')');
        }

        // Biome names: TortalText.Biome (the game's own word in the player's language since 1.7.0).

        // ---- drawing ---------------------------------------------------------------------------------------

        private void OnGUI()
        {
            // Rules 10b and 11: whatever a window's controls asked for last pass happens now, before anything is drawn,
            // on whatever event this is.
            if (_queued != null)
            {
                Action run = _queued;
                _queued = null;
                try { run(); }
                catch (Exception ex) { Plugin.Log.LogError($"TortalPortal: a window action failed (non-fatal). Reason: {ex}"); }
            }

            if (_releaseFocus)
            {
                _releaseFocus = false;
                _fieldFocused = false;
                GUI.FocusControl(null);
                GUIUtility.keyboardControl = 0;
            }

            if (!_isVisible) return;

            // Logging out does NOT destroy this object - it is DontDestroyOnLoad, so it survives the world
            // unload on purpose - and nothing was closing the window on the way out. It carried straight
            // through to the start screen and sat there drawing over the main menu, with no portal left to
            // close it and no way to dismiss it. Anything that ends the session ends the window.
            if (ZNet.instance == null || Player.m_localPlayer == null)
            {
                Configuration.LogDebug("World or player is gone; closing the portal window.");
                HideUI();
                return;
            }

            EnsureTheme();
            RelabelIfStale();

            // Esc closes (rule 6), one thing at a time: the PIN window goes back to the map, the configuration window
            // cancels, the full-size picture goes back to the list, and the destination window closes. The pause menu
            // does not open on the same press (WindowInputPatch, rule 8b).
            Event cur = Event.current;
            if (cur != null && cur.type == EventType.KeyDown && cur.keyCode == KeyCode.Escape)
            {
                cur.Use();
                ClosedByEscFrame = Time.frameCount;
                if (_pinTarget != null) ClosePinModal();
                else if (_isConfigMode) CloseConfig();
                else if (_previewExpanded) { _previewExpanded = false; _releaseFocus = true; }
                else HideUI();
                return;
            }

            // Auto-close if the map is closed, but only while picking a destination - the config window and
            // the PIN modal deliberately close the map themselves and must survive doing so.
            if (!_isConfigMode && _pinTarget == null &&
                Minimap.instance != null && Minimap.instance.m_mode != Minimap.MapMode.Large)
            {
                HideUI();
                return;
            }

            if (_pinTarget != null) DrawPinModal();
            else if (_isConfigMode) DrawConfigUI();
            else if (_previewExpanded && _selected != null) DrawExpandedPreview();
            else DrawDestinationWindow();

            // Whichever of our fields currently holds the keyboard, if any. While one does, this mod holds
            // the keyboard outright and Valheim's own Use key is suppressed with it - so anything that used
            // to be reached by pressing E at an open window needs its own on-screen control instead; see the
            // "Configure" button. With FocusSearchOnOpen off (the default) nothing is
            // focused until the player clicks a field, so walking about with the window up steers the player.
            string focused = GUI.GetNameOfFocusedControl();
            _fieldFocused = focused == SearchFieldName || focused == PinFieldName ||
                            focused == ConfigNameFieldName || focused == ConfigPinFieldName ||
                            focused == PinModalFieldName;
        }

        // Rules 9 and 12, checked every frame rather than only when something draws: a vanilla menu that takes the
        // cursor (inventory, pause menu) closes every window of ours at once, and so does losing what the window is
        // about - the portal destroyed or unloaded, the player dead or in a cutscene. Walking out of reach is the
        // portal's own update (PortalBehaviorPatch). The large map belongs to the destination window (it opens it),
        // so only the windows that closed the map treat it as a vanilla menu.
        private void Update()
        {
            if (!_isVisible) return;
            try
            {
                Player p = Player.m_localPlayer;
                // Minimap.IsOpen() stays true for two frames after the large map closes, and these two windows close
                // the map themselves as they open: read the map's mode as it is now (found by the 1.7.0 in-game test).
                bool vanillaMenu = InventoryGui.IsVisible() || Menu.IsActive() ||
                                   ((_isConfigMode || _pinTarget != null) &&
                                    Minimap.instance != null && Minimap.instance.m_mode == Minimap.MapMode.Large);
                bool targetGone = CurrentSourcePortal == null || p == null || p.IsDead() || p.InCutscene();
                if (vanillaMenu || targetGone)
                {
                    Configuration.LogDebug(vanillaMenu ? "A vanilla menu opened; closing the portal window." : "The portal or the player is gone; closing the portal window.");
                    HideUI();
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"TortalPortal: the window's close check failed (non-fatal): {ex.Message}");
            }
        }

        private static void EnsureTheme()
        {
            Color gold = Configuration.uiGoldColour != null ? Configuration.uiGoldColour.Value : new Color(0.80f, 0.62f, 0.26f, 1f);
            float scale = Configuration.uiTextScale != null ? Configuration.uiTextScale.Value : 1f;
            int delta = Configuration.uiFontSizeDelta != null ? Configuration.uiFontSizeDelta.Value : 0;
            GiltFrameTheme.EnsureBuilt(gold, scale, delta);
        }

        // ---- the destination window's shape ------------------------------------------------------------------------

        // Three shapes: the slim favorites strip, the full window, and the full window without its picture column when
        // previews are off. Grows with the text scale, never wider or taller than the screen.
        private static float DestinationWidth()
        {
            bool slim = _instance != null && _instance._slim;
            if (slim) return SlimWidth();
            float wDesign = Configuration.showPreviews != null && !Configuration.showPreviews.Value ? 640f : 860f;
            return Mathf.Min(Screen.width, GiltFrameTheme.S(wDesign));
        }

        // Rule 13: the strip widens past its design width when its header ("Click to travel") is longer in this language.
        internal static float SlimWidth()
        {
            float w = GiltFrameTheme.S(380f);
            if (GiltFrameTheme.Header != null)
            {
                float need = GiltFrameTheme.Header.CalcSize(new GUIContent(TortalText.L("tortal_ui_click_to_travel"))).x +
                             GiltFrameTheme.S(34f) + 8f + 2f * (GiltFrameTheme.Band + GiltFrameTheme.Pad) + 4f;
                w = Mathf.Max(w, Mathf.Ceil(need));
            }
            // ...and its footer ("Esc closes · drag by any empty part to move"), which ran past both edges of the
            // 380-wide strip at the default text size (1.7.0 in-game test screenshot).
            if (GiltFrameTheme.Footer != null)
            {
                float need = GiltFrameTheme.Footer.CalcSize(new GUIContent(TortalText.L("tortal_ui_footer"))).x +
                             2f * (GiltFrameTheme.Band + GiltFrameTheme.Pad) + 8f;
                w = Mathf.Max(w, Mathf.Ceil(need));
            }
            return Mathf.Min(Screen.width, w);
        }

        private static float DestinationDesignHeight()
        {
            bool slim = _instance != null && _instance._slim;
            return GiltFrameTheme.S(slim ? 560f : 680f);
        }

        // -1 in the config: pinned left so the large map, which we opened, stays readable on the right.
        private static Vector2 DestinationDefaultSpot(float w, float h)
        {
            float x = Mathf.Max(20f, Mathf.Min(52f, Screen.width - w - 20f));
            return new Vector2(x, Mathf.Round((Screen.height - h) * 0.5f));
        }

        // Shared so the map-centring maths and the map-input blocking know exactly how much of the screen the window is
        // covering, rather than guessing at it. The live rect once the window has been drawn (it can be dragged now),
        // the default spot before that.
        private static Rect SelectWindowRect()
        {
            if (_instance != null && _instance._destWin.OnScreen) return _instance._destWin.Rect;

            float w = DestinationWidth();
            float h = Mathf.Min(DestinationDesignHeight(), Mathf.Max(200f, Screen.height));
            Vector2 spot = DestinationDefaultSpot(w, h);
            return new Rect(spot.x, spot.y, w, h);
        }

        private void DrawDestinationWindow()
        {
            bool slim = _slim;
            float rowH = TopRowH();

            // The height the full layout needs: the search row, then the taller of a short list and the details column.
            float minBody;
            if (slim) minBody = rowH + 10f + RowHeight() * 2f + 8f;
            else
            {
                float bodyW = DestinationWidth() - 2f * (GiltFrameTheme.Band + GiltFrameTheme.Pad);
                float rightW = bodyW - Mathf.Round(bodyW * 0.54f) - 20f;
                minBody = rowH + 12f + Mathf.Max(GiltFrameTheme.S(150f), DetailsHeight(rightW));
            }

            if (_focusSearchPending) _destWin.Focus();

            _destWin.Draw(TortalText.L(slim ? "tortal_ui_favorites_title" : "tortal_ui_title"),
                          DestinationWidth(), DestinationDesignHeight(), minBody,
                          body: r => { if (slim) DrawSlimBody(r); else DrawSelectBody(r); },
                          buttons: DrawCloseRow,
                          buttonRowHeight: GiltFrameTheme.S(34f),
                          footer: TortalText.L("tortal_ui_footer"));
        }

        // Rule 6: the Close button at the bottom of the window, right-aligned, wide enough for the longest language.
        private void DrawCloseRow(Rect r)
        {
            string label = TortalText.L("tortal_ui_close");
            float w = TortalWindow.FitWidth(label, GiltFrameTheme.Button, GiltFrameTheme.S(110f));
            if (GUI.Button(new Rect(r.xMax - w, r.y, w, r.height), new GUIContent(label, TortalText.L("tortal_ui_close_tip")), GiltFrameTheme.Button))
                Queue(HideUI);
        }

        private void DrawSelectBody(Rect body)
        {
            const float gap = 20f;
            float leftW = Mathf.Round(body.width * 0.54f);
            Rect left = new Rect(body.x, body.y, leftW, body.height);
            Rect right = new Rect(left.xMax + gap, body.y, body.width - leftW - gap, body.height);

            // The search row, with the window's own buttons parked at the far right of it.
            float rowH = TopRowH();
            string searchLabel = TortalText.L("tortal_ui_search");
            float labelW = TortalWindow.FitWidth(searchLabel, GiltFrameTheme.Header, GiltFrameTheme.S(54f)) - 12f;
            Rect search = new Rect(left.x, left.y, left.width, rowH);
            GUI.Label(new Rect(search.x, search.y, labelW, search.height),
                      new GUIContent(searchLabel, TortalText.L("tortal_ui_search_tip")), GiltFrameTheme.Header);
            GUI.SetNextControlName(SearchFieldName);
            _searchFilter = GUI.TextField(new Rect(search.x + labelW + 4f, search.y, Mathf.Max(40f, search.width - labelW - 4f), search.height),
                                          _searchFilter, 32, GiltFrameTheme.Field);

            // Has to happen after the control exists, so it cannot be done in ShowUI.
            if (_focusSearchPending)
            {
                _focusSearchPending = false;
                GUI.FocusControl(SearchFieldName);
            }

            float buttonEdge = right.xMax;

            // The way in to this portal's own name and PIN, and the only one that works whatever the keyboard
            // is doing. Pressing E is unreliable by nature here: the moment any of our fields holds focus,
            // InputFocusPatch reports that to Chat.HasFocus, Valheim gates its Use key behind
            // Player.TakeInput(), and the keypress never reaches TeleportWorld.Interact at all. That is what
            // made the configuration window look like it needed several tries to open - whether it worked
            // came down to whether a field happened to be focused at that moment. This button never cares.
            if (SecurityPatch.CanConfigure(CurrentSourcePortal))
            {
                // "Name & PIN" until 1.3.0, which added the map-icon grid to the same window and left the
                // label describing two of its three jobs. Named for the window it opens instead.
                string configure = TortalText.L("tortal_ui_configure");
                float editW = TortalWindow.FitWidth(configure, GiltFrameTheme.Button, GiltFrameTheme.S(128f));
                buttonEdge -= editW;
                if (GUI.Button(new Rect(buttonEdge, search.y, editW, rowH),
                               new GUIContent(configure, TortalText.L("tortal_ui_configure_tip")), GiltFrameTheme.Button))
                {
                    TeleportWorld here = CurrentSourcePortal;
                    Queue(() => ShowConfigUI(here));
                }
                buttonEdge -= 8f;
            }

            // Back down to the favorites strip. Shown whenever there is a favorite to land on - collapsing
            // into an empty strip would just be a smaller window with nothing in it.
            if (_entries.Exists(e => e.Fav))
            {
                float favW = GiltFrameTheme.S(34f);
                if (GUI.Button(new Rect(buttonEdge - favW, search.y, favW, rowH),
                               new GUIContent("«", TortalText.L("tortal_ui_collapse_tip")), GiltFrameTheme.Button))
                {
                    Queue(() => { _slim = true; _releaseFocus = true; });
                }
            }

            Rect listRect = new Rect(left.x, search.yMax + 12f, left.width, left.height - search.height - 12f);
            GiltFrameTheme.DrawInset(listRect);
            DrawPortalList(listRect);

            Rect detail = new Rect(right.x, search.yMax + 12f, right.width, right.height - search.height - 12f);
            DrawDetails(detail);
        }

        // The quick launcher: a slender strip of nothing but favorites, one click to travel. Everything else
        // - search, details, previews, PINs - lives behind the expand arrow in the full window.
        private void DrawSlimBody(Rect body)
        {
            float rowH = TopRowH();

            float arrowW = GiltFrameTheme.S(34f);
            if (GUI.Button(new Rect(body.xMax - arrowW, body.y, arrowW, rowH),
                           new GUIContent("»", TortalText.L("tortal_ui_expand_tip")), GiltFrameTheme.Button))
            {
                Queue(() => { _slim = false; _focusSearchPending = Configuration.focusSearchOnOpen != null && Configuration.focusSearchOnOpen.Value; });
            }
            GUI.Label(new Rect(body.x, body.y, body.width - arrowW - 8f, rowH), TortalText.L("tortal_ui_click_to_travel"), GiltFrameTheme.Header);

            Rect listRect = new Rect(body.x, body.y + rowH + 10f, body.width, body.height - rowH - 10f);
            GiltFrameTheme.DrawInset(listRect);

            GUILayout.BeginArea(new Rect(listRect.x + 4f, listRect.y + 4f, listRect.width - 8f, listRect.height - 8f));
            _scrollPos = GUILayout.BeginScrollView(_scrollPos);

            string tip = TortalText.L("tortal_ui_slim_row_tip");
            int shown = 0;
            foreach (PortalEntry e in _entries)
            {
                if (!e.Fav) continue;
                shown++;

                Rect row = GUILayoutUtility.GetRect(GUIContent.none, GiltFrameTheme.Row,
                                                    GUILayout.ExpandWidth(true), GUILayout.Height(RowHeight()));
                if (GUI.Button(row, new GUIContent(e.Label, tip), GiltFrameTheme.Row))
                {
                    // Can tear the window down (teleport) or swap it (PIN window): queued, so this pass ends whole.
                    PortalEntry go = e;
                    Queue(() => GoOrPrompt(go));
                }
            }

            if (shown == 0)
            {
                GUILayout.Space(24f);
                GUILayout.Label(TortalText.L("tortal_ui_no_favorites"), WrapNote);
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        private void DrawPortalList(Rect area)
        {
            GUILayout.BeginArea(new Rect(area.x + 4f, area.y + 4f, area.width - 8f, area.height - 8f));
            _scrollPos = GUILayout.BeginScrollView(_scrollPos);

            string filter = _searchFilter == null ? "" : _searchFilter.ToLowerInvariant();
            int shown = 0;
            string rowTip = TortalText.L("tortal_ui_row_tip");
            string heartTip = TortalText.L("tortal_ui_heart_tip");

            foreach (PortalEntry e in _entries)
            {
                if (filter.Length > 0 && e.SearchKey.IndexOf(filter, StringComparison.Ordinal) < 0) continue;
                shown++;

                Rect row = GUILayoutUtility.GetRect(GUIContent.none, GiltFrameTheme.Row,
                                                    GUILayout.ExpandWidth(true), GUILayout.Height(RowHeight()));

                // Painted under the row rather than through the style, so the selection survives hover.
                if (_selected == e) GiltFrameTheme.DrawSelection(row);

                // The favorite mark gets its own strip of the row. IMGUI fires EVERY control under a click,
                // so the star cannot be laid over the row button - the two rects must not overlap.
                float starW = GiltFrameTheme.S(30f);
                Rect rowRect = new Rect(row.x, row.y, row.width - starW, row.height);
                Rect starRect = new Rect(row.xMax - starW, row.y, starW, row.height);

                if (GUI.Button(rowRect, new GUIContent(e.Label, rowTip), GiltFrameTheme.Row))
                {
                    PortalEntry pick = e;
                    Queue(() => Select(pick));
                }

                float d = GiltFrameTheme.S(14f);
                Rect mark = new Rect(starRect.center.x - d * 0.5f, starRect.center.y - d * 0.5f, d, d);
                if (GUI.Button(starRect, new GUIContent("", heartTip), GUIStyle.none))
                {
                    // Re-sorting changes the order of the GUILayout rows, so it waits for the queue (rule 11).
                    PortalEntry star = e;
                    Queue(() =>
                    {
                        Favorites.Toggle(star.Pos);
                        star.Fav = !star.Fav;
                        SortEntries();
                    });
                }
                GiltFrameTheme.DrawHeartMark(mark, e.Fav);
            }

            if (shown == 0)
            {
                GUILayout.Space(24f);
                GUILayout.Label(_entries.Count > 0 ? TortalText.L("tortal_ui_no_match")
                                : PortalRegistry.GetEntries().Count > 0 ? TortalText.L("tortal_ui_only_portal")
                                : TortalText.L("tortal_ui_waiting_list"),
                                WrapNote);
            }

            GUILayout.EndScrollView();
            GUILayout.EndArea();
        }

        // recentreMap: false when the selection came from a click on the map itself.
        //
        // Recentring is right for a click in the LIST - the map swings round to show you where that portal
        // is. It is wrong for a click on the map, because it drags the marker out from under the cursor: the
        // first click selected and recentred, so the second click of click-n-go landed on empty map somewhere
        // else entirely and never reached the portal. That is what broke travelling by marker.
        private void Select(PortalEntry e, bool recentreMap = true)
        {
            _selected = e;
            _showPinPrompt = e.Locked && !Configuration.IsAdmin();
            _pinInput = "";
            _previewExpanded = false;
            ClearPreview();

            StopDetailFetch();
            e.Details = DetailState.Pending;
            _detailFetch = StartCoroutine(ResolveDetails(e));

            HighlightPin(e);
            if (recentreMap) ShowPointClearOfWindow(e.Pos);
        }

        // ---- map ---------------------------------------------------------------------------------------

        // Centring the map on the chosen portal put it squarely behind this window, which is pinned to the
        // left half of the screen. Shifting the centre west by half the window's width lands the selection
        // in the middle of the strip of map the player can actually see.
        //
        // Computed from the map's own zoom and image aspect rather than a fudge factor, so it stays correct
        // at any resolution, UI scale or zoom level.
        private static void ShowPointClearOfWindow(Vector3 point)
        {
            Minimap map = Minimap.instance;
            if (map == null) return;

            float shift = 0f;
            try
            {
                RectTransform image = map.m_mapImageLarge != null ? map.m_mapImageLarge.transform as RectTransform : null;
                if (image != null && Screen.width > 0 && image.rect.height > 0f)
                {
                    // How much world the large map spans from screen edge to screen edge.
                    float aspect = image.rect.width / image.rect.height;
                    float worldWidth = map.m_largeZoom * aspect * map.m_textureSize * map.m_pixelSize;

                    shift = (FreeCentreFraction() - 0.5f) * worldWidth;
                }
            }
            catch (Exception ex)
            {
                // Falling through with shift 0 just centres it the old way - worth having the map at all.
                shift = 0f;
                Plugin.Log.LogError($"TortalPortal: could not offset the map for the window (non-fatal). Reason: {ex}");
            }

            map.ShowPointOnMap(new Vector3(point.x - shift, point.y, point.z));
        }

        // Middle of whatever the destination window is NOT covering, as a 0-1 fraction of the screen width.
        // The map centres on it and the centre message moves to it, so "the part you can actually see" is one
        // number in one place rather than two that can drift apart.
        private static float FreeCentreFraction()
        {
            if (Screen.width <= 0) return 0.5f;

            // The window can be dragged to either side since 1.7.0: the free strip is whichever side of it is wider.
            Rect win = SelectWindowRect();
            float leftFree = Mathf.Max(0f, win.x);
            float rightFree = Mathf.Max(0f, Screen.width - win.xMax);
            float centre = rightFree >= leftFree ? (win.xMax + Screen.width) * 0.5f : win.x * 0.5f;
            return Mathf.Clamp01(centre / Screen.width);
        }

        // How far, in screen pixels, Valheim's centre message has to move to clear the destination window.
        // Zero when there is nothing to clear, which is the signal to put it back where vanilla had it.
        //
        // Deliberately only the destination window. The configuration window is centred and narrow, and the
        // one message it raises fires as it closes, so there is nothing to dodge.
        public static float CentreMessageOffset()
        {
            if (_instance == null || !_instance._isVisible || IsModalOpen()) return 0f;
            if (Screen.width <= 0) return 0f;
            return (FreeCentreFraction() - 0.5f) * Screen.width;
        }

        // Vanilla marks nothing on the map for a portal, so a list of names was the only clue where any of
        // them actually were. These are transient - never saved, and removed the moment the window closes -
        // so they cannot silt up somebody's pin list.
        // Everything that gets a marker: every destination, plus the gate underfoot. Selection, travel and
        // the destination list all read _entries directly and so are untouched by the extra one.
        private IEnumerable<PortalEntry> MarkableEntries()
        {
            foreach (PortalEntry e in _entries) yield return e;
            if (_sourceEntry != null) yield return _sourceEntry;
        }

        private void AddMapPins()
        {
            ClearMapPins();

            // The window's markers and the persistent ones cover the same portals, so the persistent set
            // stands down for as long as this window is up. HideUI hands the map back.
            PortalMapPins.Suspend();

            if (!Configuration.showPortalPinsOnMap.Value || Minimap.instance == null) return;

            try
            {
                PortalPinIcon chosen = Configuration.portalPinIcon.Value;
                bool vanillaIcon = (int)chosen < 100;

                // Our own pins ride on a vanilla pin type and then have their sprite swapped: AddPin stamps
                // m_icon from the type, and the map's UI element reads pin.m_icon when it is built - so a
                // swap made here, before the next pin update, is all it takes.
                Minimap.PinType fallbackType = vanillaIcon ? (Minimap.PinType)(int)chosen : Minimap.PinType.Icon4;
                Sprite fallbackSprite = vanillaIcon ? null : TortalPinIcon.Get(chosen);

                foreach (PortalEntry e in MarkableEntries())
                {
                    // A portal's own icon wins, and quietly loses to the player's setting when this client
                    // cannot draw it yet - somebody marking their gates with icons this player does not have
                    // should not blank the map, and an icon still arriving from the server should not either.
                    Sprite own = TortalPinIcon.GetByName(e.Icon);
                    Sprite sprite = own ?? fallbackSprite;
                    Minimap.PinType type = own != null ? Minimap.PinType.Icon4 : fallbackType;

                    e.MapPin = Minimap.instance.AddPin(e.Pos, type, e.Tag, false, false);
                    if (e.MapPin != null)
                    {
                        if (sprite != null) e.MapPin.m_icon = sprite;
                        _pins.Add(e.MapPin);
                    }
                }

                _styledRevision = TortalPinLibrary.Revision;
                Configuration.LogDebug($"Marked {_pins.Count} portals on the map.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: could not mark portals on the map (non-fatal). Reason: {ex}");
            }
        }

        // The other half of the revision check in StyleMapPins. A marker built while its picture was still
        // coming down from the server keeps drawing the fallback until something re-resolves it, and the map
        // may well be open the whole time. Nothing is added or removed here - only m_icon is repointed - so
        // the marker set, the labels and the player's selection all survive untouched.
        private void RefreshPinIcons()
        {
            try
            {
                if (Minimap.instance == null) return;

                PortalPinIcon chosen = Configuration.portalPinIcon.Value;
                bool vanillaIcon = (int)chosen < 100;
                Sprite fallbackSprite = vanillaIcon ? null : TortalPinIcon.Get(chosen);

                bool changed = false;
                foreach (PortalEntry e in MarkableEntries())
                {
                    if (e.MapPin == null) continue;

                    Sprite own = TortalPinIcon.GetByName(e.Icon);
                    Sprite sprite = own ?? fallbackSprite;
                    if (sprite == null || e.MapPin.m_icon == sprite) continue;

                    e.MapPin.m_icon = sprite;

                    // Vanilla reads m_icon EXACTLY ONCE - inside the "element does not exist yet" branch of
                    // Minimap.UpdatePins, where it does `m_iconElement.sprite = m_icon`. For a marker that
                    // has already been drawn, assigning m_icon on its own is silently ignored no matter how
                    // many pin updates are requested, because the element is still there and that branch
                    // never runs again. So the live element is repointed here as well: m_icon for whenever
                    // the marker is next rebuilt, the sprite for the one on screen right now.
                    if (e.MapPin.m_iconElement != null) e.MapPin.m_iconElement.sprite = sprite;
                    changed = true;
                }

                // Only for markers that have no element yet - scrolled off screen, or added since the last
                // pass. The ones on screen were just updated directly above.
                if (changed) Minimap.instance.m_pinUpdateRequired = true;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: refreshing the map marker icons failed (non-fatal). Reason: {ex}");
            }
        }

        private void ClearMapPins()
        {
            if (_pins.Count == 0) return;

            try
            {
                if (Minimap.instance != null)
                {
                    foreach (Minimap.PinData pin in _pins) Minimap.instance.RemovePin(pin);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: could not clear the portal map markers (non-fatal). Reason: {ex}");
            }

            _pins.Clear();
            foreach (PortalEntry e in _entries) e.MapPin = null;
        }

        // How the chosen destination is picked out from everything else on the map: 30% larger and red,
        // while every other portal marker stays exactly the size and colour of a normal pin.
        private const float SelectedPinScale = 1.3f;
        private static readonly Color SelectedPinColour = new Color(1f, 0.24f, 0.20f, 1f);

        // Nothing is applied here - all this does is ask the map to redraw its pins, which is what gets
        // StyleMapPins called. Selection can change while the map is sitting perfectly still, and Minimap
        // only runs UpdatePins when this flag is set, so without it the highlight would not appear until the
        // player happened to drag or zoom.
        private void HighlightPin(PortalEntry selected)
        {
            if (Minimap.instance != null) Minimap.instance.m_pinUpdateRequired = true;
        }

        // Called from a postfix on Minimap.UpdatePins, which is the only place this can work from.
        //
        // Size used to be vanilla's m_doubleSize, and that is what made some markers look bigger than
        // others: it is a boolean, so the only sizes on offer were "normal" and "twice as big", and the
        // selected one took the second. localScale is the lever instead - Minimap reads and writes
        // sizeDelta but never touches localScale, so nothing fights us for it and any factor is available.
        //
        // Colour has to be re-applied here rather than set once, because UpdatePins assigns
        // m_iconElement.color unconditionally on every run. Running after it is what makes the red stick;
        // it also means unselected markers need no reset, since vanilla has just painted them itself.
        private static int _styledRevision = -1;

        public static void StyleMapPins()
        {
            if (_instance == null || _instance._pins.Count == 0) return;

            // An icon that arrived from the server since the map was opened, or a catalogue that changed
            // under us, means a marker currently drawing the player's fallback now has its real picture on
            // disk. Re-resolving is only done when that has actually happened - the common case is one
            // integer compare per pass.
            if (_styledRevision != TortalPinLibrary.Revision)
            {
                _styledRevision = TortalPinLibrary.Revision;
                _instance.RefreshPinIcons();
            }

            Minimap.PinData selected = _instance._selected != null ? _instance._selected.MapPin : null;

            foreach (Minimap.PinData pin in _instance._pins)
            {
                if (pin == null) continue;
                bool isSelected = pin == selected;

                if (pin.m_uiElement != null)
                {
                    // Markers are destroyed and rebuilt as they scroll on and off screen, so a fresh element
                    // arrives at scale 1 - which is why every pin is set every pass and not just the
                    // selected one.
                    Vector3 wanted = isSelected
                        ? new Vector3(SelectedPinScale, SelectedPinScale, 1f)
                        : Vector3.one;
                    if (pin.m_uiElement.localScale != wanted) pin.m_uiElement.localScale = wanted;
                }

                // Vanilla sizes every marker as a SQUARE - m_pinSizeLarge on both axes - because every icon it
                // ships is square, so nothing ever needed this flag. A custom PNG has no such guarantee, and
                // without this a wide image is stretched to fill the square instead of fitting inside it.
                // Set on every pin every pass for the same reason the scale is: the element is rebuilt from
                // the prefab whenever the marker scrolls back into view.
                if (pin.m_iconElement != null && !pin.m_iconElement.preserveAspect)
                {
                    pin.m_iconElement.preserveAspect = true;
                }

                if (!isSelected) continue;

                // Alpha is left as vanilla set it - it carries the shared-map fade, and overwriting it would
                // make the selected marker punch through a map region the player has not actually explored.
                if (pin.m_iconElement != null)
                {
                    Color c = pin.m_iconElement.color;
                    pin.m_iconElement.color = new Color(SelectedPinColour.r, SelectedPinColour.g, SelectedPinColour.b, c.a);
                }
                if (pin.m_NamePinData != null && pin.m_NamePinData.PinNameText != null)
                {
                    Color c = pin.m_NamePinData.PinNameText.color;
                    pin.m_NamePinData.PinNameText.color = new Color(SelectedPinColour.r, SelectedPinColour.g, SelectedPinColour.b, c.a);
                }
            }
        }

        private void StopDetailFetch()
        {
            if (_detailFetch == null) return;
            StopCoroutine(_detailFetch);
            _detailFetch = null;
        }

        // The row only needs the index. The snapshot (tens of kilobytes) and the PIN live on the portal's own
        // ZDO, and a client will not be holding the ZDO of a gate on the far side of the map - so ask the
        // server for that one object and fill the panel in when it lands. On a host, or for a portal already
        // in range, it is there on the first look and this finishes in a frame.
        private IEnumerator ResolveDetails(PortalEntry e)
        {
            ZDO zdo = ZDOMan.instance != null ? ZDOMan.instance.GetZDO(e.Id) : null;

            if (zdo == null && ZDOMan.instance != null)
            {
                Configuration.LogDebug($"Requesting ZDO {e.Id} from the server for portal details.");
                ZDOMan.instance.RequestZDO(e.Id);

                float deadline = Time.realtimeSinceStartup + 6f;
                while (zdo == null && Time.realtimeSinceStartup < deadline)
                {
                    yield return new WaitForSeconds(0.1f);
                    zdo = ZDOMan.instance.GetZDO(e.Id);
                }
            }

            _detailFetch = null;
            if (_selected != e) yield break; // player moved on while we waited

            if (zdo == null)
            {
                e.Details = DetailState.Unavailable;
                Configuration.LogDebug($"ZDO {e.Id} never arrived; portal details unavailable.");
                yield break;
            }

            ApplyDetails(e, zdo);
        }

        // Extracted so the risky part can sit in a try/catch - C# forbids "yield return" inside a try block
        // with a catch clause.
        private void ApplyDetails(PortalEntry e, ZDO zdo)
        {
            try
            {
                e.Pin = zdo.GetString("PortalPIN");
                e.Locked = !string.IsNullOrEmpty(e.Pin);
                e.Details = DetailState.Resolved;
                _showPinPrompt = e.Locked && !Configuration.IsAdmin();
                LoadPreview(zdo);
            }
            catch (Exception ex)
            {
                e.Details = DetailState.Unavailable;
                Plugin.Log.LogError($"TortalPortal: reading portal details failed (non-fatal, travel still works). Reason: {ex}");
            }
        }

        // How tall the details column has to be for nothing in it to overlap: the picture (when shown) and its hint, the
        // name and rule, five stat rows, the PIN row and the Teleport button. The window scrolls under this (rule 5).
        private static float DetailsHeight(float width)
        {
            float h = DetailsHeightBelowPicture();
            if (Configuration.showPreviews == null || Configuration.showPreviews.Value)
                h += MinPictureHeight(width) + 4f + GiltFrameTheme.S(20f);
            return h;
        }

        // The picture is 16:9 of the column when there is room, and gives way (down to half that) before the column has to
        // scroll: at 1280 x 720 with the Access row (1.7.0) the full-size picture pushed Teleport under the fold.
        private static float MinPictureHeight(float width) => Mathf.Round(width * 9f / 16f * 0.5f);

        private static float DetailsHeightBelowPicture()
        {
            float h = 0f;
            h += GiltFrameTheme.S(28f) + GiltFrameTheme.S(14f);
            h += 6f * (GiltFrameTheme.S(20f) + 2f);
            h += GiltFrameTheme.S(26f) + 8f + GiltFrameTheme.S(44f) + 8f;
            return h;
        }

        private void DrawDetails(Rect area)
        {
            if (_selected == null)
            {
                GUI.Label(new Rect(area.x, area.y + area.height * 0.4f, area.width, GiltFrameTheme.S(60f)),
                          TortalText.L("tortal_ui_select_hint"), WrapNote);
                return;
            }

            PortalEntry e = _selected;
            float y = area.y;

            // The preview block only exists when the player wants pictures - with ShowDestinationPreviews
            // off the details start at the top and the whole window is narrower (see DestinationWidth).
            if (Configuration.showPreviews.Value)
            {
                // Preview, 16:9 when the column has room for it, in its own inset frame.
                float room = area.height - DetailsHeightBelowPicture() - 4f - GiltFrameTheme.S(20f);
                float picH = Mathf.Clamp(room, MinPictureHeight(area.width), Mathf.Round(area.width * 9f / 16f));
                Rect preview = new Rect(area.x, y, area.width, Mathf.Round(picH));
                GiltFrameTheme.DrawInset(preview);
                if (_previewTex != null)
                {
                    GUI.DrawTexture(new Rect(preview.x + 1f, preview.y + 1f, preview.width - 2f, preview.height - 2f),
                                    _previewTex, ScaleMode.ScaleAndCrop);
                }
                else
                {
                    GUI.Label(preview,
                              e.Details == DetailState.Pending ? TortalText.L("tortal_ui_reading") :
                              e.Details == DetailState.Unavailable ? TortalText.L("tortal_ui_unreachable") :
                              TortalText.L("tortal_ui_no_snapshot"),
                              WrapNote);
                }
                GiltFrameTheme.DrawOutline(preview, new Color(GiltFrameTheme.Gold.r, GiltFrameTheme.Gold.g, GiltFrameTheme.Gold.b, 0.8f), 1f);

                // Invisible until hovered, laid over the thumbnail: clicking it opens the shot full size. Queued: the
                // picture view replaces this window (rule 11).
                if (_previewTex != null &&
                    GUI.Button(preview, new GUIContent("", TortalText.L("tortal_ui_image_tip")), GiltFrameTheme.ImageButton))
                {
                    Queue(() => { if (_selected != null) _previewExpanded = true; });
                }
                y = preview.yMax + 4f;

                if (_previewTex != null)
                {
                    GUI.Label(new Rect(area.x, y, area.width, GiltFrameTheme.S(16f)),
                              TortalText.L("tortal_ui_image_hint"), GiltFrameTheme.Footer);
                }
                y += GiltFrameTheme.S(20f);
            }

            GUI.Label(new Rect(area.x, y, area.width, GiltFrameTheme.S(24f)), e.Tag, GiltFrameTheme.SubTitle);
            y += GiltFrameTheme.S(28f);
            GiltFrameTheme.DrawRule(new Rect(area.x, y, area.width, 1f));
            y += GiltFrameTheme.S(14f);

            y = StatRow(area, y, TortalText.L("tortal_ui_owner"), e.Creator);
            y = StatRow(area, y, TortalText.L("tortal_ui_biome"), TortalText.Biome(e.Biome));
            y = StatRow(area, y, TortalText.L("tortal_ui_distance"), TortalText.L("tortal_ui_distance_m", Mathf.RoundToInt(e.Distance)));
            y = StatRow(area, y, TortalText.L("tortal_ui_position"), $"{(int)e.Pos.x}, {(int)e.Pos.y}, {(int)e.Pos.z}");
            y = StatRow(area, y, TortalText.L("tortal_ui_status"), e.Locked
                ? $"<color={GiltFrameTheme.HexLocked}>{TortalText.L("tortal_ui_locked")}</color>"
                : $"<color={GiltFrameTheme.HexOpen}>{TortalText.L("tortal_ui_open")}</color>");
            StatRow(area, y, TortalText.L("tortal_ui_access"), PortalAccess.Describe(e.Access, e.GuildName));

            // The action block is pinned to the bottom of the column so it never moves between selections.
            float actionH = GiltFrameTheme.S(44f);
            Rect action = new Rect(area.x, area.yMax - actionH, area.width, actionH);

            if (_showPinPrompt)
            {
                float pinH = GiltFrameTheme.S(26f);
                string pinLabel = TortalText.L("tortal_ui_pin");
                float pinLabelW = TortalWindow.FitWidth(pinLabel, GiltFrameTheme.Header, GiltFrameTheme.S(40f)) - 12f;
                Rect pinRow = new Rect(area.x, action.y - pinH - 8f, area.width, pinH);
                GUI.Label(new Rect(pinRow.x, pinRow.y, pinLabelW, pinRow.height), pinLabel, GiltFrameTheme.Header);
                GUI.SetNextControlName(PinFieldName);
                _pinInput = GUI.PasswordField(new Rect(pinRow.x + pinLabelW + 4f, pinRow.y, pinRow.width - pinLabelW - 4f, pinRow.height),
                                              _pinInput, '*', 10, GiltFrameTheme.Field);

                if (GUI.Button(action, new GUIContent(TortalText.L("tortal_ui_unlock_teleport"), TortalText.L("tortal_ui_teleport_tip")), GiltFrameTheme.Primary))
                {
                    // The PIN rides on the portal's own ZDO, which for a distant gate has to come from the
                    // server first. Selecting the row asked for it; this only fires early.
                    if (e.Details != DetailState.Resolved)
                    {
                        Player.m_localPlayer.Message(MessageHud.MessageType.Center,
                            TortalText.L(e.Details == DetailState.Pending ? "tortal_msg_still_reading" : "tortal_msg_unreachable"));
                    }
                    else if (_pinInput == e.Pin) Queue(() => ExecuteTeleport(e));
                    else Player.m_localPlayer.Message(MessageHud.MessageType.Center, TortalText.L("tortal_msg_wrong_pin"));
                }
            }
            else if (GUI.Button(action, new GUIContent(TortalText.L("tortal_ui_teleport"), TortalText.L("tortal_ui_teleport_tip")), GiltFrameTheme.Primary))
            {
                Queue(() => ExecuteTeleport(e));
            }
        }

        private static float StatRow(Rect area, float y, string key, string value)
        {
            float keyW = Mathf.Min(area.width * 0.45f, TortalWindow.FitWidth(key, GiltFrameTheme.Key, GiltFrameTheme.S(84f)) - 12f);
            float lineH = GiltFrameTheme.S(20f);
            GUI.Label(new Rect(area.x, y, keyW, lineH), key, GiltFrameTheme.Key);
            GUI.Label(new Rect(area.x + keyW + 4f, y, area.width - keyW - 4f, lineH), value, GiltFrameTheme.Value);
            return y + lineH + 2f;
        }

        // The snapshot at full size, sized to the screen and framed like the rest of the mod.
        //
        // Nothing else is drawn while this is up, on purpose: IMGUI hit-tests every control whose rect contains
        // the cursor, so an overlay laid on top of the picker would let one click land on both. Suppressing the
        // picker entirely is the only reliable way to make a modal modal.
        //
        // Menus schema v2: a full-screen view rather than a window - it is sized to the screen, so there is no spot to
        // drag it to or remember (rules 2-4) and nothing to scroll (5). It holds the rest: Esc closes it, and so does a
        // left click, which the footer says (6); it is modal (8: the player stands still and the map ignores the wheel
        // and the clicks, see IsModalOpen and IsPointerOverWindow); a vanilla menu or the portal going closes it (9, 12);
        // every word is the player's language (13).
        private void DrawExpandedPreview()
        {
            // Arrow keys page through the album, matching the on-screen arrows.
            Event ev = Event.current;
            if (ev != null && ev.type == EventType.KeyDown)
            {
                if (ev.keyCode == KeyCode.LeftArrow) { ev.Use(); CyclePreview(-1); return; }
                if (ev.keyCode == KeyCode.RightArrow) { ev.Use(); CyclePreview(1); return; }
            }

            GiltFrameTheme.DrawFill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0f, 0f, 0f, 0.86f));

            // The live feed rides the album. Ticking on every drawn frame is what keeps it alive - any
            // way of leaving this screen stops the ticks and the feed shuts itself down within half a
            // second (see LivePreview's deadman). Until the destination has streamed in, live is null and
            // the stored photograph stands in.
            LivePreview.Tick(_selected.Id, _selected.Pos, _selected.Rot);
            Texture live = LivePreview.CurrentTexture(_selected.Id);

            // A snapshot still on its way from the server (mid-cycle) gets a 16:9 frame to arrive into.
            float aspect = live != null && live.height > 0
                ? live.width / (float)live.height
                : _previewTex != null && _previewTex.height > 0
                    ? _previewTex.width / (float)_previewTex.height
                    : 16f / 9f;
            float chromeW = 2f * (GiltFrameTheme.Band + GiltFrameTheme.Pad);
            float chromeH = 2f * GiltFrameTheme.Band + GiltFrameTheme.TitleHeight + GiltFrameTheme.FooterHeight;

            float availW = Mathf.Max(240f, Screen.width - 48f - chromeW);
            float availH = Mathf.Max(160f, Screen.height - 48f - chromeH);

            float imgW = availW, imgH = availW / aspect;
            if (imgH > availH) { imgH = availH; imgW = availH * aspect; }

            Rect win = new Rect(
                Mathf.Round((Screen.width - imgW - chromeW) * 0.5f),
                Mathf.Round((Screen.height - imgH - chromeH) * 0.5f),
                Mathf.Round(imgW + chromeW),
                Mathf.Round(imgH + chromeH));

            GiltFrameTheme.DrawWindow(win, _selected.Tag);

            // Body() is exactly the image rect - the window was built around it.
            Rect body = GiltFrameTheme.Body(win);

            // Steering the live camera: right-drag looks around, the wheel zooms. Right button on purpose
            // - IMGUI buttons only answer the left, so steering can never collide with click-to-close, and
            // the wheel is dead air in this screen anyway. Both consumed so nothing leaks to the map.
            if (live != null && ev != null && body.Contains(ev.mousePosition))
            {
                if (ev.type == EventType.MouseDrag && ev.button == 1)
                {
                    LivePreview.AddLook(ev.delta.x, ev.delta.y);
                    ev.Use();
                }
                else if (ev.type == EventType.ScrollWheel)
                {
                    LivePreview.AddZoom(ev.delta.y);
                    ev.Use();
                }
            }

            if (live != null)
            {
                GUI.DrawTexture(body, live, ScaleMode.ScaleToFit);
            }
            else if (_previewTex != null)
            {
                GUI.DrawTexture(body, _previewTex, ScaleMode.ScaleToFit);
            }
            else
            {
                GUI.Label(body,
                          _selected.Details == DetailState.Pending ? TortalText.L("tortal_ui_reading") :
                          _selected.Details == DetailState.Unavailable ? TortalText.L("tortal_ui_unreachable") :
                          TortalText.L("tortal_ui_no_snapshot"),
                          WrapNote);
            }
            GiltFrameTheme.DrawOutline(body, new Color(GiltFrameTheme.Gold.r, GiltFrameTheme.Gold.g, GiltFrameTheme.Gold.b, 0.8f), 1f);

            // The state badge goes ON the picture, not into the footer sentence: the one thing on screen that changes
            // under you must not be the least visible thing on it.
            DrawFeedBadge(body, live != null, LivePreview.Active);

            string controls = live != null ? TortalText.L("tortal_album_live_controls") + "   ·   " : "";
            GUI.Label(GiltFrameTheme.FooterLine(win),
                      $"{TortalText.Biome(_selected.Biome)}   ·   {(int)_selected.Pos.x}, {(int)_selected.Pos.y}, {(int)_selected.Pos.z}" +
                      $"   ·   {controls}{TortalText.L("tortal_album_controls")}",
                      GiltFrameTheme.Footer);

            // The page-turn arrows, parked in the side gutters outside the frame.
            float arrowW = GiltFrameTheme.S(52f);
            float arrowH = GiltFrameTheme.S(96f);
            Rect prev = new Rect(Mathf.Max(8f, win.x - arrowW - 12f), Mathf.Round((Screen.height - arrowH) * 0.5f), arrowW, arrowH);
            Rect next = new Rect(Mathf.Min(Screen.width - arrowW - 8f, win.xMax + 12f), prev.y, arrowW, arrowH);

            bool cycled = false;
            if (GUI.Button(prev, "<", GiltFrameTheme.Primary)) { CyclePreview(-1); cycled = true; }
            if (GUI.Button(next, ">", GiltFrameTheme.Primary)) { CyclePreview(1); cycled = true; }

            // Close on a LEFT click, handled as a raw event rather than as a full-screen GUI.Button.
            //
            // A GUI.Button fires on ANY mouse button, so letting go of the RIGHT button after right-dragging
            // the live camera around counted as a click on the close overlay - the feed shut itself the
            // moment you finished looking at it, which is the one thing you were there to do. Right-drag
            // belongs to the camera; only a left click means "I am done here".
            //
            // The arrow check stays: IMGUI hands the same click to every control under it, so a page-turn
            // would otherwise close the album on its way through.
            bool overArrow = ev != null && (prev.Contains(ev.mousePosition) || next.Contains(ev.mousePosition));
            if (ev != null && ev.type == EventType.MouseUp && ev.button == 0 && !cycled && !overArrow)
            {
                _previewExpanded = false;
                ev.Use();
            }
        }
        // Page to the neighbouring portal in the list order the player is already looking at (favorites
        // first, then alphabetical, honouring the current search filter), staying inside the lightbox. The
        // new portal's snapshot is fetched exactly as a row click would - the frame just waits for it.
        private void CyclePreview(int dir)
        {
            List<PortalEntry> visible = new List<PortalEntry>();
            string filter = _searchFilter == null ? "" : _searchFilter.ToLowerInvariant();
            foreach (PortalEntry e in _entries)
            {
                if (filter.Length > 0 && e.SearchKey.IndexOf(filter, StringComparison.Ordinal) < 0) continue;
                visible.Add(e);
            }
            if (visible.Count == 0) { _previewExpanded = false; return; }

            int idx = _selected != null ? visible.IndexOf(_selected) : -1;
            idx = idx < 0 ? 0 : (idx + dir + visible.Count) % visible.Count;

            PortalEntry chosen = visible[idx];
            _selected = chosen;
            _showPinPrompt = chosen.Locked && !Configuration.IsAdmin();
            _pinInput = "";
            ClearPreview();

            StopDetailFetch();
            chosen.Details = DetailState.Pending;
            _detailFetch = StartCoroutine(ResolveDetails(chosen));
            HighlightPin(chosen);
            // _previewExpanded stays true - that is the whole point.
        }

        // Empty string first - "no icon of its own" is the default and belongs at the head of the cycle - then
        // every icon installed here. A name the portal already carries but this client has no file for is kept
        // in the list rather than dropped: opening the window on a friend's portal must not silently strip a
        // choice made by somebody whose modpack has the picture.
        private List<string> ConfigIconChoices()
        {
            List<string> choices = new List<string> { "" };
            choices.AddRange(TortalPinIcon.Names);
            if (!string.IsNullOrEmpty(_configIcon) && !choices.Contains(_configIcon)) choices.Add(_configIcon);
            return choices;
        }

        private static string ConfigIconLabel(string icon, Sprite resolved)
        {
            if (string.IsNullOrEmpty(icon)) return TortalText.L("tortal_cfg_icon_default");

            // Pretty() only ever changes how it READS. The filename stays the id - it is what goes on the
            // portal's ZDO and what the server's catalogue is keyed by.
            string shown = TortalPinIcon.Pretty(icon);
            if (resolved != null) return shown;

            // "Not here" and "on its way here" are different answers and the player deserves to know which.
            return TortalPinLibrary.Find(icon) != null
                ? $"{shown}  <color={GiltFrameTheme.HexMuted}>{TortalText.L("tortal_cfg_icon_arriving")}</color>"
                : $"{shown}  <color={GiltFrameTheme.HexMuted}>{TortalText.L("tortal_cfg_icon_missing")}</color>";
        }

        // ---- the icon grid ---------------------------------------------------------------------------------

        // Two rows inline, always, whatever the library holds. That is what keeps the configuration window a
        // fixed shape whether a player has three icons or sixty.
        private const int IconRowsInline = 2;

        private bool _iconPulloutOpen;
        private Vector2 _iconScroll;

        private static Rect IconCellRect(Rect area, int index, int perRow, float cell)
        {
            int row = index / perRow;
            int col = index % perRow;
            return new Rect(area.x + col * cell, area.y + row * cell, cell - 4f, cell - 4f);
        }

        // Returns the index that was clicked this pass, or -1. Drawing and hit-testing together is how IMGUI
        // wants to be written, and it keeps the inline grid and the pull-out sharing one implementation.
        private int DrawIconGrid(Rect area, List<string> choices, int count, int perRow, float cell)
        {
            int clicked = -1;

            for (int i = 0; i < count && i < choices.Count; i++)
            {
                Rect r = IconCellRect(area, i, perRow, cell);
                string icon = choices[i];
                bool isCurrent = string.Equals(icon ?? "", _configIcon ?? "", StringComparison.OrdinalIgnoreCase);

                if (isCurrent) GiltFrameTheme.DrawSelection(r);

                // ImageButton is transparent until hovered and then puts a gold edge round the picture. The tooltip
                // names the icon (rule 7), so the grid no longer needs a label row to say what a picture is.
                Sprite sprite = string.IsNullOrEmpty(icon) ? null : TortalPinIcon.GetByName(icon);
                string tip = string.IsNullOrEmpty(icon) ? TortalText.L("tortal_cfg_icon_default_tip") : ConfigIconLabel(icon, sprite);
                if (GUI.Button(r, new GUIContent("", tip), GiltFrameTheme.ImageButton)) clicked = i;

                if (string.IsNullOrEmpty(icon))
                {
                    // "No icon of its own" - the portal takes whatever this player's own setting says.
                    GUI.Label(r, "—", GiltFrameTheme.Note);
                    continue;
                }

                if (sprite != null && sprite.texture != null)
                {
                    Rect inner = new Rect(r.x + 4f, r.y + 4f, r.width - 8f, r.height - 8f);
                    GUI.DrawTexture(inner, sprite.texture, ScaleMode.ScaleToFit, true);
                }
                else
                {
                    // Named but not drawable here - either still coming down or genuinely absent. Either way
                    // the cell stays clickable, because a choice made by somebody whose install has the
                    // picture must not be silently strippable by somebody whose install does not.
                    GUI.Label(r, "<color=" + GiltFrameTheme.HexMuted + ">?</color>", GiltFrameTheme.Note);
                }
            }

            return clicked;
        }

        // The side list that belongs to the configuration window (rule 10: it follows its anchor rather than being a
        // window of its own to drag). Sides itself against whichever edge has room.
        private void DrawIconPullout(Rect anchor, List<string> choices)
        {
            float pw = Mathf.Min(Screen.width - 40f, GiltFrameTheme.S(340f));
            float ph = Mathf.Min(Screen.height, GiltFrameTheme.S(420f));

            float px = anchor.xMax + 12f;
            if (px + pw > Screen.width - 10f) px = anchor.x - pw - 12f;
            if (px < 10f) px = Mathf.Max(10f, (Screen.width - pw) * 0.5f);

            _iconWin.FollowAnchor(new Rect(px, anchor.y, pw, ph));
            _iconWin.Draw(TortalText.L("tortal_icons_title"), pw, ph, 0f,
                body: pbody =>
                {
                    float cell = GiltFrameTheme.S(44f);

                    // Room for the scrollbar, so the last column is never half-hidden under it.
                    float contentW = pbody.width - GiltFrameTheme.S(18f);
                    int perRow = Mathf.Max(1, Mathf.FloorToInt(contentW / cell));
                    int rows = Mathf.CeilToInt(choices.Count / (float)perRow);
                    Rect content = new Rect(0f, 0f, contentW, rows * cell);

                    _iconScroll = GUI.BeginScrollView(pbody, _iconScroll, content);
                    int clicked = DrawIconGrid(content, choices, choices.Count, perRow, cell);
                    GUI.EndScrollView();

                    if (clicked >= 0)
                    {
                        string pick = choices[clicked];
                        Queue(() => { _configIcon = pick; _iconPulloutOpen = false; });
                    }
                },
                buttons: null, buttonRowHeight: 0f,
                footer: TortalText.L("tortal_icons_count", choices.Count - 1));
            _iconWin.BringToFront();
        }

        // Leaving the configuration window. Straight back to the destination list when that is where the
        // player came from, rebuilt so a rename, a new icon or a fresh star is visible immediately rather
        // than on the next visit; otherwise closed, which is what pressing E at the gate should do.
        private void CloseConfig()
        {
            _configWin.Closing();
            _iconWin.Closing();
            if (_returnToSelect && CurrentSourcePortal != null)
            {
                _returnToSelect = false;
                _iconPulloutOpen = false;
                ShowUI(CurrentSourcePortal);
                return;
            }
            HideUI();
        }

        // Public -> Owner only -> Guild (when the player is in one) -> Admins only -> Public.
        private void StepAccess()
        {
            switch (_configAccess)
            {
                case PortalAccessProfile.Public:
                    _configAccess = PortalAccessProfile.OwnerOnly;
                    break;
                case PortalAccessProfile.OwnerOnly:
                    if (PortalAccess.TryOwnGuild(out int gid, out string gname))
                    {
                        _configAccess = PortalAccessProfile.Guild;
                        _configGuildId = gid;
                        _configGuildName = gname ?? "";
                    }
                    else _configAccess = PortalAccessProfile.AdminsOnly;
                    break;
                case PortalAccessProfile.Guild:
                    _configAccess = PortalAccessProfile.AdminsOnly;
                    break;
                default:
                    _configAccess = PortalAccessProfile.Public;
                    break;
            }
        }

        private static float ConfigWindowWidth() => Mathf.Min(Screen.width - 40f, GiltFrameTheme.S(540f));

        // The widest of a toggle's two labels, plus the heart's room on both sides for the favorite (its label is centred).
        internal static float ToggleNeed(bool fav)
        {
            GUIStyle st = GiltFrameTheme.Button;
            if (st == null) return 0f;
            float heart = fav ? 2f * (GiltFrameTheme.S(28f) - GiltFrameTheme.S(10f) + 6f) : 0f;
            float a = st.CalcSize(new GUIContent(TortalText.L(fav ? "tortal_cfg_fav_on" : "tortal_cfg_pin_on"))).x;
            float b = st.CalcSize(new GUIContent(TortalText.L(fav ? "tortal_cfg_fav_off" : "tortal_cfg_pin_off"))).x;
            return Mathf.Max(a, b) + heart;
        }

        internal static bool TogglesStacked(float bodyWidth) => Mathf.Max(ToggleNeed(false), ToggleNeed(true)) > (bodyWidth - 12f) * 0.5f;

        private void SaveConfig()
        {
            if (CurrentSourcePortal == null) { HideUI(); return; }

            string finalPin = _configHasPin ? _configPin : "";
            ZNetView nview = CurrentSourcePortal.GetComponent<ZNetView>();
            if (nview == null || !nview.IsValid()) { HideUI(); return; }
            ZDO zdo = nview.GetZDO();

            // A write to a ZDO this peer does not own is discarded at the next sync, which is what an
            // admin editing somebody else's gate would hit - the window would close on a saved message
            // and nothing would have changed.
            if (!nview.IsOwner()) nview.ClaimOwnership();

            zdo.Set(ZDOVars.s_tag, _configName);
            zdo.Set("PortalPIN", finalPin);
            zdo.Set(TortalPinIcon.ZdoKey, _configIcon ?? "");
            zdo.Set(PortalAccess.ZdoKey, (int)_configAccess);
            zdo.Set(PortalAccess.GuildIdKey, _configAccess == PortalAccessProfile.Guild ? _configGuildId : 0);
            zdo.Set(PortalAccess.GuildNameKey, _configAccess == PortalAccessProfile.Guild ? (_configGuildName ?? "") : "");

            // A favorite is a line in a local file, not ZDO state, and needs no ownership - but it is
            // written HERE rather than when the button was clicked so that Cancel discards it too.
            if (_configFavorite != Favorites.IsFavorite(zdo.GetPosition())) Favorites.Toggle(zdo.GetPosition());
            Player.m_localPlayer.Message(MessageHud.MessageType.Center, TortalText.L("tortal_msg_config_saved"));
            CloseConfig();
        }

        // The height the configuration layout needs: name, icon grid and its label, the two toggles, the PIN field and
        // the note. Under it the window scrolls (rule 5).
        private float ConfigBodyHeight(int iconChoices)
        {
            float lineH = GiltFrameTheme.S(20f), fieldH = GiltFrameTheme.S(28f);
            float h = lineH + 4f + fieldH + 16f;
            if (iconChoices > 1) h += lineH + 4f + GiltFrameTheme.S(44f) * IconRowsInline + 4f + lineH + 12f;
            h += fieldH + 12f;
            if (TogglesStacked(ConfigWindowWidth() - 2f * (GiltFrameTheme.Band + GiltFrameTheme.Pad))) h += fieldH + 8f;
            h += fieldH + 12f;                                   // 1.7.0: the access profile
            h += lineH + 4f + fieldH + 8f;
            h += lineH * 2f + 4f;
            return h;
        }

        private void DrawConfigUI()
        {
            List<string> iconChoices = ConfigIconChoices();
            if (iconChoices.Count <= 1) _iconPulloutOpen = false;

            _configWin.Draw(TortalText.L("tortal_cfg_title"), ConfigWindowWidth(), GiltFrameTheme.S(560f), ConfigBodyHeight(iconChoices.Count),
                body: body => DrawConfigBody(body, iconChoices),
                buttons: r =>
                {
                    Rect save = new Rect(r.x, r.y, r.width * 0.5f - 8f, r.height);
                    Rect cancel = new Rect(save.xMax + 16f, r.y, save.width, r.height);
                    if (GUI.Button(save, new GUIContent(TortalText.L("tortal_cfg_save"), TortalText.L("tortal_cfg_save_tip")), GiltFrameTheme.Primary))
                        Queue(SaveConfig);
                    if (GUI.Button(cancel, new GUIContent(TortalText.L("tortal_ui_cancel"), TortalText.L("tortal_cfg_cancel_tip")), GiltFrameTheme.Primary))
                        Queue(CloseConfig);
                },
                buttonRowHeight: GiltFrameTheme.S(40f),
                footer: TortalText.L("tortal_ui_footer"));

            // After the configuration window, so it is drawn (and brought) in front of it.
            if (_iconPulloutOpen) DrawIconPullout(_configWin.Rect, iconChoices);
            else _iconWin.Closing();
        }

        private void DrawConfigBody(Rect body, List<string> iconChoices)
        {
            float y = body.y;
            float lineH = GiltFrameTheme.S(20f);
            float fieldH = GiltFrameTheme.S(28f);
            float fieldW = GiltFrameTheme.S(200f);

            GUI.Label(new Rect(body.x, y, body.width, lineH), TortalText.L("tortal_cfg_name"), GiltFrameTheme.Header);
            y += lineH + 4f;
            GUI.SetNextControlName(ConfigNameFieldName);
            _configName = GUI.TextField(new Rect(body.x, y, body.width, fieldH), _configName, 20, GiltFrameTheme.Field);
            y += fieldH + 16f;

            // Hidden entirely when there is only "Default" to choose from - a picker offering one choice is
            // furniture. Otherwise: two rows of clickable icons, and a way in to the rest.
            if (iconChoices.Count > 1)
            {
                GUI.Label(new Rect(body.x, y, body.width, lineH), TortalText.L("tortal_cfg_icon"), GiltFrameTheme.Header);
                y += lineH + 4f;

                float cell = GiltFrameTheme.S(44f);
                int perRow = Mathf.Max(1, Mathf.FloorToInt(body.width / cell));
                int inlineCapacity = perRow * IconRowsInline;
                bool overflow = iconChoices.Count > inlineCapacity;

                // The overflow button takes the last cell rather than a whole extra row, so the block is the
                // same height either way and the eye finds "more" where it already is.
                int inlineCount = overflow ? inlineCapacity - 1 : iconChoices.Count;

                Rect grid = new Rect(body.x, y, body.width, cell * IconRowsInline);
                int clicked = DrawIconGrid(grid, iconChoices, inlineCount, perRow, cell);
                if (clicked >= 0)
                {
                    string pick = iconChoices[clicked];
                    Queue(() => { _configIcon = pick; _iconPulloutOpen = false; });
                }

                if (overflow)
                {
                    Rect more = IconCellRect(grid, inlineCapacity - 1, perRow, cell);
                    if (GUI.Button(more, new GUIContent($"+{iconChoices.Count - inlineCount}\n▸", TortalText.L("tortal_cfg_icon_more_tip")), GiltFrameTheme.Button))
                    {
                        Queue(() => _iconPulloutOpen = !_iconPulloutOpen);
                    }
                }

                y += grid.height + 4f;
                GUI.Label(new Rect(body.x, y, body.width, lineH),
                          ConfigIconLabel(_configIcon, TortalPinIcon.GetByName(_configIcon)), GiltFrameTheme.Value);
                y += lineH + 12f;
            }

            // The two toggles share a row when both labels fit half the body; in a language where they do not (rule 13:
            // Portuguese, Russian and Japanese did not at the default text size) each gets a row of its own.
            bool stacked = TogglesStacked(body.width);
            float toggleW = stacked ? body.width : (body.width - 12f) * 0.5f;
            Rect pinBtn = new Rect(body.x, y, toggleW, fieldH);
            Rect favBtn = stacked ? new Rect(body.x, y + fieldH + 8f, toggleW, fieldH)
                                  : new Rect(body.x + toggleW + 12f, y, toggleW, fieldH);

            if (GUI.Button(pinBtn, new GUIContent(TortalText.L(_configHasPin ? "tortal_cfg_pin_on" : "tortal_cfg_pin_off"),
                                                   TortalText.L("tortal_cfg_pin_note")), GiltFrameTheme.Button))
            {
                Queue(() => _configHasPin = !_configHasPin);
            }

            // The heart sits inside the button's left edge, so the label is pushed clear of it.
            float heart = fieldH - GiltFrameTheme.S(10f);
            if (GUI.Button(favBtn, new GUIContent(TortalText.L(_configFavorite ? "tortal_cfg_fav_on" : "tortal_cfg_fav_off"),
                                                   TortalText.L("tortal_cfg_fav_tip")), GiltFrameTheme.Button))
            {
                Queue(() => _configFavorite = !_configFavorite);
            }

            // The same heart the destination list uses, drawn over the left of the button - one texture,
            // tinted gold when lit and a grey ghost when not, so starred reads identically in both places.
            GiltFrameTheme.DrawHeartMark(new Rect(favBtn.x + 6f, favBtn.y + (fieldH - heart) * 0.5f, heart, heart), _configFavorite);

            y += fieldH + 12f + (stacked ? fieldH + 8f : 0f);

            // 1.7.0: who may use this portal. One button that steps through the profiles; Guild is offered only while
            // the player saving it is in a guild (Smoothbrain's Guilds), and takes that guild.
            string accessLabel = TortalText.L("tortal_cfg_access", PortalAccess.Describe(_configAccess, _configGuildName));
            if (GUI.Button(new Rect(body.x, y, body.width, fieldH),
                           new GUIContent(accessLabel, TortalText.L("tortal_cfg_access_tip")), GiltFrameTheme.Button))
            {
                Queue(StepAccess);
            }
            y += fieldH + 12f;

            if (_configHasPin)
            {
                GUI.Label(new Rect(body.x, y, body.width, lineH), TortalText.L("tortal_ui_pin"), GiltFrameTheme.Header);
                y += lineH + 4f;
                GUI.SetNextControlName(ConfigPinFieldName);
                _configPin = GUI.TextField(new Rect(body.x, y, fieldW, fieldH), _configPin, 10, GiltFrameTheme.Field);
                y += fieldH + 8f;
            }

            // What the old footer said, now a wrapped note in the body: the footer says how to close and move (rule 6).
            GUI.Label(new Rect(body.x, y, body.width, Mathf.Max(lineH * 2f, body.yMax - y)), TortalText.L("tortal_cfg_pin_note"), WrapNote);
        }

        // The broadcast badge in the top-left of the picture: a pulsing light and a word, the way every
        // camera that has ever been live has said so. Nothing at all while you are looking at a still - a
        // badge that is always there stops being read.
        private static void DrawFeedBadge(Rect image, bool isLive, bool warming)
        {
            if (!isLive && !warming) return;

            string label = TortalText.L(isLive ? "tortal_album_live" : "tortal_album_going_live");

            // Red for live, amber for warming, and they pulse at different rates so the two states are
            // told apart at a glance rather than by reading the word.
            Color light = isLive ? new Color(1.00f, 0.25f, 0.20f, 1f) : new Color(1.00f, 0.72f, 0.20f, 1f);
            float speed = isLive ? 3.2f : 1.5f;
            light.a = 0.40f + 0.60f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * speed));

            float pad = GiltFrameTheme.S(7f);
            float h = GiltFrameTheme.S(24f);
            float dot = GiltFrameTheme.S(11f);
            float textW = GiltFrameTheme.Value.CalcSize(new GUIContent(label)).x;

            Rect pill = new Rect(image.x + pad, image.y + pad, dot + textW + pad * 3f, h);

            // Dark plate under it, because this sits over whatever the destination happens to look like -
            // a snowfield would swallow amber text entirely.
            GiltFrameTheme.DrawFill(pill, new Color(0f, 0f, 0f, 0.66f));
            GiltFrameTheme.DrawOutline(pill, new Color(light.r, light.g, light.b, 0.85f), 1f);
            GiltFrameTheme.DrawDot(new Rect(pill.x + pad, pill.y + (h - dot) * 0.5f, dot, dot), light);

            Rect textRect = new Rect(pill.x + pad * 2f + dot, pill.y, textW + pad, h);
            GUI.Label(textRect, $"<color=#FFFFFF>{label}</color>", GiltFrameTheme.Value);
        }
        // ---- preview ---------------------------------------------------------------------------------------

        // ImageConversion.LoadImage also has a ReadOnlySpan<byte> overload typed against netstandard 2.1,
        // which net48's reference assemblies can't resolve at compile time (CS0518) even though we only
        // ever want the byte[] overload. Binding it reflectively sidesteps compile-time overload
        // resolution entirely; Valheim's actual Mono runtime resolves it fine at runtime.
        private static MethodInfo _loadImageMethod;
        private static MethodInfo _loadImageNonReadableMethod;

        // Internal rather than private: TortalPinIcon loads the custom pin PNGs through the same shim.
        internal static void LoadImageViaReflection(Texture2D tex, byte[] data)
        {
            LoadImageViaReflection(tex, data, markNonReadable: false);
        }

        // markNonReadable drops the CPU-side copy of the picture once it is on the card, halving what an image
        // costs to keep. Only safe where the pixels are never read back afterwards, which is why it is opt-in:
        // the map icons only ever get drawn, while a portal snapshot is handled as data.
        internal static void LoadImageViaReflection(Texture2D tex, byte[] data, bool markNonReadable)
        {
            if (markNonReadable)
            {
                if (_loadImageNonReadableMethod == null)
                {
                    _loadImageNonReadableMethod = typeof(ImageConversion).GetMethod(
                        "LoadImage", new[] { typeof(Texture2D), typeof(byte[]), typeof(bool) });
                }
                if (_loadImageNonReadableMethod != null)
                {
                    _loadImageNonReadableMethod.Invoke(null, new object[] { tex, data, true });
                    return;
                }
                // No three-argument overload on this runtime: load it readable rather than not at all.
            }

            if (_loadImageMethod == null)
            {
                _loadImageMethod = typeof(ImageConversion).GetMethod("LoadImage", new[] { typeof(Texture2D), typeof(byte[]) });
            }
            _loadImageMethod.Invoke(null, new object[] { tex, data });
        }

        private void ClearPreview()
        {
            // Every path that drops or swaps the picture also ends any live feed - the deadman would
            // catch it half a second later anyway, but stopping here frees the anchor for the background
            // walk immediately.
            LivePreview.Stop();

            if (_previewTex == null) return;
            Destroy(_previewTex);
            _previewTex = null;
        }

        private void LoadPreview(ZDO zdo)
        {
            ClearPreview();

            byte[] imgData = zdo.GetByteArray("PortalSnapshot");
            if (imgData != null && imgData.Length > 0)
            {
                _previewTex = new Texture2D(2, 2);
                LoadImageViaReflection(_previewTex, imgData);
            }
        }

        // ---- teleport --------------------------------------------------------------------------------------

        // Position and rotation both come off the index, so a destination can be travelled to without the
        // client ever holding its ZDO.
        private void ExecuteTeleport(PortalEntry target)
        {
            Configuration.LogDebug($"ExecuteTeleport called for ZDO {target.Id}");
            if (CurrentSourcePortal == null)
            {
                Configuration.LogDebug("CurrentSourcePortal is null! Cannot teleport.");
                return;
            }

            Quaternion rotation = target.Rot;
            Vector3 pos = target.Pos + rotation * Vector3.forward * CurrentSourcePortal.m_exitDistance + Vector3.up;

            Configuration.LogDebug($"Teleporting player to {pos}.");

            // Tell the behaviour patch to sit on the destination's auto-open before we move. The player lands
            // well inside that portal's activation range, so without this it would greet them with the menu
            // again the instant the trip finished - which looked like the menu had never closed.
            PortalBehaviorPatch.SuppressAutoOpenFor(target.Id, pos);
            HideUI();

            // A ridden mount has to be identified BEFORE the teleport starts (the controller reference is
            // gone once dismounted) but only acted on if the teleport actually takes - TeleportTo refuses
            // during cooldowns, and dismounting a player whose trip never happens would just be rude.
            Character mount = null;
            Component mountController = null;
            if (Configuration.allowMountedTeleport.Value)
            {
                TamesPatch.FindMount(Player.m_localPlayer, out mount, out mountController);
            }

            if (!Player.m_localPlayer.TeleportTo(pos, rotation, true))
            {
                Configuration.LogDebug("TeleportTo refused (already teleporting or on cooldown).");
                // The trip is off, so the arrival suppression must come off with it - left standing it
                // would eat the auto-open the next time this player walked up to that gate.
                PortalBehaviorPatch.ClearArrival();
                return;
            }
            Game.instance.IncrementPlayerStat(PlayerStatType.PortalsUsed);

            // The close above ran in whatever context called us. From the destination list that is inside
            // OnGUI, which is orderly; from a map double-click it is the middle of Minimap's own event
            // dispatch, with HideUI deactivating the large map out from under the handler that is still
            // running. Asking a second time costs nothing - HideUI is idempotent - and means the window is
            // shut whatever that did to the first request.
            HideUI();

            if (mount != null)
            {
                // Out of the saddle, mount sent ahead, and a coroutine waits out the loading fade to sit the
                // player back down through the saddle's own Interact - see TamesPatch for the multiplayer
                // reasoning (ownership claims, control RPCs).
                TamesPatch.DismountForTeleport(Player.m_localPlayer);
                TamesPatch.SendMountAhead(mount, pos, rotation);
                StartCoroutine(TamesPatch.RemountWhenArrived(Player.m_localPlayer, mountController, mount));
            }
        }
    }
}
