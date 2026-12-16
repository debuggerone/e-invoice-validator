"""Check that the static ERP API contract covers source routes and local schemas."""
import json
from pathlib import Path
import re
import unittest
import sys

ROOT = Path(__file__).resolve().parents[2]


class OpenApiContractTests(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        cls.spec = (ROOT / 'docs/openapi-erp-v1.yaml').read_text(encoding='utf-8')
        cls.source = (ROOT / 'src/EInvoice.Api/Program.cs').read_text(encoding='utf-8')

    def test_documented_routes_match_source(self):
        public = set(re.findall(r'app\.Map(?:Get|Post)\("(/[^" ]+)"', self.source))
        grouped = {'/v1/invoices' + route for route in re.findall(r'invoices\.Map(?:Get|Post)\("(/[^" ]+)"', self.source)}
        documented = re.findall(r'^  (/[^:\n]+):$', self.spec, re.MULTILINE)
        self.assertEqual(len(documented), len(set(documented)), 'duplicate OpenAPI path')
        sys.path.insert(0, str(ROOT / 'scripts'))
        from regional_contract import generated, routes
        self.assertIn(generated(), self.spec)
        grouped = {path.replace("{id:guid}", "{id}") for path in grouped}
        self.assertEqual(public | grouped | {path for path, _ in routes()}, set(documented))

    def test_component_and_external_references_exist(self):
        self.assertIn('openapi: 3.1.0', self.spec)
        components = self.spec.split('\ncomponents:\n', 1)[1]
        sections = {}
        section = None
        for line in components.splitlines():
            match = re.fullmatch(r'  ([A-Za-z]+):', line)
            if match:
                section = match.group(1)
                sections[section] = set()
            elif section:
                match = re.match(r'    ([A-Za-z][A-Za-z0-9]*):', line)
                if match:
                    sections[section].add(match.group(1))
        for section, name in re.findall(r'#/components/([A-Za-z]+)/([A-Za-z][A-Za-z0-9]*)', self.spec):
            self.assertIn(name, sections.get(section, set()), f'missing {section}/{name}')
        references = set(re.findall(r"'\.\./schemas/([^']+)'", self.spec))
        self.assertEqual(references, {'invoice-input-v1.schema.json', 'invoice-batch-v1.schema.json', 'existing-pdf-input-v1.schema.json'})
        for name in references:
            schema = json.loads((ROOT / 'schemas' / name).read_text(encoding='utf-8'))
            self.assertEqual(schema['$schema'], 'https://json-schema.org/draft/2020-12/schema')
            self.assertTrue(schema['$id'].endswith('/' + name))

    def test_pdf_selection_and_response_shapes_are_documented(self):
        compare = self.spec.split('  /v1/invoices/hybrid/compare:', 1)[1].split('  /v1/invoices/hybrid/extract:', 1)[0]
        self.assertIn('#/components/parameters/PdfLevel', compare)
        self.assertIn('#/components/parameters/Jurisdiction', compare)
        for name in ('IssuanceDiagnostics', 'ValidationResult', 'HybridFailure', 'BatchResult', 'Comparison', 'Capabilities'):
            self.assertRegex(self.spec, rf'(?m)^    {name}:$')
        self.assertIn('pdfSha256:', self.spec)
        self.assertIn('xmlSha256:', self.spec)
        self.assertIn('application/*:', self.spec)
        self.assertIn('Idempotency-Replayed', self.spec)
        self.assertIn('Retry-After', self.spec)
        render = self.spec.split('  /v1/invoices/render-html:', 1)[1].split('  /v1/invoices/hybrid/compare:', 1)[0]
        for entry in ('bearerAuth', 'application/pdf', 'application/xml', 'text/html', 'Content-Security-Policy', 'omissions'):
            self.assertIn(entry, render)
        self.assertIn('hybridHtmlRenderingConfigured:', self.spec)

    def test_issuance_documents_trust_headers_and_incomplete_failures(self):
        self.assertIn('When rule activation is configured, keyed issuance requires shared-v1 mode.', self.spec)
        batch = self.spec.split('  /v1/invoices/issue-xml-batch:', 1)[1].split('  /v1/invoices/render-html:', 1)[0]
        for text in ('#/components/headers/IssuanceCacheControl', '#/components/headers/IssuanceContentTypeOptions'):
            self.assertIn(text, batch)
            self.assertGreaterEqual(self.spec.count(text), 3)
        self.assertIn('hybrid processing failures are incomplete and return 503', self.spec)


if __name__ == '__main__':
    unittest.main()
