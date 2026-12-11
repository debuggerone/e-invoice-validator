#!/usr/bin/env python3
"""Run against an already-built CLI: python3 tests/Smoke/france-correction-cli.py path/to/EInvoice.Cli.dll."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile

cli = Path(sys.argv[1]).resolve()
xml = b'''<CreditNote xmlns="urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:ID>CN</cbc:ID><cbc:CreditNoteTypeCode>381</cbc:CreditNoteTypeCode><cac:BillingReference><cac:InvoiceDocumentReference><cbc:ID>OLD</cbc:ID><cbc:IssueDate>2025-12-31</cbc:IssueDate></cac:InvoiceDocumentReference></cac:BillingReference><cac:LegalMonetaryTotal><cbc:TaxInclusiveAmount>-10</cbc:TaxInclusiveAmount></cac:LegalMonetaryTotal></CreditNote>'''
evidence = {'inputSha256': hashlib.sha256(xml).hexdigest(), 'negativeInvoicePurpose': 'Unknown',
            'allCancellationTargetsProvided': True,
            'cancellationTargets': [{'invoiceId': 'OLD', 'issueDate': '2025-12-31', 'sellerMatches': True,
                                     'documentType': '380', 'grossAmount': -10,
                                     'negativeLinesOutweighPositiveLines': True}], 'groups': []}
with tempfile.TemporaryDirectory() as folder:
    invoice = Path(folder) / 'invoice.xml'
    facts = Path(folder) / 'evidence.json'
    invoice.write_bytes(xml)
    def run():
        return subprocess.run(['dotnet', str(cli), 'france-invoice-1.5-correction', str(invoice), '--evidence=' + str(facts)],
                              capture_output=True, text=True, timeout=30)
    facts.write_text(json.dumps(evidence), encoding='utf-8')
    positive = run()
    assert positive.returncode == 0 and json.loads(positive.stdout)['Complete']
    evidence['cancellationTargets'][0].update(documentType='381', grossAmount=10)
    facts.write_text(json.dumps(evidence), encoding='utf-8')
    negative = run()
    assert negative.returncode == 2 and any(x['Rule'] == 'AFNOR-1.5-4.4.4' for x in json.loads(negative.stdout)['Issues'])
    evidence['inputSha256'] = '0' * 64
    facts.write_text(json.dumps(evidence), encoding='utf-8')
    assert run().returncode == 3
    facts.write_text('{"inputSha256":"x","inputSha256":"y"}', encoding='utf-8')
    assert run().returncode == 3
    facts.write_text('{"inputSha256":"x","unexpected":true}', encoding='utf-8')
    assert run().returncode == 3
    evidence['inputSha256'] = hashlib.sha256(xml).hexdigest()
    del evidence['cancellationTargets'][0]['grossAmount']
    facts.write_text(json.dumps(evidence), encoding='utf-8')
    assert run().returncode == 3
