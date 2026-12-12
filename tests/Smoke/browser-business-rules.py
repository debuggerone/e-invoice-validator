"""Exercise browser schema and Schematron processing using synthetic, locally compiled assets."""
import hashlib
import http.server
import json
from functools import partial
from pathlib import Path
import subprocess
import tempfile
import threading
from playwright.sync_api import sync_playwright

root = Path(__file__).resolve().parents[2]
web = root / 'web/offline-validation'
private = root / 'var/browser-rule-test'
private.mkdir(parents=True, exist_ok=True)
runtime = root / 'var/upstream/browser/SaxonJS-2.7.zip'
subprocess.run(['python3', str(root / 'scripts/prepare-browser-saxonjs.py'), str(runtime)], check=True)
handler = partial(http.server.SimpleHTTPRequestHandler, directory=str(web))
server = http.server.ThreadingHTTPServer(('127.0.0.1', 0), handler)
threading.Thread(target=server.serve_forever, daemon=True).start()
hash_bytes = lambda data: hashlib.sha256(data).hexdigest()
try:
    with tempfile.TemporaryDirectory(dir=private) as temp:
        base = Path(temp)
        schema = base / 'schema'
        rules = base / 'rules'
        source = base / 'source'
        schema.mkdir()
        source.mkdir()
        xsd = b'''<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" elementFormDefault="qualified"><xs:element name="Invoice"><xs:complexType><xs:sequence><xs:any namespace="##other" minOccurs="0" maxOccurs="unbounded" processContents="lax"/></xs:sequence></xs:complexType></xs:element></xs:schema>'''
        (schema / 'invoice.xsd').write_bytes(xsd)
        descriptor = {'Manifest': {'Assets': [{'Path': 'invoice.xsd', 'Sha256': hash_bytes(xsd)}]}, 'Entry': 'invoice.xsd',
                      'RootName': 'Invoice', 'RootNamespace': 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2'}
        schema_bytes = json.dumps(descriptor).encode()
        (schema / 'schema-definition.json').write_bytes(schema_bytes)
        xslt = source / 'rules.xsl'
        xslt.write_text('''<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output><xsl:if test="//*[local-name()='Note']='bad'"><svrl:failed-assert id="TEST-1" flag="fatal"><svrl:text>Bad invoice</svrl:text></svrl:failed-assert></xsl:if></svrl:schematron-output></xsl:template></xsl:stylesheet>''')
        source_manifest = {'schemaVersion': 1, 'standard': 'fixture', 'version': '1',
                           'artifacts': {'rules': {'path': 'rules.xsl', 'sha256': hash_bytes(xslt.read_bytes())}},
                           'profiles': {'invoice': {'syntax': 'UblInvoice', 'documentIdentifiers': ['urn:fixture'],
                                       'processIdentifiers': ['urn:process'],
                                       'steps': [{'type': 'xslt', 'artifact': 'rules', 'resultFormat': 'svrl'}]}}}
        manifest_bytes = json.dumps(source_manifest).encode()
        (source / 'manifest.json').write_bytes(manifest_bytes)
        subprocess.run(['python3', str(root / 'scripts/prepare-browser-rule-package.py'), str(source), 'invoice',
                        hash_bytes(manifest_bytes), hash_bytes(schema_bytes), str(rules)], check=True)
        rule_bytes = (rules / 'browser-rules.json').read_bytes()
        invoice = lambda note: f'<Invoice xmlns="{descriptor["RootNamespace"]}" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:CustomizationID>urn:fixture</cbc:CustomizationID><cbc:ProfileID>urn:process</cbc:ProfileID><cbc:Note>{note}</cbc:Note></Invoice>'.encode()
        with sync_playwright() as playwright:
            browser = playwright.chromium.launch()
            page = browser.new_page()
            page.goto(f'http://127.0.0.1:{server.server_port}/')
            page.locator('#package').set_input_files(str(schema))
            page.locator('#descriptor-hash').fill(hash_bytes(schema_bytes))
            page.locator('#rules').set_input_files(str(rules))
            page.locator('#rules-hash').fill(hash_bytes(rule_bytes))
            for note, outcome in [('ok', 'Valid against the selected schema and rules'), ('bad', 'Rejected by business rules')]:
                page.locator('#invoice').set_input_files({'name': 'invoice.xml', 'mimeType': 'application/xml', 'buffer': invoice(note)})
                page.locator('#inspect').click()
                page.get_by_text(outcome, exact=False).wait_for(timeout=30000)
            page.locator('#rules-hash').fill('0' * 64)
            page.locator('#inspect').click()
            page.get_by_text('Incomplete: the invoice or selected schema package', exact=False).wait_for(timeout=30000)
            browser.close()
finally:
    server.shutdown()
    server.server_close()
