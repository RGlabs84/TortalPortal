using HarmonyLib;
using UnityEngine;
using System;
using System.Collections;
using System.Collections.Generic;

namespace TortalPortal
{
    [HarmonyPatch]
    public static class PlacementPatch
    {
        // The other end of ZNet_Start_Postfix. Leaving a world has to shut our windows explicitly: the UI
        // object is DontDestroyOnLoad and would otherwise carry an open window onto the main menu, where
        // there is no portal to walk away from and no way to dismiss it. OnGUI guards this too, but doing
        // it here means the window is gone on the frame the session ends rather than the frame after.
        [HarmonyPatch(typeof(ZNet), "Shutdown")]
        [HarmonyPostfix]
        public static void ZNet_Shutdown_Postfix()
        {
            try
            {
                PortalUIManager.HideUI();

                // Both hold state belonging to the server just left - a name register and a running export
                // routine. Carrying either into the next world would have one world answering for another.
                PlayerNames.Reset();
                PortalExport.Reset();
                PortalMapPins.Reset();
                CorpseRun.Reset();
                ConcealedPortals.Reset();
                PortalHealth.Reset();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: {nameof(ZNet_Shutdown_Postfix)} failed (non-fatal). Reason: {ex}");
            }
        }

        [HarmonyPatch(typeof(ZNet), nameof(ZNet.Start))]
        [HarmonyPostfix]
        public static void ZNet_Start_Postfix()
        {
            try
            {
                PortalRegistry.OnZNetStart();
                // Before the dedicated-server bail-out below: the RPC handlers are precisely the part a
                // dedicated server DOES run.
                SectorSubscription.OnZNetStart();
                ScatterCommand.OnZNetStart();
                TortalPinLibrary.OnZNetStart();
                PlayerNames.OnZNetStart();
                PortalExport.OnZNetStart();
                PortalMapPins.OnZNetStart();
                CorpseRun.OnZNetStart();
                ConcealedPortals.OnZNetStart();
                PortalHealth.OnZNetStart();
                InitializeBackgroundSnapshot();
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: {nameof(ZNet_Start_Postfix)} failed. Reason: {ex}");
            }
        }

        [HarmonyPatch(typeof(Player), nameof(Player.UpdatePlacement))]
        [HarmonyPrefix]
        public static void Player_UpdatePlacement_Prefix(Player __instance, ref bool __state)
        {
            try
            {
                if (!__instance.m_placementMarkerInstance) return;

                Piece piece = __instance.m_placementMarkerInstance.GetComponent<Piece>();
                if (piece != null && piece.GetComponent<TeleportWorld>() != null)
                {
                    __state = true; // We are placing a portal
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: {nameof(Player_UpdatePlacement_Prefix)} failed (non-fatal). Reason: {ex}");
            }
        }

        // The cap has to be refused on TryPlacePiece, never on PlacePiece. PlacePiece returns void - it is
        // only the instantiate step - and what the player actually pays against is TryPlacePiece's bool:
        //
        //     if (TryPlacePiece(selectedPiece)) { ConsumeResources(...); UseStamina(...); RaiseSkill(...); }
        //
        // Refusing PlacePiece skipped the portal and left that whole tail running, so a capped player was
        // charged the wood and the surtling cores for a portal that was never built. Saying no here, with
        // __result false, is the only refusal vanilla reads as "nothing happened".
        [HarmonyPatch(typeof(Player), nameof(Player.TryPlacePiece))]
        [HarmonyPrefix]
        public static bool Player_TryPlacePiece_Prefix(Player __instance, Piece piece, ref bool __result)
        {
            try
            {
                if (piece == null || piece.GetComponent<TeleportWorld>() == null) return true;
                // Not ours, so not under our cap (and not counted towards it either - see GetAllPortals).
                if (SkippedPortals.IsSkippedName(piece.name)) return true;

                int maxPortals = Configuration.maxPortalsPerPlayer.Value;
                if (maxPortals <= 0 || Configuration.IsAdmin()) return true;

                long playerID = Game.instance.GetPlayerProfile().GetPlayerID();
                int owned = CountPlayerPortals(playerID);
                if (owned < maxPortals) return true;

                __instance.Message(MessageHud.MessageType.Center, TortalText.L("tortal_msg_max_portals", maxPortals));
                __result = false;
                LogRefusal(playerID, maxPortals, owned);
                return false;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: {nameof(Player_TryPlacePiece_Prefix)} failed, falling back to vanilla placement. Reason: {ex}");
                return true;
            }
        }

        // Refusals are logged, at Info, and the line is worth every character of it. A refusal looks
        // identical from outside whether the number came from the server or the client invented it, and
        // whether the player is an admin whose bypass failed or simply is not an admin - and that ambiguity
        // is exactly what made "admins are being capped" take a release to pin down. So the line says all
        // three: what was counted, what the limit was, and what each authority thinks of the player.
        //
        // Keyed on the verdict rather than rate-limited by time, so a player leaning on the mouse button
        // writes one line, not one per click, while a cap that CHANGES underneath them still gets recorded.
        private static long _lastRefusalKey = long.MinValue;

        private static void LogRefusal(long playerID, int cap, int owned)
        {
            try
            {
                long key = ((long)cap << 32) ^ (uint)owned;
                if (key == _lastRefusalKey) return;
                _lastRefusalKey = key;

                Plugin.Log.LogInfo(
                    $"TortalPortal: refused a portal - player {playerID} owns {owned} of a maximum {cap}. " +
                    $"AdminBypass={(Configuration.adminBypass != null && Configuration.adminBypass.Value)}, " +
                    $"ServerSync says admin={Configuration.configSync.IsAdmin}, " +
                    $"the game's own admin list says admin={Configuration.LocalPlayerIsServerAdmin()}. " +
                    "If that limit is not the number set on the SERVER, this client is enforcing one of its " +
                    "own - check LockConfiguration.");
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"TortalPortal: could not log a portal-cap refusal (non-fatal). Reason: {ex.Message}");
            }
        }

