"""Collect public manufacturer model/document metadata, not manual text or images.

Standard library only. One worker per origin, robots-aware, bounded bodies and deadline.
Raw responses and crawl state stay in ignored artifacts; the portable public JSONL is
the source of truth. No credentials, browser state, product serials or customer records.
"""
from __future__ import annotations

import argparse
import concurrent.futures
import datetime as dt
import gzip
import hashlib
import html
from html.parser import HTMLParser
import io
import json
import math
import pathlib
import re
import threading
import time
import urllib.error
import urllib.parse
import urllib.request
import uuid
import xml.etree.ElementTree as ET
from collections import Counter, deque

AGENT = "TechForgeCatalogResearch/0.1"
NAMESPACE = uuid.UUID("3cd5aa59-f2db-5fb7-81c3-417fd7596ee8")
MAX_BODY = 12 * 1024 * 1024
MAX_PAGE = 3 * 1024 * 1024
REPO = pathlib.Path(__file__).resolve().parents[2]


def now() -> str:
    return dt.datetime.now(dt.timezone.utc).isoformat(timespec="seconds").replace("+00:00", "Z")


def stable_id(kind: str, key: str) -> str:
    return str(uuid.uuid5(NAMESPACE, kind + ":" + key))


def canonical(url: str) -> str:
    parsed = urllib.parse.urlsplit(html.unescape(url.strip()))
    if parsed.scheme != "https" or parsed.username or parsed.password or parsed.port not in (None, 443):
        raise ValueError("Only public HTTPS sources are supported")
    return urllib.parse.urlunsplit(("https", parsed.netloc.lower(), re.sub("/{2,}", "/", parsed.path), parsed.query, ""))


class Robots:
    def __init__(self, text: str, available: bool = True):
        self.available = available
        self.rules: list[tuple[str, bool]] = []
        self.delay = 1.5
        groups, agents, rules, delay, directives = [], [], [], 1.5, False
        def finish():
            if agents:
                groups.append((agents.copy(), rules.copy(), delay))
        for line in text.lstrip('\ufeff').splitlines():
            line = line.partition("#")[0].strip()
            if ":" not in line:
                continue
            key, value = (part.strip() for part in line.split(":", 1))
            key = key.casefold()
            if key == "user-agent":
                if directives:
                    finish()
                    agents, rules, delay, directives = [], [], 1.5, False
                if value:
                    agents.append(value.casefold())
            elif agents and key in ("allow", "disallow"):
                directives = True
                if value:
                    rules.append((value, key == "allow"))
            elif agents and key == "crawl-delay":
                directives = True
                try:
                    requested = float(value)
                    if math.isfinite(requested) and requested >= 0:
                        delay = max(delay, requested)
                except ValueError:
                    pass
        finish()
        applicable = []
        for names, group_rules, group_delay in groups:
            scores = [0 if name == '*' else len(name) for name in names if name == '*' or name in AGENT.casefold()]
            if scores:
                applicable.append((max(scores), group_rules, group_delay))
        specificity = max((score for score, _, _ in applicable), default=-1)
        for score, group_rules, group_delay in applicable:
            if score == specificity:
                self.rules.extend(group_rules)
                self.delay = max(self.delay, group_delay)

    def allowed(self, url: str) -> bool:
        if not self.available:
            return False
        path = urllib.parse.urlsplit(url).path
        query = urllib.parse.urlsplit(url).query
        if query:
            path += "?" + query
        matches = []
        for pattern, allow in self.rules:
            end = pattern.endswith("$")
            if end:
                pattern = pattern[:-1]
            regex = "^" + re.escape(pattern).replace(r"\*", ".*") + ("$" if end else "")
            if re.search(regex, path):
                matches.append((len(pattern.replace("*", "")), allow))
        return max(matches, default=(0, True))[1]


class PageParser(HTMLParser):
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.headings: list[str] = []
        self.title = ""
        self.links: list[tuple[str, str]] = []
        self._tag = ""
        self._text: list[str] = []
        self._href: str | None = None
        self._anchor: list[str] = []

    def handle_starttag(self, tag, attrs):
        attrs = dict(attrs)
        if tag in ("title", "h1"):
            self._tag, self._text = tag, []
        if tag == "a":
            self._href, self._anchor = attrs.get("href"), []

    def handle_data(self, data):
        if self._tag:
            self._text.append(data)
        if self._href:
            self._anchor.append(data)

    def handle_endtag(self, tag):
        if tag == self._tag:
            text = " ".join(" ".join(self._text).split())
            if tag == "h1" and text:
                self.headings.append(text[:200])
            elif tag == "title":
                self.title = text[:240]
            self._tag = ""
        if tag == "a" and self._href:
            self.links.append((self._href, " ".join(" ".join(self._anchor).split())[:160]))
            self._href = None


