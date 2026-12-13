#!/usr/bin/python3
"""Lets the updater of an installed release install a new archive, as the app does after "Update now".

Runs the code of the *installed* version, so it shows whether people on that release can still update to this build. Only the
download is replaced by the local archive; checksum, unpacking and the new installer are real.
"""
import argparse
import hashlib
from pathlib import Path
import sys


def main():
    parser = argparse.ArgumentParser(description=__doc__.splitlines()[0])
    parser.add_argument('archive', type=Path)
    parser.add_argument('version')
    parser.add_argument('--prefix', type=Path, default=Path.home() / '.local')
    args = parser.parse_args()
    application = args.prefix / 'share/momentum4-control-linux'
    sys.dont_write_bytecode = True
    sys.path.insert(0, str(application))
    from momentum_control import __version__, self_update, updates

    class Reply:
        status = 200

        def __enter__(self):
            self.file = args.archive.open('rb')
            self.read = self.file.read
            return self

        def __exit__(self, *details):
            self.file.close()

    if self_update.installed_prefix() != args.prefix.resolve():
        raise SystemExit('The installed version does not recognise its own installation')
    self_update._open = lambda request, timeout: Reply()
    asset = updates.ReleaseAsset(args.archive.name, args.archive.stat().st_size, hashlib.sha256(args.archive.read_bytes()).hexdigest())
    release = updates.ProjectRelease(f'v{args.version}', f'{updates.TAG_ROOT}v{args.version}', asset)
    self_update.install_release(release, args.prefix, lambda percent: None, lambda: False)
    installed = (application / 'core/version.txt').read_text().strip()
    if installed != args.version:
        raise SystemExit(f'Expected {args.version} after the update, found {installed}')
    print(f'updated {__version__} -> {installed}')


if __name__ == '__main__':
    main()
