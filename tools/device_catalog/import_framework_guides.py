"""Collect factual Framework family/variant titles and guide links from public manufacturer guide pages."""
import argparse
import pathlib
import re
import time
import urllib.error
import urllib.parse
from collections import deque
from crawl import Store, OriginCrawler, Robots, PageParser, stable_id, now, canonical


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=pathlib.Path, default=pathlib.Path('catalog/devices/framework'))
    args = parser.parse_args()
    store = Store(args.output, pathlib.Path('artifacts/device-catalog-crawl/framework-state'))
    origin = 'https://guides.frame.work'
    worker = OriginCrawler('Framework', origin, [], store, time.time() + 600, 100)
    try:
        body, status = worker.request(origin + '/robots.txt', True)
        worker.robots = Robots(body.decode('utf-8', errors='replace'))
        store.source(origin + '/robots.txt', body, status, 'RobotsPolicy')
    except urllib.error.HTTPError as error:
        worker.robots = Robots('', error.code == 404)
    pending = deque([origin + '/c/Framework_Laptop'])
    seen = set()
    while pending and len(seen) < 100 and time.time() < worker.deadline:
        url = canonical(pending.popleft())
        if url in seen or urllib.parse.urlsplit(url).netloc != 'guides.frame.work' or not worker.robots.allowed(url):
            continue
        seen.add(url)
        try:
            body, status = worker.request(url)
            source_id = store.source(url, body, status, 'ManufacturerRepairGuidePage')
            page = PageParser(); page.feed(body.decode('utf-8', errors='replace'))
            title = page.headings[0] if page.headings else ''
            category = '/c/' in url and re.match(r'^Framework (?:Laptop|Desktop)', title)
            variant = '/Guide/' in url and re.match(r'^Framework Laptop.*Quick Start Guide$', title)
            for href, label in page.links:
                candidate = urllib.parse.urljoin(url, href)
                if '/c/Framework_' in href or label.startswith('Framework Laptop') and 'Quick Start Guide' in label:
                    pending.append(candidate)
            if not (category or variant):
                continue
            name = re.sub(r'\s*(?:DIY Edition |Pre-Built )?Quick Start Guide$', '', title).strip()
            key = 'framework:' + name.casefold()
            identity = stable_id('device', key)
            links = [(url, title)] if variant else [(urllib.parse.urljoin(url, href), label) for href, label in page.links
                if re.search(r'(Mainboard Replacement|Memory Replacement|Storage Replacement|Battery Replacement|Quick Start)', label)]
            documents = []
            for href, label in links:
                uri = canonical(href)
                if urllib.parse.urlsplit(uri).netloc != 'guides.frame.work' or uri in {document['uri'] for document in documents}:
                    continue
                documents.append({'id': stable_id('document-link', uri), 'uri': uri, 'title': label[:200],
                    'kind': 'ManufacturerUserGuide', 'sourceId': source_id, 'verification': 'Fetched' if uri == url else 'LinkedNotFetched'})
            prior = store.devices.get(identity)
            store.devices[identity] = {'schemaVersion': 1, 'id': identity, 'manufacturer': 'Framework', 'vendorProductKey': key,
                'modelName': name, 'modelNameOrigin': 'ManufacturerGuideHeading', 'kind': 'Desktop' if 'Desktop' in name else 'Notebook',
                'aliases': [], 'sourceUri': url, 'sourceIds': [source_id], 'facts': [], 'documentation': documents[:64],
                'coverage': {'identity': 'PageVerified', 'specifications': 'DocumentLinked' if documents else 'NotExtracted', 'interiorLayout': 'Unavailable'},
                'firstSeenAtUtc': prior['firstSeenAtUtc'] if prior else now(), 'updatedAtUtc': now()}
            store.save()
        except urllib.error.HTTPError as error:
            print('Framework HTTP', error.code, flush=True)
            if error.code in (403, 429):
                break
    store.save()


if __name__ == '__main__':
    main()
