"""Import actual PDF links/model labels from Microsoft's public Surface Service Guides download index.

No executables, drivers, archives or repair-tool downloads. PDF links remain un-fetched metadata.
"""
import argparse
import json
import pathlib
import re
import urllib.error
import urllib.parse
import urllib.request
from crawl import Store, Robots, AGENT, stable_id, now


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=pathlib.Path, default=pathlib.Path('catalog/devices/microsoft'))
    args = parser.parse_args()
    store = Store(args.output, pathlib.Path('artifacts/device-catalog-crawl/surface-state'))
    store.devices = {identity: record for identity, record in store.devices.items()
        if record['modelName'] != 'Surface Laptop Go Removable SSD'}
    origin = 'https://www.microsoft.com'
    url = origin + '/en-us/download/details.aspx?id=100440'
    try:
        response = urllib.request.urlopen(urllib.request.Request(origin + '/robots.txt', headers={'User-Agent': AGENT}), timeout=20)
        body = response.read(500000)
        rules = Robots(body.decode('utf-8', errors='replace'))
        store.source(origin + '/robots.txt', body, response.status, 'RobotsPolicy')
    except urllib.error.HTTPError as error:
        rules = Robots('', error.code == 404)
    if not rules.allowed(url):
        raise PermissionError('Surface index is not allowed by robots policy')
    with urllib.request.urlopen(urllib.request.Request(url, headers={'User-Agent': AGENT}), timeout=20) as response:
        body = response.read(5 * 1024 * 1024)
        source_id = store.source(url, body, response.status, 'ManufacturerDownloadIndex')
    text = body.decode('utf-8')
    start = text.index('"downloadFile":') + len('"downloadFile":')
    files, _ = json.JSONDecoder().raw_decode(text[start:])
    for file in files:
        name, uri = file['name'], file['url']
        if not name.lower().endswith('.pdf') or not uri.startswith('https://download.microsoft.com/'):
            continue
        title = re.sub(r'\s*(?:Removable SSD English Service Guide|Kickstand Replacement Guide|(?:English )?Service Guide)\s*\.pdf$', '', name, flags=re.I)
        title = title.removeprefix('Microsoft ').strip()
        # Preserve joint manuals as joint reference families; never infer that two machines share an interior.
        kind = 'Notebook' if title.startswith('Surface Laptop') else 'AllInOne' if title.startswith('Surface Studio') else 'UnknownComputer'
        key = 'microsoft:' + title.casefold()
        identity = stable_id('device', key)
        document_uri = urllib.parse.quote(urllib.parse.unquote(uri), safe=':/')
        prior = store.devices.get(identity)
        store.devices[identity] = {'schemaVersion': 1, 'id': identity, 'manufacturer': 'Microsoft', 'vendorProductKey': key,
            'modelName': title, 'modelNameOrigin': 'ManufacturerDownloadFileName', 'kind': kind,
            'aliases': [], 'sourceUri': url, 'sourceIds': [source_id], 'facts': [],
            'documentation': [{'id': stable_id('document-link', document_uri), 'uri': document_uri, 'title': name,
                'kind': 'HardwareMaintenanceManual', 'sourceId': source_id, 'verification': 'LinkedNotFetched'}],
            'coverage': {'identity': 'SourceListed', 'specifications': 'DocumentLinked', 'interiorLayout': 'Unavailable'},
            'firstSeenAtUtc': prior['firstSeenAtUtc'] if prior else now(), 'updatedAtUtc': now()}
    store.save()


if __name__ == '__main__':
    main()