        // Reached only when the portal really was instantiated: TryPlacePiece is vanilla's sole caller and it
        // gets here only once every placement check has passed, ours included, so the photograph needs no
        // separate "was it allowed" flag carried down from a prefix.
        [HarmonyPatch(typeof(Player), nameof(Player.PlacePiece))]
        [HarmonyPostfix]
        public static void Player_PlacePiece_Postfix(Piece piece, Vector3 pos)
        {
            try
            {
                if (piece == null) return;

                TeleportWorld twPrefab = piece.GetComponent<TeleportWorld>();
                if (twPrefab != null && Configuration.enablePortalCameraShot.Value && !SkippedPortals.IsSkippedName(piece.name))
                {
                    // Delay screenshot slightly to ensure piece is fully initialized in the world
                    Plugin.Instance.StartCoroutine(FindAndSnapshotRoutine(pos));
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: {nameof(Player_PlacePiece_Postfix)} failed (non-fatal). Reason: {ex}");
            }
        }

        private static IEnumerator FindAndSnapshotRoutine(Vector3 pos)
        {
            yield return new WaitForSeconds(0.5f); // Wait for instantiation and physics

            Collider[] cols = Physics.OverlapSphere(pos, 2f);
            TeleportWorld instantiatedPortal = null;
            foreach (Collider c in cols)
            {
                TeleportWorld tw = c.GetComponentInParent<TeleportWorld>();
                // A skipped gate standing beside the new one is not the portal that was just placed.
                if (tw != null && !SkippedPortals.IsSkipped(tw))
                {
                    instantiatedPortal = tw;
                    break;
                }
            }

            if (instantiatedPortal != null)
            {
                yield return Plugin.Instance.StartCoroutine(TakeSnapshotRoutine(instantiatedPortal.transform));
            }
        }

        // Every portal this peer knows about. On the server that is the whole world; on a client it is the
        // portals loaded around them, which is all a client is ever sent - see PortalRegistry for why the
        // destination list cannot be built from this.
        // Every portal in the world this peer knows of - minus the corpse gates and the concealed gates, unless
        // asked for. Both are portal prefabs sitting in the same registry, and neither is a public portal: a
        // corpse gate is private, temporary and server-owned, and a concealed gate is one nobody has been told
        // about yet. Neither has any place in the destination index, on the map, in the export or in anyone's
        // cap count, and THIS is the filter that keeps them out of all four - the index is built from what this
        // returns. The corpse run, the concealed register and the health scan ask for them explicitly.
        //
        // Gates on SkipPortalPrefabs are dropped whatever is asked for: they belong to another mod (or to
        // vanilla), so nothing of ours - index, map, export, cap, health scan - has any business with them.
        public static List<ZDO> GetAllPortals(bool includeCorpseGates = false, bool includeConcealed = false)
        {
            List<ZDO> all = GetAllPortalsRaw();
            if (includeCorpseGates && includeConcealed && !SkippedPortals.Any) return all;

            List<ZDO> kept = new List<ZDO>(all.Count);
            foreach (ZDO zdo in all)
            {
                if (SkippedPortals.IsSkipped(zdo)) continue;
                if (!includeCorpseGates && CorpseRun.IsCorpseGate(zdo)) continue;
                if (!includeConcealed && ConcealedPortals.IsConcealed(zdo)) continue;
                kept.Add(zdo);
            }
            return kept;
        }

        private static List<ZDO> GetAllPortalsRaw()
        {
            List<ZDO> allZdos = new List<ZDO>();
            if (ZDOMan.instance == null) return allZdos;

            // ZDOMan keeps its own portal registry, maintained as ZDOs are loaded, received and destroyed. It
            // covers every prefab in Game.PortalPrefabHash, so modded portal pieces come along for free, and
            // it does not walk every sector in the world the way the prefab scan below does. On 1.0 that
            // registry is bucketed per sector (GetPortals() returns the Dictionary<SectorIndex, List<ZDO>>);
            // GetPortalList() flattens it into a fresh list, which is the shape this always wanted.
            List<ZDO> known = ZDOMan.instance.GetPortalList();
            if (known != null)
            {
                foreach (ZDO zdo in known)
                {
                    if (zdo != null && zdo.IsValid()) allZdos.Add(zdo);
                }
            }
            if (allZdos.Count > 0) return allZdos;

            // Belt and braces for a world that somehow loaded without that list populated.
            int index = 0;
            while (!ZDOMan.instance.GetAllZDOsWithPrefabIterative("portal_wood", allZdos, ref index)) { }
            index = 0;
            while (!ZDOMan.instance.GetAllZDOsWithPrefabIterative("portal_stone", allZdos, ref index)) { }
            index = 0;
            while (!ZDOMan.instance.GetAllZDOsWithPrefabIterative("portal_blackmarble", allZdos, ref index)) { }

            return allZdos;
        }

        // Counted from two sources, because on a client neither one is complete.
        //
        // The synced index is the server's whole-world view, so it is the only thing that knows about a gate
        // the player raised a thousand metres away and has not stood near since - which is exactly what a cap
        // is meant to catch. What it cannot know is a portal placed in the last few seconds, because the
        // server republishes on an interval.
        //
        // The local ZDOs are the mirror image: current to the frame, but on a dedicated server they only ever
        // cover what is loaded around the player. Counting those alone is what let a capped player keep
        // building simply by walking somewhere else first.
        //
        // Union by ZDOID rather than adding the two totals, since anything nearby appears in both.
        private static int CountPlayerPortals(long playerID)
        {
            // Without this a profile carrying no ID would match every portal that records no creator.
            if (playerID == 0) return 0;

            HashSet<ZDOID> owned = new HashSet<ZDOID>();

            foreach (PortalRegistry.Entry e in PortalRegistry.GetEntries())
            {
                if (e.CreatorId == playerID) owned.Add(e.Id);
            }

            foreach (ZDO zdo in GetAllPortals())
            {
                if (zdo.GetLong(ZDOVars.s_creator) == playerID) owned.Add(zdo.m_uid);
            }

            return owned.Count;
        }

        private static IEnumerator TakeSnapshotRoutine(Transform portalTransform)
        {
            yield return new WaitForEndOfFrame(); // wait a frame
            TakeSnapshotCore(portalTransform);
        }

        // How often the backfill looks around for a portal that has never been photographed. Has come down
        // twice by request: 15s originally, 12.5s in 1.1.2, and 10.5s now - a further ~16% - because with
        // the anchor walking the far portals the whole world fills at this cadence, not just the cluster
        // around the player.
        //
        // Two kinds of portal get filled in per tick: the ones spawned around this player (the ordinary
        // pass, CollectLoadedPortals), and ONE portal nobody is near, loaded briefly through SnapshotAnchor,
        // photographed and unloaded again - from local memory on the hosting player, over a
        // SectorSubscription on a client of a dedicated server.
        private const float BackfillScanSeconds = 10.5f;

        // The settle budget and rebuild-check radius are synced dials now (AnchorSettleBudgetSeconds,
        // AnchorSettleRadius), read through Configuration's NaN-proof clamped accessors at each use - a
        // dial can change mid-session and the next attempt honours it.
        //
        // The area is considered settled when, this many consecutive polls (at 0.25s each), the sector
        // holds a stable number of ZDOs, every one of them has an instance, and no heightmap nearby has a
        // rebuild queued. IsAreaReady alone lied on dedicated servers: it judges only the ZDOs that have
        // ARRIVED so far, so early in the stream a half-empty area reads as complete - which is exactly
        // what the half-loaded pictures were. Stability catches in-flight arrivals; the heightmap check
        // catches terrain edits (TerrainComp) that landed but have not rebuilt their mesh yet.
        private const int AnchorSettledPolls = 6;

        private static Coroutine _snapshotRoutine;

        public static void InitializeBackgroundSnapshot()
        {
            // A snapshot is a camera render, so only a peer that actually draws the world can take one. A
            // dedicated server draws nothing - which is why 1.0.0, where this ran server-side only, left
            // every portal on a dedicated server without a photograph indefinitely.
            if (ZNet.instance == null || ZNet.instance.IsDedicated()) return;

            // ZNet.Start runs again on every world load; these coroutines live on the plugin object, which
            // does not get torn down with the world - as does every scrap of static state below, so a
            // give-up on one server must not carry into the next world, nor a stopped routine's anchor.
            SnapshotAnchor.Clear();
            _farShotsGivenUp = false;
            _farShotTimeouts = 0;

            if (_snapshotRoutine != null) Plugin.Instance.StopCoroutine(_snapshotRoutine);
            _snapshotRoutine = Plugin.Instance.StartCoroutine(BackgroundSnapshotRoutine());
        }

        private static IEnumerator BackgroundSnapshotRoutine()
        {
            float nextRefresh = Time.realtimeSinceStartup + 60f;

            while (true)
            {
                yield return new WaitForSeconds(BackfillScanSeconds);

                if (!Configuration.enablePortalCameraShot.Value ||
                    ZNetScene.instance == null || ZDOMan.instance == null || Player.m_localPlayer == null)
                {
                    continue;
                }

                // Gaps first. A world that already had portals when the mod was installed has none of them
                // photographed, and this is what fills them in: each player shoots the portals loaded around
                // them, so between everyone playing the network completes itself.
                yield return Plugin.Instance.StartCoroutine(SnapshotLoadedPortals(missingOnly: true, max: 2));

                // Then the portals nobody is walking near - the camera walking the world on its own, one
                // portal per tick. Skipped mid-teleport because the player's own active area is not loaded
                // then, and ZNetScene refuses to create objects until it is.
                // The live preview holds the same single anchor the walk uses; while a player is actually
                // watching a destination, the background camera waits its turn.
                if (Configuration.remoteSnapshots.Value && !Player.m_localPlayer.IsTeleporting() &&
                    ZNet.instance != null && !LivePreview.Active)
                {
                    if (ZNet.instance.IsServer())
                    {
                        // The hosting player holds the whole world's ZDOs, so candidates come straight out
                        // of local memory and the anchor loads from disk.
                        ZDO remote = FindRemoteUnphotographedPortal();
                        if (remote != null)
                        {
                            yield return Plugin.Instance.StartCoroutine(SnapshotAnchoredPortal(remote));
                        }
                    }
                    else if (!_farShotsGivenUp)
                    {
                        // A client of a dedicated server holds almost nothing, but it does hold the portal
                        // INDEX. Candidates come from there, the portal's own ZDO is pulled with vanilla's
                        // RequestZDO, and the world around it arrives through SectorSubscription.
                        yield return Plugin.Instance.StartCoroutine(ClientFarShotRoutine());
                    }
                }

                int interval = Configuration.snapshotRefreshIntervalMinutes.Value;
                if (interval > 0 && Time.realtimeSinceStartup >= nextRefresh)
                {
                    nextRefresh = Time.realtimeSinceStartup + interval * 60f;
                    yield return Plugin.Instance.StartCoroutine(SnapshotLoadedPortals(missingOnly: false, max: 3));
                }
            }
            // ReSharper disable once IteratorNeverReturns
        }

        private static IEnumerator SnapshotLoadedPortals(bool missingOnly, int max)
        {
            foreach (TeleportWorld portal in CollectLoadedPortals(missingOnly, max))
            {
                if (portal == null) continue;
                yield return TakeSnapshotRoutine(portal.transform);
            }
        }

        // Round-robin cursor over the unphotographed far portals, so one that keeps timing out (a portal
        // buried in an enormous base, say) delays the others once per lap instead of starving them forever.
        private static int _remoteCursor;

        private static ZDO FindRemoteUnphotographedPortal()
        {
            try
            {
                List<ZDO> candidates = new List<ZDO>();
                foreach (ZDO zdo in GetAllPortals())
                {
                    if (zdo == null || !zdo.IsValid()) continue;

                    byte[] existing = zdo.GetByteArray("PortalSnapshot");
                    if (existing != null && existing.Length > 0) continue;

                    // A portal that is already spawned belongs to the ordinary pass - anchoring it would
                    // just photograph it a tick later than CollectLoadedPortals will anyway.
                    if (ZNetScene.instance.FindInstance(zdo) != null) continue;

                    candidates.Add(zdo);
                }
                if (candidates.Count == 0) return null;
                return candidates[_remoteCursor++ % candidates.Count];
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: scanning for far portals to photograph failed (non-fatal). Reason: {ex}");
                return null;
            }
        }

        // ---- the client edition, for dedicated servers -----------------------------------------------------

        // Portals closer than this are the walk-near pass's business - and inside roughly this range the
        // anchor's overlap guards would refuse to double-load them anyway. A little beyond the active area
        // (2 zones = 128m) plus the anchor ring.
        private const float FarShotMinDistanceMeters = 250f;

        // A shoot that ends with no world ever arriving most likely means the server does not know the
        // subscription RPC - it is running a pre-1.2 TortalPortal, and every further attempt would burn a
        // full timeout to learn nothing. Three strikes and the client stops for the session. Set back to
        // false on every world load, so updating the server needs no client-side ceremony. Note the flag
        // tracks the world ARRIVING, not the shot landing: an area that arrived but needed longer to
        // settle than the budget is a retry, not a strike.
        private static int _farShotTimeouts;
        private static bool _farShotsGivenUp;
        private static bool _lastAnchorReceivedWorld;
        private static int _registryCursor;

        private static IEnumerator ClientFarShotRoutine()
        {
            // One candidate considered per tick, round-robin over the index the server already pushes to
            // every client for the destination list. No new wire format, nothing to version.
            PortalRegistry.Entry pick = null;
            List<PortalRegistry.Entry> entries = PortalRegistry.GetEntries();
            if (entries.Count == 0 || Player.m_localPlayer == null || ZDOMan.instance == null) yield break;

            Vector3 here = Player.m_localPlayer.transform.position;
            for (int i = 0; i < entries.Count; i++)
            {
                PortalRegistry.Entry cand = entries[_registryCursor++ % entries.Count];
                if (Vector3.Distance(cand.Pos, here) < FarShotMinDistanceMeters) continue;
                pick = cand;
                break;
            }
            if (pick == null)
            {
                Configuration.LogDebug("far pass: every portal in the index is within walking range - nothing for the anchor to do.");
                yield break;
            }

            // The index row says where the portal is; whether it already has its photograph lives on the
            // portal's own ZDO, which this client is not holding. Vanilla's RequestZDO pulls exactly one -
            // the same call the destination window already uses for far snapshots - so the expensive
            // anchor only ever spins up for a portal that genuinely has no picture.
            ZDO zdo = ZDOMan.instance.GetZDO(pick.Id);
            if (zdo == null)
            {
                ZDOMan.instance.RequestZDO(pick.Id);
                float deadline = Time.realtimeSinceStartup + 6f;
                while (zdo == null && Time.realtimeSinceStartup < deadline)
                {
                    yield return new WaitForSeconds(0.25f);
                    if (ZDOMan.instance == null) yield break;
                    zdo = ZDOMan.instance.GetZDO(pick.Id);
                }
            }
            // Never arriving is a stale index row (demolished portal) or a server too old to answer -
            // either way not worth a strike; the cursor has already moved on.
            if (zdo == null || !zdo.IsValid())
            {
                Configuration.LogDebug($"far pass: portal '{pick.Tag}' never arrived from the server (stale index row?); moving on.");
                yield break;
            }

            byte[] existing = zdo.GetByteArray("PortalSnapshot");
            if (existing != null && existing.Length > 0)
            {
                Configuration.LogDebug($"far pass: '{pick.Tag}' already photographed; moving on.");
                yield break;
            }

            yield return Plugin.Instance.StartCoroutine(SnapshotAnchoredPortal(zdo));

            if (_lastAnchorReceivedWorld)
            {
                _farShotTimeouts = 0;
            }
            else if (++_farShotTimeouts >= 3)
            {
                _farShotsGivenUp = true;
                Plugin.Log.LogWarning(
                    "TortalPortal: three far-portal shoots in a row never received their world from the server. " +
                    "It is most likely running a TortalPortal older than 1.2.0, which does not know the sector " +
                    "subscription - far portals will fill in when players walk near them, exactly as before. " +
                    "No further attempts this session.");
            }
        }

        private static IEnumerator SnapshotAnchoredPortal(ZDO zdo)
        {
            Vector3 pos = zdo.GetPosition();
            // On a client the world around the anchor is not on disk - it has to be ASKED for, and kept
            // asked for: the server-side subscription is renewal-driven so a crashed client costs nothing.
            bool viaServer = ZNet.instance != null && !ZNet.instance.IsServer();

            // One line per attempt and one per outcome, at Info on purpose: the whole feature is invisible
            // work far from any player, and a silent success is indistinguishable from a pass that never
            // ran - which has already cost a debugging session.
            float started = Time.realtimeSinceStartup;
            Plugin.Log.LogInfo($"TortalPortal: far pass: anchoring '{zdo.GetString(ZDOVars.s_tag)}' at ({pos.x:0},{pos.z:0}){(viaServer ? " via sector subscription" : " from local memory")}.");

            // The walk and the live feed share ONE anchor and ONE borrowed environment, and the guard
            // that keeps them apart is checked before this routine is started - which is not the same
            // as still being true when it gets here. ClientFarShotRoutine waits on a RequestZDO round
            // trip first, and a player can open a gate in that window. Going ahead anyway would call
            // Attach, whose first act is Detach, and quietly strip the sky off a feed somebody is
            // actually watching. A lost background photograph is much the cheaper of the two.
            if (LivePreview.Active) yield break;

            _lastAnchorReceivedWorld = false;
            SnapshotAnchor.Set(pos);
            // Up front, before the settle loop: the destination's weather is a CLONE that has to
            // simulate for a moment before ash is actually falling in shot, and grass fills in one
            // patch per frame. Both want the settle budget, not the instant before the shutter.
            AnchorEnvironment.Attach(pos);
            // try/finally (no catch - the iterator rule) so the anchor NEVER outlives this routine: an
            // anchor left standing would keep a patch of far-off world loaded for the rest of the session.
            try
            {
                if (viaServer) SectorSubscription.Renew(pos);
                float nextRenew = Time.realtimeSinceStartup + SectorSubscription.RenewSeconds;

                float budget = Configuration.AnchorTimeoutSafe;
                int settledStreak = 0;
                int lastZdoCount = -1;
                float deadline = Time.realtimeSinceStartup + budget;
                while (Time.realtimeSinceStartup < deadline)
                {
                    if (ZNetScene.instance == null || ZoneSystem.instance == null || Player.m_localPlayer == null)
                    {
                        yield break; // world unloading; finally drops the anchor
                    }
                    // Same reasoning as the check above the settle loop, for a feed opened DURING it:
                    // give the anchor and the sky straight back. The finally does the handing over.
                    if (LivePreview.Active) yield break;

                    SnapshotAnchor.PokeZones();
                    AnchorEnvironment.Tick();
                    if (viaServer && Time.realtimeSinceStartup >= nextRenew)
                    {
                        SectorSubscription.Renew(pos);
                        nextRenew = Time.realtimeSinceStartup + SectorSubscription.RenewSeconds;
                    }

                    // Settled = vanilla's readiness (zone built, every KNOWN near ZDO instanced), no
                    // heightmap rebuild pending, and no new ZDOs arrived since the last poll - held for
                    // AnchorSettledPolls in a row, because on a dedicated server the ZDOs trickle in and
                    // any single poll can catch a lull mid-stream.
                    int zdoCount = CountAnchorSectorZdos(pos);
                    bool ready = zdoCount > 0 &&
                                 zdoCount == lastZdoCount &&
                                 ZNetScene.instance.IsAreaReady(pos) &&
                                 !Heightmap.HaveQueuedRebuild(pos, Configuration.AnchorSettleRadiusSafe) &&
                                 SnapshotAnchor.DistantTerrainReady;
                    lastZdoCount = zdoCount;

                    settledStreak = ready ? settledStreak + 1 : 0;
                    if (settledStreak >= AnchorSettledPolls) break;

                    yield return new WaitForSeconds(0.25f);
                }
                bool settled = settledStreak >= AnchorSettledPolls;

                ZNetView nview = ZNetScene.instance != null ? ZNetScene.instance.FindInstance(zdo) : null;
                TeleportWorld tw = (nview != null && nview.IsValid()) ? nview.GetComponent<TeleportWorld>() : null;

                // The portal instance existing proves the world DID arrive - which is what separates "this
                // server is too old to answer" (strikes toward giving up) from "a big area needed longer
                // than the budget" (just try again later).
                _lastAnchorReceivedWorld = tw != null;

                if (tw != null && settled)
                {
                    yield return TakeSnapshotRoutine(tw.transform);
                    Plugin.Log.LogInfo($"TortalPortal: far pass: photographed '{zdo.GetString(ZDOVars.s_tag)}' after {Time.realtimeSinceStartup - started:0.0}s.");
                }
                else if (tw != null)
                {
                    // Never shoot a half-loaded scene. A missing photograph heals itself on a later lap; a
                    // photograph of missing terrain and bald ground is worse than none and - because the
                    // backfill only chases portals with NO picture - would stand forever.
                    Plugin.Log.LogInfo($"TortalPortal: far portal at {pos} arrived but had not settled within {budget:0}s (still streaming or terrain still building); skipping the shot rather than storing a half-loaded picture.");
                }
                else
                {
                    Plugin.Log.LogInfo($"TortalPortal: far portal at {pos} did not stream in within {budget:0}s; will try it again next lap.");
                }
            }
            finally
            {
                // Only drop what is still OURS. Normally the anchor standing here is this routine's
                // own hold and the feed - if one just opened - is still waiting its turn, so clearing
                // is both safe and the handover itself. But if the feed decided this routine's hold
                // was stale (its owner never coming back) and anchored OVER it while this iterator
                // was suspended, the anchor in the ground now belongs to a live view somebody is
                // watching, and stripping it would break their feed for the rest of the session.
                if (!LivePreview.HoldsAnchor)
                {
                    AnchorEnvironment.Detach();
                    SnapshotAnchor.Clear();
                    if (viaServer) SectorSubscription.Release();
                }
            }
        }

        private static readonly List<ZDO> _anchorCountTemp = new List<ZDO>();

        private static int CountAnchorSectorZdos(Vector3 pos)
        {
            if (ZDOMan.instance == null) return 0;
            _anchorCountTemp.Clear();
            ZoneCompat.FindSector(ZoneSystem.GetZone(pos), SnapshotAnchor.Ring, 0, _anchorCountTemp);
            return _anchorCountTemp.Count;
        }

        // Only portals whose instance is spawned around this player can be photographed, and on a client
        // GetAllPortals returns exactly those - a client's ZDOMan holds nothing further away.
        private static List<TeleportWorld> CollectLoadedPortals(bool missingOnly, int max)
        {
            List<TeleportWorld> found = new List<TeleportWorld>();
            try
            {
                // includeConcealed: the photographer only ever looks at portals loaded around this player, and a
                // concealed gate standing in front of them is one of those. Taken whether or not they have
                // found it yet - the picture lives on the gate's own ZDO and is only ever fetched for a row
                // that exists, so an unfound gate simply has its photograph ready for the day it is found.
                foreach (ZDO zdo in GetAllPortals(includeConcealed: true))
                {
                    if (found.Count >= max) break;
                    if (zdo == null || !zdo.IsValid()) continue;

                    if (missingOnly)
                    {
                        byte[] existing = zdo.GetByteArray("PortalSnapshot");
                        if (existing != null && existing.Length > 0) continue;
                    }

                    ZNetView nview = ZNetScene.instance.FindInstance(zdo);
                    if (nview == null || !nview.IsValid()) continue;

                    TeleportWorld tw = nview.GetComponent<TeleportWorld>();
                    if (tw != null) found.Add(tw);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: scanning for portals to photograph failed (non-fatal). Reason: {ex}");
            }
            return found;
        }

        // Extracted from TakeSnapshotRoutine: C# forbids "yield return" inside a try block that has
        // a catch clause, so the risky post-yield work lives in this ordinary (non-iterator) method.
        // How the destination preview is framed. The camera used to sit 1.5m BEHIND the portal shooting through
        // the arch, so every preview was the gate itself with the rune VFX blazing across the middle of it and
        // the actual destination hidden behind. Standing it out in front looking away puts the portal, and
        // everything we draw inside it, behind the camera entirely.
        // Public: LivePreview frames its camera identically, so the live feed picks up exactly where the
        // stored photograph left off.
        public const float CameraForwardOffset = 2.0f;   // metres out the front of the gate
        public const float CameraHeight = 1.7f;          // roughly eye level
        public const float CameraPitch = 8f;             // nose down a touch, so the shot is ground not sky
        public const float CameraFieldOfView = 78f;      // wide angle

        // The game's own post-processing profile, borrowed onto a camera of ours.
        //
        // Valheim runs Post Processing Stack v1: a PostProcessingBehaviour sitting beside CameraEffects on
        // the main camera's object, carrying the tonemapper, colour grading, bloom, vignette and the rest.
        // Camera.CopyFrom copies the Camera COMPONENT only, so a camera built the obvious way renders the
        // raw linear buffer - milky, flat, highlights blown - which is what made photographs and live feeds
        // look over-exposed no matter what resolution they were shot at.
        //
        // The profile is BORROWED, never cloned or edited: it is the live asset the player's own graphics
        // settings are written into, so touching it would change what they see out of their own eyes.
        //
        // Public so the live preview takes the identical path. A still and a feed of the same place looking
        // different would be worse than both looking wrong.
        //
        // Fails soft everywhere: no behaviour, no profile, or an exception all mean the shot is taken
        // without post-processing, exactly as it was before - still a picture, just a flatter one.
        // The live feed's own copy of the game's post-processing profile - a runtime asset, so it has
        // to be destroyed by hand or every opened feed leaks one. Made here because this is where it
        // is made; released by LivePreview when the feed closes.
        private static UnityEngine.PostProcessing.PostProcessingProfile _liveProfile;

        public static void ReleaseLiveProfile()
        {
            try
            {
                if (_liveProfile != null) UnityEngine.Object.Destroy(_liveProfile);
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"TortalPortal: could not release the live feed's post-processing copy (non-fatal). Reason: {ex.Message}");
            }
            _liveProfile = null;
        }

        // liveFeed: the camera will persist and render every frame rather than being fired once and
        // thrown away. That distinction matters more than it looks. A single Camera.Render() gets the
        // profile's opening exposure and stops there, but a camera that keeps rendering runs Post
        // Processing's HISTORY-driven effects - and eye adaptation is an auto-exposure that ramps over
        // about a second, which is precisely how long a correct Ashlands sky stayed red before washing
        // out to pale. The player's own camera is allowed to do that because the player's eyes are
        // supposed to adjust; a window onto somewhere else is not a second pair of eyes.
        public static void AttachPostProcessing(GameObject camObj, Camera gameCam, bool liveFeed = false)
        {
            try
            {
                if (camObj == null) return;

                UnityEngine.PostProcessing.PostProcessingBehaviour src = null;

                // Where the game finds it itself, in CameraEffects.Awake.
                if (CameraEffects.instance != null)
                {
                    src = CameraEffects.instance.GetComponent<UnityEngine.PostProcessing.PostProcessingBehaviour>();
                }
                if (src == null && gameCam != null)
                {
                    src = gameCam.GetComponent<UnityEngine.PostProcessing.PostProcessingBehaviour>();
                }
                if (src == null || src.profile == null)
                {
                    Configuration.LogDebug("No post-processing profile found to borrow; the portal camera shoots flat.");
                    return;
                }

                UnityEngine.PostProcessing.PostProcessingBehaviour dst =
                    camObj.AddComponent<UnityEngine.PostProcessing.PostProcessingBehaviour>();

                if (!liveFeed)
                {
                    // Borrowed, not cloned: one render, no history, and nothing of ours to own.
                    dst.profile = src.profile;
                    return;
                }

                // A live feed needs its own COPY of the profile, because the settings below have to be
                // turned off for this camera without turning them off for the player - and the profile
                // is a shared asset. Instantiate gives a runtime copy; LivePreview owns and destroys it.
                UnityEngine.PostProcessing.PostProcessingProfile copy =
                    UnityEngine.Object.Instantiate(src.profile);
                copy.name = src.profile.name + " (TortalPortal live)";

                // Auto-exposure. The whole reason for the copy.
                if (copy.eyeAdaptation.enabled)
                {
                    UnityEngine.PostProcessing.EyeAdaptationModel.Settings eye = copy.eyeAdaptation.settings;
                    eye.minLuminance = 0f;
                    eye.maxLuminance = 0f;   // a fixed 0EV window - no ramp, nothing to adapt to
                    copy.eyeAdaptation.settings = eye;
                    copy.eyeAdaptation.enabled = false;
                }
                // Also history-driven, and a camera that teleports across the map every time the viewer
                // flips portals has no history worth keeping - it smears the first frames of every feed.
                copy.motionBlur.enabled = false;

                // THE SHIMMER. Temporal AA jitters the projection a sub-pixel every render and counts
                // on reprojecting the previous frame to cancel it back out - and a hand-rendered
                // camera read back at its own cadence never hands it a history that matches, so the
                // cancellation fails and the whole feed vibrates finely, forever. A single photograph
                // never showed it because a single frame IS the jitter, uncancelled and invisible.
                // FXAA does its entire job inside one frame, which is the only kind of frame this
                // camera has - so the feed keeps smoothed edges instead of trading shimmer for stairs.
                UnityEngine.PostProcessing.AntialiasingModel.Settings aa = copy.antialiasing.settings;
                if (aa.method == UnityEngine.PostProcessing.AntialiasingModel.Method.Taa)
                {
                    aa.method = UnityEngine.PostProcessing.AntialiasingModel.Method.Fxaa;
                    copy.antialiasing.settings = aa;
                }

                // Animated film grain: designed to be invisible because it moves every frame, which
                // in a 30fps readback shown beside a rock-steady UI reads as a faint static crawl.
                copy.dithering.enabled = false;

                dst.profile = copy;
                _liveProfile = copy;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"TortalPortal: could not borrow the game's post-processing for the portal camera (non-fatal, the picture will just look flat). Reason: {ex.Message}");
            }
        }