def model_from_url(vendor: str, url: str) -> tuple[str, str, str] | None:
    """Use explicit manufacturer URL taxonomy; a slug is listed, not page-verified."""
    path = urllib.parse.unquote(urllib.parse.urlsplit(url).path).lower()
    if vendor == "ASUS":
        if not path.startswith("/us/") or any(token in path for token in
                ("/sitemap/", "/support/", "/helpdesk", "/techspec/", "/where-to-buy/", "/review/", "/gallery/", "/comparison/", "/filter/")):
            return None
        tokens = [part for part in path.split("/") if part]
        categories = {"laptops": "Notebook", "desktops": "Desktop", "all-in-one-pcs": "AllInOne",
                      "motherboards": "Motherboard", "mini-pcs": "Desktop", "workstations": "Workstation"}
        kind = next((value for key, value in categories.items() if key in tokens), None)
        if kind is None or len(tokens) < 5 or tokens[-1] in ("all-series", "overview", "for-home", "for-work", "for-gaming", "asus", "rog"):
            return None
        slug = tokens[-1]
        if not any(char.isdigit() for char in slug) and not re.search(r"(vivobook|zenbook|expertbook|proart|rog|tuf)", slug):
            return None
        return slug.replace("-", " ").upper(), kind, "asus:" + slug
    if vendor == "Dell":
        match = re.search(r"/(?:product-support/product|drivers/supportedos)/([^/]+)", path)
        if not match or "/en-us/" not in path:
            return None
        slug = match[1]
        if not re.search(r"(latitude|inspiron|xps|vostro|optiplex|precision|alienware|dell-pro|dell-plus|dell-premium|adamo|studio|dimension)", slug):
            return None
        kind = "Notebook" if re.match(r"(latitude|adamo|vostro.*laptop|inspiron.*laptop|alienware.*laptop|xps.*laptop)", slug) else \
            "AllInOne" if re.search(r"(aio|all-in-one)", slug) else \
            "Desktop" if re.search(r"(optiplex|dimension|desktop|tower|micro|small-form)", slug) else "UnknownComputer"
        return slug.replace("-", " ").upper(), kind, "dell:" + slug
    if vendor == "HP":
        if not re.match(r"/us-en/(product|product-details|product-setup|product-support|setup|document)/", path):
            return None
        tokens = [token for token in path.split("/") if token]
        slug = next((token for token in tokens[2:] if token.startswith(("hp-", "compaq-", "omen-", "victus-"))), "")
        if not slug or not re.search(r"(notebook|laptop|desktop|elitebook|probook|zbook|elitedesk|prodesk|workstation|pavilion|envy|spectre|omen|victus)", slug):
            return None
        if re.search(r"(printer|laserjet|officejet|scanner|monitor|display)", slug):
            return None
        kind = "Notebook" if re.search(r"(notebook|laptop|elitebook|probook|zbook|spectre)", slug) else \
            "AllInOne" if re.search(r"(all-in-one|aio)", slug) else \
            "Desktop" if re.search(r"(desktop|elitedesk|prodesk)", slug) else \
            "Workstation" if "workstation" in slug else "UnknownComputer"
        return slug.replace("-", " ").upper(), kind, "hp:" + slug
    return None


