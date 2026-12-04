using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using BepInEx;
using HarmonyLib;

namespace TortalPortal
{
    // 1.7.0 "9L" (libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md, section "A mod without Jotunn", after Njord 2.1.2's
    // Core/NjordLocalization.cs and Sailwright 0.1.1's Game/SailwrightLocalization.cs): every string a player sees is a
    // "tortal_" key in the player's game language.
    //
    // TortalPortal has no Jotunn, so it does what Jotunn does by hand: a Localization.SetupLanguage postfix
    // (WindowInputPatch) writes TortalPortal's words into Valheim's own dictionary, English first and the language on
    // top, so a key a language lacks stays English.
    //
    // Where a word comes from (later wins, key by key):
    //   1. English, compiled in below: always there, so a key can never show as "[tortal_...]".
    //   2. Translations/<Language>/tortalportal.json, embedded in the DLL (the English file is the source for translators).
    //   3. BepInEx/config/TortalPortal/Translations/<Language>/*.json on the player's machine: fix a word or add a
    //      language with no rebuild. A broken file is a warning and is skipped; unknown keys are ignored.
    //
    // Config names and descriptions, console commands and the log stay English (9L trap 6). Portal names are the
    // players' own words and are never translated (that includes the "Forgotten <Biome> Gate 001" names the concealed
    // seeding writes into the world: they are data, stored once, and the same for everyone).
    //
    // On the wire (9L trap 2): the SERVER sends its toasts as English text over vanilla's "Message" RPC (ServerPeers.Toast),
    // so a 1.6.6 client still reads them. The keys named tortal_wire_* are those English lines; a 1.7.0 client matches the
    // English back to its key in a MessageHud.ShowMessage prefix (FromWire) and shows it in its own language. Anything it
    // does not recognise is shown as sent.
    internal static class TortalText
    {
        public const string WirePrefix = "tortal_wire_";