        // Never store a picture the wire cannot carry.
        //
        // The snapshot lives on the portal's own ZDO, and a ZDO crosses the wire WHOLE - there is no
        // mechanism anywhere that splits one. ZDOMan checks its ~10KB packet budget BEFORE appending rather
        // than after, so an oversized ZDO is appended anyway and goes out alone; ZRpc hands each packet to
        // the socket as its own Steam message with no coalescing; and Steam refuses any reliable message
        // over 512 KiB outright with k_EResultInvalidParam.
        //
        // What makes that a disaster rather than a dropped picture is ZSteamSocket.SendQueuedPackages: it
        // PEEKS the head of the send queue and breaks on failure. A refused message is never discarded - it
        // sits at the head and blocks every packet behind it, retried once a frame, forever. The sender
        // simply stops talking to the server, is disconnected thirty seconds later by the ZRpc timeout,
        // reconnects, re-photographs the same gate and does it all again. A boot loop, out of one JPEG.
        //
        // 440KB. Steam's ceiling is 512 KiB; ZDOMan may already have packed up to its own ~10KB budget into
        // the same message ahead of ours, and ZRpc adds framing on top, which leaves roughly 500KB genuinely
        // available. This sits 60KB under that - and 15KB ABOVE the largest shot a 92-portal world has
        // actually produced (1080p at quality 85 measured 48KB to 425KB across it), so nothing that fits
        // today is touched and there is real room for a scene denser than any of them.
        private const int SnapshotWireBudgetBytes = 440 * 1024;

