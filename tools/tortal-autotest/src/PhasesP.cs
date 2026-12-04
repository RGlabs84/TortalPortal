// Phase P (1.7.0, owner 2026-12-04): portal access profiles (TortalPortal/PortalAccess.cs) - Public, Owner only, Guild and
// Admins only, restricting a portal as a DESTINATION (not listed, no marker, not clickable on the map) and as a SOURCE (the
// destination window does not open at it; a centre-screen notice says why).
// Single-player: the local player is the host, so a server admin by definition. AdminBypass is turned off for the phase so
// only the profile decides, and turned on once to show admins always pass. The far portal (phase U) is given another
// owner (a made-up player id) through its ZDO on the host.
//   - Public: listed;
//   - Owner only, someone else's: not listed, no map marker, not found by a map click; my own: listed;
//   - Guild, a guild this player is not in (Guilds is not in the rig, so nobody is in any guild): not listed;
//   - Admins only: listed exactly when this player is a server admin (the host is);
//   - AdminBypass on: an admin sees every portal;
//   - the home gate made someone else's Owner only: walking up opens no window and shows the restricted notice;
//   - the configuration window's Access button steps Public -> Owner only -> (no guild) Admins only -> Public, and Save
//     writes the profile to the ZDO and the server's index carries it.
// Guild membership with Smoothbrain's Guilds installed is NOT assessed here (Guilds is not in the rig).
using System;
using System.Collections;
using System.Linq;
using TortalPortal;
using UnityEngine;

namespace TortalAutoTest
{
    public partial class AutoTest
    {
        const long OtherOwner = 424242L;

        static ZDO FarZdo()
        {
            var idx = PortalRegistry.GetEntries().FirstOrDefault(e => e.Tag == FarTag);
            return idx != null ? ZDOMan.instance.GetZDO(idx.Id) : null;
        }

        static IEnumerator SetProfile(ZDO zdo, PortalAccessProfile profile, long owner, int guildId = 0, string guildName = "")
        {
            ServerPeers.ClaimAndWrite(zdo, z =>
            {
                z.Set(PortalAccess.ZdoKey, (int)profile);
                z.Set(ZDOVars.s_creator, owner);
                z.Set(PortalAccess.GuildIdKey, guildId);
                z.Set(PortalAccess.GuildNameKey, guildName);
            });
            PortalRegistry.Publish(true);
            ZDOID id = zdo.m_uid;
            yield return WaitFor(() => PortalRegistry.GetEntries().Any(e => e.Id == id && e.Access == profile && e.CreatorId == owner), 10f);
            if (!waitOk) Log($"profile {profile} for {id} did not reach the index within 10 s");
        }

        /// <summary>Is the far portal a destination for this player right now? (the window rebuilt from the index)</summary>
        static IEnumerator FarListed()
        {
            if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
            yield return null;
            PortalUIManager.ShowUI(gateHome);
            yield return Sec(0.4f);
            farListed = Entry(FarTag) != null;
            var idx = PortalRegistry.GetEntries().FirstOrDefault(e => e.Tag == FarTag);
            farClickable = idx != null && Ui != null && Ui.FindEntryNear(idx.Pos, 5f) != null;
            PortalUIManager.HideUI();
            yield return Sec(0.3f);
            PortalMapPins.Rebuild();     // the persistent markers poll; rebuild now instead of waiting for the poll
            farMarked = idx != null && PortalMapPins.Pins.Any(pin => pin != null && Vector3.Distance(pin.m_pos, idx.Pos) < 1f);
        }
        static bool farListed, farClickable, farMarked;

