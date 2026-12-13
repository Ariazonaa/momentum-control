import hashlib
import io
from pathlib import Path
import sys
import tarfile
import tempfile
import unittest
from unittest.mock import patch
from urllib.request import Request

from momentum_control import self_update, updates


class Reply(io.BytesIO):
    status = 200


class SelfUpdateTests(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.prefix = Path(temporary.name) / 'prefix with space'
        self.prefix.mkdir()
        self.marker = self.prefix / 'installed'

    def archive(self, members):
        stream = io.BytesIO()
        with tarfile.open(fileobj=stream, mode='w:gz') as archive:
            for name, content in members:
                info = tarfile.TarInfo(name)
                if isinstance(content, tuple):
                    info.type, info.linkname = content
                    archive.addfile(info)
                else:
                    info.size = len(content)
                    archive.addfile(info, io.BytesIO(content))
        return stream.getvalue()

    def package(self, installer):
        return self.archive([('momentum-control-linux-1.4.2/install.py', installer.encode())])

    def release(self, data, **changes):
        fields = dict(name='Momentum4Control-1.4.2-linux-x64.tar.gz', size=len(data), sha256=hashlib.sha256(data).hexdigest())
        return updates.ProjectRelease('v1.4.2', updates.TAG_ROOT + 'v1.4.2', updates.ReleaseAsset(**(fields | changes)))

    def install(self, data, release=None, cancelled=lambda: False, progress=lambda percent: None):
        with patch.object(self_update, '_open', return_value=Reply(data)) as transport:
            self_update.install_release(release or self.release(data), self.prefix, progress, cancelled)
        return transport

    good = "import sys, pathlib; prefix = pathlib.Path(sys.argv[sys.argv.index('--prefix') + 1]); (prefix / 'installed').write_text('yes')"

    def test_verified_archive_runs_its_installer_for_the_same_prefix(self):
        seen = []
        transport = self.install(self.package(self.good), progress=seen.append)
        self.assertEqual(self.marker.read_text(), 'yes')
        self.assertEqual(transport.call_args.args[0].full_url,
            'https://github.com/Ariazonaa/momentum-control/releases/download/v1.4.2/Momentum4Control-1.4.2-linux-x64.tar.gz')
        self.assertEqual(seen[-2:], [100, None])  # None: installing, no longer cancellable

    def test_wrong_hash_or_size_never_reaches_the_installer(self):
        data = self.package(self.good)
        for changes in ({'sha256': '0' * 64}, {'size': len(data) + 1}, {'size': len(data) - 1}):
            with self.subTest(changes=changes), self.assertRaises(updates.ReleaseError):
                self.install(data, self.release(data, **changes))
        self.assertFalse(self.marker.exists())

    def test_unexpected_archive_content_is_refused(self):
        root = 'momentum-control-linux-1.4.2'
        installer = (f'{root}/install.py', self.good.encode())
        cases = ([installer, ('../escape', b'x')], [installer, ('/absolute', b'x')], [installer, ('other/file', b'x')],
                 [installer, (f'{root}/link', (tarfile.SYMTYPE, '/etc/passwd'))], [(f'{root}/README.md', b'x')])
        for members in cases:
            with self.subTest(members=members[-1][0]), self.assertRaises(updates.ReleaseError):
                self.install(self.archive(members))
        with self.assertRaises(updates.ReleaseError):
            self.install(b'not an archive')
        self.assertFalse(self.marker.exists())

    def test_refused_installation_reports_the_installer_message(self):
        data = self.package("import sys; print('Installation refused: modified file', file=sys.stderr); sys.exit(1)")
        with self.assertRaisesRegex(updates.ReleaseError, 'Installation refused: modified file'):
            self.install(data)

    def test_cancelled_download_stops_before_the_installer(self):
        with self.assertRaisesRegex(updates.ReleaseError, 'cancelled'):
            self.install(self.package(self.good), cancelled=lambda: True)
        self.assertFalse(self.marker.exists())

    def test_redirects_stay_on_github_over_https(self):
        handler = self_update.GitHubRedirect()
        request = Request('https://github.com/Ariazonaa/momentum-control/releases/download/v1/x')
        self.assertIsNotNone(handler.redirect_request(request, None, 302, '', {}, 'https://release-assets.githubusercontent.com/x'))
        for url in ('https://evil.invalid/x', 'http://release-assets.githubusercontent.com/x', 'https://githubusercontent.com.evil.invalid/x'):
            with self.subTest(url=url), self.assertRaises(updates.ReleaseError):
                handler.redirect_request(request, None, 302, '', {}, url)

    def test_only_newer_versions_count(self):
        for tag, current, expected in (('v1.4.0', '1.3.1', True), ('v1.10.0', '1.9.9', True), ('v1.3.1', '1.3.1', False), ('v1.3.0', '1.3.1', False),
                                       ('v1.4.0', 'development', None), ('v1.4.0', '1.4.0-beta', True), ('v1.4', '1.3.0', None), ('nightly', '1.3.0', None)):
            with self.subTest(tag=tag, current=current):
                self.assertIs(self_update.is_newer(tag, current), expected)

    def test_prefix_is_only_known_for_a_managed_installation(self):
        application = self.prefix / 'share/momentum4-control-linux'
        module = application / 'momentum_control/self_update.py'
        module.parent.mkdir(parents=True)
        module.touch()
        self.assertIsNone(self_update.installed_prefix(module))
        (application / 'manifest.json').touch()
        self.assertEqual(self_update.installed_prefix(module), self.prefix.resolve())
        self.assertIsNone(self_update.installed_prefix(Path(self_update.__file__)))


if __name__ == '__main__':
    unittest.main()
