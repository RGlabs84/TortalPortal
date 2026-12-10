// The joined test (1.7.1, run-join.ps1): a hidden dedicated server on THIS build and one real client on the RELEASED 1.7.0 DLL.
// It shows what HidePublicPortalsFromOthers does to a player nobody has updated: which portals their map marks, their
// destination window lists and a map click finds, with Smoothbrain's Guilds really installed on both sides.
// Shape from Njord's tools/njord-autotest/src/Multiplayer.cs (a server role that answers one routed RPC).
//
// Two clients on one Steam account share one Steam id, so the other builders are made up on the server: portals with their
// player ids as creator, and register rows (platform id, name) as if they had once connected. The client is NOT an admin.
//
//   session 1  setting off: everything public shows. On, nobody in a guild. On, the client's guild made live. Off again:
//              everything is back and no portal's ZDO was written. A stranger's portal still works to leave by. On, stop.
//   restart    the register files, the guilds and the setting come back from disk.
//   session 2  the same picture straight after the start; then the client is made an admin and sees everything.
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using TortalPortal;
using UnityEngine;

namespace TortalAutoTest
{
    public partial class AutoTest
    {
        static string MpRole => Environment.GetEnvironmentVariable("TP_MP_ROLE") ?? "";
        static string MpTarget => Environment.GetEnvironmentVariable("TP_MP_TARGET");
        static int MpSession => int.TryParse(Environment.GetEnvironmentVariable("TP_MP_SESSION"), out int s) ? s : 1;

        const long Stranger = 900001L, AdminBuilder = 900002L, Mate = 900003L, OtherGuildie = 900004L, OldMate = 900005L, NeverSeen = 900006L;
        const string AdminHost = "76561190000000002";   // made up; run-join.ps1 writes it to the throwaway server's adminlist

        // tag -> builder, in the order they stand round the client. 0 = creator 0, -1 = the client
        static readonly (string tag, long builder)[] Gates =
        {
            ("JT mine", -1L), ("JT stranger", Stranger), ("JT admin", AdminBuilder), ("JT nobody", 0L), ("JT mate", Mate),
            ("JT other guild", OtherGuildie), ("JT old mate", OldMate), ("JT never seen", NeverSeen), ("JT admins only", Stranger)
        };

        static readonly string[] AllPublic = Gates.Select(g => g.tag).Where(t => t != "JT admins only").ToArray();
        static readonly string[] OnNoGuild = { "JT mine", "JT admin", "JT nobody" };
        static readonly string[] OnWithGuild = { "JT mine", "JT admin", "JT nobody", "JT mate", "JT old mate" };
        static readonly string[] Everything = Gates.Select(g => g.tag).ToArray();

        // ------------------------------------------------------------------------------------------ server role

        IEnumerator JoinServerMain()
        {
            phase = "server";
            yield return WaitFor(() => ZNet.instance != null && ZRoutedRpc.instance != null && ZNet.instance.IsServer() && ZDOMan.instance != null, 900f);
            if (!waitOk) { Result("FAIL", "server up", "no ZNet within 900 s"); yield break; }
            ZRoutedRpc.instance.Register<string>("TPJ_Cmd", (sender, cmd) => StartCoroutine(Flat(JoinServerDo(sender, cmd), "server command")));
            Result("INFO", "server up", $"TortalPortal {BepInEx.Bootstrap.Chainloader.PluginInfos["wubarrk.TortalPortal"].Metadata.Version}");
            string req = Path.Combine(Out, "stop-request.txt"), saved = Path.Combine(Out, "stop-saved.txt");
            while (!finished)
            {
                yield return Sec(1f);
                if (!File.Exists(req)) continue;
                try { File.Delete(req); } catch { }
                string how;
                try { ZNet.instance.Save(true); how = "saved"; } catch (Exception e) { how = "save threw: " + e.Message; }
                File.WriteAllText(saved, how);
                yield return Sec(2f);
                Application.Quit();
                yield break;
            }
        }

