#!/usr/bin/env python3
"""Generate the currently annotated v2 field inventory, not a normative completeness claim."""
import argparse
import json
from pathlib import Path

ROOT = Path(__file__).resolve().parents[2]
SCHEMA = ROOT / 'schemas/invoice-input-v2.schema.json'
OUTPUT = ROOT / 'docs/validation/en16931-json-v2-coverage.json'

# Paths are derived from InvoiceJsonV2.SelectTarget. Null means no mapping was reviewed.
MODELS = {
    'invoice': {'invoiceNumber':'Id', 'issueDate':'IssueDate', 'dueDate':'DueDate', 'invoiceTypeCode':'TypeCode',
        'currencyCode':'CurrencyCode', 'buyerReference':'BuyerReference', 'deliveryDate':'DeliveryDate',
        'taxPointDate':'TaxPointDate', 'periodStart':'PeriodStart', 'periodEnd':'PeriodEnd',
        'previousInvoiceDate':'ReferencedInvoiceDate', 'previousInvoiceNumber':'ReferencedInvoiceId',
        'purchaseOrderReference':'PurchaseOrderReference', 'contractReference':'ContractReference',
        'note':'Note', 'paymentTerms':'PaymentTerms', 'paymentReference':'PaymentReference',
        'salesOrderReference':'SalesOrderReference', 'despatchAdviceReference':'DespatchAdviceReference',
        'receivingAdviceReference':'ReceivingAdviceReference', 'projectReference':'ProjectReference'},
    'line': {'id':'Id', 'itemName':'Description', 'quantity':'Quantity', 'unitCode':'UnitCode',
        'netUnitPrice':'UnitPrice', 'vatCategoryCode':'TaxCategoryCode', 'vatRate':'TaxPercent',
        'netAmount':'NetAmount', 'priceBaseQuantity':'PriceBaseQuantity', 'description':'ItemDetail',
        'grossUnitPrice':'GrossUnitPrice', 'priceDiscountAmount':'PriceDiscountAmount'},
    'payment': {'meansCode':'MeansCode','accountIdentifier':'AccountId','financialInstitutionIdentifier':'FinancialInstitutionId'},
    'tax': {'categoryCode':'CategoryCode','rate':'Percent','taxableAmount':'TaxableAmount','taxAmount':'TaxAmount',
        'exemptionReasonCode':'ExemptionReasonCode','exemptionReason':'ExemptionReason'},
    'totals': {'lineNetAmount':'LineExtensionAmount','netAmount':'TaxExclusiveAmount','vatAmount':'TaxAmount',
        'grossAmount':'TaxInclusiveAmount','allowanceAmount':'AllowanceTotalAmount','chargeAmount':'ChargeTotalAmount',
        'paidAmount':'PrepaidAmount','roundingAmount':'PayableRoundingAmount','payableAmount':'PayableAmount'},
    'delivery': {'name':'Name','locationIdentifier':'LocationId'},
    'reference': {'invoiceNumber':'Id','issueDate':'IssueDate'},
    'supportingDocument': {'identifier':'Id','description':'Description','uri':'Uri','content':'Content'}
}
PREFIX = {'invoice':'InvoiceDocument', 'line':'InvoiceLine', 'payment':'InvoicePayment', 'tax':'InvoiceTaxSubtotal',
          'totals':'InvoiceTotals', 'delivery':'InvoiceDelivery', 'reference':'InvoiceReference',
          'supportingDocument':'InvoiceSupportingDocument'}


def generate(schema):
    rows = []
    def walk(node, pointer, definition):
        if '$ref' in node:
            name = node['$ref'].removeprefix('#/$defs/')
            walk(schema['$defs'][name], pointer, name)
            return
        if node.get('type') == 'array':
            walk(node['items'], pointer + '/*', definition)
            return
        for name, child in node.get('properties', {}).items():
            path = pointer + '/' + name.replace('~','~0').replace('/','~1')
            metadata = child.get('x-en16931')
            if metadata:
                sdk = MODELS.get(definition, {}).get(name)
                rows.append({'identifier':metadata['id'], 'kind':'business-term', 'meaning':child.get('title'),
                    'meaningSource':'project schema label; normative wording not independently verified',
                    'jsonProperty':name, 'jsonPointer':path, 'sdkProperty':f'{PREFIX[definition]}.{sdk}' if sdk else None,
                    'dataType':child.get('type'), 'cardinality':metadata.get('cardinality'),
                    'businessRules':None, 'ublMapping':None, 'ciiMapping':None, 'supportedProfiles':None,
                    'implementationStatus':'mapped-unverified' if sdk else 'mapping-unreviewed',
                    'testCoverage':'not-attributed'})
            walk(child, path, definition)
    walk(schema['properties']['invoice'], '/invoice', None)
    return {'version':1, 'scope':'annotated JSON v2 fields only; not a complete EN 16931 inventory',
        'references':[{'title':'Peppol BIS Billing November 2026 EN 16931 rules',
                       'url':'https://docs.peppol.eu/poacc/billing/3.0/2026-Q4/rules/ubl-tc434/'}],
        'fields':sorted(rows, key=lambda row: (row['identifier'], row['jsonPointer']))}


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--output', type=Path, default=OUTPUT)
    args = parser.parse_args()
    result = generate(json.loads(SCHEMA.read_text(encoding='utf-8')))
    args.output.write_text(json.dumps(result, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')

if __name__ == '__main__':
    main()
