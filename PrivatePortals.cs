using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using BepInEx.Bootstrap;
using UnityEngine;

namespace TortalPortal
{
    // The game-facing half of HidePublicPortalsFromOthers (AccessCloak.cs decides). Server only, called from the index publish.
    //
    // A portal records its builder as a playerID and nothing more. The adminlist is keyed by platform id, and Smoothbrain's
    // Guilds by (platform id, character name), so the builder is looked up in PlayerNames' register (platform id from the
    // peer's own socket, name from the character ZDO) and only then asked about:
    //   admin - ZNet.IsAdmin(platform id), or this process's own player on a listen host;
    //   guild - the member list of every guild, read once per publish; a builder whose platform id was never seen is placed
    //           only when exactly one member of all guilds carries their exact character name.
    // Anything that cannot be established counts as "not admin, no guild", and anything that throws leaves that portal
    // announced as stored, with a line in the log. The index is always published.
    public static class PrivatePortals
    {
        /// <summary>One publish's worth of lookups. Null from <see cref="Begin"/> means the setting is off or could not start.</summary>
        public sealed class Pass
        {
            private readonly AccessCloak.GuildIndex _guilds;
            private readonly Dictionary<long, BuilderFacts> _cache = new Dictionary<long, BuilderFacts>();
            public readonly AccessTally Tally = new AccessTally();

            internal Pass(AccessCloak.GuildIndex guilds) { _guilds = guilds; }

            public BuilderFacts BuilderOf(long creator)
            {
                if (_cache.TryGetValue(creator, out BuilderFacts cached)) return cached;

                BuilderFacts facts = default;
                string host = PlayerNames.HostOf(creator);
                string name = PlayerNames.Get(creator);
                if (host != null)
                {
                    facts.Known = true;
                    facts.IsAdmin = IsAdminHost(host);
                    if (_guilds.TryFindByPlatformId(host, name, out int id, out string guild)) { facts.GuildId = id; facts.GuildName = guild; }
                }
                else if (_guilds.TryFindByUniqueName(name, out int id, out string guild))
                {
                    facts.GuildId = id;
                    facts.GuildName = guild;
                }

                _cache[creator] = facts;
                return facts;
            }

            public string Summary(int portals)
            {
                AccessTally t = Tally;
                string text = $"TortalPortal: HidePublicPortalsFromOthers is on. Of {portals} portal(s), {t.KeptPublic + t.ToGuild + t.ToOwnerOnly + t.Failed} are stored as public: {t.KeptPublic} announced public (built by an admin or by no one), " +
                              $"{t.ToGuild} to the builder's guild, {t.ToOwnerOnly} owner-only. {t.UnknownBuilders.Count} builder(s) are still unknown to the register (they count as ordinary players until they log in once).";
                if (t.Failed > 0) text += $" {t.Failed} portal(s) are announced as stored because the lookup failed ({t.FirstFailure}).";
                return text;
            }
        }

        /// <summary>A new pass, or null when the setting is off. Never throws.</summary>
        public static Pass Begin()
        {
            try
            {
                if (Configuration.hidePublicPortalsFromOthers == null || !Configuration.hidePublicPortalsFromOthers.Value) return null;
                return new Pass(GuildDirectory.Snapshot());
            }
            catch (Exception ex)
            {
                Plugin.Log.LogError($"TortalPortal: HidePublicPortalsFromOthers could not start, so every portal is announced as stored (non-fatal). Reason: {ex}");
                return null;
            }
        }

        private static bool IsAdminHost(string host)
        {
            if (ZNet.instance == null) return false;
            if (ZNet.instance.IsAdmin(host)) return true;
            // A listen host is the authority and need not be on its own adminlist.
            return !ZNet.instance.IsDedicated() && AccessCloak.PlatformIdsMatch(host, PlayerNames.LocalPlatformId());
        }

