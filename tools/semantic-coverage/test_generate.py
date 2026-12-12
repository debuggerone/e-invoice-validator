"""Checks that the generated inventory tracks the annotated schema, not assumed coverage."""
import importlib.util
import json
from pathlib import Path
import unittest

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location('semantic_coverage', HERE / 'generate.py')
module = importlib.util.module_from_spec(spec)
spec.loader.exec_module(module)

class CoverageInventoryTests(unittest.TestCase):
    def test_inventory_is_regenerated_from_schema(self):
        generated = module.generate(json.loads(module.SCHEMA.read_text(encoding='utf-8')))
        checked_in = json.loads(module.OUTPUT.read_text(encoding='utf-8'))
        self.assertEqual(generated, checked_in)
        invoice = next(row for row in generated['fields'] if row['jsonPointer'] == '/invoice/invoiceNumber')
        self.assertEqual((invoice['identifier'], invoice['sdkProperty']), ('BT-1', 'InvoiceDocument.Id'))
        self.assertIsNone(invoice['businessRules'])
        self.assertEqual(invoice['implementationStatus'], 'mapped-unverified')

if __name__ == '__main__':
    unittest.main()
