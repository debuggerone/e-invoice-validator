"""Offline browser XSD checks; install npm and Playwright dependencies before running."""
import hashlib
import http.server
import json
from pathlib import Path
import tempfile
import threading
from functools import partial
from playwright.sync_api import sync_playwright

root = Path(__file__).resolve().parents[2]
web = root / 'web/offline-validation'
private = root / 'var/browser-schema-test'
private.mkdir(parents=True, exist_ok=True)
handler = partial(http.server.SimpleHTTPRequestHandler, directory=str(web))
server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), handler)
thread = threading.Thread(target=server.serve_forever, daemon=True)
thread.start()
try:
    with tempfile.TemporaryDirectory(dir=private) as temp:
        bundle = Path(temp) / 'bundle'
        bundle.mkdir()
        xsd = b'''<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" elementFormDefault="qualified"><xs:element name="Invoice"><xs:complexType><xs:sequence><xs:element name="Required" type="xs:string"/></xs:sequence></xs:complexType></xs:element></xs:schema>'''
        (bundle / 'invoice.xsd').write_bytes(xsd)
        definition = {'Manifest': {'Assets': [{'Path': 'invoice.xsd', 'Sha256': hashlib.sha256(xsd).hexdigest()}]},
                      'Entry': 'invoice.xsd', 'RootName': 'Invoice', 'RootNamespace': 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2'}
        descriptor = json.dumps(definition).encode()
        (bundle / 'schema-definition.json').write_bytes(descriptor)
        with sync_playwright() as playwright:
            browser = playwright.chromium.launch()
            page = browser.new_page()
            page.goto(f'http://127.0.0.1:{server.server_port}/')
            page.locator('#package').set_input_files(str(bundle))
            page.locator('#descriptor-hash').fill(hashlib.sha256(descriptor).hexdigest())
            page.locator('#invoice').set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"><Required>ok</Required></Invoice>'})
            page.locator('#inspect').click()
            page.get_by_text('Incomplete: the selected schema passed', exact=False).wait_for(timeout=20000)
            page.locator('#invoice').set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': b'<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2"/>'})
            page.locator('#inspect').click()
            page.get_by_text('Rejected by the selected schema:', exact=False).wait_for(timeout=20000)
            page.locator('#descriptor-hash').fill('0' * 64)
            page.locator('#inspect').click()
            page.get_by_text('Incomplete: the invoice or selected schema package', exact=False).wait_for()
            browser.close()
finally:
    server.shutdown()
    server.server_close()
