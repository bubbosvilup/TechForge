"""Resume bounded public PSREF archive downloads from previously observed official links.

PDFs stay in ignored research storage. No generated URL discovery or authenticated API.
"""
import argparse
import datetime as dt
import json
import pathlib
import time
import urllib.error
import urllib.parse
import urllib.request
from crawl import AGENT, Robots, canonical


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--links', type=pathlib.Path, required=True)
    parser.add_argument('--output', type=pathlib.Path, required=True)
    parser.add_argument('--deadline', required=True)
    args = parser.parse_args()
    deadline = dt.datetime.fromisoformat(args.deadline.replace('Z', '+00:00')).timestamp()
    origin = 'https://psrefstuff.lenovo.com'
    args.output.mkdir(parents=True, exist_ok=True)
    manifest_path = args.output / 'manifest.json'
    manifest = json.loads(manifest_path.read_text()) if manifest_path.exists() else {}
    try:
        response = urllib.request.urlopen(urllib.request.Request(origin + '/robots.txt', headers={'User-Agent': AGENT}), timeout=20)
        policy = Robots(response.read(256000).decode('utf-8', errors='replace'))
    except urllib.error.HTTPError as error:
        policy = Robots('', error.code == 404)
    # Keep one representative region first; preserve additional regional variants when actually linked.
    links = sorted(json.loads(args.links.read_text()), key=lambda url: ('_WE' in url, 'book' not in url.lower(), url))
    total = 0
    opener = urllib.request.build_opener(NoRedirect())
    for raw in links:
        url = canonical(raw)
        if time.time() >= deadline or total >= 400 * 1024 * 1024:
            break
        if urllib.parse.urlsplit(url).netloc != 'psrefstuff.lenovo.com' or not policy.allowed(url):
            continue
        name = pathlib.PurePosixPath(urllib.parse.unquote(urllib.parse.urlsplit(url).path)).name
        if not name.lower().endswith('.pdf') or name != pathlib.Path(name).name:
            continue
        target = args.output / name
        if target.exists() and manifest.get(name) == url:
            continue
        time.sleep(policy.delay)
        request = urllib.request.Request(urllib.parse.quote(url, safe=':/?=&%'), headers={'User-Agent': AGENT})
        try:
            with opener.open(request, timeout=20) as response:
                chunks, size, end = [], 0, min(deadline, time.time() + 90)
                while True:
                    if time.time() >= end:
                        raise TimeoutError('download deadline')
                    chunk = response.read1(65536)
                    if not chunk:
                        break
                    size += len(chunk)
                    if size > 80 * 1024 * 1024:
                        raise ValueError('PDF size limit')
                    chunks.append(chunk)
                body = b''.join(chunks)
            if not body.startswith(b'%PDF-'):
                raise ValueError('Not a PDF')
            partial = target.with_suffix('.partial')
            partial.write_bytes(body)
            partial.replace(target)
            total += size
            manifest[name] = url
            manifest_path.write_text(json.dumps(manifest, indent=2) + '\n')
            print(name, size, flush=True)
        except urllib.error.HTTPError as error:
            print(name, 'HTTP', error.code, flush=True)
            if error.code in (403, 429):
                break
        except (OSError, ValueError) as error:
            print(name, type(error).__name__, flush=True)


class NoRedirect(urllib.request.HTTPRedirectHandler):
    def redirect_request(self, *args, **kwargs):
        raise PermissionError('Archive redirects require separate source review')


if __name__ == '__main__':
    main()
