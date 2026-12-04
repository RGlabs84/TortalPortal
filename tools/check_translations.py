#!/usr/bin/env python3
"""Check Translations/<Language>/tortalportal.json against the English compiled into Core/TortalLocalization.cs
(9L schema, libs-Tools/IMPLEMENTATIONS/9L-LOCALIZATION.md; after Sailwright's and Njord's tools/check_translations.py,
token prefix tortal_).

Every check ends PASS or FAIL with a denominator. A missing key is not an error (English shows), only reported.
  python -I tools/check_translations.py            check
  python -I tools/check_translations.py --english  (re)write Translations/English/tortalportal.json from the code first
"""
import json
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
LANGS = ["English", "German", "French", "Spanish", "Portuguese_Brazilian", "Russian", "Polish", "Chinese", "Korean", "Japanese"]
FORBIDDEN = set(" (){}[]+-!?/\\&%,.:-=<>\n")      # Valheim's Localization word ends, for token names
PAIR = r'\{\s*"(tortal_\w+)",\s*"((?:[^"\\]|\\.)*)"\s*\}'
src = (ROOT / "Core" / "TortalLocalization.cs").read_text(encoding="utf-8")
block = src[src.index("Dictionary<string, string> English"):]
block = block[:block.index("};")]


def unescape(s):
    return s.encode("utf-8").decode("unicode_escape").encode("latin-1").decode("utf-8") if "\\" in s else s


english = {k: unescape(v) for k, v in re.findall(PAIR, block)}
order = [k for k, _ in re.findall(PAIR, block)]

if "--english" in sys.argv:
    path = ROOT / "Translations" / "English" / "tortalportal.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(json.dumps({k: english[k] for k in order}, ensure_ascii=False, indent=2) + "\n", encoding="utf-8", newline="\n")
    print(f"wrote {path.relative_to(ROOT)} ({len(order)} keys)")

checks, fails, notes = 0, [], []


def need(ok, msg):
    global checks
    checks += 1
    if not ok:
        fails.append(msg)


need(len(english) > 0, "no English dictionary found in Core/TortalLocalization.cs")
need(len(order) == len(english), "a key appears twice in the English dictionary")
for key in english:
    need(not (set(key) & FORBIDDEN), f"token {key} holds a character Valheim's Localization ends a word on")

skip = {"tools", "obj", "bin", "HexiumDist", ".git", ".idea", ".claude"}
files = [p for p in ROOT.rglob("*.cs") if not (set(p.relative_to(ROOT).parts) & skip)]
code = "".join(p.read_text(encoding="utf-8") for p in files if p.name != "TortalLocalization.cs")

# every whole key literal in the code (a literal ending in "_" is a built prefix, 9L trap 10)
# Keys are tortal_<area>_<name>; the console commands (tortal_scatter, tortal_health ...) are one word after the prefix.
used = {k for k in re.findall(r'"(tortal_[a-z0-9]+_[a-z0-9_]+)"', code) if not k.endswith("_")}

for key in sorted(used):
    need(key in english, f"code uses {key} but it has no English text")
for key in sorted(set(english) - used):
    need(False, f"{key} has English text but no code uses it")

# The server's toasts travel as English (9L trap 2): every wire key must be SENT through TortalText.Wire, and no wire
# key may be shown with L() directly by the sender (the receiver translates it).
texts = {p: p.read_text(encoding="utf-8") for p in files if p.name != "TortalLocalization.cs"}
for key in sorted(k for k in english if k.startswith("tortal_wire_")):
    holders = [p for p, t in texts.items() if f'"{key}"' in t]
    need(len(holders) > 0 and all("TortalText.Wire(" in texts[p] for p in holders),
         f"wire key {key} is not sent through TortalText.Wire")
    need(not re.search(r'TortalText\.L\(\s*"' + key + '"', code), f"wire key {key} is shown with L() by its sender")

for lang in LANGS:
    path = ROOT / "Translations" / lang / "tortalportal.json"
    need(path.is_file(), f"{lang}: {path.relative_to(ROOT)} missing")
    if not path.is_file():
        continue
    raw = path.read_bytes()
    need(not raw.startswith(b"\xef\xbb\xbf"), f"{lang}: file has a UTF-8 BOM")
    try:
        data = json.loads(raw.decode("utf-8"))
    except Exception as e:      # noqa: BLE001
        need(False, f"{lang}: not valid UTF-8 JSON ({e})")
        continue
    for key, text in data.items():
        need(key in english, f"{lang}: unknown key {key}")
        need(isinstance(text, str), f"{lang}: {key} is not a string")
        if key not in english or not isinstance(text, str):
            continue
        want = sorted(set(re.findall(r"\$\d", english[key])))
        need(sorted(set(re.findall(r"\$\d", text))) == want, f"{lang}: {key} must keep the placeholders {want}")
        need(re.search(r"\$(?!\d)", text) is None, f"{lang}: {key} holds a '$' that is not $1/$2 (Valheim would read it as a token)")
        need(re.search(r"\[[A-Za-z0-9_]+\]", text) is None, f"{lang}: {key} holds a [word] that reads as a missing token")
        need("\n" not in text or "\n" in english[key], f"{lang}: {key} holds a line break the English has not")
        need("<" not in text or "<" in english[key], f"{lang}: {key} holds a '<' (rich text) the English has not")
    if lang == "English":
        need(data == english, "English JSON differs from the English compiled into Core/TortalLocalization.cs")
    missing = [k for k in english if not data.get(k)]
    notes.append(f"{lang}: {len(english) - len(missing)} of {len(english)} keys" + (f" (English shows for: {', '.join(missing)})" if missing else ""))

print(f"  code uses {len(used)} tokens; English has {len(english)}")
for n in notes:
    print("  " + n)
print(f"check_translations: {len(fails)} failed of {checks} checks -> {'PASS' if not fails else 'FAIL'}")
for f in fails:
    print("  FAIL", f)
sys.exit(1 if fails else 0)
