using System;
using System.Collections.Generic;
using Newtonsoft.Json;

namespace TortalPortal
{
    // 1.7.1, server only: HidePublicPortalsFromOthers (owner, 2026-12-10). With it on, the server announces every Public
    // portal in the index as private, and a 1.7.0 client - which judges the index's access block with PortalAccess.LocalMay -
    // neither marks it on the map nor lists it as a destination, except for its builder, the builder's guild and admins.
    // Server-built portals (creator 0, or an admin's) stay Public: they are the shared hubs.
    //
    // Nothing here touches the game, so tools/access-cloak-check compiles this very file. It decides; PrivatePortals.cs
    // gathers the facts from the world, the register and Guilds; PortalRegistry only writes what comes out. Nothing is ever
    // written to a portal's ZDO: the override lives in one published blob, and turning the setting off restores everything
    // at the next publish.

    /// <summary>One portal's access as its own ZDO stores it, plus who built it.</summary>
    public readonly struct StoredAccess
    {
        public readonly PortalAccessProfile Profile;
        public readonly int GuildId;
        public readonly string GuildName;
        public readonly long Creator;

        public StoredAccess(PortalAccessProfile profile, int guildId, string guildName, long creator)
        {
            Profile = profile;
            GuildId = guildId;
            GuildName = guildName ?? "";
            Creator = creator;
        }
    }

    /// <summary>What the server knows about a builder. The default - not known, not an admin, no guild - is the safe answer.</summary>
    public struct BuilderFacts
    {
        /// <summary>The register holds their platform id, so admin and guild were answered rather than guessed.</summary>
        public bool Known;
        public bool IsAdmin;
        public int GuildId;
        public string GuildName;
    }

    /// <summary>One row of the index's access block: (index, profile, guild id, guild name).</summary>
    public readonly struct AccessRow
    {
        public readonly int Index;
        public readonly PortalAccessProfile Profile;
        public readonly int GuildId;
        public readonly string GuildName;

        public AccessRow(int index, PortalAccessProfile profile, int guildId, string guildName)
        {
            Index = index;
            Profile = profile;
            GuildId = guildId;
            GuildName = guildName ?? "";
        }
    }

    /// <summary>What one publish did, for the log line.</summary>
    public sealed class AccessTally
    {
        public int KeptPublic, ToGuild, ToOwnerOnly, Failed;
        public string FirstFailure;
        public readonly HashSet<long> UnknownBuilders = new HashSet<long>();
    }

    public static class AccessCloak
    {
        /// <summary>
        /// The block's rows, in portal order. With the setting off this is exactly the 1.7.0 rule - every portal that is not
        /// stored Public, as stored. With it on, a portal stored Public is announced by who built it: creator 0 or an admin
        /// stays Public, a guild member's is that guild's, anyone else's is owner-only. A builder lookup that throws
        /// announces that portal as stored, and is counted in the tally.
        /// </summary>
        public static List<AccessRow> BuildRows(IList<StoredAccess> portals, bool settingOn, Func<long, BuilderFacts> builderOf, AccessTally tally)
        {
            var rows = new List<AccessRow>();
            for (int i = 0; i < portals.Count; i++)
            {
                StoredAccess s = portals[i];
                PortalAccessProfile profile = s.Profile;
                int guildId = s.GuildId;
                string guildName = s.GuildName;

                if (settingOn && s.Profile == PortalAccessProfile.Public && s.Creator != 0)
                {
                    try
                    {
                        BuilderFacts who = builderOf(s.Creator);
                        Decide(s.Creator, who, out profile, out guildId, out guildName);
                        if (tally != null)
                        {
                            if (profile == PortalAccessProfile.Guild) tally.ToGuild++;
                            else if (profile == PortalAccessProfile.OwnerOnly) tally.ToOwnerOnly++;
                            else tally.KeptPublic++;
                            if (!who.Known) tally.UnknownBuilders.Add(s.Creator);
                        }
                    }
                    catch (Exception ex)
                    {
                        profile = s.Profile;
                        guildId = s.GuildId;
                        guildName = s.GuildName;
                        if (tally != null)
                        {
                            tally.Failed++;
                            if (tally.FirstFailure == null) tally.FirstFailure = ex.GetType().Name + ": " + ex.Message;
                        }
                    }
                }
                else if (settingOn && s.Profile == PortalAccessProfile.Public && tally != null)
                {
                    tally.KeptPublic++;   // creator 0: an admin-spawned gate, or one older than the field
                }

                if (profile != PortalAccessProfile.Public) rows.Add(new AccessRow(i, profile, guildId, guildName));
            }
            return rows;
        }

        /// <summary>The announced access of a portal that is stored Public, with the setting on.</summary>
        public static void Decide(long creator, BuilderFacts who, out PortalAccessProfile profile, out int guildId, out string guildName)
        {
            guildId = 0;
            guildName = "";
            // Unknown means not admin, and so owner-only: a builder the server cannot place is never given the benefit.
            if (creator == 0 || who.IsAdmin) { profile = PortalAccessProfile.Public; return; }
            if (who.GuildId != 0)
            {
                profile = PortalAccessProfile.Guild;
                guildId = who.GuildId;
                guildName = who.GuildName ?? "";
                return;
            }
            profile = PortalAccessProfile.OwnerOnly;
        }