class Store:
    def __init__(self, directory: pathlib.Path, state: pathlib.Path):
        self.directory, self.state = directory, state
        directory.mkdir(parents=True, exist_ok=True)
        state.mkdir(parents=True, exist_ok=True)
        self.lock = threading.Lock()
        self.devices: dict[str, dict] = {}
        self.sources: dict[str, dict] = {}
        for file, target in (("sources.jsonl", self.sources), ("devices.jsonl", self.devices)):
            if (directory / file).exists():
                for line in (directory / file).read_text(encoding="utf-8").splitlines():
                    item = json.loads(line)
                    target[item["id"]] = item
        self.stats = Counter()

    def source(self, url: str, body: bytes, status: int, role: str, retrieval_range: str | None = None) -> str:
        digest = hashlib.sha256(body).hexdigest()
        identity = stable_id("source", url + ":" + digest)
        with self.lock:
            self.sources.setdefault(identity, {"schemaVersion": 1, "id": identity, "uri": url, "retrievedAtUtc": now(),
                "sha256": digest, "httpStatus": status, "byteLength": len(body), "role": role,
                "rights": "Manufacturer source; only factual model/link metadata redistributed; no document assets."})
            if retrieval_range:
                self.sources[identity]["retrievalRange"] = retrieval_range
            self.stats["responses"] += 1
        return identity

    def listed(self, vendor: str, url: str, source_id: str) -> str | None:
        model = model_from_url(vendor, url)
        if model is None:
            return None
        name, kind, key = model
        identity = stable_id("device", key)
        with self.lock:
            item = self.devices.setdefault(identity, {"schemaVersion": 1, "id": identity, "manufacturer": vendor,
                "vendorProductKey": key, "modelName": name, "modelNameOrigin": "ManufacturerUrlSlug", "kind": kind,
                "aliases": [], "sourceUri": url, "sourceIds": [], "documentation": [], "facts": [],
                "coverage": {"identity": "SourceListed", "specifications": "NotExtracted", "interiorLayout": "Unavailable"},
                "firstSeenAtUtc": now(), "updatedAtUtc": now()})
            if source_id not in item["sourceIds"]:
                item["sourceIds"].append(source_id)
                item["updatedAtUtc"] = now()
            return identity

    def enrich(self, identity: str, vendor: str, url: str, source_id: str, page: PageParser):
        with self.lock:
            item = self.devices[identity]
            headings = [text for text in page.headings if 3 < len(text) <= 120 and
                        not re.search(r"(cookie|access denied|robot|captcha|page not found|support services|welcome)", text, re.I)]
            if headings:
                heading = headings[0]
                if not re.match(r"^(support|overview|features|technical specifications|product specifications)$", heading, re.I):
                    if item["modelName"] != heading and item["modelName"] not in item["aliases"]:
                        item["aliases"].append(item["modelName"])
                    item["modelName"], item["modelNameOrigin"] = heading, "ManufacturerPageHeading"
                    item["coverage"]["identity"] = "PageVerified"
            if source_id not in item["sourceIds"]:
                item["sourceIds"].append(source_id)
            known = {document["uri"] for document in item["documentation"]}
            for href, label in page.links:
                if len(item["documentation"]) >= 20:
                    break
                if not re.search(r"(manual|service guide|maintenance|hardware.*guide|user.*guide|\.pdf(?:\?|$))", href + " " + label, re.I):
                    continue
                try:
                    link = canonical(urllib.parse.urljoin(url, href))
                except ValueError:
                    continue
                host = urllib.parse.urlsplit(link).hostname or ""
                if not any(host == domain or host.endswith("." + domain) for domain in
                           ("asus.com", "dell.com", "hp.com", "lenovo.com")) or link in known:
                    continue
                item["documentation"].append({"id": stable_id("document-link", link), "uri": link,
                    "title": label or "Manufacturer document link", "kind": "ServiceManualCandidate" if
                    re.search(r"(service|maintenance|hardware)", label, re.I) else "DocumentationCandidate",
                    "sourceId": source_id, "verification": "LinkedNotFetched"})
                known.add(link)
            item["updatedAtUtc"] = now()

    def save(self):
        with self.lock:
            for name, items in (("sources.jsonl", self.sources), ("devices.jsonl", self.devices)):
                target = self.directory / name
                temporary = target.with_suffix(".jsonl.tmp")
                with temporary.open("w", encoding="utf-8", newline="\n") as output:
                    for item in sorted(items.values(), key=lambda value: value["id"]):
                        output.write(json.dumps(item, ensure_ascii=False, separators=(",", ":")) + "\n")
                # Windows readers may briefly hold a public JSONL file without delete sharing.
                # Retry only this local atomic replacement; never repeat a network request here.
                for attempt in range(20):
                    try:
                        temporary.replace(target)
                        break
                    except PermissionError:
                        if attempt == 19:
                            raise
                        time.sleep(0.1)
            summary = {"updatedAtUtc": now(), "devices": len(self.devices), "sources": len(self.sources),
                "byManufacturer": dict(Counter(item["manufacturer"] for item in self.devices.values())),
                "byKind": dict(Counter(item["kind"] for item in self.devices.values())),
                "byIdentityCoverage": dict(Counter(item["coverage"]["identity"] for item in self.devices.values())),
                "withDocumentLinks": sum(bool(item["documentation"]) for item in self.devices.values()),
                "verifiedInteriorLayouts": 0, "crawl": dict(self.stats)}
            (self.directory / "summary.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")
        print(json.dumps(summary, ensure_ascii=True), flush=True)