        static ZDO GateZdo(string tag) => PlacementPatch.GetAllPortals().FirstOrDefault(z => z.GetString(ZDOVars.s_tag) == tag);

        /// <summary>Every staged portal as its ZDO holds it, so "nothing was written" can be compared as text.</summary>
        static string StoredState() => string.Join(" | ", Gates.Select(g =>
        {
            ZDO z = GateZdo(g.tag);
            return z == null ? g.tag + ": gone" : $"{g.tag}: {z.GetInt(PortalAccess.ZdoKey, 0)}/{z.GetInt(PortalAccess.GuildIdKey, 0)}/'{z.GetString(PortalAccess.GuildNameKey)}'/{(g.builder == -1L ? "client" : z.GetLong(ZDOVars.s_creator).ToString())} r{z.DataRevision}";
        }));

        static object GuildRef(string id, string name)
        {
            object r = Activator.CreateInstance(GuildsType("Guilds.PlayerReference"));
            r.GetType().GetField("id").SetValue(r, id);
            r.GetType().GetField("name").SetValue(r, name);
            return r;
        }
        static Type GuildsType(string name) => BepInEx.Bootstrap.Chainloader.PluginInfos["org.bepinex.plugins.guilds"].Instance.GetType().Assembly.GetType(name);
        static object GuildsCall(string method, params object[] args) =>
            GuildsType("Guilds.API").GetMethods(BindingFlags.Public | BindingFlags.Static).First(m => m.Name == method && m.GetParameters().Length == args.Length).Invoke(null, args);

        IEnumerator JoinServerDo(long sender, string cmd)
        {
            Log("server: " + cmd.Substring(0, Math.Min(60, cmd.Length)));
            string[] a = cmd.Split(';');
            string reply;
            ZNetPeer peer = ZNet.instance.GetPeer(sender);
            switch (a[0])
            {
                case "raise":
                {
                    long client = long.Parse(a[1], IC);
                    // The photographer writes a picture onto each new portal in its own time, which would move the revision StoredState compares.
                    Configuration.enablePortalCameraShot.Value = false;
                    yield return Sec(2f);
                    for (int i = 0; i < Gates.Length; i++)
                    {
                        string[] c = a[2 + i].Split(' ');
                        ZDO z = PortalMint.Create(new Vector3(float.Parse(c[0], IC), float.Parse(c[1], IC), float.Parse(c[2], IC)), Quaternion.Euler(0f, float.Parse(c[3], IC), 0f), Gates[i].tag, null, 0L, immune: true);
                        long builder = Gates[i].builder == -1L ? client : Gates[i].builder;
                        string tag = Gates[i].tag;
                        ServerPeers.ClaimAndWrite(z, d =>
                        {
                            d.Set(ZDOVars.s_creator, builder);
                            if (tag == "JT admins only") d.Set(PortalAccess.ZdoKey, (int)PortalAccessProfile.AdminsOnly);
                        });
                    }
                    // as if these four had connected since 1.7.1; OldMate is only known by name, NeverSeen not at all
                    PlayerNames.Get(1L);
                    foreach (var (id, name) in new[] { (Stranger, "Strangerson"), (AdminBuilder, "Adminson"), (Mate, "Matesson"), (OtherGuildie, "Othersson"), (OldMate, "Oldsson") }) PlayerNames.Names[id] = name;
                    PlayerNames.Save();
                    PlayerNames.RememberHost(Stranger, "76561190000000001");
                    PlayerNames.RememberHost(AdminBuilder, AdminHost);
                    PlayerNames.RememberHost(Mate, "76561190000000003");
                    PlayerNames.RememberHost(OtherGuildie, "76561190000000004");
                    yield return Sec(1f);
                    reply = "raised " + Gates.Count(g => GateZdo(g.tag) != null);
                    break;
                }
                case "set":
                    Configuration.hidePublicPortalsFromOthers.Value = a[1] == "on";   // live, at the next ordinary publish
                    reply = "set " + Configuration.hidePublicPortalsFromOthers.Value;
                    break;
                case "guild":
                {
                    var info = ZNet.instance.m_players.First(p => p.m_characterID == peer.m_characterID);
                    object mine = GuildsCall("CreateGuild", "Testers", GuildRef(info.m_userInfo.m_id.ToString(), info.m_name));
                    GuildsCall("AddPlayerToGuild", GuildRef("Steam_76561190000000003", "Matesson"), mine);
                    GuildsCall("AddPlayerToGuild", GuildRef("Steam_76561190000000005", "Oldsson"), mine);
                    GuildsCall("CreateGuild", "Others", GuildRef("Steam_76561190000000004", "Othersson"));
                    reply = "guilds " + ((ICollection)GuildsCall("GetGuilds")).Count;
                    break;
                }
                case "admin":
                    ZNet.instance.m_adminList.Add(peer.m_socket.GetHostName());
                    reply = "admin " + ZNet.instance.IsAdmin(peer.m_socket.GetHostName());
                    break;
                case "state": reply = StoredState(); break;
                case "register":
                {
                    string f = Path.Combine(BepInEx.Paths.ConfigPath, "TortalPortal", "playerhosts.json");
                    bool harvested = false;
                    for (int i = 0; i < 30 && !harvested; i++) { harvested = PlayerNames.HostOf(long.Parse(a[1], IC)) == peer.m_socket.GetHostName(); if (!harvested) yield return Sec(1f); }
                    reply = $"harvested {harvested}, on disk {File.Exists(f) && File.ReadAllText(f).Contains(a[1])}, setting {Configuration.hidePublicPortalsFromOthers.Value}, admin {ZNet.instance.IsAdmin(peer.m_socket.GetHostName())}";
                    break;
                }
                default: reply = "unknown command"; break;
            }
            ZRoutedRpc.instance.InvokeRoutedRPC(sender, "TPJ_Reply", reply);
        }