        /// <summary>The access block as 1.7.0 wrote it: version, count, then (index, profile, guild id, guild name) per row.</summary>
        public static void WriteBlock(ZPackage pkg, byte version, IList<AccessRow> rows)
        {
            pkg.Write(version);
            pkg.Write(rows.Count);
            foreach (AccessRow r in rows)
            {
                pkg.Write(r.Index);
                pkg.Write((int)r.Profile);
                pkg.Write(r.GuildId);
                pkg.Write(r.GuildName ?? "");
            }
        }

        // ---- who is in which guild --------------------------------------------------------------------------

        /// <summary>
        /// Guilds keys a member by (platform user id, name) and both must match, so a player who renames has left their guild. The
        /// id is "Steam_7656..." (PlatformUserID.ToString); a socket's host name is that on PlayFab and the bare number on Steamworks.
        /// </summary>
        public static bool PlatformIdsMatch(string a, string b)
        {
            if (string.IsNullOrWhiteSpace(a) || string.IsNullOrWhiteSpace(b)) return false;
            a = a.Trim();
            b = b.Trim();
            if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return true;
            string longer = a.Length >= b.Length ? a : b;
            string shorter = ReferenceEquals(longer, a) ? b : a;
            return shorter.IndexOf('_') < 0 && longer.EndsWith("_" + shorter, StringComparison.OrdinalIgnoreCase);
        }

        public readonly struct GuildMemberRef
        {
            public readonly int GuildId;
            public readonly string GuildName;
            public readonly string MemberId;
            public readonly string MemberName;

            public GuildMemberRef(int guildId, string guildName, string memberId, string memberName)
            {
                GuildId = guildId;
                GuildName = guildName ?? "";
                MemberId = memberId ?? "";
                MemberName = memberName ?? "";
            }
        }

        /// <summary>Every member of every guild, as one flat list built once per publish.</summary>
        public sealed class GuildIndex
        {
            public static readonly GuildIndex Empty = new GuildIndex(new List<GuildMemberRef>());

            private readonly List<GuildMemberRef> _members;
            public GuildIndex(List<GuildMemberRef> members) { _members = members; }
            public int MemberCount => _members.Count;

            /// <summary>The guild of the player with this platform id. A known name must match too, as it does inside Guilds.</summary>
            public bool TryFindByPlatformId(string platformId, string name, out int guildId, out string guildName)
            {
                foreach (GuildMemberRef m in _members)
                {
                    if (m.GuildId == 0 || !PlatformIdsMatch(m.MemberId, platformId)) continue;
                    if (!string.IsNullOrEmpty(name) && !string.Equals(m.MemberName, name, StringComparison.Ordinal)) continue;
                    guildId = m.GuildId;
                    guildName = m.GuildName;
                    return true;
                }
                guildId = 0;
                guildName = "";
                return false;
            }

            /// <summary>For a builder whose platform id was never seen: the guild of the one member, in all guilds together, with exactly this name.</summary>
            public bool TryFindByUniqueName(string name, out int guildId, out string guildName)
            {
                guildId = 0;
                guildName = "";
                if (string.IsNullOrEmpty(name)) return false;
                int hits = 0;
                foreach (GuildMemberRef m in _members)
                {
                    if (m.GuildId == 0 || !string.Equals(m.MemberName, name, StringComparison.Ordinal)) continue;
                    if (++hits > 1) { guildId = 0; guildName = ""; return false; }
                    guildId = m.GuildId;
                    guildName = m.GuildName;
                }
                return hits == 1;
            }
        }
    }

    // The two register files, as plain text in and out. playernames.json is the 1.4.1 file, untouched since: {"playerID": "name"}.
    // playerhosts.json (1.7.1) sits beside it, {"playerID": "platform id"}, so a register written by any older build loads
    // exactly as before and a server put back to an older build still reads its names.
    public static class RegisterFiles
    {
        public static Dictionary<long, string> ParseNames(string json, Func<string, bool> isPlaceholder)
        {
            var result = new Dictionary<long, string>();
            Dictionary<long, string> stored = JsonConvert.DeserializeObject<Dictionary<long, string>>(json);
            if (stored == null) return result;
            foreach (KeyValuePair<long, string> pair in stored)
            {
                if (pair.Key == 0 || string.IsNullOrWhiteSpace(pair.Value)) continue;
                if (isPlaceholder(pair.Value)) continue;
                result[pair.Key] = pair.Value;
            }
            return result;
        }

        public static Dictionary<long, string> ParseHosts(string json)
        {
            var result = new Dictionary<long, string>();
            Dictionary<long, string> stored = string.IsNullOrWhiteSpace(json) ? null : JsonConvert.DeserializeObject<Dictionary<long, string>>(json);
            if (stored == null) return result;
            foreach (KeyValuePair<long, string> pair in stored)
                if (pair.Key != 0 && !string.IsNullOrWhiteSpace(pair.Value)) result[pair.Key] = pair.Value.Trim();
            return result;
        }

        public static string WriteHosts(Dictionary<long, string> hosts) => JsonConvert.SerializeObject(hosts, Formatting.Indented);
    }
}
