"""Opt-in loopback test for configured large model and JSON batch endpoints."""
import hashlib
import http.client
import json
import os
from pathlib import Path
import time
import unittest
from urllib.parse import urlsplit


@unittest.skipUnless(os.environ.get('EINVOICE_TEST_FRANCE_LARGE') == '1', 'large model probe is opt-in')
class FrenchLargeModelIntake(unittest.TestCase):
    def test_model_and_batch_endpoints(self):
        url = urlsplit(os.environ['EINVOICE_TEST_INTAKE_URL'])
        if url.scheme != 'http' or url.hostname not in ('127.0.0.1', 'localhost', '::1') or url.path not in ('', '/'):
            self.fail('The probe requires a loopback HTTP API root.')
        xml = Path(os.environ['EINVOICE_TEST_INTAKE_XML']).read_bytes()
        batch = Path(os.environ['EINVOICE_TEST_INTAKE_BATCH']).read_bytes()
        key = os.environ['EINVOICE_TEST_API_KEY']
        if not xml or not batch or max(len(xml), len(batch)) >= 99_999_999:
            self.fail('Synthetic fixtures have an invalid size.')

        def post(path, fixture, size, content_type, output_hash=False):
            conn = http.client.HTTPConnection(url.hostname, url.port or 80, timeout=180)
            try:
                conn.putrequest('POST', path)
                conn.putheader('Authorization', 'Bearer ' + key)
                conn.putheader('Content-Type', content_type)
                conn.putheader('Content-Length', str(size))
                conn.endheaders()
                conn.send(fixture)
                expected = hashlib.sha256(fixture)
                remaining = size - len(fixture)
                chunk = b' ' * 65536
                while remaining:
                    part = chunk[:min(remaining, len(chunk))]
                    conn.send(part)
                    expected.update(part)
                    remaining -= len(part)
                response = conn.getresponse()
                digest = hashlib.sha256()
                body = bytearray()
                while True:
                    data = response.read(65536)
                    if not data:
                        break
                    if output_hash:
                        digest.update(data)
                    else:
                        body.extend(data)
                        if len(body) > 1_000_000:
                            self.fail('The model probe response exceeds its diagnostic bound.')
                if output_hash and response.status == 200:
                    self.assertEqual(digest.digest(), expected.digest())
                return response.status, bytes(body)
            finally:
                conn.close()

        for path in ('/v1/invoices/inspect', '/v1/invoices/convert?target=CrossIndustryInvoice'):
            baseline, _ = post(path, xml, len(xml), 'application/xml', path.startswith('/v1/invoices/convert'))
            self.assertEqual(baseline, 200)
            status, _ = post(path, xml, 99_999_999, 'application/xml', path.startswith('/v1/invoices/convert'))
            self.assertEqual(status, 200)
        baseline, body = post('/v1/invoices/issue-xml-batch', batch, len(batch), 'application/json')
        self.assertEqual(baseline, 200)
        self.assertTrue(json.loads(body)['documents'], 'The synthetic batch must contain a document.')
        status, body = post('/v1/invoices/issue-xml-batch', batch, 99_999_999, 'application/json')
        self.assertEqual(status, 200)
        self.assertTrue(all(item['outcome'] == 'valid' for item in json.loads(body)['documents']))

        # Hold one request before its body completes and probe the same shared
        # slot through an equivalent route spelling.
        held = http.client.HTTPConnection(url.hostname, url.port or 80, timeout=10)
        other = http.client.HTTPConnection(url.hostname, url.port or 80, timeout=10)
        try:
            held.putrequest('POST', '/v1/invoices/inspect')
            held.putheader('Authorization', 'Bearer ' + key)
            held.putheader('Content-Type', 'application/xml')
            held.putheader('Content-Length', '99999999')
            held.endheaders()
            held.send(b'<')
            time.sleep(.5)
            other.request('POST', '/V1/INVOICES/CONVERT/?target=CrossIndustryInvoice', b'<x/>',
                          {'Authorization': 'Bearer ' + key, 'Content-Type': 'application/xml'})
            response = other.getresponse()
            response.read()
            self.assertEqual(response.status, 503)
        finally:
            held.close()
            other.close()