class OriginCrawler:
    def __init__(self, vendor: str, origin: str, seeds: list[str], store: Store, deadline: float, limit: int):
        self.vendor, self.origin, self.store, self.deadline, self.limit = vendor, origin, store, deadline, limit
        self.queue = deque((url, 0, "sitemap") for url in seeds)
        self.pages = deque((item["sourceUri"], 1, identity) for identity, item in store.devices.items() if item["manufacturer"] == vendor)
        self.seen = set()
        persisted_sources = {source["uri"] for source in store.sources.values()}
        self.last = 0.0
        self.robots = Robots("", False)
        self.visited_file = store.state / (vendor.lower() + "-visited.jsonl")
        if self.visited_file.exists():
            for line in self.visited_file.read_text(encoding="utf-8").splitlines():
                record = json.loads(line)
                if record.get("ok") and record["uri"] in persisted_sources and (
                    not re.search(r"\.xml(?:\.gz)?$", record["uri"]) or "support-supportedos-href-lang-sitemap-" in record["uri"]):
                    self.seen.add(record["uri"])

    def request(self, url: str, robots: bool = False, prefix: int | None = None) -> tuple[bytes, int]:
        if not robots and not self.robots.allowed(url):
            raise PermissionError("robots-disallowed")
        delay = self.robots.delay - (time.monotonic() - self.last)
        if delay > self.deadline - time.time():
            raise TimeoutError("robots delay exceeds remaining crawl budget")
        if delay > 0:
            time.sleep(delay)
        if time.time() >= self.deadline:
            raise TimeoutError("deadline")
        self.last = time.monotonic()
        request = urllib.request.Request(url, headers={"User-Agent": AGENT, "Accept": "text/html,application/xml,text/xml;q=0.9,*/*;q=0.5"})
        if prefix:
            request.add_header("Range", "bytes=0-" + str(prefix - 1))
            request.add_header("Accept-Encoding", "identity")
        class ReviewedRedirect(urllib.request.HTTPRedirectHandler):
            def redirect_request(handler, previous, response, code, message, headers, new_url):
                redirected = canonical(new_url)
                if urllib.parse.urlsplit(redirected).netloc != urllib.parse.urlsplit(self.origin).netloc:
                    raise PermissionError("cross-origin redirect not accepted")
                if not robots and not self.robots.allowed(redirected):
                    raise PermissionError("redirect disallowed by robots")
                return super().redirect_request(previous, response, code, message, headers, redirected)
        with urllib.request.build_opener(ReviewedRedirect()).open(request, timeout=18) as response:
            redirected = urllib.parse.urlsplit(response.url)
            if redirected.netloc != urllib.parse.urlsplit(self.origin).netloc or redirected.scheme != "https":
                raise PermissionError("cross-origin redirect not accepted")
            chunks, length, response_deadline = [], 0, min(self.deadline, time.time() + 40)
            while True:
                if time.time() >= response_deadline:
                    raise TimeoutError("response deadline")
                chunk = response.read1(min(65536, prefix - length) if prefix else 65536)
                if not chunk:
                    break
                length += len(chunk)
                if length > MAX_BODY:
                    raise ValueError("response-size-limit")
                chunks.append(chunk)
                if prefix and length >= prefix:
                    break
            body = b"".join(chunks)
            if body[:2] == b"\x1f\x8b":
                if prefix:
                    raise ValueError("Compressed sitemap prefix cannot attest a complete model locator")
                with gzip.GzipFile(fileobj=io.BytesIO(body)) as compressed:
                    body = compressed.read(MAX_BODY + 1)
                if len(body) > MAX_BODY:
                    raise ValueError("decompressed-size-limit")
            return body, response.status

    def child_sitemap(self, url: str, depth: int) -> bool:
        path = urllib.parse.urlsplit(url).path
        if self.vendor == "ASUS":
            return bool(re.match(r"/us/sitemap/us\d+\.xml$", path))
        if self.vendor == "Dell":
            return bool(re.match(r"/(support-home-sitemap|support-supportedos-href-lang-sitemap)-\d+\.xml\.gz$", path))
        if self.vendor == "HP":
            return "/sitemap/" in path and re.search(r"(pdp-product-specs|pdp-setup-user-guides)", path, re.I) is not None
        return depth <= 2

    def run(self):
        try:
            body, status = self.request(self.origin + "/robots.txt", True)
            self.robots = Robots(body.decode("utf-8", errors="replace"))
            self.store.source(self.origin + "/robots.txt", body, status, "RobotsPolicy")
        except urllib.error.HTTPError as error:
            self.robots = Robots("", error.code == 404)
        except Exception as error:
            print(self.vendor, "robots unavailable:", type(error).__name__, flush=True)
            return
        fetched = 0
        consecutive_failures = 0
        # Always revisit discovery sitemap seeds on resume; product pages retain successful checkpoints.
        self.seen.difference_update(url for url, _, _ in self.queue)
        with self.visited_file.open("a", encoding="utf-8") as journal:
            while (self.queue or self.pages) and time.time() < self.deadline and fetched < self.limit:
                url, depth, role = (self.queue if self.queue else self.pages).popleft()
                try:
                    url = canonical(url)
                    if urllib.parse.urlsplit(url).netloc != urllib.parse.urlsplit(self.origin).netloc or url in self.seen:
                        continue
                    self.seen.add(url)
                    prefix = 65536 if self.vendor == "Dell" and "support-supportedos-href-lang-sitemap-" in url else None
                    body, status = self.request(url, prefix=prefix)
                    consecutive_failures = 0
                    fetched += 1
                    source_id = self.store.source(url, body, status, "ManufacturerSitemapPrefix" if prefix else "Sitemap" if role == "sitemap" else "ProductPage",
                        "bytes=0-" + str(len(body) - 1) if prefix else None)
                    if role == "sitemap":
                        if prefix:
                            # Dell repeats every locale for one product. Its first complete en-US locator is sufficient;
                            # attest only the downloaded prefix rather than downloading megabytes of locale alternates.
                            urls = [html.unescape(match.decode("utf-8")) for match in re.findall(rb"<loc>([^<]+)</loc>", body)]
                            is_index = False
                            if not urls:
                                raise ValueError("No complete sitemap locator in bounded prefix")
                        else:
                            tree = ET.fromstring(body)
                            is_index = tree.tag.endswith("sitemapindex")
                            urls = [element.text for element in tree.iter() if element.tag.endswith("}loc") and element.text]
                        for location in urls[:100000]:
                            if is_index:
                                if depth < 4 and self.child_sitemap(location, depth + 1):
                                    self.queue.append((location, depth + 1, "sitemap"))
                            else:
                                try:
                                    location = canonical(location)
                                    identity = self.store.listed(self.vendor, location, source_id)
                                    if identity:
                                        self.pages.append((location, depth + 1, identity))
                                except ValueError:
                                    continue
                        self.store.save()
                    elif len(body) <= MAX_PAGE:
                        page = PageParser()
                        page.feed(body.decode("utf-8", errors="replace"))
                        self.store.enrich(role, self.vendor, url, source_id, page)
                    journal.write(json.dumps({"uri": url, "atUtc": now(), "ok": True}) + "\n")
                    journal.flush()
                except Exception as error:
                    consecutive_failures += 1
                    with self.store.lock:
                        self.store.stats[type(error).__name__] += 1
                    journal.write(json.dumps({"uri": url, "atUtc": now(), "ok": False, "error": type(error).__name__}) + "\n")
                    journal.flush()
                    if isinstance(error, urllib.error.HTTPError) and error.code in (403, 429):
                        print(self.vendor, "pausing origin after HTTP", error.code, flush=True)
                        break
                    if consecutive_failures >= 5 and not isinstance(error, PermissionError):
                        print(self.vendor, "pausing unresponsive origin after five consecutive failures", flush=True)
                        break
                if fetched and fetched % 25 == 0:
                    self.store.save()
        self.store.save()


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--deadline", required=True, help="UTC ISO timestamp; stop before owner returns")
    parser.add_argument("--output", type=pathlib.Path, default=REPO / "catalog/devices")
    parser.add_argument("--state", type=pathlib.Path, default=REPO / "artifacts/device-catalog-crawl")
    parser.add_argument("--limit-per-origin", type=int, default=5000)
    args = parser.parse_args()
    deadline = dt.datetime.fromisoformat(args.deadline.replace("Z", "+00:00")).timestamp()
    if deadline <= time.time() or not 1 <= args.limit_per_origin <= 10000:
        parser.error("Deadline must be in the future and origin limit between 1 and 10000")
    store = Store(args.output, args.state)
    origins = [
        ("ASUS", "https://www.asus.com", ["https://www.asus.com/sitemap.xml"]),
        ("Dell", "https://www.dell.com", ["https://www.dell.com/index-support-href-sitemap.xml.gz"]),
        ("HP", "https://support.hp.com", ["https://support.hp.com/sitemapindex/contextual.xml"]),
    ]
    with concurrent.futures.ThreadPoolExecutor(max_workers=len(origins)) as pool:
        futures = [pool.submit(OriginCrawler(vendor, origin, seeds, store, deadline, args.limit_per_origin).run)
                   for vendor, origin, seeds in origins]
        for future in concurrent.futures.as_completed(futures):
            future.result()
    store.save()


if __name__ == "__main__":
    main()