        // ------------------------------------------------------------------------------------------ client role

        static string joinReply;

        static IEnumerator Ask(string cmd)
        {
            joinReply = null;
            ZRoutedRpc.instance.InvokeRoutedRPC("TPJ_Cmd", cmd);
            yield return WaitFor(() => joinReply != null, 50f);
            if (joinReply == null) joinReply = "(no reply in 50 s)";
            Log("asked: " + joinReply);
        }

        IEnumerator JoinClientMain()
        {
            yield return RunPhase("J", "the released client joins the new server", JoinTheServer);
            if (!inWorld) yield break;
            if (MpSession == 1) yield return RunPhase("H", "HidePublicPortalsFromOthers, switched live", JoinHide);
            else yield return RunPhase("R", "after a server restart, then as an admin", JoinRestart);
        }

        IEnumerator JoinTheServer()
        {
            var profile = EnsureCharacter();
            Game.SetProfile(profile.GetFilename(), profile.m_fileSource);
            int c = MpTarget.LastIndexOf(':');
            string pw = Environment.GetEnvironmentVariable("TP_MP_PASSWORD") ?? "";
            typeof(FejdStartup).GetProperty("ServerPassword", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic).GetSetMethod(true).Invoke(null, new object[] { pw });
            ZNet.m_onlineBackend = OnlineBackendType.Steamworks;
            ZNet.SetServer(false, false, false, "", pw, null);
            ZNet.SetServerHost(MpTarget.Substring(0, c), int.Parse(MpTarget.Substring(c + 1), IC), OnlineBackendType.Steamworks);
            FejdStartup.instance.LoadMainScene();
            yield return WaitFor(() => Player.m_localPlayer != null && ZoneSystem.instance != null && ZoneSystem.instance.IsActiveAreaLoaded() && !Player.m_localPlayer.IsTeleporting(), 600f);
            string mine = BepInEx.Bootstrap.Chainloader.PluginInfos["wubarrk.TortalPortal"].Metadata.Version.ToString();
            Check(waitOk, "a released client gets into the new server", waitOk ? $"client TortalPortal {mine}" : $"not in within 600 s, status {ZNet.GetConnectionStatus()}");
            if (!waitOk) yield break;
            Check(mine == "1.7.0", "the client runs the released version", mine);
            ZRoutedRpc.instance.Register<string>("TPJ_Reply", (sender, r) => joinReply = r);
            yield return Sec(8f);
            Player.m_localPlayer.SetGodMode(true);
            Player.m_localPlayer.SetGhostMode(true);
            Check(!PortalAccess.IsServerAdmin(), "the client is not an admin", $"admin {PortalAccess.IsServerAdmin()}");
            Check(PortalAccess.GuildsInstalled, "Guilds is installed on the client", $"{PortalAccess.GuildsInstalled}");
            inWorld = true;
        }

