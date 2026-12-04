// Phase U (menus schema v2, 1.7.0): TortalPortal's windows behave like Let It Grow's Scarecrow panel and Njord's windows
// (libs-Tools/IMPLEMENTATIONS/MENUS-SCHEMA-V2.md, checklist step 7; after Sailwright's PhasesM.cs and Njord's PhasesU.cs).
//
// Three portals are raised by the host: "Home Gate" (the player's own, here), "Distant Gate" (300 m away, later PIN-locked)
// and "Doomed Gate" (12 m away, destroyed under an open window). Then, window by window:
//   destination  opens by walking up (the real path), at its default spot left of the map at -1, on screen (1/4); a moved
//                window remembers its spot and reopens there (3); a spot far off the screen is pulled back (4); on a short
//                screen it is no taller than the screen and the body scrolls (5); the Close row and footer (6, screenshot);
//                not modal by design (8: the map is open, walking stays); the pause menu cannot open over it nor on the Esc
//                frame (8b); the inventory closes it (9); queued clicks (select, favorite + re-sort, strip, Close) run on
//                the next pass with no IMGUI layout error (10b, 11); the portal destroyed, or walking away, closes it (12);
//   configure    opened from the destination window's Configure (queued), the destination window gives way (10); modal (8:
//                no player input, cursor free, the wheel patch in place); its spot (3); the large map closes it (9); Cancel
//                goes back to the list (6);
//   PIN          a locked portal's quick PIN window: on screen, the map shut behind it, modal (8), a wrong PIN keeps it up,
//                Cancel goes back to the list with the map (6);
//   picture      the full-size view: modal (8), closes back to the list;
//   13           every button's words fit (English here, every language in phase L).
// Not assessable without a real mouse and keyboard: a physical drag (2), hovering a tooltip (7), the Esc key itself (its
// close paths and the 8b frame are checked): reported NOTA.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using SharedUI;
using TortalPortal;
using UnityEngine;

namespace TortalAutoTest
{
    public partial class AutoTest
    {
        static TeleportWorld gateHome, gateFar, gateDoomed;
        const string HomeTag = "Home Gate", FarTag = "Distant Gate", DoomedTag = "Doomed Gate";

        static PortalUIManager Ui => PortalUIManager._instance;

        static PortalUIManager.PortalEntry Entry(string tag) =>
            Ui == null ? null : Ui._entries.FirstOrDefault(e => e.Tag == tag);

        /// <summary>A wood portal raised by the host (the single-player host is the server), tagged, owned by the local player.</summary>
        static TeleportWorld Raise(Vector3 at, Vector3 facing, string tag)
        {
            GameObject prefab = ZNetScene.instance.GetPrefab("portal_wood");
            at = OnGround(at);
            GameObject go = UnityEngine.Object.Instantiate(prefab, at, Quaternion.LookRotation(new Vector3(facing.x, 0f, facing.z).normalized));
            TeleportWorld tw = go.GetComponent<TeleportWorld>();
            ZNetView nv = go.GetComponent<ZNetView>();
            if (nv != null && nv.IsValid())
            {
                nv.GetZDO().Set(ZDOVars.s_tag, tag);
                nv.GetZDO().Set(ZDOVars.s_creator, Game.instance.GetPlayerProfile().GetPlayerID());
            }
            return tw;
        }

        /// <summary>Stands the player on a gate's trigger point, facing it (the auto-open is the gate's own update).</summary>
        static IEnumerator StandAt(TeleportWorld gate)
        {
            Vector3 g = gate.transform.position;
            Vector3 root = gate.m_proximityRoot != null ? gate.m_proximityRoot.position : g;
            Vector3 at = new Vector3(root.x, g.y, root.z) + gate.transform.forward * 0.4f;
            yield return PlaceAt(at, g - at);
        }

        static IEnumerator AwayFrom(TeleportWorld gate, float metres)
        {
            Vector3 at = gate.transform.position + gate.transform.right * metres;
            yield return PlaceAt(at, gate.transform.position - at);
        }