        // Stepping down costs one portal a slightly softer picture. Not stepping down costs somebody their
        // session, repeatedly. Only ever reached by a shot that busted the budget at the quality above, so
        // the ordinary case is still exactly one encode.
        private static readonly int[] SnapshotQualityLadder = { 85, 75, 65, 55 };

        private static byte[] EncodeWithinWireBudget(Texture2D tex, Vector3 pos)
        {
            byte[] bytes = null;

            foreach (int quality in SnapshotQualityLadder)
            {
                bytes = tex.EncodeToJPG(quality);
                if (bytes == null || bytes.Length == 0) return null;
                if (bytes.Length > SnapshotWireBudgetBytes) continue;

                if (quality != SnapshotQualityLadder[0])
                {
                    Plugin.Log.LogInfo(
                        $"TortalPortal: the shot at ({pos.x:0},{pos.z:0}) needed quality {quality} to fit " +
                        $"inside the {SnapshotWireBudgetBytes / 1024}KB wire budget ({bytes.Length / 1024}KB).");
                }
                return bytes;
            }

            // Discarded, not stored and not truncated. The portal keeps whichever picture it already had,
            // and because the refresh pass re-photographs regardless of whether one exists, a later lap in
            // different weather or a thinner scene will get one that fits.
            Plugin.Log.LogWarning(
                $"TortalPortal: the shot at ({pos.x:0},{pos.z:0}) is still {bytes.Length / 1024}KB at the " +
                $"lowest quality this will try, over the {SnapshotWireBudgetBytes / 1024}KB a ZDO can be " +
                "sent in - discarding it rather than storing a picture that cannot cross the wire. The " +
                "portal keeps the picture it had and a later pass will try again.");
            return null;
        }

