"""Read Apple's public model-identification articles; never query serial-number services."""
from __future__ import annotations

import pathlib
import re
import time
import urllib.parse
from html.parser import HTMLParser

from crawl import Store, OriginCrawler, Robots, stable_id, now, canonical


class Sections(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.models, self.current = [], None
        self.heading, self.title = "", []
        self.paragraph, self.text = False, []
        self.href, self.anchor = None, []

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag in ("h2", "h3"):
            self.heading, self.title = tag, []
        if tag == "p":
            self.paragraph, self.text = True, []
        if tag == "a":
            self.href, self.anchor = attrs.get("href"), []

    def handle_data(self, text):
        if self.heading:
            self.title.append(text)
        if self.paragraph:
            self.text.append(text)
        if self.href:
            self.anchor.append(text)

    def handle_endtag(self, tag):
        if tag == self.heading:
            title = " ".join(" ".join(self.title).split())
            if re.match(r"^(MacBook(?: Pro| Air| Neo)?|iMac(?: Pro)?|Mac mini|Mac Studio|Mac Pro)\b", title) and ("(" in title or re.search(r"\d", title)):
                self.current = {"name": title, "paragraphs": [], "links": []}
                self.models.append(self.current)
            self.heading = ""
        if tag == "p" and self.paragraph:
            text = " ".join(" ".join(self.text).split())
            if self.current and text:
                self.current["paragraphs"].append(text)
            self.paragraph = False
        if tag == "a" and self.href:
            if self.current:
                self.current["links"].append((self.href, " ".join(" ".join(self.anchor).split())))
            self.href = None


def main():
    root = pathlib.Path("catalog/devices/apple")
    state = pathlib.Path("artifacts/device-catalog-crawl/apple")
    store = Store(root, state)
    origin = OriginCrawler("Apple", "https://support.apple.com", [], store, time.time() + 1800, 40)
    body, status = origin.request("https://support.apple.com/robots.txt", True)
    origin.robots = Robots(body.decode("utf-8"))
    store.source("https://support.apple.com/robots.txt", body, status, "RobotsPolicy")
    # These are public identification articles, not account/coverage or private device APIs.
    for article in ["108052", "102869", "103257", "108054", "102852", "102887", "102844"]:
        url = "https://support.apple.com/en-us/" + article
        body, status = origin.request(url)
        source_id = store.source(url, body, status, "ManufacturerModelIdentification")
        parser = Sections()
        parser.feed(body.decode("utf-8"))
        for model in parser.models:
            identifiers, year = [], None
            for paragraph in model["paragraphs"]:
                if paragraph.startswith(("Model Identifier:", "Model Identifiers:")):
                    identifiers.extend(re.findall(r"(?:MacBookPro|MacBookAir|MacBook|Macmini|MacPro|iMacPro|iMac|MacStudio|Mac)\d+,\d+", paragraph))
                if paragraph.startswith("Year introduced:"):
                    match = re.search(r"\b(19\d{2}|20\d{2})\b", paragraph)
                    if match:
                        year = match[1]
            identifiers = sorted(set(identifiers))
            key = "apple:" + ("+".join(identifiers) if identifiers else model["name"].casefold())
            identity = stable_id("device", key)
            kind = "Notebook" if model["name"].startswith("MacBook") else "AllInOne" if model["name"].startswith("iMac") else "Desktop"
            documents = []
            for href, label in model["links"]:
                if not re.search(r"(tech specs|technical specifications|user guide)", label, re.I):
                    continue
                try:
                    uri = canonical(urllib.parse.urljoin(url, href))
                except ValueError:
                    continue
                host = urllib.parse.urlsplit(uri).hostname or ""
                if host != "apple.com" and not host.endswith(".apple.com"):
                    continue
                if uri not in {document["uri"] for document in documents}:
                    documents.append({"id": stable_id("document-link", uri), "uri": uri, "title": label[:180],
                        "kind": "ManufacturerUserGuide" if "guide" in label.casefold() else "ManufacturerSpecifications",
                        "sourceId": source_id, "verification": "LinkedNotFetched"})
            facts = [{"key": "Model Identifiers", "value": ", ".join(identifiers), "sourceId": source_id,
                "scope": "DocumentedModelCapability", "verification": "SourceReported"}] if identifiers else []
            if year:
                facts.append({"key": "Introduced Year", "value": year, "sourceId": source_id,
                    "scope": "DocumentedModelCapability", "verification": "SourceReported"})
            prior = store.devices.get(identity)
            store.devices[identity] = {"schemaVersion": 1, "id": identity, "manufacturer": "Apple", "vendorProductKey": key,
                "modelName": model["name"], "modelNameOrigin": "ManufacturerArticleHeading", "kind": kind,
                "aliases": identifiers, "sourceUri": url, "sourceIds": [source_id], "documentation": documents, "facts": facts,
                "coverage": {"identity": "PageVerified", "specifications": "DocumentLinked" if documents else "NotExtracted", "interiorLayout": "Unavailable"},
                "firstSeenAtUtc": prior["firstSeenAtUtc"] if prior else now(), "updatedAtUtc": now()}
        store.save()


if __name__ == "__main__":
    main()
