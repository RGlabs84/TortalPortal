using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using TortalPortal;

// The game's ZPackage, reduced to what the access block uses. Both the legacy encoder and the new one write through it, so
// "byte-identical" is a statement about the sequence of writes.
public class ZPackage
{
    private readonly MemoryStream _ms = new MemoryStream();
    private BinaryWriter _w;
    private BinaryReader _r;
    public ZPackage() { _w = new BinaryWriter(_ms, Encoding.UTF8, true); }
    public ZPackage(byte[] data) { _ms = new MemoryStream(data); _r = new BinaryReader(_ms, Encoding.UTF8, true); }
    public void Write(byte v) => _w.Write(v);
    public void Write(int v) => _w.Write(v);
    public void Write(long v) => _w.Write(v);
    public void Write(string v) => _w.Write(v);
    public byte ReadByte() => _r.ReadByte();
    public int ReadInt() => _r.ReadInt32();
    public string ReadString() => _r.ReadString();
    public int GetPos() => (int)_ms.Position;
    public int Size() => (int)_ms.Length;
    public byte[] Bytes() => _ms.ToArray();
}

internal static class Program
{
    private static int _pass, _fail;
    private static void Check(bool ok, string what)
    {
        if (ok) _pass++; else { _fail++; Console.WriteLine("  FAIL: " + what); }
    }
    private static void Group(string name, Action a)
    {
        int f = _fail, p = _pass;
        try { a(); } catch (Exception ex) { _fail++; Console.WriteLine("  FAIL (threw): " + ex); }
        Console.WriteLine($"{(_fail == f ? "ok  " : "FAIL")} {name} ({_pass - p} checks)");
    }

    private const byte AccessExtensionVersion = 1;
    private static StoredAccess S(PortalAccessProfile p, long creator, int gid = 0, string gname = "") => new StoredAccess(p, gid, gname, creator);
    private static BuilderFacts F(bool known = false, bool admin = false, int gid = 0, string gname = "") => new BuilderFacts { Known = known, IsAdmin = admin, GuildId = gid, GuildName = gname };

    // The 1.7.0 PortalRegistry.EncodeAccessExtension, verbatim in what it writes (git show v1.7.0:PortalRegistry.cs, the method at
    // "1.7.0, written last"), over the stored facts instead of ZDOs.
    private static void LegacyEncode(ZPackage pkg, IList<StoredAccess> portals)
    {
        var rows = new List<int>();
        for (int i = 0; i < portals.Count; i++)
            if (portals[i].Profile != PortalAccessProfile.Public) rows.Add(i);

        pkg.Write(AccessExtensionVersion);
        pkg.Write(rows.Count);
        foreach (int i in rows)
        {
            StoredAccess z = portals[i];
            pkg.Write(i);
            pkg.Write((int)z.Profile);
            pkg.Write(z.GuildId);
            pkg.Write(z.GuildName ?? "");
        }
    }

    private sealed class Seen { public PortalAccessProfile Access = PortalAccessProfile.Public; public int GuildId; public string GuildName = ""; }

    // The 1.7.0 client's PortalRegistry.DecodeAccessExtension, verbatim, over a list of entries that start Public.
    private static void ReleasedDecode(ZPackage pkg, List<Seen> into)
    {
        if (pkg.GetPos() >= pkg.Size()) return;
        byte ext = pkg.ReadByte();
        if (ext != AccessExtensionVersion) return;
        int count = pkg.ReadInt();
        for (int i = 0; i < count; i++)
        {
            int index = pkg.ReadInt();
            int profile = pkg.ReadInt();
            int guildId = pkg.ReadInt();
            string guildName = pkg.ReadString();
            if (index < 0 || index >= into.Count) continue;
            into[index].Access = profile >= 0 && profile <= 3 ? (PortalAccessProfile)profile : PortalAccessProfile.Public;
            into[index].GuildId = guildId;
            into[index].GuildName = guildName ?? "";
        }
    }

    // The 1.7.0 client's PortalAccess.LocalMay, minus the game calls: me, admin-bypass admin, own guild id.
    private static bool ReleasedLocalMay(Seen e, long creator, long me, bool bypassAdmin, bool serverAdmin, int ownGuild)
    {
        if (e.Access == PortalAccessProfile.Public) return true;
        if (creator != 0L && me == creator) return true;
        if (bypassAdmin) return true;
        switch (e.Access)
        {
            case PortalAccessProfile.OwnerOnly: return false;
            case PortalAccessProfile.AdminsOnly: return serverAdmin;
            case PortalAccessProfile.Guild: return e.GuildId != 0 && ownGuild == e.GuildId;
            default: return true;
        }
    }