        // The English source. Translations/English/tortalportal.json must say exactly the same (tools/check_translations.py).
        public static readonly Dictionary<string, string> English = new Dictionary<string, string>
        {
            // ---- the window frame, shared by every window
            { "tortal_ui_footer", "Esc closes · drag by any empty part to move" },
            { "tortal_ui_close", "Close" },
            { "tortal_ui_close_tip", "Close the window. Esc does the same." },
            { "tortal_ui_cancel", "Cancel" },

            // ---- the destination window (full list and favorites strip)
            { "tortal_ui_title", "Total Portal Control" },
            { "tortal_ui_favorites_title", "Favorites" },
            { "tortal_ui_search", "Search" },
            { "tortal_ui_search_tip", "Type part of a portal's name to filter the list." },
            { "tortal_ui_configure", "Configure" },
            { "tortal_ui_configure_tip", "Name, PIN and map icon of the portal you are standing at." },
            { "tortal_ui_collapse_tip", "Fold down to the favorites strip." },
            { "tortal_ui_expand_tip", "Open the full list: search, details and pictures." },
            { "tortal_ui_row_tip", "Click to select. On the map, click a portal's marker to select it and click it again to travel." },
            { "tortal_ui_heart_tip", "Mark or unmark this portal as a favorite. Only you see it." },
            { "tortal_ui_click_to_travel", "Click to travel" },
            { "tortal_ui_slim_row_tip", "One click travels. A locked portal asks for its PIN first." },
            { "tortal_ui_no_favorites", "No favorites in this world yet.\nOpen the full list with » and mark some portals with the heart." },
            { "tortal_ui_no_match", "Nothing matches that search." },
            { "tortal_ui_only_portal", "This is the only portal in the world." },
            { "tortal_ui_waiting_list", "Waiting for the server's portal list..." },
            { "tortal_ui_select_hint", "Select a portal from the list." },
            { "tortal_ui_reading", "Reading portal..." },
            { "tortal_ui_unreachable", "Could not reach that portal." },
            { "tortal_ui_no_snapshot", "No snapshot captured yet." },
            { "tortal_ui_image_hint", "click the image to view it full size" },
            { "tortal_ui_image_tip", "View the picture full size. The arrow keys flip through the portals." },
            { "tortal_ui_owner", "Owner" },
            { "tortal_ui_biome", "Biome" },
            { "tortal_ui_distance", "Distance" },
            { "tortal_ui_position", "Position" },
            { "tortal_ui_status", "Status" },
            { "tortal_ui_locked", "Locked" },
            { "tortal_ui_open", "Open" },
            { "tortal_ui_distance_m", "$1 m" },
            { "tortal_ui_tag_locked", "LOCKED" },
            { "tortal_ui_tag_found", "FOUND" },
            { "tortal_ui_unnamed", "Unnamed portal" },
            { "tortal_ui_unknown", "Unknown" },
            { "tortal_ui_here", "$1 (here)" },
            { "tortal_ui_pin", "PIN" },
            { "tortal_ui_unlock_teleport", "Unlock & Teleport" },
            { "tortal_ui_teleport", "Teleport" },
            { "tortal_ui_teleport_tip", "Travel to this portal now." },

            // ---- the quick PIN window
            { "tortal_pin_title", "PIN Required" },
            { "tortal_pin_unlock", "Unlock" },
            { "tortal_pin_unlock_tip", "Check the PIN and travel. Enter does the same." },
            { "tortal_pin_cancel_tip", "Back to the map without travelling. Esc does the same." },
            { "tortal_pin_reading", "Reading the portal..." },
            { "tortal_pin_hint", "Type the PIN; Enter unlocks." },

            // ---- the configuration window and its icon list
            { "tortal_cfg_title", "Portal Configuration" },
            { "tortal_cfg_name", "Portal name" },
            { "tortal_cfg_icon", "Map icon" },
            { "tortal_cfg_icon_default", "Default" },
            { "tortal_cfg_icon_default_tip", "No icon of its own: everyone sees the icon their own settings choose." },
            { "tortal_cfg_icon_arriving", "(arriving from the server...)" },
            { "tortal_cfg_icon_missing", "(not installed here)" },
            { "tortal_cfg_icon_more_tip", "Show every icon." },
            { "tortal_cfg_pin_on", "PIN lock: ON" },
            { "tortal_cfg_pin_off", "PIN lock: OFF" },
            { "tortal_cfg_pin_note", "A PIN is required from anyone but you and the server admins." },
            { "tortal_cfg_fav_on", "Favorite: ON" },
            { "tortal_cfg_fav_off", "Favorite: OFF" },
            { "tortal_cfg_fav_tip", "Mark this portal as a favorite in your own list. Only you see it." },
            { "tortal_cfg_save", "Save" },
            { "tortal_cfg_save_tip", "Write the name, PIN and icon to the portal and close." },
            { "tortal_cfg_cancel_tip", "Close without saving. Esc does the same." },
            { "tortal_cfg_access", "Access: $1" },
            { "tortal_cfg_access_tip", "Who may travel to this portal and leave by it. You and the server admins always may. Click to change. Guild is offered while you are in a guild (the Guilds mod)." },
            { "tortal_access_public", "Public" },
            { "tortal_access_owner", "Owner only" },
            { "tortal_access_guild", "Guild $1" },
            { "tortal_access_admins", "Admins only" },
            { "tortal_ui_access", "Access" },
            { "tortal_msg_restricted", "This portal is restricted: $1." },
            { "tortal_icons_title", "Map Icons" },
            { "tortal_icons_count", "Icons available: $1" },

            // ---- the full-size picture
            { "tortal_album_controls", "arrows flip through portals · Esc or a left click closes" },
            { "tortal_album_live_controls", "right-drag to look, wheel to zoom" },
            { "tortal_album_live", "LIVE" },
            { "tortal_album_going_live", "GOING LIVE" },

            // ---- what a gate says when looked at
            { "tortal_hover_silent_gate", "Silent gate" },
            { "tortal_hover_touch_runes", "Touch the runes" },
            { "tortal_hover_corpse_gate", "Corpse gate" },
            { "tortal_hover_travel_grave", "Travel to your grave" },
            { "tortal_hover_not_yours", "Not yours" },
            { "tortal_hover_one_way", "One way - it closes when your grave is emptied" },

            // ---- messages this client raises itself
            { "tortal_msg_still_reading", "Still reading that portal..." },
            { "tortal_msg_unreachable", "That portal could not be reached." },
            { "tortal_msg_wrong_pin", "Wrong PIN!" },
            { "tortal_msg_config_saved", "Portal configuration saved." },
            { "tortal_msg_lock_removed", "Portal lock removed." },
            { "tortal_msg_pin_set", "Portal PIN set." },
            { "tortal_msg_max_portals", "Maximum portals reached ($1)." },
            { "tortal_msg_ward_up", "Grave ward: $1 s" },
            { "tortal_msg_ward_fades", "The grave ward fades." },
            { "tortal_msg_blocked_unknown", "You are carrying something that can't go through a portal." },
            { "tortal_msg_blocked_list", "You can't teleport with: $1.\nStore or drop them to use the portal." },
            { "tortal_msg_blocked_more", "$1 and $2 more" },

            // ---- the server's English toasts, matched back on arrival (see the class comment)
            { "tortal_wire_gate_found", "Gate found: $1" },
            { "tortal_wire_corpse_open_bed", "A corpse gate has opened near your bed." },
            { "tortal_wire_corpse_open_spawn", "A corpse gate has opened at the world spawn." },
            { "tortal_wire_corpse_open_bed_dungeon", "A corpse gate has opened near your bed. It comes out at the dungeon entrance." },
            { "tortal_wire_corpse_open_spawn_dungeon", "A corpse gate has opened at the world spawn. It comes out at the dungeon entrance." },
            { "tortal_wire_grave_recovered", "Your grave has been recovered - the corpse gate has closed." },
            { "tortal_wire_gate_closed", "The corpse gate has closed." },
        };

