"""Installs a newer project release in place: download, verify, then run the archive's own installer.

GitHub's SHA-256 protects against damaged downloads, not against a compromised GitHub account; releases are not signed.
"""
import hashlib
import os
from pathlib import Path
import re
import subprocess
import tarfile
import tempfile
from urllib.parse import urlsplit
from urllib.request import HTTPRedirectHandler, ProxyHandler, Request, build_opener

from .updates import ReleaseError

DOWNLOAD_ROOT = 'https://github.com/Ariazonaa/momentum-control/releases/download/'
READ_TIMEOUT = 15
INSTALL_TIMEOUT = 180
MAX_UNPACKED_BYTES = 256 * 1024 * 1024
_VERSION = re.compile(r'([0-9]{1,5})\.([0-9]{1,5})\.([0-9]{1,5})', re.ASCII)


class GitHubRedirect(HTTPRedirectHandler):
    def redirect_request(self, request, response, code, message, headers, url):
        target = urlsplit(url)
        if target.scheme != 'https' or not (target.hostname or '').endswith('.githubusercontent.com'):
            raise ReleaseError('Update download was redirected to an unexpected address')
        return super().redirect_request(request, response, code, message, headers, url)


def _open(request, timeout):
    return build_opener(ProxyHandler({}), GitHubRedirect()).open(request, timeout=timeout)


def is_newer(tag, current):
    """True or False for two released versions, None when one of them cannot be compared."""
    latest = _VERSION.fullmatch(tag.removeprefix('v'))
    number, _, prerelease = current.partition('-')
    installed = _VERSION.fullmatch(number)
    if latest is None or installed is None:
        return None
    latest, installed = (tuple(map(int, match.groups())) for match in (latest, installed))
    return latest > installed or latest == installed and bool(prerelease)


def installed_prefix(module=Path(__file__)):
    """The prefix install.py used for the running copy, or None for a source checkout or foreign layout."""
    application = Path(module).resolve().parent.parent
    if application.parts[-2:] != ('share', 'momentum4-control-linux') or not (application / 'manifest.json').is_file():
        return None
    return application.parent.parent


def _download(release, path, progress, cancelled):
    asset = release.asset
    request = Request(f'{DOWNLOAD_ROOT}{release.tag}/{asset.name}', headers={'User-Agent': 'Momentum-Control-Linux'})
    digest = hashlib.sha256()
    size = 0
    reported = -1
    with _open(request, timeout=READ_TIMEOUT) as response, path.open('xb') as output:
        if response.status != 200:
            raise ReleaseError('Update download is unavailable')
        while True:
            if cancelled():
                raise ReleaseError('Update cancelled')
            chunk = getattr(response, 'read1', response.read)(65536)
            if not chunk:
                break
            size += len(chunk)
            if size > asset.size:
                raise ReleaseError('Update is larger than announced')
            digest.update(chunk)
            output.write(chunk)
            percent = size * 100 // asset.size
            if percent != reported:
                reported = percent
                progress(percent)
    if size != asset.size or digest.hexdigest() != asset.sha256:
        raise ReleaseError('Update checksum does not match')


def _unpack(path, directory, root):
    with tarfile.open(path, 'r:gz') as archive:
        total = 0
        for member in archive:
            total += member.size
            if not (member.isreg() or member.isdir()) or member.name.split('/')[0] != root or total > MAX_UNPACKED_BYTES:
                raise ReleaseError('Update archive has unexpected content')
        archive.extractall(directory, filter='data')
    installer = directory / root / 'install.py'
    if not installer.is_file():
        raise ReleaseError('Update archive has no installer')
    return installer


def install_release(release, prefix, progress, cancelled):
    """Replaces the installation below ``prefix``; ``progress`` gets percent, then None once it can no longer be cancelled."""
    try:
        with tempfile.TemporaryDirectory(prefix='momentum-update-') as temporary:
            directory = Path(temporary)
            archive = directory / 'release.tar.gz'
            _download(release, archive, progress, cancelled)
            installer = _unpack(archive, directory, f'momentum-control-linux-{release.tag.removeprefix("v")}')
            if cancelled():
                raise ReleaseError('Update cancelled')
            progress(None)
            result = subprocess.run(['/usr/bin/python3', '-B', str(installer), '--prefix', str(prefix)], cwd=directory,
                                    stdin=subprocess.DEVNULL, capture_output=True, text=True, errors='replace', timeout=INSTALL_TIMEOUT)
            if result.returncode:
                raise ReleaseError(result.stderr.strip()[:500] or 'Installation failed')
    except ReleaseError:
        raise
    except subprocess.TimeoutExpired as error:
        raise ReleaseError('Installation timed out') from error
    except (OSError, ValueError, EOFError, tarfile.TarError) as error:
        raise ReleaseError('Update could not be downloaded or unpacked') from error


def restart(prefix, minimized):
    """Replaces this process with the updated application."""
    command = ['/usr/bin/python3', str(prefix / 'bin/momentum-control'), *(['--minimized'] if minimized else [])]
    os.execv(command[0], command)
