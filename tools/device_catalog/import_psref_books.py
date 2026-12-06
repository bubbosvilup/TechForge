"""Import factual model identities from already downloaded official Lenovo PSREF books.

Requires pypdf. PDFs remain in ignored crawl storage, not the public source catalogue.
Only model titles, source page ranges, provenance and short technical field values are saved.
"""
from __future__ import annotations

import argparse
import hashlib
import pathlib
import re
import sys

from crawl import Store, stable_id, now


def destinations(reader, items):
    for entry in items:
        if isinstance(entry, list):
            yield from destinations(reader, entry)
        else:
            title = str(entry.get("/Title", "")).strip()
            page = reader.get_destination_page_number(entry)
            if page is not None:
                yield title, page


def model_bookmark(title):
    """Keep source-reported variants, excluding accessory/photo/group navigation."""
    if not re.match(r"^(?:IBM )?(ThinkPad|ThinkBook|ThinkCentre|ThinkStation|IdeaPad|IdeaCentre|Yoga|Legion|Lenovo|LOQ)\s", title):
        return False
    if re.search(r"accessor|photograph|\bseries\b|\boptions\b|\bwide\b|monitor|display", title, re.I):
        return False
    if re.match(r"^ThinkPad (?:Tablet\b|8\b|10\b)", title):
        return False
    # Multi-model headings are document groups, not a single identified machine.
    if re.search(r",|\band\b", title, re.I):
        return False
    return any(character.isdigit() for character in title)


def device_kind(title):
    family = title.removeprefix("IBM ")
    if re.search(r"\b(AIO|All.in.One)\b", family, re.I):
        return "AllInOne"
    if family.startswith("ThinkStation"):
        return "Workstation"
    if family.startswith(("ThinkPad", "ThinkBook", "IdeaPad", "Yoga", "LOQ")):
        return "Notebook"
    return "Desktop" if family.startswith(("ThinkCentre", "IdeaCentre")) else "UnknownComputer"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--books", type=pathlib.Path, required=True)
    parser.add_argument("--output", type=pathlib.Path, default=pathlib.Path("catalog/devices/lenovo"))
    parser.add_argument("--python-libs", type=pathlib.Path)
    args = parser.parse_args()
    if args.python_libs:
        sys.path.insert(0, str(args.python_libs.resolve()))
    from pypdf import PdfReader

    store = Store(args.output, args.books / "import-state")
    manifest_path = args.books / "manifest.json"
    manifest = __import__("json").loads(manifest_path.read_text(encoding="utf-8")) if manifest_path.exists() else {}
    # Family/group bookmarks are navigation, not individual device models.
    store.devices = {identity: item for identity, item in store.devices.items()
        if item.get("modelNameOrigin") != "ManufacturerPdfOutline" or model_bookmark(item["modelName"])}
    for file in sorted(args.books.glob("*.pdf")):
        reader = PdfReader(file)
        source_uri = manifest.get(file.name, "https://psref.lenovo.com/syspool/Sys/i_pdf/" + file.name)
        source_id = store.source(source_uri, file.read_bytes(), 200, "ManufacturerSpecificationBook")
        outline = list(destinations(reader, reader.outline))
        models = sorted(set((title, page) for title, page in outline if
            model_bookmark(title)), key=lambda entry: (entry[1], entry[0]))
        final_model_page = max((page for _, page in models), default=-1)
        end = min((page for title, page in outline if page > final_model_page and
            title.casefold().startswith(("legal information", "notices"))), default=len(reader.pages))
        for index, (title, first) in enumerate(models):
            last = min((page for _, page in models if page > first), default=end) - 1
            key = "lenovo:" + re.sub(r"\s+", " ", title).casefold()
            identity = stable_id("device", key)
            kind = device_kind(title)
            entry = store.devices.setdefault(identity, {"schemaVersion": 1, "id": identity, "manufacturer": "Lenovo",
                "vendorProductKey": key, "modelName": title, "modelNameOrigin": "ManufacturerPdfOutline", "kind": kind,
                "aliases": [], "sourceUri": source_uri, "sourceIds": [], "documentation": [], "facts": [],
                "coverage": {"identity": "DocumentVerified", "specifications": "DocumentLinked", "interiorLayout": "Unavailable"},
                "firstSeenAtUtc": now(), "updatedAtUtc": now()})
            entry["kind"] = kind
            entry["manufacturer"] = "IBM" if title.startswith("IBM ") else "Lenovo"
            if source_id not in entry["sourceIds"]:
                entry["sourceIds"].append(source_id)
            document_id = stable_id("document-link", source_uri + "#page=" + str(first + 1))
            entry["documentation"] = [document for document in entry["documentation"] if document["id"] != document_id]
            entry["documentation"].append({"id": document_id, "uri": source_uri, "title": "Lenovo PSREF " + file.stem,
                    "kind": "ManufacturerSpecifications", "sourceId": source_id, "verification": "Fetched",
                    "firstPdfPage": first + 1, "lastPdfPage": last + 1})
            # Source-reported platform options, never installed-machine observations or physical slot assignments.
            wanted = {"Memory Slots", "Max Memory", "Memory Type", "Storage Slot", "Storage Slots", "Storage Support"}
            existing = {(fact["key"], fact.get("sourceId")) for fact in entry["facts"]}
            for page_index in range(first, min(last + 1, first + 6)):
                lines = [line.strip() for line in reader.pages[page_index].extract_text().splitlines() if line.strip()]
                for position, line in enumerate(lines[:-1]):
                    if line not in wanted or (line, source_id) in existing:
                        continue
                    value = lines[position + 1]
                    if len(value) > 180 or len(value) < 2 or value in wanted:
                        continue
                    entry["facts"].append({"key": line, "value": value, "sourceId": source_id,
                        "pdfPage": page_index + 1, "scope": "DocumentedModelCapability", "verification": "SourceReported"})
                    existing.add((line, source_id))
            entry["updatedAtUtc"] = now()
        print(file.name, "models", len(models), "pages", len(reader.pages), flush=True)
        store.save()


if __name__ == "__main__":
    main()