        /// <summary>The destination window, open on the home gate (re-opened by hand when an earlier step closed it).</summary>
        static IEnumerator OpenHome()
        {
            if (!PortalUIManager.IsUIVisible() || PortalUIManager.CurrentSourcePortal != gateHome || PortalUIManager.IsModalOpen())
            {
                if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
                yield return null;
                PortalUIManager.ShowUI(gateHome);
            }
            yield return Sec(0.4f);
        }

        static void Queue(Action a) => Ui.Queue(a);

        static bool ModalInputOff(out string detail)
        {
            Player p = Player.m_localPlayer;
            PlayerController pc = p.GetComponent<PlayerController>();
            bool pcIn = pc != null && pc.TakeInput(false);
            bool pIn = p.TakeInput();
            detail = $"Player.TakeInput {pIn}, PlayerController.TakeInput {(pc != null ? pcIn.ToString() : "none")}, cursor {Cursor.lockState} visible {Cursor.visible}, " +
                     $"wheel patch {(WheelPatched() ? "in place" : "MISSING")}";
            return !pIn && pc != null && !pcIn && Cursor.lockState == CursorLockMode.None && Cursor.visible && WheelPatched();
        }

        static bool WheelPatched()
        {
            var m = HarmonyLib.AccessTools.Method(typeof(ZInput), "Internal_GetMouseScrollWheel");
            var info = m != null ? HarmonyLib.Harmony.GetPatchInfo(m) : null;
            return info != null && info.Postfixes.Any(x => x.owner == "wubarrk.TortalPortal");
        }

        static string LayoutErrors(int mark)
        {
            var layout = ErrorWatch.Since(mark).Where(l => l.IndexOf("Getting control", StringComparison.Ordinal) >= 0 ||
                                                           l.IndexOf("GUILayout", StringComparison.Ordinal) >= 0 ||
                                                           l.IndexOf("[Window", StringComparison.Ordinal) >= 0).ToList();
            return layout.Count == 0 ? null : $"{layout.Count}: " + string.Join(" || ", layout.Take(3).Select(Short));
        }

