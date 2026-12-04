// Phase L (9L, 1.7.0): TortalPortal's words in every shipped language, in the live game, with no Jotunn.
// After Sailwright's PhasesI.cs and Njord's PhasesL.cs (libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md, "A mod without Jotunn").
//
// Boot: ten languages built in at every key, the player's override folder (the runner writes a Swedish file with one real
// key and one unknown, and a broken French file), the log line, the TEMPLATE-English.json the mod writes.
// For each of the ten: Localization.SetLanguage (the game settings' own path, 9L trap 5), then every token both ways
// (TortalText.L for the windows, Localization.Localize for "$tortal_..." the game itself would translate) against the repo's
// Translations/<Language>/tortalportal.json exactly; a message with $1 $2; the server's English toasts shown in the language
// (9L trap 2, through the real MessageHud); a biome in the game's own words; the gate hover texts; every button fits
// (rule 13); the destination window (a portal selected), the configuration window and the PIN window photographed in
// German, Russian, Chinese, Japanese and Korean, with a font report. Then the English fallback for a key the Swedish override
// lacks, and the language is put back.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using TortalPortal;
using UnityEngine;

namespace TortalAutoTest
{
    public partial class AutoTest
    {
        static readonly string[] Langs9L = { "English", "German", "French", "Spanish", "Portuguese_Brazilian", "Russian", "Polish", "Chinese", "Korean", "Japanese" };
        static readonly HashSet<string> ShotLangs = new HashSet<string> { "German", "Russian", "Chinese", "Japanese", "Korean" };
        static readonly Regex MissingToken = new Regex(@"\[tortal_[A-Za-z0-9_]+\]");

