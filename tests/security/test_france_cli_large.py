"""Opt-in supervised CLI capacity checks with synthetic local fixtures."""
import hashlib
import json
import os
from pathlib import Path
import subprocess
import tempfile
import unittest

ROOT = Path(__file__).resolve().parents[2]


@unittest.skipUnless(os.environ.get('EINVOICE_TEST_FRANCE_LARGE') == '1', 'large CLI probe is opt-in')
class FrenchLargeCliIntake(unittest.TestCase):
    def test_supervised_model_and_batch(self):
        dotnet = os.environ['DOTNET_EXECUTABLE']
        cli = os.environ['EINVOICE_TEST_CLI']
        package = os.environ['EINVOICE_TEST_RULES']
        version = os.environ['EINVOICE_TEST_RULE_VERSION']
        xml = Path(os.environ['EINVOICE_TEST_INTAKE_XML']).read_bytes()
        batch = Path(os.environ['EINVOICE_TEST_INTAKE_BATCH']).read_bytes()
        if not xml or not batch or max(len(xml), len(batch)) >= 99_999_999:
            self.fail('Synthetic fixtures have an invalid size.')
        (ROOT / 'var').mkdir(exist_ok=True)
        with tempfile.TemporaryDirectory(prefix='fr-cli-intake-', dir=ROOT / 'var') as temporary:
            root = Path(temporary)

            def padded(path, fixture):
                with path.open('wb') as out:
                    out.write(fixture)
                    remaining = 99_999_999 - len(fixture)
                    chunk = b' ' * 65536
                    while remaining:
                        count = min(remaining, len(chunk))
                        out.write(chunk[:count])
                        remaining -= count

            def digest(path):
                result = hashlib.sha256()
                with path.open('rb') as source:
                    while data := source.read(65536):
                        result.update(data)
                return result.digest()

            source = root / 'invoice.xml'
            input_batch = root / 'batch.json'
            padded(source, xml)
            padded(input_batch, batch)
            converted = root / 'converted.xml'
            output = root / 'results.json'
            commands = [
                ['inspect', str(source), '--large-input'],
                ['convert', 'CrossIndustryInvoice', str(source), str(converted), '--large-input'],
                ['issue-xml-batch', package, version, str(input_batch), str(output), '--large-input'],
            ]
            for args in commands:
                result = subprocess.run([dotnet, cli, *args], stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=360)
                self.assertEqual(result.returncode, 0, 'A supervised large CLI operation did not complete.')
            self.assertEqual(digest(source), digest(converted))
            self.assertTrue(all(item['outcome'] == 'valid' for item in json.loads(output.read_bytes())['documents']))
            oversized = root / 'oversized.xml'
            with oversized.open('wb') as out:
                out.truncate(100_000_001)
            rejected = subprocess.run([dotnet, cli, 'inspect', str(oversized), '--large-input'],
                                      stdout=subprocess.DEVNULL, stderr=subprocess.DEVNULL, timeout=60)
            self.assertNotEqual(rejected.returncode, 0)
