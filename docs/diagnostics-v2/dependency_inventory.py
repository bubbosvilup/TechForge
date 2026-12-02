"""Regenerate the metadata inventory after restoring the isolated diagnostic solution.

Reads restored NuGet metadata only; does not execute collectors or access hardware.
"""
import json
from pathlib import Path
import xml.etree.ElementTree as ET

root = Path(__file__).resolve().parents[2]
projects = ["src/TechForge.Diagnostics", "src/TechForge.Diagnostics.Center", "tests/TechForge.Diagnostics.Tests"]
packages = {}
for project in projects:
    assets = json.loads((root / project / "obj/project.assets.json").read_text(encoding="utf-8-sig"))
    for identity, entry in assets["libraries"].items():
        if entry["type"] != "package":
            continue
        name, version = identity.rsplit("/", 1)
        package = packages.setdefault(identity, {"id": name, "version": version, "projects": [],
            "contentHash": entry.get("sha512"),
            "nuget": f"https://www.nuget.org/packages/{name}/{version}", "license": None,
            "licenseType": None, "licenseUrl": None, "repository": None})
        package["projects"].append(project)
        for folder in assets["packageFolders"]:
            location = Path(folder) / entry["path"]
            specifications = list(location.glob("*.nuspec"))
            if not specifications:
                continue
            metadata = ET.parse(specifications[0]).getroot()
            for element in metadata.iter():
                tag = element.tag.rsplit("}", 1)[-1]
                if tag == "license":
                    package["license"], package["licenseType"] = element.text, element.attrib.get("type")
                elif tag == "licenseUrl":
                    package["licenseUrl"] = element.text
                elif tag == "repository":
                    package["repository"] = element.attrib.get("url")
            break
output = {"scope": "Resolved diagnostic solution packages; metadata, not a complete redistribution license bundle",
    "upstreamEmbeddedNotices": "LHM-0.9.6-THIRD-PARTY-NOTICES.txt", "packages": [packages[k] for k in sorted(packages, key=str.casefold)]}
(Path(__file__).parent / "DEPENDENCIES.json").write_text(json.dumps(output, indent=2) + "\n", encoding="utf-8")
print(f"Recorded {len(packages)} resolved packages.")
