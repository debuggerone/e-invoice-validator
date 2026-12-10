import json
import os
import subprocess
import unittest
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]


class HardenedCompose(unittest.TestCase):
    def test_expanded_profile_keeps_limits_and_worker_isolation(self):
        env = os.environ.copy()
        env.update(EINVOICE_HARDENED_IMAGE='example.invalid/einvoice@sha256:' + '0' * 64,
                   EINVOICE_API_KEY='synthetic-key', EINVOICE_RULE_VERSION='test',
                   EINVOICE_RULE_PACKAGE_PATH=str(ROOT / 'tests' / 'fixtures'),
                   EINVOICE_RULE_PUBLIC_KEY_PATH=str(ROOT / 'tests' / 'fixtures' / 'public.pem'),
                   EINVOICE_RULE_SIGNATURE_PATH=str(ROOT / 'tests' / 'fixtures' / 'manifest.sig'))
        result = subprocess.run(['docker', 'compose', '-f', 'compose.hardened.yaml', 'config', '--format', 'json'],
                                cwd=ROOT, env=env, text=True, capture_output=True, check=True)
        config = json.loads(result.stdout)
        api = config['services']['api']
        def bytes_value(value):
            value = str(value).lower()
            if value.endswith('g'): return int(value[:-1]) * 1024 ** 3
            return int(value)
        self.assertEqual(bytes_value(api['mem_limit']), 3 * 1024 ** 3)
        self.assertEqual(bytes_value(api['memswap_limit']), 3 * 1024 ** 3)
        self.assertEqual(float(api['cpus']), 2.0)
        self.assertEqual(api['pids_limit'], 256)
        self.assertTrue(api['read_only'])
        self.assertIn('ALL', api['cap_drop'])
        self.assertIn('no-new-privileges:true', api['security_opt'])
        self.assertEqual(api['environment']['EINVOICE_TRUST_MODE'], 'production')
        self.assertEqual(api['environment']['EINVOICE_RULE_PUBLIC_KEY_PATH'], '/trust/public.pem')
        self.assertEqual(api['environment']['EINVOICE_RULE_SIGNATURE_PATH'], '/trust/manifest.sig')
        self.assertTrue(all(volume['read_only'] for volume in api['volumes']))
        self.assertEqual(api['environment']['EINVOICE_VALIDATION_WORKER'], '/worker/EInvoice.Validation.Worker')
        self.assertEqual(api['environment']['EINVOICE_VALIDATION_BWRAP'], '/usr/bin/bwrap')
        self.assertEqual(api['environment']['EINVOICE_VALIDATION_WORKER_ROOT'], '/worker')
        self.assertEqual(api['environment']['EINVOICE_API_MAX_CONCURRENT_REQUESTS'], '2')
        self.assertTrue(config['networks']['validation']['internal'])
        self.assertEqual(api['ports'][0]['host_ip'], '127.0.0.1')
        self.assertTrue(api['volumes'][0]['read_only'])


if __name__ == '__main__':
    unittest.main()