        IEnumerator PhaseU()
        {
            Player p = Player.m_localPlayer;
            int errMark = ErrorWatch.Mark();
            bool bypassWas = Configuration.adminBypass.Value;
            Configuration.adminBypass.Value = false;        // the PIN paths are for ordinary players
            Configuration.openFavoritesView.Value = true;

            // ---- three portals
            Vector3 here = p.transform.position;
            Vector3 fwd = p.transform.forward; fwd.y = 0f; fwd = fwd.sqrMagnitude > 0.01f ? fwd.normalized : Vector3.forward;
            gateHome = Raise(here + fwd * 6f, -fwd, HomeTag);
            gateDoomed = Raise(here + fwd * 6f + Vector3.Cross(Vector3.up, fwd) * 12f, -fwd, DoomedTag);
            Vector3 far = here + Vector3.Cross(Vector3.up, fwd) * 300f;
            gateFar = Raise(new Vector3(far.x, WorldGenerator.instance.GetHeight(far.x, far.z), far.z), fwd, FarTag);
            yield return Sec(2f);
            PortalRegistry.Publish(true);
            yield return WaitFor(() => PortalRegistry.GetEntries().Count >= 3, 30f);
            Check(waitOk, "U: three portals raised and in the server's index",
                $"{PortalRegistry.GetEntries().Count} indexed: " + string.Join(", ", PortalRegistry.GetEntries().Select(e => e.Tag)));
            if (!waitOk) yield break;

            // ---- destination window: the real path, and its default spot (rules 1, 4)
            Configuration.windowDestinationX.Value = -1f;
            Configuration.windowDestinationY.Value = -1f;
            yield return AwayFrom(gateHome, 15f);
            yield return Sec(1f);
            yield return StandAt(gateHome);
            yield return WaitFor(() => PortalUIManager.IsUIVisible() && PortalUIManager.CurrentSourcePortal == gateHome, 8f);
            Check(waitOk, "U: walking up to a portal opens the destination window", waitOk ? "open" : "no window within 8 s of standing at the gate");
            if (!waitOk) { yield return OpenHome(); }
            yield return Sec(0.6f);
            Rect r = PortalUIManager.DestinationWindowRect;
            // At 1280x720 the window is nearly screen-tall, so "centred" can only be a few pixels either way of the middle.
            Check(Ui._destWin.OnScreen && r.x >= 19f && r.x <= 53f && Mathf.Abs(r.y + r.height / 2f - Screen.height / 2f) <= 4f && OnScreen(r),
                "U: rules 1/4: a real window at its default spot (left of the map, centred top to bottom), on the screen",
                $"{R(r)} on {Screen.width}x{Screen.height}, map {Minimap.instance.m_mode}, slim {PortalUIManager.IsSlim()}");
            yield return Shot("U-destinations-default", null, keepHud: true);

            // Rule 8 for this window, by design: the map is open (vanilla keeps attacks, looking and zoom off), walking stays.
            PlayerController pc0 = p.GetComponent<PlayerController>();
            Check(!p.TakeInput() && Cursor.lockState == CursorLockMode.None && Cursor.visible && Minimap.IsOpen(),
                "U: rule 8 (destination, not modal by design): cursor free, no attacks or looking while the map is open; walking still closes it",
                $"Player.TakeInput {p.TakeInput()}, PlayerController.TakeInput {(pc0 != null ? pc0.TakeInput(false).ToString() : "none")}, cursor {Cursor.lockState} {Cursor.visible}, map {Minimap.instance.m_mode}");

            // Rules 10b / 11: a queued row click selects on the next pass.
            var far0 = Entry(FarTag);
            Check(far0 != null, "U: the far portal is listed", far0 != null ? far0.Tag : "not in the list: " + string.Join(", ", Ui._entries.Select(e => e.Tag)));
            if (far0 != null)
            {
                Queue(() => Ui.Select(far0));
                yield return Sec(0.4f);
                Check(Ui._selected == far0 && Ui._queued == null, "U: rule 10b/11: a queued row click selects on the next pass",
                    $"selected {(Ui._selected != null ? Ui._selected.Tag : "none")}, queue {(Ui._queued == null ? "empty" : "STILL FULL")}");
                yield return Sec(0.6f);
                yield return Shot("U-destinations-selected", null, keepHud: true);
            }

            // Rule 3: a moved window remembers its spot, written once the button is up, and reopens there.
            // A spot the window can actually take: it is nearly screen-tall at 720 p, so there is little room up and down.
            float ty = Mathf.Max(0f, Mathf.Min(40f, Mathf.Floor(Screen.height - Ui._destWin._rect.height)));
            Ui._destWin._rect.x = 300f;
            Ui._destWin._rect.y = ty;
            Ui._destWin._positionDirty = true;
            yield return Sec(0.4f);
            Check(Configuration.windowDestinationX.Value == 300f && Configuration.windowDestinationY.Value == ty, "U: rule 3: a moved window writes its spot once",
                $"config {Configuration.windowDestinationX.Value}, {Configuration.windowDestinationY.Value} (want 300, {ty})");
            Queue(PortalUIManager.HideUI);                    // what Close does
            yield return Sec(0.3f);
            Check(!PortalUIManager.IsUIVisible(), "U: rule 6/10b: a queued Close closes on the next pass", PortalUIManager.IsUIVisible() ? "still open" : "closed");
            PortalUIManager.ShowUI(gateHome);
            yield return Sec(0.4f);
            r = PortalUIManager.DestinationWindowRect;
            Check(Mathf.Abs(r.x - 300f) < 0.5f && Mathf.Abs(r.y - ty) < 0.5f, "U: rule 3: it reopens where it was left", R(r) + $" (want 300, {ty})");

            // Rule 4: a spot saved far off the screen is pulled back on.
            PortalUIManager.HideUI();
            Configuration.windowDestinationX.Value = 99999f;
            Configuration.windowDestinationY.Value = 99999f;
            yield return null;
            PortalUIManager.ShowUI(gateHome);
            yield return Sec(0.4f);
            Check(OnScreen(PortalUIManager.DestinationWindowRect), "U: rule 4: a spot saved off the screen is pulled back on",
                $"saved 99999, 99999 -> {R(PortalUIManager.DestinationWindowRect)}");
            Configuration.windowDestinationX.Value = -1f;
            Configuration.windowDestinationY.Value = -1f;

            // Rule 5: a short screen. The window is no taller than the screen, and the body scrolls.
            int sw = Screen.width, sh = Screen.height;
            PortalUIManager.HideUI();
            yield return null;
            PortalUIManager.ShowUI(gateHome);
            if (far0 != null) { var f = Entry(FarTag); if (f != null) Queue(() => Ui.Select(f)); }
            Screen.SetResolution(sw, 520, FullScreenMode.Windowed);
            yield return Sec(1.5f);
            if (Screen.height < sh)
            {
                Rect s = PortalUIManager.DestinationWindowRect;
                Check(OnScreen(s) && s.height <= Screen.height, "U: rule 5: on a short screen the window is no taller than the screen (its body scrolls)",
                    $"{R(s)} on {Screen.width}x{Screen.height}");
                yield return Shot("U-destinations-short-screen", null, keepHud: true);
            }
            else Result("NOTA", "U: rule 5: short screen", $"the window did not resize (asked {sw}x520, still {Screen.width}x{Screen.height})");
            Screen.SetResolution(sw, sh, FullScreenMode.Windowed);
            yield return Sec(1.5f);

            // Rule 8b: no pause menu over the window, nor on the Esc frame; a frame later it opens as normal.
            yield return OpenHome();
            Menu.instance.Show();
            yield return null;
            bool menuOver = Menu.IsActive();
            if (menuOver) { Menu.instance.Hide(); yield return null; }
            Check(!menuOver && PortalUIManager.IsUIVisible(), "U: rule 8b: the pause menu cannot open over a TortalPortal window",
                $"menu {(menuOver ? "OPENED" : "stayed shut")}, window {(PortalUIManager.IsUIVisible() ? "open" : "closed")}");
            PortalUIManager.ClosedByEscFrame = Time.frameCount;   // what OnGUI does when Esc closes a window
            PortalUIManager.HideUI();
            Menu.instance.Show();
            bool menuOnEsc = Menu.IsActive();
            if (menuOnEsc) Menu.instance.Hide();
            yield return null;
            yield return null;
            Menu.instance.Show();
            bool menuLater = Menu.IsActive();
            Menu.instance.Hide();
            yield return Sec(0.3f);
            Check(!menuOnEsc && menuLater, "U: rule 8b: the Esc that closes a window does not also open the pause menu",
                $"on the Esc frame the menu {(menuOnEsc ? "OPENED" : "stayed shut")}; two frames later it {(menuLater ? "opens as normal" : "STILL would not open")}");

            // Rule 9: the inventory closes it.
            yield return OpenHome();
            InventoryGui.instance.Show(null);
            yield return Sec(0.5f);
            bool closedByInv = !PortalUIManager.IsUIVisible();
            InventoryGui.instance.Hide();
            yield return Sec(0.5f);
            Check(closedByInv, "U: rule 9: the inventory opening closes the destination window", closedByInv ? "closed" : "still open with the inventory up");

            // ---- the configuration window, from the destination window's Configure (queued)
            yield return OpenHome();
            Configuration.windowConfigX.Value = -1f;
            Configuration.windowConfigY.Value = -1f;
            Queue(() => PortalUIManager.ShowConfigUI(gateHome));
            yield return Sec(0.6f);
            Rect c = PortalUIManager.ConfigWindowRect;
            Check(PortalUIManager.IsConfigUIVisible() && Ui._configWin.OnScreen && !Ui._destWin.OnScreen && !Minimap.IsOpen(),
                "U: rule 10: Configure opens the configuration window and the destination window gives way",
                $"config {(PortalUIManager.IsConfigUIVisible() ? "open" : "CLOSED")} {R(c)}, destination drawn {Ui._destWin.OnScreen}, map {Minimap.instance.m_mode}");
            Check(Mathf.Abs(c.x + c.width / 2f - Screen.width / 2f) <= 2f && Mathf.Abs(c.y + c.height / 2f - Screen.height / 2f) <= 2f && OnScreen(c),
                "U: rules 1/4: the configuration window opens centred at -1, on the screen", R(c));
            Check(ModalInputOff(out string cin), "U: rule 8: while the configuration window is up the player takes no input, the cursor is free, the wheel is held", cin);
            yield return Shot("U-configure", null, keepHud: true);

            Ui._configWin._rect.x = 200f; Ui._configWin._rect.y = 60f; Ui._configWin._positionDirty = true;
            yield return Sec(0.4f);
            Check(Configuration.windowConfigX.Value == 200f && Configuration.windowConfigY.Value == 60f, "U: rule 3: the configuration window remembers its spot",
                $"config {Configuration.windowConfigX.Value}, {Configuration.windowConfigY.Value} (want 200, 60)");

            // Rule 11: a toggle that adds a control (the PIN field) runs on the next pass.
            bool hadPin = Ui._configHasPin;
            Queue(() => Ui._configHasPin = !Ui._configHasPin);
            yield return Sec(0.4f);
            Check(Ui._configHasPin != hadPin, "U: rule 11: a queued toggle that adds the PIN field runs on the next pass", $"PIN lock {hadPin} -> {Ui._configHasPin}");
            yield return Shot("U-configure-pin-field", null, keepHud: true);
            Queue(() => Ui._configHasPin = hadPin);
            yield return Sec(0.3f);

            // Rule 10, the side list: the full icon list follows the configuration window (FollowAnchor), in front of it,
            // never dragged. 1.7.0 ships 16 icons (Default + 16 = 17 choices).
            var choices = Ui.ConfigIconChoices();
            Check(choices.Count >= 17, "U: the icon choices include the 16 shipped icons", $"{choices.Count - 1} icon(s): {string.Join(", ", choices.Skip(1))}");
            Queue(() => Ui._iconPulloutOpen = true);
            yield return Sec(0.5f);
            Rect ir = PortalUIManager.IconWindowRect, cr = PortalUIManager.ConfigWindowRect;
            bool beside = Mathf.Abs(ir.y - cr.y) < 1f && (ir.x >= cr.xMax - 1f || ir.xMax <= cr.x + 1f);
            Check(Ui._iconWin.OnScreen && beside && OnScreen(ir), "U: rule 10: the icon list follows the configuration window, beside it, on the screen",
                $"icon list {R(ir)}, configuration {R(cr)}");
            yield return Shot("U-icon-list", null, keepHud: true);
            string pickIcon = choices.Count > 1 ? choices[1] : "";
            Queue(() => { Ui._configIcon = pickIcon; Ui._iconPulloutOpen = false; });   // what a click in the list does
            yield return Sec(0.4f);
            Check(Ui._configIcon == pickIcon && !Ui._iconWin.OnScreen, "U: picking from the icon list sets the icon and closes the list",
                $"icon '{Ui._configIcon}', list drawn {Ui._iconWin.OnScreen}");

            // Cancel goes back to the list (the window came from it), map up.
            Queue(Ui.CloseConfig);
            yield return Sec(0.6f);
            Check(PortalUIManager.IsSelectUIVisible() && Minimap.instance.m_mode == Minimap.MapMode.Large && !PortalUIManager.IsConfigUIVisible(),
                "U: rule 6: Cancel closes the configuration window and hands back the destination list",
                $"destination {PortalUIManager.IsSelectUIVisible()}, map {Minimap.instance.m_mode}");

            // Rule 9: the large map opening closes the configuration window.
            Queue(() => PortalUIManager.ShowConfigUI(gateHome));
            yield return Sec(0.5f);
            Minimap.instance.SetMapMode(Minimap.MapMode.Large);
            yield return Sec(0.5f);
            bool cfgClosedByMap = !PortalUIManager.IsConfigUIVisible();
            Check(cfgClosedByMap, "U: rule 9: the large map opening closes the configuration window", cfgClosedByMap ? "closed" : "still open with the map up");
            if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
            Minimap.instance.SetMapMode(Minimap.MapMode.Small);
            yield return Sec(0.3f);

            // ---- the quick PIN window, on the far portal locked with a PIN
            // 300 m out, the far portal's zone is unloaded (gateFar is gone): lock it through its ZDO on the host.
            var farIdx = PortalRegistry.GetEntries().FirstOrDefault(e => e.Tag == FarTag);
            ZDO farZdo = farIdx != null ? ZDOMan.instance.GetZDO(farIdx.Id) : null;
            if (farZdo != null)
            {
                ServerPeers.ClaimAndWrite(farZdo, z => z.Set("PortalPIN", "1234"));
                PortalRegistry.Publish(true);
                yield return WaitFor(() => PortalRegistry.GetEntries().Any(e => e.Tag == FarTag && e.Locked), 15f);
            }
            else Log("far portal: no ZDO on the host for " + FarTag);
            yield return OpenHome();
            var locked = Entry(FarTag);
            Check(locked != null && locked.Locked, "U: the far portal shows as locked", locked != null ? $"locked {locked.Locked}" : "not listed");
            if (locked != null)
            {
                Configuration.windowPinX.Value = -1f; Configuration.windowPinY.Value = -1f;
                Queue(() => Ui.OpenPinModal(locked));
                yield return Sec(0.5f);
                Rect pr = PortalUIManager.PinWindowRect;
                Check(PortalUIManager.IsPinPromptVisible() && Ui._pinWin.OnScreen && !Ui._destWin.OnScreen && !Minimap.IsOpen() && OnScreen(pr),
                    "U: rules 1/4/10: the PIN window opens on the screen, alone, with the map shut behind it",
                    $"PIN {PortalUIManager.IsPinPromptVisible()} {R(pr)}, destination drawn {Ui._destWin.OnScreen}, map {Minimap.instance.m_mode}");
                Check(ModalInputOff(out string pin), "U: rule 8: while the PIN window is up the player takes no input, the cursor is free, the wheel is held", pin);
                yield return WaitFor(() => locked.Details != PortalUIManager.DetailState.Pending, 8f);
                Ui._pinModalInput = "0000";
                int mm = MessageMark();
                Queue(Ui.SubmitPinModal);
                yield return Sec(0.5f);
                Check(PortalUIManager.IsPinPromptVisible() && MessagesSince(mm).Any(m => m == TortalText.L("tortal_msg_wrong_pin")),
                    "U: a wrong PIN keeps the PIN window up and says so", string.Join(" | ", MessagesSince(mm)));
                yield return Shot("U-pin-window", null, keepHud: true);
                Queue(Ui.ClosePinModal);
                yield return Sec(0.5f);
                Check(!PortalUIManager.IsPinPromptVisible() && PortalUIManager.IsSelectUIVisible() && Minimap.instance.m_mode == Minimap.MapMode.Large,
                    "U: rule 6: Cancel closes the PIN window and hands back the list with the map",
                    $"PIN {PortalUIManager.IsPinPromptVisible()}, destination {PortalUIManager.IsSelectUIVisible()}, map {Minimap.instance.m_mode}");
            }

            // ---- the full-size picture (a full-screen view: modal, back to the list)
            yield return OpenHome();
            var pic = Entry(FarTag);
            if (pic != null)
            {
                Queue(() => Ui.Select(pic));
                yield return Sec(0.3f);
                Queue(() => Ui._previewExpanded = true);
                yield return Sec(0.6f);
                Check(PortalUIManager.IsAlbumVisible() && ModalInputOff(out string alb), "U: rule 8: the full-size picture is modal", ModalInputOff(out string alb2) ? "input held" : alb2);
                yield return Shot("U-picture", null, keepHud: true);
                Queue(() => Ui._previewExpanded = false);
                yield return Sec(0.4f);
                Check(!PortalUIManager.IsAlbumVisible() && PortalUIManager.IsSelectUIVisible(), "U: closing the picture goes back to the list",
                    $"picture {PortalUIManager.IsAlbumVisible()}, list {PortalUIManager.IsSelectUIVisible()}");
            }

            // ---- rule 11: a favorite toggled (the rows re-sort) and the strip, both queued
            var star = Entry(FarTag);
            if (star != null)
            {
                bool favBefore = star.Fav;
                Queue(() => { Favorites.Toggle(star.Pos); star.Fav = !star.Fav; Ui.SortEntries(); });
                yield return Sec(0.4f);
                Check(star.Fav != favBefore && Ui._entries.First().Fav, "U: rule 11: a queued favorite re-sorts the rows on the next pass",
                    $"fav {favBefore} -> {star.Fav}, first row {Ui._entries.First().Tag}");
                Queue(() => Ui._slim = true);
                yield return Sec(0.5f);
                Check(PortalUIManager.IsSlim() && OnScreen(PortalUIManager.DestinationWindowRect), "U: the favorites strip is the same window, on the screen",
                    R(PortalUIManager.DestinationWindowRect));
                yield return Shot("U-favorites-strip", null, keepHud: true);
                Queue(() => Ui._slim = false);
                yield return Sec(0.3f);
                if (star.Fav) Favorites.Toggle(star.Pos);
            }
            string lay = LayoutErrors(errMark);
            Check(lay == null, "U: rule 11: no IMGUI layout errors while the windows changed their controls", lay ?? "none");

            // ---- rule 13 in English (phase L does the other nine)
            yield return InGui(WidthReport);
            Check(widthFits, "U: rule 13: every button's words fit its window (English)", guiAnswer ?? "no answer from OnGUI");

            // ---- rule 12: the portal destroyed under the window, and walking away
            if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
            yield return AwayFrom(gateHome, 15f);
            yield return Sec(0.8f);
            yield return StandAt(gateDoomed);
            yield return WaitFor(() => PortalUIManager.IsUIVisible() && PortalUIManager.CurrentSourcePortal == gateDoomed, 8f);
            if (!waitOk) { PortalUIManager.ShowUI(gateDoomed); yield return Sec(0.3f); }
            ZNetScene.instance.Destroy(gateDoomed.gameObject);
            yield return Sec(0.5f);
            Check(!PortalUIManager.IsUIVisible(), "U: rule 12: the portal destroyed under the window closes it", PortalUIManager.IsUIVisible() ? "STILL OPEN" : "closed");

            yield return StandAt(gateHome);
            yield return WaitFor(() => PortalUIManager.IsUIVisible(), 8f);
            if (!waitOk) { PortalUIManager.ShowUI(gateHome); yield return Sec(0.3f); }
            yield return AwayFrom(gateHome, 20f);
            yield return Sec(0.8f);
            Check(!PortalUIManager.IsUIVisible(), "U: rule 12: walking out of reach closes it", PortalUIManager.IsUIVisible() ? "STILL OPEN" : "closed");

            Check(p.TakeInput() && !Menu.IsActive() && !PortalUIManager.IsUIVisible(), "U: after closing, the player takes input again",
                $"Player.TakeInput {p.TakeInput()}, menu {(Menu.IsActive() ? "open" : "shut")}");

            Result("NOTA", "U: rule 2: a physical drag by an empty part", "needs a real mouse; GUI.DragWindow over the whole window is last in TortalWindow.DrawWindow (code), the saved spot is checked above");
            Result("NOTA", "U: rule 7: a floating tooltip under a hovered control", "needs a real mouse hover; the controls carry GUIContent tooltips (code), see the screenshots");
            Result("NOTA", "U: rule 6: the Esc key itself", "no key injection; the close paths Esc takes (back to the map, cancel, close) and the rule-8b frame are checked above");

            Configuration.adminBypass.Value = bypassWas;
        }