        private static Dictionary<string, string> _current = English;

        /// <summary>The language TortalPortal's words are in now (the last Localization.SetupLanguage).</summary>
        public static string Language { get; private set; } = "English";

        /// <summary>Bumped every time the words change, so text built once (the destination rows) knows to rebuild.</summary>
        public static int Revision { get; private set; }

        internal static void SetCurrent(string language, Dictionary<string, string> words)
        {
            Language = language ?? "English";
            _current = words ?? English;
            Revision++;
        }

        /// <summary>A TortalPortal word in the player's language, $1.. replaced by <paramref name="words"/>. Never throws;
        /// an unknown key comes back as itself. The windows use this, not Localize: no LRU churn every frame, and a portal
        /// name with a '$' in it is never read as a token.</summary>
        public static string L(string key, params object[] words)
        {
            if (key == null) return string.Empty;
            if (!_current.TryGetValue(key, out string text) && !English.TryGetValue(key, out text))
                text = key;
            return Insert(text, words);
        }

        /// <summary>The English line of a key with its values in, for a message that travels to another machine.</summary>
        public static string Wire(string key, params object[] words)
        {
            if (!English.TryGetValue(key, out string text)) text = key;
            return Insert(text, words);
        }

        private static string Insert(string text, object[] words)
        {
            if (words == null) return text;
            for (int i = words.Length - 1; i >= 0; i--)          // highest first, so "$1" never eats the start of "$10"
                text = text.Replace("$" + (i + 1), Word(words[i]));
            return text;
        }

        private static string Word(object w)
        {
            if (w == null) return string.Empty;
            if (w is IFormattable f) return f.ToString(null, CultureInfo.InvariantCulture);
            return w.ToString();
        }

