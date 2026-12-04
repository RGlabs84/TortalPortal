using HarmonyLib;
using System;
using UnityEngine;

namespace TortalPortal
{
    // Menus schema v2 (1.7.0), rule 8 option (a) after Let It Grow 0.4.1 and Sailwright 0.1.1, for the windows that own
    // the player outright (PortalUIManager.IsModalOpen: the configuration window, the PIN window, the full-size picture).
    // The cursor half lives in InputFocusPatch (GameCamera.UpdateMouseCapture), and the "is the player typing" half
    // (Chat.HasFocus) already stopped most input for two of the three; these make it explicit and cover the wheel.
    //
    // The destination window is not modal on purpose: it opens as the player walks up and closes as they walk away, and
    // it lives beside the large map, which already keeps attacks, the hotbar, looking and the camera zoom off.
    [HarmonyPatch]
    public static class WindowInputPatch
    {
        // Player.TakeInput gates attacks, the hotbar, interaction and looking; PlayerController's gates walking.
        [HarmonyPatch(typeof(Player), "TakeInput")]
        [HarmonyPostfix]
        public static void Player_TakeInput_Postfix(ref bool __result)
        {
            try { if (PortalUIManager.IsModalOpen()) __result = false; }
            catch (Exception ex) { Plugin.Log.LogError($"TortalPortal: {nameof(Player_TakeInput_Postfix)} failed (non-fatal). Reason: {ex.Message}"); }
        }

        [HarmonyPatch(typeof(PlayerController), "TakeInput")]
        [HarmonyPostfix]
        public static void PlayerController_TakeInput_Postfix(ref bool __result)
        {
            try { if (PortalUIManager.IsModalOpen()) __result = false; }
            catch (Exception ex) { Plugin.Log.LogError($"TortalPortal: {nameof(PlayerController_TakeInput_Postfix)} failed (non-fatal). Reason: {ex.Message}"); }
        }

        // GameCamera.UpdateCamera reads the wheel for its zoom, and the large map reads it for its own. IMGUI scroll
        // views and the picture's live zoom read Event.ScrollWheel, not ZInput, so they still work. The private
        // Internal_ method, not the public one-line wrapper the JIT may inline past a patch.
        [HarmonyPatch(typeof(ZInput), "Internal_GetMouseScrollWheel")]
        [HarmonyPostfix]
        public static void ZInput_GetMouseScrollWheel_Postfix(ref float __result)
        {
            try { if (PortalUIManager.IsModalOpen()) __result = 0f; }
            catch (Exception ex) { Plugin.Log.LogError($"TortalPortal: {nameof(ZInput_GetMouseScrollWheel_Postfix)} failed (non-fatal). Reason: {ex.Message}"); }
        }

        // Rule 8b: Esc closes ours, not ours AND the pause menu. Vanilla's Menu.Update reads the same Esc and, with the
        // map closed under a modal window, would open the pause menu on the same press. Refused while any window of
        // ours is up and on the frame Esc closed one.
        [HarmonyPatch(typeof(Menu), nameof(Menu.Show))]
        [HarmonyPrefix]
        public static bool Menu_Show_Prefix()
        {
            try { return !PortalUIManager.IsUIVisible() && Time.frameCount != PortalUIManager.ClosedByEscFrame; }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: {nameof(Menu_Show_Prefix)} failed (non-fatal, the menu opens as usual). Reason: {ex.Message}");
                return true;
            }
        }

        // 9L without Jotunn: every time the game sets up a language, TortalPortal's words go into its dictionary,
        // English first and the language on top (Core/TortalLocalization.cs).
        [HarmonyPatch(typeof(Localization), nameof(Localization.SetupLanguage))]
        [HarmonyPostfix]
        public static void Localization_SetupLanguage_Postfix(Localization __instance, string language)
        {
            try { TortalLocalization.Apply(__instance, language); }
            catch (Exception ex) { Plugin.Log.LogWarning($"TortalPortal: Localization: {ex.Message}"); }
        }

        // 9L trap 2: the server's toasts arrive as English text (so a 1.6.6 client still reads them); a 1.7.0 client
        // shows them in its own language. Anything that is not one of ours passes untouched.
        [HarmonyPatch(typeof(MessageHud), nameof(MessageHud.ShowMessage))]
        [HarmonyPrefix]
        public static void MessageHud_ShowMessage_Prefix(ref string text)
        {
            try { text = TortalText.FromWire(text); }
            catch (Exception ex) { Plugin.Log.LogWarning($"TortalPortal: a message could not be translated (shown as sent): {ex.Message}"); }
        }
    }
}