        // ------------------------------------------------------------------------------------------ rule 13, shared with phase L

        static bool widthFits;

        /// <summary>Run inside OnGUI (live gilt styles): every fixed-width control's words against the room the window gives
        /// them, for the language shown now. Buttons sized by TortalWindow.FitWidth grow to their words, so for those the
        /// check is that the row they sit in still fits its column.</summary>
        static string WidthReport()
        {
            PortalUIManager.EnsureTheme();
            float chrome = 2f * (GiltFrameTheme.Band + GiltFrameTheme.Pad);
            float W(string key, GUIStyle s) => s.CalcSize(new GUIContent(TortalText.L(key))).x;
            var bad = new List<string>();
            void Need(string what, float need, float room) { if (need > room + 0.5f) bad.Add($"{what} {need:0}>{room:0}"); }

            // the destination window, full shape (as DestinationWidth with previews on)
            float destW = Mathf.Min(Screen.width, GiltFrameTheme.S(860f));
            float body = destW - chrome;
            float left = Mathf.Round(body * 0.54f), right = body - left - 20f;
            float searchLabel = TortalWindow.FitWidth(TortalText.L("tortal_ui_search"), GiltFrameTheme.Header, GiltFrameTheme.S(54f)) - 12f;
            Need("search label + field", searchLabel + 4f + 40f, left);
            float configure = TortalWindow.FitWidth(TortalText.L("tortal_ui_configure"), GiltFrameTheme.Button, GiltFrameTheme.S(128f));
            Need("Configure + «", configure + 8f + GiltFrameTheme.S(34f), right);
            Need("Unlock & Teleport", W("tortal_ui_unlock_teleport", GiltFrameTheme.Primary), right);
            Need("Teleport", W("tortal_ui_teleport", GiltFrameTheme.Primary), right);
            foreach (string k in new[] { "tortal_ui_owner", "tortal_ui_biome", "tortal_ui_distance", "tortal_ui_position", "tortal_ui_status" })
                Need(k, W(k, GiltFrameTheme.Key), right * 0.45f);
            Need("Close", TortalWindow.FitWidth(TortalText.L("tortal_ui_close"), GiltFrameTheme.Button, GiltFrameTheme.S(110f)), body);

            // the favorites strip
            float slim = PortalUIManager.SlimWidth() - chrome;
            Need("Click to travel", W("tortal_ui_click_to_travel", GiltFrameTheme.Header), slim - GiltFrameTheme.S(34f) - 8f);

            // the PIN window
            float pinBody = Mathf.Min(Screen.width - 40f, GiltFrameTheme.S(440f)) - chrome;
            Need("Unlock", W("tortal_pin_unlock", GiltFrameTheme.Primary), pinBody * 0.5f - 8f);
            Need("Cancel (PIN)", W("tortal_ui_cancel", GiltFrameTheme.Primary), pinBody * 0.5f - 8f);

            // the configuration window
            float cfgBody = Mathf.Min(Screen.width - 40f, GiltFrameTheme.S(540f)) - chrome;
            Need("Save", W("tortal_cfg_save", GiltFrameTheme.Primary), cfgBody * 0.5f - 8f);
            Need("Cancel (configure)", W("tortal_ui_cancel", GiltFrameTheme.Primary), cfgBody * 0.5f - 8f);
            bool stacked = PortalUIManager.TogglesStacked(cfgBody);
            float toggle = stacked ? cfgBody : (cfgBody - 12f) * 0.5f;
            Need("PIN lock toggle", PortalUIManager.ToggleNeed(false), toggle);
            Need("Favorite toggle", PortalUIManager.ToggleNeed(true), toggle);

            widthFits = bad.Count == 0;
            return $"{TortalText.Language}: destination body {body:0} (list {left:0}, details {right:0}), strip {slim:0}, PIN {pinBody:0}, configure {cfgBody:0}{(stacked ? " (toggles stacked)" : "")}" +
                   (bad.Count == 0 ? "; every label fits" : "; TOO WIDE: " + string.Join(", ", bad));
        }

        static bool OnScreen(Rect r) =>
            r.x >= -0.5f && r.y >= -0.5f && r.xMax <= Screen.width + 0.5f && r.yMax <= Screen.height + 0.5f && r.height <= Screen.height + 0.5f;

        static string R(Rect r) => $"({r.x:0},{r.y:0} {r.width:0}x{r.height:0})";
    }
}
