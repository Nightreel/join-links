#!/usr/bin/env python3
"""Packs out/ (made by build.sh) into the two zips of a release, and writes manifest.json for Jellyfin's plugin list.

    python3 pack.py v0.1.0 [base address of the zips]
"""
import hashlib, json, os, sys, zipfile
from datetime import datetime, timezone

tag = sys.argv[1]
base = sys.argv[2] if len(sys.argv) > 2 else "https://github.com/nightreel/join-links/releases/download/" + tag
number = tag.lstrip("v")
versions = []
os.makedirs("out/release", exist_ok=True)
for folder, line, abi in (("net10.0", "12", "12.0.0.0"), ("net9.0", "10", "10.11.0.0")):
    name = f"join-links_{number}.{line}.zip"
    with zipfile.ZipFile("out/release/" + name, "w", zipfile.ZIP_DEFLATED) as z:
        for path, inside in ((f"out/{folder}/Nightreel.JoinLinks.dll", "Nightreel.JoinLinks.dll"), ("LICENSE", "LICENSE"), ("NOTICE.md", "NOTICE.md")):
            z.write(path, inside)
    data = open("out/release/" + name, "rb").read()
    versions.append({
        "version": f"{number}.{line}",
        "changelog": "Early test version.",
        "targetAbi": abi,
        "sourceUrl": base + "/" + name,
        "checksum": hashlib.md5(data).hexdigest(),  # (Jellyfin asks for MD5.)
        "timestamp": datetime.now(timezone.utc).strftime("%Y-%m-%dT%H:%M:%SZ"),
    })
json.dump([{
    "guid": "6f0c0f0e-5f0b-4d0e-9b43-3b0f6a1c7d52",
    "name": "Join Links",
    "description": "Pick a person and get a link. They open it, tap once, and the app has your server and is signed in.",
    "overview": "One-time links that add your server and sign one person in",
    "owner": "Nightreel",
    "category": "Authentication",
    "versions": versions,
}], open("manifest.json", "w"), indent=2)
print("out/release:", ", ".join(v["version"] for v in versions))
