"""Exercise release artifact inventory and tampering checks with synthetic files."""
import hashlib
import importlib.util
from pathlib import Path
import tempfile
import unittest
import zipfile

ROOT = Path(__file__).resolve().parents[2]
spec = importlib.util.spec_from_file_location('erp_distribution_verifier', ROOT / 'scripts/verify-erp-distribution.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)


class ErpDistributionTests(unittest.TestCase):
    def make_bundle(self, root, extra=None):
        payload = {
            'cli/EInvoice.Cli': b'cli', 'worker/EInvoice.Validation.Worker': b'worker', 'einvoice': b'launcher',
            'api/EInvoice.Api': b'api', 'api/wwwroot/index.html': b'html', 'api/wwwroot/app.js': b'js', 'einvoice-server': b'server',
            'schemas/invoice-input-v1.schema.json': b'{}', 'schemas/invoice-batch-v1.schema.json': b'{}',
            'schemas/existing-pdf-input-v1.schema.json': b'{}', 'schemas/offline-assets-v1.schema.json': b'{}', 'schemas/offline-runtime-v1.schema.json': b'{}', 'dependency-sbom.cdx.json': b'{"bomFormat":"CycloneDX"}',
            'docs/openapi-erp-v1.yaml': b'openapi: 3.1.0',
            'licenses/dependencies/dependency-license-inventory.json': b'{}', 'licenses/dotnet/LICENSE.txt': b'license',
            'licenses/dotnet/ThirdPartyNotices.txt': b'notice', 'LICENSE': b'license', 'NOTICE': b'notice',
            'distribution.json': b'{"schemaVersion":1,"version":"0.6.0","sourceCommit":"aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa","rid":"linux-x64"}'
        }
        if extra:
            payload.update(extra)
        entries = ''.join(hashlib.sha256(value).hexdigest() + '  ' + key + '\n' for key, value in sorted(payload.items()))
        archive = root / 'einvoice-erp-linux-x64.zip'
        with zipfile.ZipFile(archive, 'w') as zipped:
            for name, content in payload.items():
                zipped.writestr(name, content)
            zipped.writestr('SHA256SUMS', entries)
        (root / 'SHA256SUMS').write_text(hashlib.sha256(archive.read_bytes()).hexdigest() + '  ' + archive.name + '\n', encoding='ascii')
        return archive

    def test_complete_inventory_and_tampering(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            archive = self.make_bundle(root)
            self.assertTrue(module.verify(root, 'linux-x64'))
            self.assertTrue(module.verify(root, 'linux-x64', '0.6.0', 'a' * 40))
            with self.assertRaises(ValueError):
                module.verify(root, 'linux-x64', '0.7.0', 'a' * 40)
            archive.write_bytes(archive.read_bytes() + b'tampered')
            with self.assertRaises(ValueError):
                module.verify(root, 'linux-x64')

    def test_rejects_unsafe_and_rule_assets(self):
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self.make_bundle(root, {'../escape': b'not allowed'})
            with self.assertRaises(ValueError):
                module.verify(root, 'linux-x64')
        with tempfile.TemporaryDirectory() as directory:
            root = Path(directory)
            self.make_bundle(root, {'rules/invoice.xsl': b'not authorized'})
            with self.assertRaises(ValueError):
                module.verify(root, 'linux-x64')


if __name__ == '__main__':
    unittest.main()
