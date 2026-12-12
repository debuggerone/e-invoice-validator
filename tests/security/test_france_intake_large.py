"""Opt-in local API/worker capacity probe using a synthetic valid XML fixture."""
import http.client
import json
import os
from pathlib import Path
import unittest
from urllib.parse import urlsplit


@unittest.skipUnless(os.environ.get('EINVOICE_TEST_FRANCE_LARGE') == '1', 'large intake probe is opt-in')
class FrenchLargeIntake(unittest.TestCase):
    def test_below_and_above_threshold(self):
        endpoint = urlsplit(os.environ['EINVOICE_TEST_INTAKE_URL'])
        if endpoint.scheme != 'http' or endpoint.hostname not in ('127.0.0.1', 'localhost', '::1') or endpoint.path not in ('', '/'):
            self.fail('The intake probe requires a loopback HTTP API root.')
        fixture = Path(os.environ['EINVOICE_TEST_INTAKE_XML']).read_bytes()
        key = os.environ['EINVOICE_TEST_API_KEY']
        if not fixture or len(fixture) >= 99_999_999:
            self.fail('The synthetic fixture has an invalid size.')

        def request(size, send_body):
            connection = http.client.HTTPConnection(endpoint.hostname, endpoint.port or 80, timeout=180)
            try:
                connection.putrequest('POST', '/v1/invoices/validate')
                connection.putheader('Authorization', 'Bearer ' + key)
                connection.putheader('Content-Type', 'application/xml')
                connection.putheader('Content-Length', str(size))
                connection.endheaders()
                if send_body:
                    connection.send(fixture)
                    remaining = size - len(fixture)
                    chunk = b' ' * 65536
                    while remaining:
                        count = min(remaining, len(chunk))
                        connection.send(chunk[:count])
                        remaining -= count
                response = connection.getresponse()
                body = response.read(1_000_001)
                if len(body) > 1_000_000:
                    self.fail('The API response exceeded the probe limit.')
                return response.status, json.loads(body) if response.status == 200 else None
            finally:
                connection.close()

        baseline_status, baseline = request(len(fixture), True)
        self.assertEqual(baseline_status, 200)
        self.assertTrue(baseline.get('complete') and baseline.get('isValid'), 'The synthetic fixture must validate before the capacity probe.')
        below_status, below = request(99_999_999, True)
        self.assertEqual(below_status, 200)
        self.assertTrue(below.get('complete') and below.get('isValid'), 'The configured API and worker did not complete the below-threshold invoice.')
        over_status, _ = request(100_000_001, False)
        self.assertEqual(over_status, 413)
