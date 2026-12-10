#!/usr/bin/env python3
"""Replay privately supplied AFNOR 1.5 examples against the implemented focused checks."""
import json
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET
from concurrent.futures import ThreadPoolExecutor

cli, work = map(Path, sys.argv[1:])
root = Path(__file__).resolve().parents[3]
index = json.loads((root / 'resources/france/afnor-1.5-examples-index.json').read_text(encoding='utf-8'))
def replay_example(indexed_sample):
    number, sample = indexed_sample
    results = []
    path = work / 'examples' / f'{number:03}.xml'
    try:
        name = ET.parse(path).getroot().tag.split('}')[-1]
        if name == 'CrossDomainAcknowledgementAndResponse':
            recipient = '--public-platform' if 'POUR_PPF' in sample['archivePath'] else '--other-recipient'
            commands = [('cdar-supplement', ['france-cdar-1.5-check', str(path), recipient]),
                        ('codelists', ['france-codelist-check', str(work / 'codelists.json'), index['codelistsSha256'], str(path)])]
        elif name in ('CrossIndustryInvoice', 'Invoice', 'CreditNote'):
            commands = [('invoice-supplement', ['france-invoice-1.5-check', str(path), '--other-processing', '--seller-listed']),
                        ('text-limits', ['france-invoice-1.5-text-limits', str(path)]),
                        ('multiseller-supplement', ['france-multiseller-1.5-check', str(path)]),
                        ('credit-reference', ['france-invoice-1.5-credit-reference', str(path)]),
                        ('group-structure', ['france-invoice-1.5-group-structure', str(path)]),
                        ('codelists', ['france-codelist-check', str(work / 'codelists.json'), index['codelistsSha256'], str(path)])]
            if sample['archivePath'].endswith('UC13_AUTOF202600035_BIDIRECTIONNELLE_EXTENDED-CTC-FR_CII_Commentee.xml'):
                try:
                    result = subprocess.run(['dotnet', str(cli), 'france-bidirectional-1.5-view', str(path)], capture_output=True, timeout=60)
                    payload = json.loads(result.stdout)
                    main, inverse = payload['SelfBilled'], payload['Inverse']
                    valid = (result.returncode == 0 and payload.get('scope') == 'structured-intermediate-views' and
                             main['Seller']['Id'] == inverse['Buyer']['Id'] and main['Buyer']['Id'] == inverse['Seller']['Id'] and
                             main['InvoiceType'] == '389' and inverse['InvoiceType'] == '380' and
                             len(main['Details']) > 0 and len(inverse['Details']) > 0)
                    item = {'example': number, 'kind': name, 'case': 'bidirectional-cii-view', 'exit': result.returncode}
                    if not valid:
                        item['error'] = 'Bidirectional views were not produced as expected'
                    results.append(item)
                except (OSError, ValueError, KeyError, subprocess.SubprocessError) as error:
                    results.append({'example': number, 'kind': name, 'case': 'bidirectional-cii-view', 'error': type(error).__name__})
            if sample['archivePath'].endswith('UC13_AUTOF202600035_BIDIRECTIONNELLE_EXTENDED-CTC-FR_UBL_Commentee.xml'):
                try:
                    cii_number = next(i for i, example in enumerate(index['examples']) if example['archivePath'].endswith('UC13_AUTOF202600035_BIDIRECTIONNELLE_EXTENDED-CTC-FR_CII_Commentee.xml'))
                    cii_root = ET.parse(work / 'examples' / f'{cii_number:03}.xml').getroot()
                    ns = {'r': 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100', 'a': 'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100'}
                    gross = {}
                    for line in cii_root.findall('./r:SupplyChainTradeTransaction/a:IncludedSupplyChainTradeLineItem', ns):
                        if line.findtext('./a:AssociatedDocumentLineDocument/a:LineStatusReasonCode', namespaces=ns) == 'GROUP':
                            key = line.findtext('./a:AssociatedDocumentLineDocument/a:LineID', namespaces=ns)
                            value = line.findtext('./a:SpecifiedLineTradeSettlement/a:SpecifiedTradeSettlementLineMonetarySummation/a:GrandTotalAmount', namespaces=ns)
                            if key is None or value is None or key in gross:
                                raise ValueError('Missing or duplicate group amount')
                            gross[key] = value
                    gross_path = work / f'bidirectional-gross-{number:03}.json'
                    gross_path.write_text(json.dumps(gross), encoding='utf-8')
                    try:
                        result = subprocess.run(['dotnet', str(cli), 'france-bidirectional-1.5-view', str(path), '--group-gross=' + str(gross_path)], capture_output=True, timeout=60)
                    finally:
                        gross_path.unlink(missing_ok=True)
                    payload = json.loads(result.stdout)
                    main, inverse = payload['SelfBilled'], payload['Inverse']
                    cii_result = subprocess.run(['dotnet', str(cli), 'france-bidirectional-1.5-view', str(work / 'examples' / f'{cii_number:03}.xml')], capture_output=True, timeout=60)
                    cii_payload = json.loads(cii_result.stdout)
                    comparable = ('InvoiceId', 'InvoiceType', 'Framework', 'Seller', 'Buyer', 'IssueDate', 'DueDate', 'InvoiceCurrency', 'AccountingCurrency', 'Notes', 'Delivery', 'VatAmount',
                                  'AccountingCurrencyVatAmount', 'NetAmount', 'GrossAmount', 'PreviousInvoiceId',
                                  'PreviousInvoiceDate', 'Details', 'TaxBreakdowns')
                    valid = (result.returncode == 0 and payload.get('scope') == 'structured-intermediate-views' and
                             cii_result.returncode == 0 and all(payload[side][key] == cii_payload[side][key] for side in ('SelfBilled', 'Inverse') for key in comparable) and
                             len(main.get('SourceSha256', '')) == 64 and len(main.get('GroupGrossEvidenceSha256', '')) == 64 and
                             main['GroupGrossEvidenceSha256'] == inverse['GroupGrossEvidenceSha256'] and
                             main['Seller']['Id'] == inverse['Buyer']['Id'] and main['Buyer']['Id'] == inverse['Seller']['Id'] and
                             main['InvoiceType'] == '389' and inverse['InvoiceType'] == '380' and
                             len(main['Details']) > 0 and len(inverse['Details']) > 0)
                    item = {'example': number, 'kind': name, 'case': 'bidirectional-ubl-view', 'exit': result.returncode}
                    if not valid:
                        item['error'] = 'Bidirectional views were not produced as expected'
                    results.append(item)
                    ubl = ET.parse(path)
                    ubl_root = ubl.getroot()
                    cac = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
                    cbc = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
                    document_id = ubl_root.findtext(cbc + 'ID')
                    group_line = next(line for line in ubl_root if line.tag in (cac + 'InvoiceLine', cac + 'CreditNoteLine') and
                                      any(ref.findtext(cac + 'InvoiceDocumentReference/' + cbc + 'ID') == document_id and
                                          ref.findtext(cac + 'InvoiceDocumentReference/' + cbc + 'DocumentStatusCode') == 'GROUP'
                                          for ref in line.findall(cac + 'BillingReference')))
                    for reference in group_line.findall(cac + 'BillingReference'):
                        detail = reference.find(cac + 'InvoiceDocumentReference')
                        if detail is not None and detail.find(cbc + 'DocumentStatusCode') is None and reference.find(cac + 'BillingReferenceLine') is None:
                            group_line.remove(reference)
                    prior = ET.SubElement(group_line, cac + 'BillingReference')
                    previous = ET.SubElement(prior, cac + 'InvoiceDocumentReference')
                    ET.SubElement(previous, cbc + 'ID').text = document_id
                    ET.SubElement(previous, cbc + 'IssueDate').text = '2026-01-01'
                    mutated_path = work / f'bidirectional-same-id-{number:03}.xml'
                    try:
                        gross_path.write_text(json.dumps(gross), encoding='utf-8')
                        ubl.write(mutated_path, encoding='utf-8', xml_declaration=True)
                        same_id = subprocess.run(['dotnet', str(cli), 'france-bidirectional-1.5-view', str(mutated_path), '--group-gross=' + str(gross_path)], capture_output=True, timeout=60)
                    finally:
                        mutated_path.unlink(missing_ok=True)
                        gross_path.unlink(missing_ok=True)
                    same_id_payload = json.loads(same_id.stdout)
                    same_id_ok = same_id.returncode == 0 and any(same_id_payload[side]['PreviousInvoiceId'] == document_id for side in ('SelfBilled', 'Inverse'))
                    same_id_item = {'example': number, 'kind': name, 'case': 'bidirectional-ubl-same-id-prior', 'exit': same_id.returncode}
                    if not same_id_ok:
                        same_id_item['error'] = 'A prior invoice sharing the current identifier was not preserved'
                    results.append(same_id_item)
                except (OSError, ValueError, KeyError, StopIteration, ET.ParseError, subprocess.SubprocessError) as error:
                    results.append({'example': number, 'kind': name, 'case': 'bidirectional-ubl-view', 'error': type(error).__name__})
        else:
            raise ValueError('Unsupported official sample root')
        for label, args in commands:
            item = {'example': number, 'kind': name, 'case': label}
            try:
                process = subprocess.run(['dotnet', str(cli), *args], capture_output=True, timeout=60)
                item['exit'] = process.returncode
                payload = json.loads(process.stdout)
                item['rules'] = [issue.get('Rule') or issue.get('Stage') for issue in payload.get('Issues', [])][:100]
                # UBL group gross amounts have no assigned 2.1 mapping; retain that explicit
                # incomplete status while still failing on an actual diagnostic or crash.
                known_incomplete = (label == 'multiseller-supplement' and name in ('Invoice', 'CreditNote') and process.returncode == 3
                                    and payload.get('Complete') is False and not payload.get('Issues'))
                if known_incomplete:
                    item['status'] = 'incomplete-unmapped-group-gross'
                elif process.returncode != 0:
                    # The CLI error can contain source-derived text or a private path.
                    # Persist the exit code and rule identifiers, never the raw message.
                    item['error'] = 'Official example did not pass the focused check'
            except (OSError, ValueError, subprocess.SubprocessError) as error:
                item['error'] = type(error).__name__
            results.append(item)
    except (OSError, ET.ParseError, ValueError) as error:
        results.append({'example': number, 'case': 'setup', 'error': type(error).__name__})
    return results


# Keep resource use bounded while allowing slow cases to finish without serially
# consuming the entire job timeout. map preserves the official inventory order.
with ThreadPoolExecutor(max_workers=4) as executor:
    results = [item for example in executor.map(replay_example, enumerate(index['examples'])) for item in example]
(work / 'summary.json').write_text(json.dumps(results, indent=2) + '\n', encoding='utf-8')
failed = [item for item in results if 'error' in item]
incomplete = [item for item in results if item.get('status') == 'incomplete-unmapped-group-gross']
print('Private AFNOR 1.5 focused replay:', len(results), 'checks;', len(failed), 'failures;', len(incomplete), 'explicitly incomplete')
if failed:
    raise SystemExit(1)