        static string listedNow, markedNow, clickNow;

        /// <summary>What this player sees now: the staged tags in the destination window, on the map, and found by a map click.</summary>
        static IEnumerator See()
        {
            if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
            yield return null;
            PortalUIManager.ShowUI(gateHome);
            yield return Sec(0.5f);
            var index = PortalRegistry.GetEntries();
            Func<string, Vector3?> at = t => index.FirstOrDefault(e => e.Tag == t)?.Pos;
            listedNow = string.Join(", ", Everything.Where(t => Entry(t) != null));
            clickNow = string.Join(", ", Everything.Where(t => at(t).HasValue && Ui.FindEntryNear(at(t).Value, 4f)?.Tag == t));
            PortalUIManager.HideUI();
            yield return Sec(0.3f);
            PortalMapPins.Rebuild();
            markedNow = string.Join(", ", Everything.Where(t => at(t).HasValue && PortalMapPins.Pins.Any(p => p != null && Vector3.Distance(p.m_pos, at(t).Value) < 1f)));
        }

        static IEnumerator Expect(string[] want, string what)
        {
            string w = string.Join(", ", Everything.Where(want.Contains));
            float t0 = Time.realtimeSinceStartup;
            do { yield return See(); if (listedNow == w && markedNow == w && clickNow == w) break; yield return Sec(1.5f); }
            while (Time.realtimeSinceStartup - t0 < 75f);
            float took = Time.realtimeSinceStartup - t0;
            yield return Sec(3f);
            yield return See();     // and it stays so
            Check(listedNow == w, what + ": the destination window lists exactly these", $"want [{w}], got [{listedNow}], after {took:0} s");
            Check(markedNow == w, what + ": the main map marks exactly these", $"want [{w}], got [{markedNow}]");
            Check(clickNow == w, what + ": a map click finds exactly these", $"want [{w}], got [{clickNow}]");
        }

        static IEnumerator MapShot(string name)
        {
            Minimap.instance.SetMapMode(Minimap.MapMode.Large);
            Minimap.instance.CenterMap(Player.m_localPlayer.transform.position);
            Minimap.instance.m_largeZoom = Minimap.instance.m_minZoom;
            yield return Sec(1f);
            yield return Shot(name, null, keepHud: true);
            Minimap.instance.SetMapMode(Minimap.MapMode.Small);
        }

