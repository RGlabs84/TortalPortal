<!-- CHECKPOINT -->
- **Updated:** 2026-12-04 10:50 (Windows PC; local copy from the owner's share by one paced copy, nothing written back).
- **Current task:** 1.7.0 AT THE PUBLISH GATE, waiting for the owner. Last published: 1.6.6 (Thunderstore + Hexium APIs, 2026-12-04).
  1.7.0 = menus schema v2 (every window a GUI.Window: UI/TortalWindow.cs, shared SharedUI/GiltFrameTheme.cs, WindowInputPatch.cs),
  9L (Core/TortalLocalization.cs, 105 tokens x 10 languages, Translations/, tools/check_translations.py), and portal access profiles
  (owner's add: PortalAccess.cs; Public / Owner only / Guild (Smoothbrain Guilds, soft) / Admins only; destination + source),
  and 8 new map icons (owner-approved sheet; tools/pin-icons/make-place-icons.ps1; fold EXPECTED_PINS 8 -> 16).
- **Floor raised:** MinimumRequiredVersion 1.5.0 -> 1.7.0 (a 1.6.6 client cannot read the profiles). Server + every player update together.
- **Package:** HexiumDist/TortalPortal-v1.7.0-hexium.zip sha256 370720da...; packed DLL 9ffa6e09... = bin/Release (fold PASS, 23 of 23 entries).
- **Tested (all on that zip/DLL):** build 0 warn / 0 err; check_translations 0 failed of 7597; refcheck client 27032906 + server 1.0.32:
  OK, 14150 refs, 71 Harmony targets each; server smoke (tools/server-smoke.ps1) 0 failed of 9; in-game (tools/tortal-autotest/run-autotest.ps1
  -Zip, run 20261204-102757 on the 15-entry zip, same DLL): 193 pass, 0 fail, 4 NOT ASSESSED of 197, 0 error lines; screenshots looked at (EN/DE/RU/ZH/JA/KO).
  Icons only (owner: test the changed portion): phases A W U from the 23-entry zip, run 20261204-103956: 57 pass, 0 fail, 3 NOTA of 60.
- **NOT ASSESSED:** physical drag (rule 2), tooltip hover (rule 7), the Esc key itself (rule 6) - need a real mouse/keyboard; Guild membership
  with Guilds installed (not in the rig); two-player enforcement of profiles; native-speaker review of the 9 machine translations.
- **Next step:** owner's word on publishing ("pub to 3" = Thunderstore + Hexium + GitHub), then commit (RGlabs84 no-reply) and New Dawn pin.
- **Blocked on:** the owner. NO upload, commit, push or New Dawn change made.
- **Files in progress:** none (all edits are uncommitted in this local copy; git index was stale from the share copy: reset before staging).
- **Open questions for the owner:** (1) floor to 1.7.0 OK? (2) destination window stays non-modal (walk-up/walk-away) and exempt from rule 9's
  "map open closes it"; the full-size picture is a full-screen view, exempt from rules 2-5. (3) config window scrolls at 1280x720 when map icons
  are installed. (4) RU centre message shifted beside the map runs off the right edge (old MessageHudPatch shift). (5) DE "Öffentlich" looks
  dotless in the screenshot (bytes are right). (6) fold removed the local 1.6.2/1.6.6 zips (still on the share and the stores). (7) pre-existing: 34 of 38
  public commits carry the personal email; four stray files uncommitted on purpose.
<!-- /CHECKPOINT -->

# TortalPortal status

- 1.6.4 checks (code identical to the tested 1.6.3-numbered build; the 1.6.4 rebuild was NOT re-tested, owner said skip): Release build 0 errors / 0 warnings; pdb_match PASS (no home path); fold PASS (15 entries, DLL a0b2f228..., PDB 2f60bd0f...);
  forge PASS (36 of 36 badges 200); Thunderstore render 36 of 36 images, 14 of 14 details, URLs identical; screenshots looked at.
- Server test (Linux 1.0.21 dedicated, 121-portal world, export total_portals): 5 of 5 PASS, 0 errors. Script: ~/valheim-testbed is the rig
  (profile-tortal-skip, saves-tortal-skip are throwaway copies).
- NOT ASSESSED: client side of SkipPortalPrefabs (Interact/SetText/Update/Teleport fall-through) - needs a real client.
- README: edit README.src.md, never HexiumDist/README.md; `python3 tools/fold.py [--check-badges]` forges and folds.
