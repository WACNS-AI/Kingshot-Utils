"""Writes tests/phone/out/strings.js: the site's own English and Arabic text for every key the phone-check flows use.

Usage: python3 tests/phone/make-strings.py

The flows never spell the site's words themselves: they name a resource key, as ${output.t['Home.Title']}, and this script
reads Kingshot-Utils/Resources/SharedResource.resx and SharedResource.ar.resx and writes each key's text for the language the
flow runs in (the LANG variable). So a check follows the site's wording in both languages, and a key a flow names that the
site no longer has fails here, before any phone starts.

Maestro matches a text selector as a regular expression against the whole text of an element, so each value is written as a
pattern: regex characters are escaped, markup is dropped, and a placeholder such as {0} matches anything. A value is matched
as part of an element's text (output.t: ".*text.*"), because a line often carries more than the resource (a count, a name);
output.e is the whole text only (for a short label that is also part of longer lines, such as a tab name), and output.x the
plain text (to type it).
"""

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
RESX = ROOT / "Kingshot-Utils" / "Resources"
FLOWS = ROOT / "tests" / "phone" / "flows"
OUT = ROOT / "tests" / "phone" / "out" / "strings.js"
KEY = re.compile(r"""output\.(t|e|x)\['([^']+)'\]""")


def read(path):
    return {d.get("name"): (d.findtext("value") or "") for d in ET.parse(path).getroot().iterfind("data")}


def exact(text):
    text = re.sub(r"<[^>]+>", "", text)  # markup in a value is not part of the visible text
    text = " ".join(text.split())
    parts = re.split(r"\{\d+(?::[^}]*)?\}", text)
    return ".*".join(re.escape(p) for p in parts)


def pattern(text):
    return ".*" + exact(text) + ".*"


def main():
    en, ar = read(RESX / "SharedResource.resx"), read(RESX / "SharedResource.ar.resx")
    keys = sorted({m.group(2) for f in FLOWS.rglob("*.yaml") for m in KEY.finditer(f.read_text(encoding="utf-8"))})
    missing = [k for k in keys if k not in en or k not in ar]
    if missing:
        sys.exit("keys the flows use that the site has no text for: " + ", ".join(missing))
    table = {
        "en": {k: pattern(en[k]) for k in keys},
        "ar": {k: pattern(ar[k]) for k in keys},
    }
    whole = {"en": {k: exact(en[k]) for k in keys}, "ar": {k: exact(ar[k]) for k in keys}}
    raw = {"en": {k: en[k] for k in keys}, "ar": {k: ar[k] for k in keys}}
    OUT.parent.mkdir(parents=True, exist_ok=True)
    OUT.write_text(
        "// Written by tests/phone/make-strings.py from the site's resource files; do not edit.\n"
        f"var T = {json.dumps(table, ensure_ascii=False)};\n"
        f"var E = {json.dumps(whole, ensure_ascii=False)};\n"
        f"var X = {json.dumps(raw, ensure_ascii=False)};\n"
        "var lang = (typeof LANG !== 'undefined' && LANG === 'ar') ? 'ar' : 'en';\n"
        "output.t = T[lang];\n"
        "output.e = E[lang];\n"
        "output.x = X[lang];\n",
        encoding="utf-8",
    )
    print(f"{OUT.relative_to(ROOT)}: {len(keys)} keys")


if __name__ == "__main__":
    main()