        /// <summary>A biome in the game's own words ($biome_meadows ...), or spelled out when the game has none for it.</summary>
        public static string Biome(Heightmap.Biome biome)
        {
            try
            {
                if (biome != Heightmap.Biome.None && Localization.instance != null)
                {
                    string s = Localization.instance.Localize("$biome_" + biome.ToString().ToLowerInvariant());
                    if (!string.IsNullOrEmpty(s) && !s.StartsWith("[", StringComparison.Ordinal)) return s;
                }
            }
            catch { }

            string raw = biome.ToString();
            var sb = new StringBuilder(raw.Length + 4);
            for (int i = 0; i < raw.Length; i++)
            {
                if (i > 0 && char.IsUpper(raw[i])) sb.Append(' ');
                sb.Append(raw[i]);
            }
            return sb.ToString();
        }

        private static List<KeyValuePair<string, Regex>> _wire;

        /// <summary>A message as the server sent it (English), in the player's language when it is one of ours.</summary>
        public static string FromWire(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;

            try
            {
                if (_wire == null)
                {
                    var list = new List<KeyValuePair<string, Regex>>();
                    foreach (var kv in English)
                    {
                        if (!kv.Key.StartsWith(WirePrefix, StringComparison.Ordinal)) continue;
                        string pattern = "^" + Regex.Escape(kv.Value) + "$";
                        for (int i = 1; i <= 9; i++)
                            pattern = pattern.Replace(Regex.Escape("$" + i), "(?<w" + i + ">.+?)");
                        list.Add(new KeyValuePair<string, Regex>(kv.Key, new Regex(pattern, RegexOptions.CultureInvariant | RegexOptions.Singleline)));
                    }
                    _wire = list;
                }

                foreach (var kv in _wire)
                {
                    Match m = kv.Value.Match(text);
                    if (!m.Success) continue;
                    var words = new List<object>();
                    for (int i = 1; i <= 9 && m.Groups["w" + i].Success; i++)
                        words.Add(m.Groups["w" + i].Value);
                    return L(kv.Key, words.ToArray());
                }
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"TortalPortal: a message from the server was shown as sent: {e.Message}");
            }

