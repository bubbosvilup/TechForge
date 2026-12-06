"""Record public manual provenance for the two independently reviewed embedded layout profiles.

Run only against the original PDFs in ignored research storage. No PDF/image assets are copied.
"""
import argparse
import json
import pathlib
from crawl import Store, stable_id, now


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--research', type=pathlib.Path, required=True)
    parser.add_argument('--output', type=pathlib.Path, default=pathlib.Path('catalog/devices/reviewed'))
    args = parser.parse_args()
    store = Store(args.output, args.research / 'reviewed-import-state')
    configurations = [
        ('asus-rog-strix-b560-a-gaming-wifi.json', 'E17906.pdf', 'ASUS', 'Motherboard', [], 14),
        ('lenovo-thinkpad-t14-gen5-intel.json', 't14g5_hmm.pdf', 'Lenovo', 'Notebook', ['21ML', '21MM', 'ThinkPad T14 Gen 5 Intel'], None),
    ]
    for profile_file, pdf, vendor, kind, aliases, first_page in configurations:
        profile = json.loads((pathlib.Path('src/TechForge.Diagnostics.Center/DeviceLayouts') / profile_file).read_text(encoding='utf-8'))
        body = (args.research / pdf).read_bytes()
        source_id = store.source(profile['sourceUrl'], body, 200, 'VisuallyReviewedManufacturerManual')
        key = vendor.casefold() + ':reviewed:' + profile['id']
        identity = stable_id('device', key)
        document = {'id': stable_id('document-link', profile['sourceUrl']), 'uri': profile['sourceUrl'],
            'title': profile['sourceRevision'], 'kind': 'HardwareMaintenanceManual', 'sourceId': source_id, 'verification': 'Fetched'}
        if first_page:
            document['firstPdfPage'] = document['lastPdfPage'] = first_page
        store.devices[identity] = {'schemaVersion': 1, 'id': identity, 'manufacturer': vendor, 'vendorProductKey': key,
            'modelName': profile['model'], 'modelNameOrigin': 'VisuallyReviewedManufacturerManual', 'kind': kind,
            'aliases': aliases, 'sourceUri': profile['sourceUrl'], 'sourceIds': [source_id], 'documentation': [document],
            'facts': [{'key': 'Layout profile', 'value': profile['id'], 'sourceId': source_id, 'pdfPage': profile['pdfPage'],
                'scope': 'DocumentedModelCapability', 'verification': 'ManuallyReviewed'}],
            'coverage': {'identity': 'DocumentVerified', 'specifications': 'DocumentLinked', 'interiorLayout': 'ReviewedSimplifiedProfile'},
            'firstSeenAtUtc': now(), 'updatedAtUtc': now()}
    store.save()


if __name__ == '__main__':
    main()