        // Smoothbrain's Guilds by reflection (the way PortalAccess reads the client's own guild): API.GetGuilds() lists every
        // guild, Guild.Members is a Dictionary keyed by PlayerReference { id, name } (Guilds 1.1.14: Guilds.decompiled.cs
        // API.GetGuilds, Guild.Members, PlayerReference). Resolved once. A Guilds that is missing or not this API means nobody
        // is in a guild, said once; a call that throws keeps the last good snapshot, so one bad refresh does not flip every
        // guild portal to owner-only and back.
        private static class GuildDirectory
        {
            private static bool _resolved;
            private static MethodInfo _getGuilds;
            private static FieldInfo _guildName, _guildGeneral, _generalId, _members, _refId, _refName;
            private static AccessCloak.GuildIndex _lastGood = AccessCloak.GuildIndex.Empty;
            private static float _lastWarning = -1000f;

            public static AccessCloak.GuildIndex Snapshot()
            {
                if (!Resolve()) return AccessCloak.GuildIndex.Empty;
                try
                {
                    var members = new List<AccessCloak.GuildMemberRef>();
                    foreach (object guild in (IEnumerable)_getGuilds.Invoke(null, null))
                    {
                        if (guild == null) continue;
                        object general = _guildGeneral.GetValue(guild);
                        if (general == null) continue;
                        int id = (int)_generalId.GetValue(general);
                        string name = _guildName.GetValue(guild) as string ?? "";
                        if (!(_members.GetValue(guild) is IDictionary dict)) continue;
                        foreach (object key in dict.Keys)
                            members.Add(new AccessCloak.GuildMemberRef(id, name, _refId.GetValue(key) as string, _refName.GetValue(key) as string));
                    }
                    return _lastGood = new AccessCloak.GuildIndex(members);
                }
                catch (Exception ex)
                {
                    // Every publish would repeat this, so one line every five minutes.
                    float now = Time.realtimeSinceStartup;
                    if (now - _lastWarning > 300f)
                    {
                        _lastWarning = now;
                        Plugin.Log.LogWarning($"TortalPortal: could not read the guilds from Guilds (non-fatal, the last good list is used): {(ex is TargetInvocationException && ex.InnerException != null ? ex.InnerException : ex).Message}");
                    }
                    return _lastGood;
                }
            }

            private static bool Resolve()
            {
                if (_resolved) return _getGuilds != null;
                _resolved = true;
                try
                {
                    if (!Chainloader.PluginInfos.TryGetValue(PortalAccess.GuildsGuid, out var info) || info.Instance == null)
                    {
                        Plugin.Log.LogInfo("TortalPortal: Guilds is not installed, so nobody is in a guild for HidePublicPortalsFromOthers.");
                        return false;
                    }

                    Assembly asm = info.Instance.GetType().Assembly;
                    Type api = asm.GetType("Guilds.API"), guild = asm.GetType("Guilds.Guild"), general = asm.GetType("Guilds.GuildGeneral"), reference = asm.GetType("Guilds.PlayerReference");
                    _getGuilds = api?.GetMethod("GetGuilds", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
                    _guildName = guild?.GetField("Name");
                    _guildGeneral = guild?.GetField("General");
                    _generalId = general?.GetField("id");
                    _members = guild?.GetField("Members");
                    _refId = reference?.GetField("id");
                    _refName = reference?.GetField("name");
                    if (_getGuilds == null || _guildName == null || _guildGeneral == null || _generalId == null || _members == null || _refId == null || _refName == null)
                    {
                        Plugin.Log.LogWarning($"TortalPortal: Guilds {info.Metadata.Version} is installed but is not the API TortalPortal knows (API.GetGuilds, Guild.Members, PlayerReference.id and name): for HidePublicPortalsFromOthers nobody is in a guild.");
                        _getGuilds = null;
                        return false;
                    }
                    return true;
                }
                catch (Exception ex)
                {
                    Plugin.Log.LogWarning($"TortalPortal: reading Guilds' API failed, so for HidePublicPortalsFromOthers nobody is in a guild: {ex.Message}");
                    _getGuilds = null;
                    return false;
                }
            }
        }
    }
}
