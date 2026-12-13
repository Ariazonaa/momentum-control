from dataclasses import asdict, dataclass
import json
import os
from pathlib import Path
import platform
import selectors
import subprocess
import sys
import re
import time
from urllib.error import HTTPError, URLError
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener


ENDPOINT = 'https://api.github.com/repos/Ariazonaa/momentum-control/releases/latest'
TAG_ROOT = 'https://github.com/Ariazonaa/momentum-control/releases/tag/'
MAX_BYTES = 256 * 1024
MAX_ARCHIVE_BYTES = 256 * 1024 * 1024


class ReleaseError(ValueError):
    pass


@dataclass(frozen=True)
class ReleaseAsset:
    name: str
    size: int
    sha256: str


@dataclass(frozen=True)
class ProjectRelease:
    tag: str
    url: str
    asset: ReleaseAsset | None = None


def _archive_asset(tag, name, size, sha256):
    """The archive for this machine, or None when it is not exactly what a release of this project provides."""
    architecture = {'x86_64': 'x64', 'aarch64': 'arm64'}.get(platform.machine())
    if (architecture is None or re.fullmatch(r'v[0-9]+\.[0-9]+\.[0-9]+', tag, re.ASCII) is None
            or name != f'Momentum4Control-{tag[1:]}-linux-{architecture}.tar.gz'
            or type(size) is not int or not 0 < size <= MAX_ARCHIVE_BYTES
            or type(sha256) is not str or re.fullmatch(r'[0-9a-f]{64}', sha256, re.ASCII) is None):
        return None
    return ReleaseAsset(name, size, sha256)


def _find_asset(tag, assets):
    for entry in assets if type(assets) is list else ():
        if type(entry) is dict and type(entry.get('digest')) is str and entry['digest'].startswith('sha256:'):
            asset = _archive_asset(tag, entry.get('name'), entry.get('size'), entry['digest'].removeprefix('sha256:'))
            if asset is not None:
                return asset
    return None


class NoRedirect(HTTPRedirectHandler):
    def redirect_request(self, req, fp, code, msg, headers, newurl):
        raise ReleaseError('Project release redirects are refused')


def _open(request, timeout):
    return build_opener(ProxyHandler({}), NoRedirect()).open(request, timeout=timeout)


def _object(pairs):
    result = {}
    for key, value in pairs:
        if key in result:
            raise ReleaseError('Invalid project release JSON')
        result[key] = value
    return result


def _fetch_release(cancelled=None) -> ProjectRelease:
    deadline = time.monotonic() + 10
    def remaining():
        budget = deadline - time.monotonic()
        if cancelled is not None and cancelled():
            raise ReleaseError('Project release check cancelled')
        if budget <= 0:
            raise ReleaseError('Project release check timed out')
        return min(3, budget)
    request = Request(ENDPOINT, headers={'Accept': 'application/vnd.github+json', 'User-Agent': 'Momentum-Control-Linux'})
    try:
        with _open(request, timeout=remaining()) as response:
            if response.status != 200:
                raise ReleaseError('Project release service unavailable')
            chunks = []
            size = 0
            while True:
                budget = remaining()
                socket = getattr(getattr(getattr(response, 'fp', None), 'raw', None), '_sock', None)
                if socket is not None:
                    socket.settimeout(budget)
                reader = getattr(response, 'read1', response.read)
                chunk = reader(min(16384, MAX_BYTES + 1 - size))
                remaining()
                if not chunk:
                    break
                size += len(chunk)
                if size > MAX_BYTES:
                    raise ReleaseError('Project release response exceeds size limit')
                chunks.append(chunk)
        document = json.loads(b''.join(chunks), object_pairs_hook=_object,
            parse_constant=lambda value: (_ for _ in ()).throw(ReleaseError('Invalid project release JSON')))
        if type(document) is not dict:
            raise ReleaseError('Invalid project release JSON')
        tag = document.get('tag_name')
        if type(tag) is not str or re.fullmatch(r'[A-Za-z0-9_.-]{1,64}', tag, re.ASCII) is None:
            raise ReleaseError('Invalid project release tag')
        url = TAG_ROOT + tag
        if 'html_url' in document and document['html_url'] != url:
            raise ReleaseError('Invalid project release URL')
        return ProjectRelease(tag, url, _find_asset(tag, document.get('assets')))
    except ReleaseError:
        raise
    except (HTTPError, URLError, OSError, ValueError, RecursionError) as error:
        raise ReleaseError('Project release check failed') from error


def _release_result(data):
    document = json.loads(data, object_pairs_hook=_object)
    if type(document) is not dict or not {'tag', 'url'} <= set(document) <= {'tag', 'url', 'asset'}:
        raise ReleaseError('Invalid project release result')
    tag = document['tag']
    if type(tag) is not str or re.fullmatch(r'[A-Za-z0-9_.-]{1,64}', tag, re.ASCII) is None:
        raise ReleaseError('Invalid project release tag')
    if document['url'] != TAG_ROOT + tag:
        raise ReleaseError('Invalid project release URL')
    asset = None
    if 'asset' in document:
        fields = document['asset']
        if type(fields) is dict and set(fields) == {'name', 'size', 'sha256'}:
            asset = _archive_asset(tag, **fields)
        if asset is None:
            raise ReleaseError('Invalid project release archive')
    return ProjectRelease(tag, document['url'], asset)


def check_project_release(cancelled=None) -> ProjectRelease:
    deadline = time.monotonic() + 10
    process = None
    def remaining():
        if cancelled is not None and cancelled():
            raise ReleaseError('Project release check cancelled')
        budget = deadline - time.monotonic()
        if budget <= 0:
            raise ReleaseError('Project release check timed out')
        return budget
    try:
        remaining()
        process = subprocess.Popen(
            [sys.executable, '-I', '-S', str(Path(__file__).resolve())],
            stdin=subprocess.DEVNULL, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL,
            close_fds=True, env={}, cwd='/')
        assert process.stdout is not None  # PIPE
        os.set_blocking(process.stdout.fileno(), False)
        data = bytearray()
        eof = False
        with selectors.DefaultSelector() as selector:
            selector.register(process.stdout, selectors.EVENT_READ)
            while True:
                budget = remaining()
                if eof and process.poll() is not None:
                    break
                for key, _ in selector.select(min(.05, budget)):
                    chunk = os.read(key.fd, 1025 - len(data))
                    if not chunk:
                        eof = True
                        selector.unregister(process.stdout)
                    data.extend(chunk)
                    if len(data) > 1024:
                        raise ReleaseError('Project release result exceeds size limit')
            remaining()
        if process.returncode != 0:
            raise ReleaseError('Project release check failed')
        return _release_result(data)
    except ReleaseError:
        raise
    except (OSError, ValueError, RecursionError) as error:
        raise ReleaseError('Project release check failed') from error
    finally:
        if process is not None:
            try:
                if process.poll() is None:
                    process.terminate()
                    try:
                        process.wait(timeout=.2)
                    except subprocess.TimeoutExpired:
                        process.kill()
                process.wait()
            finally:
                if process.stdout is not None:
                    process.stdout.close()


if __name__ == '__main__':
    try:
        release = _fetch_release()
        fields: dict[str, object] = {'tag': release.tag, 'url': release.url}
        if release.asset is not None:
            fields['asset'] = asdict(release.asset)
        print(json.dumps(fields, separators=(',', ':')))
    except Exception:
        print('{"error":"failed"}')
        sys.exit(1)
