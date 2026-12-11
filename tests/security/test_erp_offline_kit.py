"""Check operator kit integrity and input binding with synthetic artifacts."""
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import sys
import tempfile
import unittest
import zipfile

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('erp_distribution_tests', ROOT / 'tests/security/test_erp_distribution.py')
fixtures = importlib.util.module_from_spec(spec)
spec.loader.exec_module(fixtures)


class OfflineKitTests(unittest.TestCase):
    def test_kit_snapshots_inputs_and_rejects_wrong_digest(self):
        local = ROOT / 'var'
        local.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='offline-kit-test-', dir=local) as name:
            root = Path(name)
            dist = root / 'distribution'
            dist.mkdir()
            portable = fixtures.ErpDistributionTests().make_bundle(dist)
            assets = root / 'assets.zip'
            notice = b'synthetic license notice'
            with zipfile.ZipFile(assets, 'w') as archive:
                archive.writestr('offline-assets.json', json.dumps({'schemaVersion': 1, 'files': [
                    {'path': 'licenses/notice.txt', 'sha256': hashlib.sha256(notice).hexdigest(), 'kind': 'notice'}], 'rulePackages': []}))
                archive.writestr('licenses/notice.txt', notice)
            digest = hashlib.sha256(assets.read_bytes()).hexdigest()
            kit = root / 'kit.zip'
            base = [sys.executable, str(ROOT / 'scripts/build-offline-kit.py'), str(dist), 'linux-x64', str(assets)]
            def invoke(expected, destination, version='0.6.0'):
                return subprocess.run(base + [expected, str(destination), '--version', version, '--source-commit', 'a' * 40],
                                      stdout=subprocess.PIPE, stderr=subprocess.PIPE, check=False)
            completed = invoke(digest, kit)
            self.assertEqual(completed.returncode, 0, completed.stderr.decode('utf-8', 'replace'))
            with zipfile.ZipFile(kit) as archive:
                self.assertEqual(archive.read('einvoice-erp-linux-x64.zip'), portable.read_bytes())
                self.assertEqual(archive.read('offline-assets.zip'), assets.read_bytes())
                self.assertIn(digest, archive.read('INSTALL-OFFLINE.txt').decode('utf-8'))
                checksums = archive.read('SHA256SUMS').decode('ascii')
                self.assertIn(digest + '  offline-assets.zip', checksums)
            wrong = root / 'wrong.zip'
            self.assertNotEqual(invoke('0' * 64, wrong).returncode, 0)
            self.assertFalse(wrong.exists())
            mismatch = root / 'mismatch.zip'
            self.assertNotEqual(invoke(digest, mismatch, '0.7.0').returncode, 0)
            self.assertFalse(mismatch.exists())
            bad_data = b'unreviewed tool'
            with zipfile.ZipFile(assets, 'w') as archive:
                archive.writestr('offline-assets.json', json.dumps({'schemaVersion': 1, 'files': [
                    {'path': 'tools/example', 'sha256': hashlib.sha256(bad_data).hexdigest(), 'kind': 'tool',
                     'license': 'synthetic', 'notice': 'licenses/missing.txt', 'executable': True}], 'rulePackages': []}))
                archive.writestr('tools/example', bad_data)
            rejected = root / 'missing-notice.zip'
            self.assertNotEqual(invoke(hashlib.sha256(assets.read_bytes()).hexdigest(), rejected).returncode, 0)
            self.assertFalse(rejected.exists())

    def test_runtime_profile_requires_declared_compatible_assets(self):
        local = ROOT / 'var'
        local.mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='offline-kit-runtime-', dir=local) as name:
            root = Path(name)
            dist = root / 'distribution'
            dist.mkdir()
            fixtures.ErpDistributionTests().make_bundle(dist)
            assets = root / 'assets.zip'
            notice = b'synthetic license notice'
            profile = {'schemaVersion': 1, 'rulePackage': 'rules/test', 'ruleVersion': '1',
                       'qpdf': 'tools/qpdf', 'veraPdf': 'tools/verapdf', 'icc': 'data/rgb.icc', 'font': 'data/font.ttf'}
            def bundle(config, executable=True, rule_version='1'):
                content = {'licenses/notice.txt': notice, 'profiles/runtime.json': json.dumps(config).encode(),
                           'rules/test/manifest.json': json.dumps({'version': rule_version}).encode(),
                           'tools/qpdf': b'qpdf', 'tools/verapdf': b'verapdf', 'data/rgb.icc': b'icc', 'data/font.ttf': b'font'}
                entries = []
                for path, data in content.items():
                    kind = 'notice' if path.startswith('licenses/') else 'rule' if path.startswith('rules/') else 'tool' if path.startswith('tools/') else 'data'
                    item = {'path': path, 'sha256': hashlib.sha256(data).hexdigest(), 'kind': kind}
                    if kind != 'notice': item.update(license='synthetic', notice='licenses/notice.txt')
                    if kind == 'tool': item['executable'] = executable
                    entries.append(item)
                with zipfile.ZipFile(assets, 'w') as archive:
                    archive.writestr('offline-assets.json', json.dumps({'schemaVersion': 1, 'files': entries, 'rulePackages': ['rules/test']}))
                    for path, data in content.items(): archive.writestr(path, data)
                return hashlib.sha256(assets.read_bytes()).hexdigest()
            def invoke(digest, output, *extra):
                return subprocess.run([sys.executable, str(ROOT / 'scripts/build-offline-kit.py'), str(dist), 'linux-x64', str(assets), digest,
                                       str(output), '--version', '0.6.0', '--source-commit', 'a' * 40, *extra],
                                      stdout=subprocess.PIPE, stderr=subprocess.PIPE, check=False)
            options = ('--runtime-profile', 'profiles/runtime.json', '--require', 'pdf')
            good = root / 'good.zip'
            result = invoke(bundle(profile), good, *options)
            self.assertEqual(result.returncode, 0, result.stderr.decode('utf-8', 'replace'))
            with zipfile.ZipFile(good) as archive:
                self.assertIn('Checked runtime profile: profiles/runtime.json', archive.read('INSTALL-OFFLINE.txt').decode())
            for index, (config, executable, rule_version, requirement) in enumerate([
                ({**profile, 'font': None}, True, '1', 'pdf'),
                (profile, False, '1', 'pdf'),
                (profile, True, '2', 'pdf'),
                ({**profile, 'qpdf': 'tools/missing'}, True, '1', 'xml'),
                ({**profile, 'java': 'tools/qpdf'}, True, '1', 'xml'),
            ]):
                rejected = root / f'rejected-{index}.zip'
                result = invoke(bundle(config, executable, rule_version), rejected, '--runtime-profile', 'profiles/runtime.json', '--require', requirement)
                self.assertNotEqual(result.returncode, 0)
                self.assertFalse(rejected.exists())
            rejected = root / 'missing-profile.zip'
            self.assertNotEqual(invoke(bundle(profile), rejected, '--require', 'pdf').returncode, 0)
            self.assertFalse(rejected.exists())


if __name__ == '__main__':
    unittest.main()