        IEnumerator JoinHide()
        {
            Player p = Player.m_localPlayer;
            long me = Game.instance.GetPlayerProfile().GetPlayerID();
            Vector3 here = p.transform.position;
            gateHome = Raise(here + Vector3.forward * 7f, Vector3.back, HomeTag);
            string cmd = "raise;" + me.ToString(IC);
            for (int i = 0; i < Gates.Length; i++)
            {
                float deg = i * 360f / Gates.Length + 20f;
                Vector3 g = OnGround(here + Quaternion.Euler(0f, deg, 0f) * Vector3.forward * 26f);
                cmd += string.Format(IC, ";{0:0.00} {1:0.00} {2:0.00} {3:0}", g.x, g.y, g.z, deg + 180f);
            }
            yield return Ask(cmd);
            Check(joinReply == "raised " + Gates.Length, "the staged portals stand", joinReply);
            yield return Expect(AllPublic, "setting off");
            yield return Ask("state");
            string before = joinReply;
            yield return MapShot("1-off");

            yield return Ask("set;on");
            yield return Expect(OnNoGuild, "on, in no guild");
            yield return MapShot("2-on-no-guild");
            Check(PortalRegistry.GetEntries().Count(e => Everything.Contains(e.Tag)) == Gates.Length, "every portal is still in the published index (hidden, not removed)", $"{PortalRegistry.GetEntries().Count(e => Everything.Contains(e.Tag))} of {Gates.Length}");

            yield return Ask("guild");
            Check(joinReply == "guilds 2", "two guilds made on the server", joinReply);
            yield return WaitFor(() => PortalAccess.TryOwnGuild(out _, out _), 30f);
            Check(waitOk, "the client knows its own guild", $"{waitOk}");
            yield return Expect(OnWithGuild, "on, in a guild");
            yield return MapShot("3-on-guild");

            // leaving by a portal you found: the gate in front of you is judged by its own ZDO
            TeleportWorld strange = UnityEngine.Object.FindObjectsByType<TeleportWorld>(FindObjectsSortMode.None).FirstOrDefault(t => t.GetComponent<ZNetView>().GetZDO()?.GetString(ZDOVars.s_tag) == "JT stranger");
            if (strange == null) Result("FAIL", "a stranger's portal still works to leave by", "no instance of it near the client");
            else
            {
                yield return StandAt(strange);
                yield return WaitFor(() => PortalUIManager.IsUIVisible(), 10f);
                Check(waitOk && PortalAccess.LocalMayUse(strange), "a stranger's portal still works to leave by", $"window opened {waitOk}");
                if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
                yield return PlaceAt(here, Vector3.forward);
            }

            yield return Ask("set;off");
            yield return Expect(AllPublic, "off again");
            yield return Ask("state");
            Check(joinReply == before && before.IndexOf("gone", StringComparison.Ordinal) < 0, "no portal was written to by the setting", joinReply == before ? "identical: " + before : $"before {before} || after {joinReply}");
            yield return Ask("register;" + me.ToString(IC));
            Check(joinReply.StartsWith("harvested True, on disk True"), "the client's platform id was read from its connection and saved", joinReply);
            yield return Ask("set;on");
            yield return Expect(OnWithGuild, "on before the restart");
            Result("INFO", "session 1 finished", "the server is restarted next");
        }

        IEnumerator JoinRestart()
        {
            long me = Game.instance.GetPlayerProfile().GetPlayerID();
            yield return WaitFor(() => UnityEngine.Object.FindObjectsByType<TeleportWorld>(FindObjectsSortMode.None).Any(t => t.GetComponent<ZNetView>().GetZDO()?.GetString(ZDOVars.s_tag) == HomeTag), 60f);
            gateHome = UnityEngine.Object.FindObjectsByType<TeleportWorld>(FindObjectsSortMode.None).FirstOrDefault(t => t.GetComponent<ZNetView>().GetZDO()?.GetString(ZDOVars.s_tag) == HomeTag);
            if (gateHome == null) { Result("FAIL", "the client's own gate after the restart", "not found near the spawn"); yield break; }
            yield return Ask("register;" + me.ToString(IC));
            Check(joinReply.Contains("setting True") && joinReply.Contains("admin False"), "the setting came back from the server's file", joinReply);
            yield return Expect(OnWithGuild, "after the restart");
            yield return Ask("admin");
            Check(joinReply == "admin True", "the client is put on the server's admin list", joinReply);
            yield return WaitFor(() => PortalAccess.IsServerAdmin(), 90f);
            Check(waitOk, "the client learns it is an admin", $"{waitOk}");
            yield return Expect(Everything, "as an admin");
            Result("INFO", "session 2 finished", "");
        }
    }
}