        private static void TakeSnapshotCore(Transform portalTransform)
        {
            // The routine that got us here waits a frame between choosing the portal and this call, and in
            // that frame the instance can be unloaded out from under us - the player crossing a zone
            // boundary mid-walk, or an anchor's world being swept up. Seen exactly once in a 100-portal
            // scatter test, as an NRE on .position below; a destroyed Transform compares equal to null.
            if (portalTransform == null) return;

            GameObject camObj = null;
            RenderTexture rt = null;
            Texture2D tex = null;
            TortalPortalRuneVFX vfx = null;
            // Declared before the try so the shared helper below can be found from both shot paths.
            try
            {
                camObj = new GameObject("PortalSnapshotCam");
                Camera cam = camObj.AddComponent<Camera>();

                // Inherit the game camera's clear flags, culling mask, fog and rendering path so the preview
                // looks like the world does rather than a flat render of it.
                Camera gameCam = Camera.main;
                if (gameCam != null) cam.CopyFrom(gameCam);

                // AFTER CopyFrom, which copies the enabled flag along with everything else. Setting it before
                // the copy - as this did - handed the flag straight back, leaving a second live camera in the
                // scene rendering the player's view for a frame before the deferred Destroy caught up with it.
                // We drive this camera with one explicit Render(); it must never draw to the screen.
                cam.enabled = false;

                camObj.transform.position = portalTransform.position
                                          + portalTransform.forward * CameraForwardOffset
                                          + Vector3.up * CameraHeight;
                camObj.transform.rotation = portalTransform.rotation * Quaternion.Euler(CameraPitch, 0f, 0f);

                cam.fieldOfView = CameraFieldOfView;
                cam.nearClipPlane = 0.15f;
                if (gameCam == null) cam.farClipPlane = 300f;

                // Resolution is the CameraResolution dropdown, read through the sanitized accessor.
                // Valheim's tonemapping, colour grading, bloom and vignette are Post Processing Stack v1,
                // living on a PostProcessingBehaviour on the main camera's OBJECT - and Camera.CopyFrom
                // copies the Camera COMPONENT and nothing else. Without it this camera hands back the raw
                // linear buffer: flat, milky, highlights blown out, nothing like the view the player is
                // standing in. Borrowing the profile (not cloning it) is what makes a photograph look like
                // the game.
                AttachPostProcessing(camObj, gameCam);

                Configuration.GetCameraResolution(out int rw, out int rh);
                rt = new RenderTexture(rw, rh, 24);
                cam.targetTexture = rt;
                cam.ResetAspect(); // CopyFrom brings the game window's aspect with it; the RT's is what matters

                // Belt and braces now that the camera faces away from the gate: the motes drift in WORLD space
                // and can wander into frame. This hides only what the rune VFX drew - the old code called
                // SetActive(false) on vfx.gameObject, which IS the portal root, briefly taking the whole piece
                // (ZNetView and all) down mid-frame.
                vfx = portalTransform.GetComponent<TortalPortalRuneVFX>();
                if (vfx != null) vfx.SetVisible(false);

                // A no-op unless an anchor is standing, so a shot taken where the player is actually
                // standing keeps the sky it already has - which is the correct one.
                AnchorEnvironment.Bind(cam);

                cam.Render();

                if (vfx != null)
                {
                    vfx.SetVisible(true);
                    vfx = null; // restored; keep the finally from doing it twice
                }

                RenderTexture.active = rt;
                tex = new Texture2D(rw, rh, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, rw, rh), 0, 0);
                tex.Apply();

                cam.targetTexture = null;
                RenderTexture.active = null;

                // Quality starts at 85 - raised from 75 after the 1.2.0b run, at roughly a third more bytes
                // per picture on the wire and in the save - and steps down only if the result will not fit
                // in a ZDO. Resolution is the CameraResolution dial and no longer 1280x720; that is exactly
                // why the budget below stopped being optional.
                byte[] jpgBytes = EncodeWithinWireBudget(tex, portalTransform.position);
                if (jpgBytes == null) return; // the finally below still tears the camera down

                // Store in closest ZDO (the one just placed). Ownership has to be claimed first: a portal
                // somebody else raised is owned by them or by the server, and a write to a ZDO this peer
                // does not own is discarded at the next sync - which is most portals when backfilling a
                // world that already existed.
                var nview = portalTransform.GetComponent<ZNetView>();
                if (nview && nview.IsValid())
                {
                    if (!nview.IsOwner()) nview.ClaimOwnership();
                    nview.GetZDO().Set("PortalSnapshot", jpgBytes);
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: Portal snapshot capture failed (non-fatal, portal placement unaffected). Reason: {ex}");
            }
            finally
            {
                // Only set if Render() threw before we could put it back.
                if (vfx != null) vfx.SetVisible(true);

                RenderTexture.active = null;
                if (rt != null) UnityEngine.Object.Destroy(rt);
                if (camObj != null) UnityEngine.Object.Destroy(camObj);
                if (tex != null) UnityEngine.Object.Destroy(tex);
            }
        }
    }
}