        IEnumerator PhaseL()
        {
            Localization loc = Localization.instance;
            string was = loc.GetSelectedLanguage();
            string dir = Environment.GetEnvironmentVariable("TP_AUTOTEST_TRANSLATIONS");
            int keys = TortalText.English.Count;
            Player p = Player.m_localPlayer;

            var expect = new Dictionary<string, Dictionary<string, string>>();
            foreach (string lang in Langs9L)
            {
                string path = dir != null ? Path.Combine(dir, lang, "tortalportal.json") : null;
                if (path != null && File.Exists(path)) expect[lang] = FlatJson.Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            Check(expect.Count == Langs9L.Length, "L: expected words read", $"{expect.Count} of {Langs9L.Length} language files from {dir ?? "(TP_AUTOTEST_TRANSLATIONS not set)"}");
            if (expect.Count == 0) yield break;

            var langs = TortalLocalization.Languages;
            bool allTen = Langs9L.All(l => langs.TryGetValue(l, out var d) && d.Count == keys);
            Check(allTen, "L: all ten languages built in, every key", string.Join(", ", langs.Select(kv => $"{kv.Key} {kv.Value.Count}")) + $" (of {keys})");
            Check(langs.TryGetValue("Swedish", out var sv) && sv.Count == 1, "L: a player's override folder adds a language",
                $"Swedish: {(sv != null ? sv.Count.ToString() : "not loaded")} key(s), want 1 (the unknown key in the same file is ignored)");
            string bep = ReadBepLog();
            Check(bep.Contains("broken.json skipped"), "L: a broken translation file is skipped with a warning", Line(bep, "broken.json skipped"));
            Check(bep.Contains("Localization: 11 languages"), "L: the log names the languages", Line(bep, "Localization: "));
            string template = Path.Combine(TortalLocalization.OverrideDir, TortalLocalization.TemplateFile);
            Dictionary<string, string> tpl = null;
            try { if (File.Exists(template)) tpl = FlatJson.Parse(File.ReadAllText(template, Encoding.UTF8)); } catch (Exception e) { Log("template: " + e.Message); }
            Check(tpl != null && tpl.Count == keys && tpl.All(kv => TortalText.English.TryGetValue(kv.Key, out var en) && en == kv.Value),
                "L: TEMPLATE-English.json is written with every English word", tpl == null ? $"{template} missing or unreadable" : $"{tpl.Count} of {keys} keys");

            // the portals phase U raised (the destination window needs one to open on)
            // the far portal is 300 m out and its zone unloads (gateFar goes null); its index entry is what the window lists
            bool haveGates = gateHome != null && Entry(FarTag) != null || gateHome != null && PortalRegistry.GetEntries().Any(e => e.Tag == FarTag);
            if (!haveGates) Result("NOTA", "L: windows on screen", "phase U did not raise the portals: the screenshots and hover texts are not assessed");
            else
            {
                // Phase U ended 20 m out (rule 12): back to the home gate, so a window opened on it stays open.
                yield return StandAt(gateHome);
                yield return WaitFor(() => PortalUIManager.IsUIVisible(), 6f);
                if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
                yield return Sec(0.3f);
            }

            foreach (string lang in Langs9L)
            {
                if (!expect.TryGetValue(lang, out var want)) continue;
                if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
                loc.SetLanguage(lang);
                yield return null;

                var bad = new List<string>();
                foreach (var kv in TortalText.English)
                {
                    string exp = Expect(want, kv.Key);
                    string own = TortalText.L(kv.Key);
                    string game = loc.Localize("$" + kv.Key);
                    if (own != exp) bad.Add($"{kv.Key}: L '{own}' want '{exp}'");
                    else if (game != exp && !exp.Contains("$")) bad.Add($"{kv.Key}: Localize '{game}' want '{exp}'");
                }
                Check(bad.Count == 0 && TortalText.Language == lang, $"L {lang}: every word as the file says",
                    bad.Count == 0 ? $"{keys} of {keys} tokens (TortalText.Language {TortalText.Language})" : $"{bad.Count} of {keys} wrong: " + string.Join(" || ", bad.Take(5)));

                // values: $1 and $2 in the language's own order
                string more = TortalText.L("tortal_msg_blocked_more", "Copper Ore, Tin Ore", 3);
                Check(more == Expect(want, "tortal_msg_blocked_more").Replace("$2", "3").Replace("$1", "Copper Ore, Tin Ore") && !more.Contains("$"),
                    $"L {lang}: a message with two values in its own order", more);

                // the server's English toast, through the real MessageHud, in this language (9L trap 2)
                string sent = TortalText.Wire("tortal_wire_gate_found", "Old Ruin 007");
                MessageHud.instance.ShowMessage(MessageHud.MessageType.Center, sent);
                string shownCentre = MessageHud.instance.m_messageCenterText != null ? MessageHud.instance.m_messageCenterText.text : "(no centre text)";
                string wantToast = Expect(want, "tortal_wire_gate_found").Replace("$1", "Old Ruin 007");
                Check(shownCentre == wantToast, $"L {lang}: the server's English toast shows in the language", $"sent '{sent}', shown '{shownCentre}'");
                string corpse = TortalText.FromWire(TortalText.Wire("tortal_wire_corpse_open_spawn_dungeon"));
                Check(corpse == Expect(want, "tortal_wire_corpse_open_spawn_dungeon"), $"L {lang}: a whole corpse-gate sentence matched back", corpse);
                Check(TortalText.FromWire("Some other mod's message") == "Some other mod's message", $"L {lang}: a message that is not ours passes untouched", "unchanged");

                string biome = TortalText.Biome(Heightmap.Biome.Meadows);
                Check(!string.IsNullOrEmpty(biome) && !biome.StartsWith("[") && biome == loc.Localize("$biome_meadows"), $"L {lang}: a biome in the game's own words", biome);

                yield return InGui(WidthReport);
                Check(widthFits, $"L {lang}: every button's words fit its window (rule 13)", guiAnswer ?? "no answer from OnGUI");

                if (haveGates && ShotLangs.Contains(lang))
                {
                    PortalUIManager.ShowUI(gateHome);
                    yield return Sec(0.4f);
                    var far = Entry(FarTag);
                    if (far != null) Queue(() => Ui.Select(far));
                    yield return Sec(1.2f);
                    string row = far != null ? far.Label : "";
                    Check(far != null && !MissingToken.IsMatch(row) && row.Contains(Expect(want, "tortal_ui_tag_locked")),
                        $"L {lang}: a destination row in the language", row.Replace("\n", " | "));
                    yield return Shot($"L-{lang}-destinations", null, keepHud: true);
                    TitleFooterFit(lang, "destination", PortalUIManager.DestinationWindowRect, "tortal_ui_title");

                    Queue(() => PortalUIManager.ShowConfigUI(gateHome));
                    yield return Sec(0.6f);
                    yield return Shot($"L-{lang}-configure", null, keepHud: true);
                    TitleFooterFit(lang, "configuration", PortalUIManager.ConfigWindowRect, "tortal_cfg_title");
                    Queue(Ui.CloseConfig);
                    yield return Sec(0.5f);

                    var locked = Entry(FarTag);
                    if (locked != null)
                    {
                        Queue(() => Ui.OpenPinModal(locked));
                        yield return Sec(0.6f);
                        yield return Shot($"L-{lang}-pin", null, keepHud: true);
                        TitleFooterFit(lang, "PIN", PortalUIManager.PinWindowRect, "tortal_pin_title");
                        Queue(Ui.ClosePinModal);
                        yield return Sec(0.4f);
                    }
                    PortalUIManager.HideUI();
                    Result("INFO", $"L {lang}: window font", FontReport(want));
                }
            }

            // A player's override (Swedish, one key) and the English under it.
            loc.SetLanguage("Swedish");
            yield return null;
            string svCancel = TortalText.L("tortal_ui_cancel");
            string svClose = TortalText.L("tortal_ui_close");
            Check(svCancel == "Avbryt" && svClose == TortalText.English["tortal_ui_close"], "L: a key the override lacks falls back to English",
                $"Swedish 'Cancel' '{svCancel}' (from the override), 'Close' '{svClose}' (English)");

            loc.SetLanguage(was);
            yield return null;
            Check(loc.GetSelectedLanguage() == was && TortalText.Language == was, "L: language put back",
                $"{loc.GetSelectedLanguage()}, 'Close' '{TortalText.L("tortal_ui_close")}'");
        }

        /// <summary>Rule 13 for the frame itself: the window is at least as wide as its title (clear of the corner
        /// ornament) and its footer need, in this language (both were clipped before 1.7.0's fix).</summary>
        static void TitleFooterFit(string lang, string which, Rect r, string titleKey)
        {
            float need = TortalWindow.MinWidth(TortalText.L(titleKey), TortalText.L("tortal_ui_footer"));
            Check(r.width + 0.5f >= Mathf.Min(need, Screen.width), $"L {lang}: the {which} window holds its title and footer",
                $"window {r.width:0} px, title and footer need {need:0} px");
        }

        static string Expect(Dictionary<string, string> want, string key) =>
            want.TryGetValue(key, out string w) && !string.IsNullOrEmpty(w) ? w : TortalText.English[key];

        static string ReadBepLog()
        {
            try
            {
                string path = Path.Combine(Paths.BepInExRootPath, "LogOutput.log");
                using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var r = new StreamReader(fs, Encoding.UTF8))
                    return r.ReadToEnd();
            }
            catch (Exception e) { return "(LogOutput.log unreadable: " + e.Message + ")"; }
        }

        static string Line(string text, string marker)
        {
            int i = text.IndexOf(marker, StringComparison.Ordinal);
            if (i < 0) return $"no '{marker}' line";
            int end = text.IndexOf('\n', i);
            return text.Substring(i, (end < 0 ? text.Length : end) - i).Trim();
        }

        /// <summary>Which font the windows draw with and whether it reports every glyph of the language's words. A dynamic
        /// font may still draw a glyph it reports missing (the OS fills it in): the screenshots decide.</summary>
        static string FontReport(Dictionary<string, string> want)
        {
            try
            {
                Font font = SharedUI.GiltFrameTheme.Value?.font ?? GUI.skin?.font;
                if (font == null) return "no font on the theme or the skin";
                string all = string.Concat(want.Values);
                font.RequestCharactersInTexture(all, 13);
                var missing = all.Where(c => !char.IsWhiteSpace(c) && !font.HasCharacter(c)).Distinct().Take(12).ToArray();
                return $"{font.name} (dynamic {font.dynamic}): {(missing.Length == 0 ? "every glyph reported" : $"reports missing {new string(missing)}")}";
            }
            catch (Exception e) { return "font check threw: " + e.Message; }
        }
    }
}
