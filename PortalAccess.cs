using System;
using System.Reflection;
using BepInEx.Bootstrap;
using UnityEngine;

namespace TortalPortal
{
    // Who may use a portal (owner, 2026-12-04: "portal profiling, like admin only, group, guild"; profiles picked:
    // Public, Owner only, Guild, Admins only; they restrict a portal as a DESTINATION and as a SOURCE).
    //
    // The owner picks the profile in the configuration window; it is written on the portal's own ZDO and the server's
    // portal index carries it to every client (PortalRegistry's access block). A player outside a portal's profile:
    //   - never sees it in the destination list, on the window's map markers or on the persistent map markers, so it
    //     cannot be chosen, clicked on the map, or quick-launched from the favorites strip;
    //   - walking up to it gets a centre-screen notice instead of the destination window (it cannot be left through).
    // Always allowed whatever the profile: the portal's owner, and admins while AdminBypass is on (as with the PIN).
    // "Admins only" means server admins (the adminlist, or the host), whether or not AdminBypass is on.
    // "Guild" is the owner's guild in Smoothbrain's Guilds mod, stored as the guild's id (and its name, for display) when
    // the owner saves; membership is read live from Guilds on the player's own client. Without Guilds installed nobody is
    // in a guild, so a Guild portal is owner-only.
    //
    // Like the PIN, this is enforced by each player's own TortalPortal: the reason the 1.7.0 floor goes up is that a
    // 1.6.6 client cannot read the profile at all.
    public enum PortalAccessProfile
    {
        Public = 0,
        OwnerOnly = 1,
        Guild = 2,
        AdminsOnly = 3
    }

    public static class PortalAccess
    {
        public const string ZdoKey = "TortalAccess";            // int: PortalAccessProfile
        public const string GuildIdKey = "TortalAccessGuild";   // int: Guilds' Guild.General.id
        public const string GuildNameKey = "TortalAccessGuildName";

        public const string GuildsGuid = "org.bepinex.plugins.guilds";

        public static PortalAccessProfile Read(ZDO zdo)
        {
            if (zdo == null) return PortalAccessProfile.Public;
            int v = zdo.GetInt(ZdoKey, 0);
            return v >= 0 && v <= 3 ? (PortalAccessProfile)v : PortalAccessProfile.Public;
        }

        /// <summary>May the local player use a portal with this profile, owner and guild?</summary>
        public static bool LocalMay(PortalAccessProfile profile, long ownerId, int guildId)
        {
            try
            {
                if (profile == PortalAccessProfile.Public) return true;
                long me = Game.instance != null && Game.instance.GetPlayerProfile() != null ? Game.instance.GetPlayerProfile().GetPlayerID() : 0L;
                if (ownerId != 0L && me == ownerId) return true;
                if (Configuration.IsAdmin()) return true;              // AdminBypass on and an admin

                switch (profile)
                {
                    case PortalAccessProfile.OwnerOnly: return false;
                    case PortalAccessProfile.AdminsOnly: return IsServerAdmin();
                    case PortalAccessProfile.Guild: return guildId != 0 && TryOwnGuild(out int g, out _) && g == guildId;
                    default: return true;
                }
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"TortalPortal: could not judge a portal's access profile, treating it as closed to this player: {ex.Message}");
                return false;
            }
        }

        /// <summary>The portal the player is standing at: may they use it to leave?</summary>
        public static bool LocalMayUse(TeleportWorld portal)
        {
            if (portal == null) return true;
            ZNetView nv = portal.GetComponent<ZNetView>();
            if (nv == null || !nv.IsValid()) return true;
            ZDO zdo = nv.GetZDO();
            return LocalMay(Read(zdo), zdo.GetLong(ZDOVars.s_creator), zdo.GetInt(GuildIdKey, 0));
        }

        /// <summary>The profile in the player's language, the guild's name in it.</summary>
        public static string Describe(PortalAccessProfile profile, string guildName)
        {
            switch (profile)
            {
                case PortalAccessProfile.OwnerOnly: return TortalText.L("tortal_access_owner");
                case PortalAccessProfile.Guild: return TortalText.L("tortal_access_guild", string.IsNullOrEmpty(guildName) ? "?" : guildName);
                case PortalAccessProfile.AdminsOnly: return TortalText.L("tortal_access_admins");
                default: return TortalText.L("tortal_access_public");
            }
        }

        public static string Describe(ZDO zdo) => Describe(Read(zdo), zdo != null ? zdo.GetString(GuildNameKey) : "");

        /// <summary>Server admin (the adminlist, or the host), whether or not AdminBypass is on.</summary>
        public static bool IsServerAdmin()
        {
            try { return Configuration.configSync.IsAdmin || Configuration.LocalPlayerIsServerAdmin(); }
            catch { return false; }
        }

        // ---- Smoothbrain's Guilds, without a hard dependency --------------------------------------------------------

        private static bool _guildsResolved;
        private static MethodInfo _getOwnGuild;
        private static FieldInfo _guildName, _guildGeneral, _generalId;

        public static bool GuildsInstalled => Chainloader.PluginInfos.ContainsKey(GuildsGuid);

        /// <summary>The local player's guild in the Guilds mod: false when Guilds is not installed or the player is in none.</summary>
        public static bool TryOwnGuild(out int id, out string name)
        {
            id = 0;
            name = null;
            try
            {
                if (!ResolveGuilds()) return false;
                object guild = _getOwnGuild.Invoke(null, null);
                if (guild == null) return false;
                name = _guildName?.GetValue(guild) as string;
                object general = _guildGeneral?.GetValue(guild);
                if (general == null || _generalId == null) return false;
                id = (int)_generalId.GetValue(general);
                return id != 0;
            }
            catch (Exception ex)
            {
                Plugin.Log.LogWarning($"TortalPortal: could not read the player's guild from Guilds (non-fatal, guild portals act as owner-only): {ex.Message}");
                return false;
            }
        }

        private static bool ResolveGuilds()
        {
            if (_guildsResolved) return _getOwnGuild != null;
            if (!Chainloader.PluginInfos.TryGetValue(GuildsGuid, out var info) || info.Instance == null) return false;
            _guildsResolved = true;

            Assembly asm = info.Instance.GetType().Assembly;
            Type api = asm.GetType("Guilds.API");
            Type guild = asm.GetType("Guilds.Guild");
            Type general = asm.GetType("Guilds.GuildGeneral");
            _getOwnGuild = api?.GetMethod("GetOwnGuild", BindingFlags.Public | BindingFlags.Static, null, Type.EmptyTypes, null);
            _guildName = guild?.GetField("Name");
            _guildGeneral = guild?.GetField("General");
            _generalId = general?.GetField("id");
            if (_getOwnGuild == null || _guildGeneral == null || _generalId == null)
            {
                Plugin.Log.LogWarning("TortalPortal: Guilds is installed but its API is not the one TortalPortal knows (Guilds.API.GetOwnGuild, Guild.General.id): guild portals act as owner-only.");
                _getOwnGuild = null;
                return false;
            }
            Plugin.Log.LogInfo($"TortalPortal: Guilds {info.Metadata.Version} found: guild portal profiles are on.");
            return true;
        }
    }
}