            return text;
        }
    }

    internal static class TortalLocalization
    {
        public const string ResourcePrefix = "TortalPortal.Translations.";
        public const string TemplateFile = "TEMPLATE-English.json";
        public static string OverrideDir => Path.Combine(Paths.ConfigPath, "TortalPortal", "Translations");

        /// <summary>Every language TortalPortal knows and its words: English, the built-in nine, and the player's overrides.</summary>
        public static readonly Dictionary<string, Dictionary<string, string>> Languages =
            new Dictionary<string, Dictionary<string, string>>();

        private static readonly AccessTools.FieldRef<Localization, Dictionary<string, string>> Translations =
            AccessTools.FieldRefAccess<Localization, Dictionary<string, string>>("m_translations");

        private static bool _setUp;

        /// <summary>From Plugin.Awake: reads the built-in and the override files once.</summary>
        public static void Setup()
        {
            if (_setUp) return;
            _setUp = true;

            Languages.Clear();
            Languages["English"] = new Dictionary<string, string>(TortalText.English);

            try { LoadEmbedded(); }
            catch (Exception e) { Plugin.Log?.LogWarning($"TortalPortal: built-in translations not loaded (English stays): {e.Message}"); }

            try { LoadOverrides(); }
            catch (Exception e) { Plugin.Log?.LogWarning($"TortalPortal: translation overrides not loaded: {e.Message}"); }

            var parts = new List<string>();
            foreach (var kv in Languages) parts.Add($"{kv.Key} {kv.Value.Count}");
            Plugin.Log?.LogInfo($"TortalPortal: Localization: {Languages.Count} languages ({string.Join(", ", parts)}) of {TortalText.English.Count} tokens.");

            WriteTemplate();
        }

        /// <summary>The words for <paramref name="language"/>: English under the language (or an English override file).</summary>
        public static Dictionary<string, string> WordsFor(string language)
        {
            var words = new Dictionary<string, string>(TortalText.English);
            if (string.IsNullOrEmpty(language) || !Languages.TryGetValue(language, out var lang)) return words;
            foreach (var kv in lang) words[kv.Key] = kv.Value;
            return words;
        }

        /// <summary>From the Localization.SetupLanguage postfix and from Awake: puts TortalPortal's words for
        /// <paramref name="language"/> into Valheim's dictionary and empties its cache. SetLanguage clears the dictionary
        /// first, so English is written again every time (that is the fallback).</summary>
        public static void Apply(Localization loc, string language)
        {
            if (!_setUp) Setup();

            if (string.IsNullOrEmpty(language))
            {
                try { language = loc?.GetSelectedLanguage(); } catch { language = null; }
            }
            if (string.IsNullOrEmpty(language)) language = TortalText.Language;

            Dictionary<string, string> words = WordsFor(language);
            TortalText.SetCurrent(language, words);

            if (loc == null) return;

            try
            {
                Dictionary<string, string> map = Translations(loc);
                foreach (var kv in words) map[kv.Key] = kv.Value;
                object cache = AccessTools.Field(typeof(Localization), "m_cache")?.GetValue(loc);
                cache?.GetType().GetMethod("EvictAll")?.Invoke(cache, null);
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"TortalPortal: could not add its words to the game's dictionary: {e.Message}");
            }
        }

        private static void LoadEmbedded()
        {
            Assembly asm = typeof(TortalLocalization).Assembly;
            foreach (string name in asm.GetManifestResourceNames())
            {
                if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal) || !name.EndsWith(".json", StringComparison.Ordinal)) continue;
                string lang = name.Substring(ResourcePrefix.Length, name.Length - ResourcePrefix.Length - ".json".Length);
                try
                {
                    using (Stream s = asm.GetManifestResourceStream(name))
                    using (var r = new StreamReader(s, Encoding.UTF8))
                        Merge(lang, r.ReadToEnd(), "built-in " + lang);
                }
                catch (Exception e)
                {
                    Plugin.Log?.LogWarning($"TortalPortal: built-in {lang} translation skipped: {e.Message}");
                }
            }
        }

        private static void LoadOverrides()
        {
            string root = OverrideDir;
            if (!Directory.Exists(root)) return;

            foreach (string dir in Directory.GetDirectories(root))
            {
                string lang = Path.GetFileName(dir);
                foreach (string file in Directory.GetFiles(dir, "*.json"))
                {
                    try
                    {
                        Merge(lang, File.ReadAllText(file, Encoding.UTF8), file);
                        Plugin.Log?.LogInfo($"TortalPortal: translation override loaded: {lang}/{Path.GetFileName(file)}");
                    }
                    catch (Exception e)
                    {
                        Plugin.Log?.LogWarning($"TortalPortal: translation override {file} skipped: {e.Message}");
                    }
                }
            }
        }

        private static void Merge(string lang, string json, string source)
        {
            if (string.IsNullOrEmpty(lang) || !char.IsUpper(lang[0]))
            {
                Plugin.Log?.LogWarning($"TortalPortal: {source}: '{lang}' is not a Valheim language name (e.g. German, Portuguese_Brazilian); skipped.");
                return;
            }

            Dictionary<string, string> parsed = FlatJson.Parse(json);
            if (!Languages.TryGetValue(lang, out var words)) Languages[lang] = words = new Dictionary<string, string>();

            int unknown = 0;
            foreach (var kv in parsed)
            {
                string key = kv.Key.TrimStart('$');
                if (string.IsNullOrEmpty(kv.Value)) continue;            // empty = "not translated yet": English shows
                if (!TortalText.English.ContainsKey(key)) { unknown++; continue; }
                words[key] = kv.Value;
            }
            if (unknown > 0) Plugin.Log?.LogWarning($"TortalPortal: {source}: {unknown} unknown key(s) ignored.");
        }

        // The current English source next to the overrides, for anyone writing a translation. It sits at the folder's top
        // level, where nothing is loaded from, and is rewritten only when the English changed.
        private static void WriteTemplate()
        {
            try
            {
                string text = FlatJson.Write(TortalText.English);
                string path = Path.Combine(OverrideDir, TemplateFile);
                if (File.Exists(path) && File.ReadAllText(path, Encoding.UTF8) == text) return;
                Directory.CreateDirectory(OverrideDir);
                File.WriteAllText(path, text, new UTF8Encoding(false));
            }
            catch (Exception e)
            {
                Plugin.Log?.LogWarning($"TortalPortal: translation template not written (non-fatal): {e.Message}");
            }
        }
    }

    /// <summary>
    /// A JSON object of string values, nothing more: what a translation file is (Njord 2.1.2's FlatJson). Anything else
    /// (a nested object, a number, a trailing comma) is an error, and the file is skipped with a warning.
    /// </summary>
    internal static class FlatJson
    {
        public static Dictionary<string, string> Parse(string json)
        {
            var result = new Dictionary<string, string>();
            int i = 0;
            if (json == null) throw new FormatException("empty file");
            if (json.Length > 0 && json[0] == '﻿') i++;   // a BOM is tolerated here; check_translations refuses it in the repo

            Skip(json, ref i);
            Expect(json, ref i, '{');
            Skip(json, ref i);
            if (Peek(json, i) == '}') { i++; return End(json, i, result); }

            while (true)
            {
                Skip(json, ref i);
                string key = ReadString(json, ref i);
                Skip(json, ref i);
                Expect(json, ref i, ':');
                Skip(json, ref i);
                string value = ReadString(json, ref i);
                result[key] = value;
                Skip(json, ref i);
                char c = Peek(json, i);
                if (c == ',') { i++; continue; }
                if (c == '}') { i++; return End(json, i, result); }
                throw new FormatException($"',' or '}}' expected at character {i}");
            }
        }

        private static Dictionary<string, string> End(string json, int i, Dictionary<string, string> result)
        {
            Skip(json, ref i);
            if (i < json.Length) throw new FormatException($"text after the closing '}}' at character {i}");
            return result;
        }

        private static char Peek(string s, int i) => i < s.Length ? s[i] : '\0';

        private static void Skip(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        private static void Expect(string s, ref int i, char c)
        {
            if (Peek(s, i) != c) throw new FormatException($"'{c}' expected at character {i}");
            i++;
        }

        private static string ReadString(string s, ref int i)
        {
            Expect(s, ref i, '"');
            var sb = new StringBuilder();
            while (true)
            {
                if (i >= s.Length) throw new FormatException("a string never ends");
                char c = s[i++];
                if (c == '"') return sb.ToString();
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) throw new FormatException("a string never ends");
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'u':
                        if (i + 4 > s.Length) throw new FormatException("a \\u escape is cut short");
                        sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture));
                        i += 4;
                        break;
                    default: throw new FormatException($"unknown escape \\{e} at character {i - 1}");
                }
            }
        }

        public static string Write(Dictionary<string, string> words)
        {
            var sb = new StringBuilder("{\n");
            int n = 0;
            foreach (var kv in words)
            {
                sb.Append("  ").Append(Quote(kv.Key)).Append(": ").Append(Quote(kv.Value));
                sb.Append(++n < words.Count ? ",\n" : "\n");
            }
            return sb.Append("}\n").ToString();
        }

        private static string Quote(string s)
        {
            var sb = new StringBuilder("\"");
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.Append('"').ToString();
        }
    }
}