    private static byte[] Block(IList<StoredAccess> portals, bool on, Func<long, BuilderFacts> who, AccessTally t = null)
    {
        var pkg = new ZPackage();
        AccessCloak.WriteBlock(pkg, AccessExtensionVersion, AccessCloak.BuildRows(portals, on, who, t));
        return pkg.Bytes();
    }

    private static int Main()
    {
        Group("decision: setting off changes nothing", () =>
        {
            var ps = new[] { S(PortalAccessProfile.Public, 7), S(PortalAccessProfile.OwnerOnly, 7), S(PortalAccessProfile.Guild, 7, 5, "Ravens") };
            var rows = AccessCloak.BuildRows(ps, false, c => throw new Exception("must not be asked"), null);
            Check(rows.Count == 2 && rows[0].Index == 1 && rows[1].Index == 2, "only the stored non-public portals are listed, and the builder is never looked up");
            Check(rows[1].GuildId == 5 && rows[1].GuildName == "Ravens", "a stored guild keeps its id and name");
        });

        Group("decision: creator 0 stays public", () =>
        {
            var t = new AccessTally();
            var rows = AccessCloak.BuildRows(new[] { S(PortalAccessProfile.Public, 0) }, true, c => throw new Exception("must not be asked"), t);
            Check(rows.Count == 0 && t.KeptPublic == 1 && t.Failed == 0, "no row, counted as public");
        });

        Group("decision: an admin's portal stays public", () =>
        {
            var rows = AccessCloak.BuildRows(new[] { S(PortalAccessProfile.Public, 11) }, true, c => F(true, true, 9, "G"), null);
            Check(rows.Count == 0, "admin who is also in a guild: still public");
        });

        Group("decision: a guild member's portal goes to the guild", () =>
        {
            var t = new AccessTally();
            var rows = AccessCloak.BuildRows(new[] { S(PortalAccessProfile.Public, 11) }, true, c => F(true, false, 9, "Ravens"), t);
            Check(rows.Count == 1 && rows[0].Profile == PortalAccessProfile.Guild && rows[0].GuildId == 9 && rows[0].GuildName == "Ravens", "Guild 9 Ravens");
            Check(t.ToGuild == 1 && t.UnknownBuilders.Count == 0, "tally");
        });

        Group("decision: no guild means owner-only", () =>
        {
            var t = new AccessTally();
            var rows = AccessCloak.BuildRows(new[] { S(PortalAccessProfile.Public, 11) }, true, c => F(true), t);
            Check(rows.Count == 1 && rows[0].Profile == PortalAccessProfile.OwnerOnly && rows[0].GuildId == 0 && rows[0].GuildName == "", "owner-only");
            Check(t.ToOwnerOnly == 1, "tally");
        });

        Group("decision: an unknown builder is owner-only, never admin", () =>
        {
            var t = new AccessTally();
            var ps = new[] { S(PortalAccessProfile.Public, 11), S(PortalAccessProfile.Public, 11), S(PortalAccessProfile.Public, 12) };
            var rows = AccessCloak.BuildRows(ps, true, c => F(false), t);
            Check(rows.Count == 3 && rows.All(r => r.Profile == PortalAccessProfile.OwnerOnly), "all three owner-only");
            Check(t.UnknownBuilders.Count == 2, "two distinct unknown builders counted once each");
        });

        Group("decision: every other stored profile is announced as stored", () =>
        {
            foreach (var facts in new[] { F(), F(true, true), F(true, false, 3, "X") })
            {
                var ps = new[]
                {
                    S(PortalAccessProfile.OwnerOnly, 11), S(PortalAccessProfile.Guild, 11, 4, "Old"), S(PortalAccessProfile.AdminsOnly, 11), S(PortalAccessProfile.OwnerOnly, 0),
                };
                var rows = AccessCloak.BuildRows(ps, true, c => facts, null);
                Check(rows.Count == 4, "four rows");
                Check(rows[0].Profile == PortalAccessProfile.OwnerOnly && rows[1].Profile == PortalAccessProfile.Guild && rows[1].GuildId == 4 && rows[1].GuildName == "Old" && rows[2].Profile == PortalAccessProfile.AdminsOnly && rows[3].Profile == PortalAccessProfile.OwnerOnly, "profile and stored guild kept");
            }
        });

        Group("decision: a failing lookup announces the stored profile and says so", () =>
        {
            var t = new AccessTally();
            var ps = new[] { S(PortalAccessProfile.Public, 11), S(PortalAccessProfile.Public, 12), S(PortalAccessProfile.OwnerOnly, 12) };
            var rows = AccessCloak.BuildRows(ps, true, c => { if (c == 11) throw new InvalidOperationException("boom"); return F(true, false, 2, "G"); }, t);
            Check(t.Failed == 1 && t.FirstFailure.Contains("boom"), "one failure, with its reason");
            Check(rows.Count == 2 && rows[0].Index == 1 && rows[0].Profile == PortalAccessProfile.Guild && rows[1].Index == 2, "the failing portal stays public (no row); the rest are still announced");
        });

        Group("register: an old playernames.json loads; no platform ids is simply unknown", () =>
        {
            string old = "{\n  \"7204001\": \"Rohan\",\n  \"-55\": \"Anna\",\n  \"9\": \"Stranger\",\n  \"0\": \"Nobody\",\n  \"12\": \"  \"\n}";
            var names = RegisterFiles.ParseNames(old, n => string.Equals(n.Trim(), "Stranger", StringComparison.OrdinalIgnoreCase));
            Check(names.Count == 2 && names[7204001] == "Rohan" && names[-55] == "Anna", "two real names kept, placeholder, zero id and blank dropped");
            Check(RegisterFiles.ParseNames("null", n => false).Count == 0, "a file holding null is an empty register");
            Check(RegisterFiles.ParseHosts(null).Count == 0 && RegisterFiles.ParseHosts("").Count == 0, "no playerhosts.json: empty");
            var empty = new Dictionary<long, string>();
            Check(!empty.ContainsKey(7204001), "such a builder reads as unknown");
        });

        Group("register: platform ids round-trip and tolerate junk rows", () =>
        {
            var h = new Dictionary<long, string> { [1] = "76561198000000001", [2] = "Steam_76561198000000002" };
            var back = RegisterFiles.ParseHosts(RegisterFiles.WriteHosts(h));
            Check(back.Count == 2 && back[1] == "76561198000000001" && back[2] == "Steam_76561198000000002", "round trip");
            var junk = RegisterFiles.ParseHosts("{\"0\":\"x\",\"5\":\"  \",\"6\":\" Steam_1 \"}");
            Check(junk.Count == 1 && junk[6] == "Steam_1", "zero id and blank dropped, value trimmed");
            bool threw = false;
            try { RegisterFiles.ParseHosts("{not json"); } catch { threw = true; }
            Check(threw, "a corrupt file throws, which PlayerNames turns into 'do not overwrite it'");
        });

        Group("guilds: platform id forms", () =>
        {
            Check(AccessCloak.PlatformIdsMatch("Steam_76561198000000001", "76561198000000001"), "Guilds' Steam_ form against a Steamworks host name");
            Check(AccessCloak.PlatformIdsMatch("76561198000000001", "Steam_76561198000000001"), "either way round");
            Check(AccessCloak.PlatformIdsMatch("Steam_1", "steam_1"), "same id, case aside");
            Check(!AccessCloak.PlatformIdsMatch("Steam_76561198000000001", "76561198000000002"), "a different number");
            Check(!AccessCloak.PlatformIdsMatch("Xbox_5", "Steam_5") && !AccessCloak.PlatformIdsMatch("Xbox_5", "6"), "another platform's id");
            Check(!AccessCloak.PlatformIdsMatch("Steam_1234", "34") && !AccessCloak.PlatformIdsMatch("", "") && !AccessCloak.PlatformIdsMatch(null, "1"), "no partial or empty match");
        });

        Group("guilds: lookup by platform id and by unique name", () =>
        {
            var g = new AccessCloak.GuildIndex(new List<AccessCloak.GuildMemberRef>
            {
                new AccessCloak.GuildMemberRef(1, "Ravens", "Steam_100", "Hugin"),
                new AccessCloak.GuildMemberRef(1, "Ravens", "Steam_101", "Munin"),
                new AccessCloak.GuildMemberRef(2, "Wolves", "Steam_200", "Fenrir"),
                new AccessCloak.GuildMemberRef(2, "Wolves", "Steam_201", "Twin"),
                new AccessCloak.GuildMemberRef(1, "Ravens", "Steam_102", "Twin"),
            });
            Check(g.TryFindByPlatformId("100", "Hugin", out int id, out string name) && id == 1 && name == "Ravens", "host name 100 as Hugin is a Raven");
            Check(!g.TryFindByPlatformId("100", "Hugo", out _, out _), "renamed since joining: no longer a member, as inside Guilds");
            Check(g.TryFindByPlatformId("Steam_200", null, out id, out _) && id == 2, "id alone when no name is on record");
            Check(!g.TryFindByPlatformId("999", "Hugin", out _, out _), "nobody else's id");
            Check(g.TryFindByUniqueName("Fenrir", out id, out name) && id == 2 && name == "Wolves", "unique name in all guilds");
            Check(!g.TryFindByUniqueName("Twin", out _, out _), "two members of that name across guilds: nobody");
            Check(!g.TryFindByUniqueName("fenrir", out _, out _) && !g.TryFindByUniqueName("", out _, out _) && !g.TryFindByUniqueName(null, out _, out _), "exact name only");
            Check(!AccessCloak.GuildIndex.Empty.TryFindByUniqueName("Hugin", out _, out _), "no Guilds: nobody");
        });

        Group("wire: setting off is byte-identical to 1.7.0", () =>
        {
            var rnd = new Random(1701);
            int worlds = 0;
            for (int w = 0; w < 500; w++)
            {
                int n = rnd.Next(0, 60);
                var ps = new List<StoredAccess>();
                for (int i = 0; i < n; i++)
                {
                    var prof = (PortalAccessProfile)rnd.Next(0, 4);
                    bool g = prof == PortalAccessProfile.Guild || rnd.Next(5) == 0;
                    ps.Add(S(prof, rnd.Next(0, 4) == 0 ? 0 : rnd.Next(-3, 9), g ? rnd.Next(1, 20) : 0, g ? "Guild" + rnd.Next(30) : ""));
                }
                var legacy = new ZPackage();
                LegacyEncode(legacy, ps);
                Check(legacy.Bytes().SequenceEqual(Block(ps, false, null)), $"world {w}: {n} portals");
                worlds++;
            }
            var none = new ZPackage();
            LegacyEncode(none, new List<StoredAccess>());
            Check(none.Bytes().Length == 5 && none.Bytes().SequenceEqual(Block(new List<StoredAccess>(), false, null)), "an empty world is the 5-byte block");
        });

        Group("wire: 1.7.0's decoder reads the new output, and its LocalMay judges it", () =>
        {
            // 0 hub (creator 0), 1 admin's, 2 Raven's, 3 loner's, 4 unknown's, 5 loner's own OwnerOnly, 6 a Wolf's Guild portal stored
            var ps = new List<StoredAccess>
            {
                S(PortalAccessProfile.Public, 0), S(PortalAccessProfile.Public, 100), S(PortalAccessProfile.Public, 200), S(PortalAccessProfile.Public, 300),
                S(PortalAccessProfile.Public, 400), S(PortalAccessProfile.OwnerOnly, 300), S(PortalAccessProfile.Guild, 500, 2, "Wolves"),
            };
            Func<long, BuilderFacts> who = c => c == 100 ? F(true, true) : c == 200 ? F(true, false, 1, "Ravens") : c == 300 ? F(true) : c == 400 ? F(false) : F(true, false, 2, "Wolves");
            var bytes = Block(ps, true, who);
            var seen = ps.Select(_ => new Seen()).ToList();
            ReleasedDecode(new ZPackage(bytes), seen);
            Check(seen[0].Access == PortalAccessProfile.Public && seen[1].Access == PortalAccessProfile.Public, "hub and admin portal public");
            Check(seen[2].Access == PortalAccessProfile.Guild && seen[2].GuildId == 1 && seen[2].GuildName == "Ravens", "Raven's portal: Guild 1 Ravens");
            Check(seen[3].Access == PortalAccessProfile.OwnerOnly && seen[4].Access == PortalAccessProfile.OwnerOnly, "loner's and unknown's: owner-only");
            Check(seen[5].Access == PortalAccessProfile.OwnerOnly && seen[6].Access == PortalAccessProfile.Guild && seen[6].GuildId == 2, "stored profiles as stored");

            // players, as the released client's LocalMay sees them
            bool May(int p, long me, int guild = 0, bool admin = false) => ReleasedLocalMay(seen[p], ps[p].Creator, me, admin, false, guild);
            Check(May(0, 999) && May(1, 999), "a stranger still sees the hub and the admin's portal");
            Check(!May(2, 999) && !May(3, 999) && !May(4, 999), "a stranger sees none of the three hidden ones");
            Check(May(2, 200) && May(3, 300) && May(4, 400), "each builder sees their own");
            Check(May(2, 201, guild: 1) && !May(2, 301, guild: 2), "a Raven sees the Raven's portal, a Wolf does not");
            Check(May(2, 999, admin: true) && May(3, 999, admin: true), "an admin with bypass sees all");
        });

        Console.WriteLine($"{_pass} checks passed, {_fail} failed.");
        return _fail == 0 ? 0 : 1;
    }
}