        IEnumerator PhaseP()
        {
            Player p = Player.m_localPlayer;
            long me = Game.instance.GetPlayerProfile().GetPlayerID();
            bool bypassWas = Configuration.adminBypass.Value;
            Configuration.adminBypass.Value = false;
            ZDO far = FarZdo();
            ZDO home = gateHome != null && gateHome.GetComponent<ZNetView>().IsValid() ? gateHome.GetComponent<ZNetView>().GetZDO() : null;
            if (far == null || home == null) { Result("NOTA", "P: access profiles", "phase U did not leave the two portals (home gate and far gate) to test with"); yield break; }
            yield return StandAt(gateHome);
            yield return Sec(0.5f);
            if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
            Result("INFO", "P: the player", $"id {me}, server admin {PortalAccess.IsServerAdmin()}, Guilds installed {PortalAccess.GuildsInstalled}, persistent map markers {Configuration.showPortalPinsOnMap.Value}");

            // Public
            yield return SetProfile(far, PortalAccessProfile.Public, OtherOwner);
            yield return FarListed();
            Check(farListed && farClickable, "P: Public: listed and clickable on the map", $"listed {farListed}, map click finds it {farClickable}, marker {farMarked}");

            // Owner only, someone else's
            yield return SetProfile(far, PortalAccessProfile.OwnerOnly, OtherOwner);
            yield return FarListed();
            Check(!farListed && !farClickable && !farMarked, "P: Owner only (someone else's): not listed, not clickable, no map marker",
                $"listed {farListed}, map click finds it {farClickable}, marker {farMarked}");
            yield return Shot("P-owner-only-hidden", null, keepHud: true);

            // Owner only, mine
            yield return SetProfile(far, PortalAccessProfile.OwnerOnly, me);
            yield return FarListed();
            Check(farListed, "P: Owner only (my own): listed", $"listed {farListed}");

            // Guild, a guild this player is not in
            yield return SetProfile(far, PortalAccessProfile.Guild, OtherOwner, 777, "Strangers");
            yield return FarListed();
            Check(!farListed && !farClickable, "P: Guild (a guild this player is not in): not listed", $"listed {farListed}, map click finds it {farClickable}");

            // Admins only
            yield return SetProfile(far, PortalAccessProfile.AdminsOnly, OtherOwner);
            yield return FarListed();
            bool admin = PortalAccess.IsServerAdmin();
            Check(farListed == admin, "P: Admins only: listed exactly when this player is a server admin", $"server admin {admin}, listed {farListed}");
            if (farListed)
            {
                PortalUIManager.ShowUI(gateHome);
                yield return Sec(0.3f);
                var e = Entry(FarTag);
                if (e != null) Queue(() => Ui.Select(e));
                yield return Sec(0.8f);
                yield return Shot("P-admins-only-details", null, keepHud: true);
                PortalUIManager.HideUI();
            }

            // AdminBypass on: an admin passes every profile
            yield return SetProfile(far, PortalAccessProfile.OwnerOnly, OtherOwner);
            Configuration.adminBypass.Value = true;
            yield return FarListed();
            Check(farListed == admin, "P: AdminBypass on: an admin sees someone else's Owner only portal", $"admin {admin}, listed {farListed}");
            Configuration.adminBypass.Value = false;

            // As a SOURCE: the home gate made someone else's Owner only
            yield return SetProfile(home, PortalAccessProfile.OwnerOnly, OtherOwner);
            yield return AwayFrom(gateHome, 15f);
            yield return Sec(1f);
            int mm = MessageMark();
            yield return StandAt(gateHome);
            yield return Sec(2.5f);
            string want = TortalText.L("tortal_msg_restricted", TortalText.L("tortal_access_owner"));
            bool noticed = MessagesSince(mm).Any(m => m == want);
            Check(!PortalUIManager.IsUIVisible() && noticed, "P: a restricted source gate opens no window and says why",
                $"window {(PortalUIManager.IsUIVisible() ? "OPENED" : "stayed shut")}, messages: {string.Join(" | ", MessagesSince(mm))}");
            yield return Shot("P-restricted-source", null, keepHud: true);
            if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();

            // The home gate back to mine and Public, then the configuration window's Access button
            yield return SetProfile(home, PortalAccessProfile.Public, me);
            yield return AwayFrom(gateHome, 15f);
            yield return Sec(1f);
            yield return StandAt(gateHome);
            yield return WaitFor(() => PortalUIManager.IsUIVisible(), 6f);
            if (!PortalUIManager.IsUIVisible()) PortalUIManager.ShowUI(gateHome);
            yield return Sec(0.3f);
            Queue(() => PortalUIManager.ShowConfigUI(gateHome));
            yield return Sec(0.5f);
            if (PortalUIManager.IsConfigUIVisible())
            {
                var seen = new System.Collections.Generic.List<PortalAccessProfile> { Ui._configAccess };
                for (int i = 0; i < 3; i++)
                {
                    Queue(Ui.StepAccess);
                    yield return Sec(0.25f);
                    seen.Add(Ui._configAccess);
                }
                bool inGuild = PortalAccess.TryOwnGuild(out _, out _);
                var wantSteps = inGuild
                    ? new[] { PortalAccessProfile.Public, PortalAccessProfile.OwnerOnly, PortalAccessProfile.Guild, PortalAccessProfile.AdminsOnly }
                    : new[] { PortalAccessProfile.Public, PortalAccessProfile.OwnerOnly, PortalAccessProfile.AdminsOnly, PortalAccessProfile.Public };
                Check(seen.SequenceEqual(wantSteps), "P: the Access button steps through the profiles (Guild only when in a guild)",
                    $"{string.Join(" -> ", seen)} (in a guild: {inGuild})");

                // to Owner only and save
                while (Ui._configAccess != PortalAccessProfile.OwnerOnly) { Queue(Ui.StepAccess); yield return Sec(0.2f); }
                yield return Shot("P-configure-access", null, keepHud: true);
                Queue(Ui.SaveConfig);
                yield return Sec(0.6f);
                PortalRegistry.Publish(true);
                ZDOID hid = home.m_uid;
                yield return WaitFor(() => PortalRegistry.GetEntries().Any(e => e.Id == hid && e.Access == PortalAccessProfile.OwnerOnly), 10f);
                Check(PortalAccess.Read(home) == PortalAccessProfile.OwnerOnly && waitOk, "P: Save writes the profile to the portal and the server's index carries it",
                    $"ZDO {PortalAccess.Read(home)}, index {(waitOk ? "OwnerOnly" : "not updated")}");
                Check(PortalAccess.LocalMayUse(gateHome), "P: the owner may still use their own Owner only portal", $"may use {PortalAccess.LocalMayUse(gateHome)}");
            }
            else Result("FAIL", "P: the configuration window", "it did not open on the home gate");

            Result("NOTA", "P: Guild membership with the Guilds mod installed", "Guilds is not in the test rig: only the 'not in that guild' side (and the fallback without Guilds) is checked; membership is read through Guilds.API.GetOwnGuild");

            // leave both portals as phase U made them, and the setting as it was
            if (PortalUIManager.IsUIVisible()) PortalUIManager.HideUI();
            yield return SetProfile(home, PortalAccessProfile.Public, me);
            yield return SetProfile(far, PortalAccessProfile.Public, OtherOwner);
            Configuration.adminBypass.Value = bypassWas;
            yield return AwayFrom(gateHome, 20f);
        }
    }
}
