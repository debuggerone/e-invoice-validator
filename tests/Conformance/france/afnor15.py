#!/usr/bin/env python3
"""Replay privately supplied AFNOR 1.5 examples against the implemented focused checks."""
import hashlib
import json
from annex_expectations import expected_finding, supply_group_tags, RAM
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET
from concurrent.futures import ThreadPoolExecutor

cli, work = map(Path, sys.argv[1:])
root = Path(__file__).resolve().parents[3]
index = json.loads((root / 'resources/france/afnor-1.5-examples-index.json').read_text(encoding='utf-8'))
def equal_uc13_field(key, ubl, cii):
    if key != 'Details':
        return ubl == cii
    # In the pinned UC13 pair UBL carries gross price in a zero allowance.
    # CII uses a separate gross price element without any price adjustment.
    # Assert both original representations before comparing all other fields.
    return len(ubl) == len(cii) and all(
        left['Allowances'] == [0] and right['Allowances'] == [] and
        left['GrossUnitPrice'] == left['UnitPrice'] and left['GrossUnitPrice'] is not None and
        {**left, 'Allowances': []} == right
        for left, right in zip(ubl, cii))


def replay_example(indexed_sample):
    number, sample = indexed_sample
    results = []
    path = work / 'examples' / f'{number:03}.xml'
    try:
        if hashlib.sha256(path.read_bytes()).hexdigest() != sample['sha256']:
            raise ValueError('Example identity mismatch')
        source = ET.parse(path).getroot()
        name = source.tag.split('}')[-1]
        if name == 'CrossDomainAcknowledgementAndResponse':
            recipient = '--public-platform' if 'POUR_PPF' in sample['archivePath'] else '--other-recipient'
            commands = [('cdar-supplement', ['france-cdar-1.5-check', str(path), recipient]),
                        ('codelists', ['france-codelist-check', str(work / 'codelists.json'), index['codelistsSha256'], str(path)])]
        elif name in ('CrossIndustryInvoice', 'Invoice', 'CreditNote'):
            commands = [('invoice-supplement', ['france-invoice-1.5-check', str(path), '--other-processing', '--seller-listed']),
                        ('text-limits', ['france-invoice-1.5-text-limits', str(path)]),
                        ('field-cardinality', ['france-invoice-1.5-cardinality', str(path)]),
                        ('payable', ['france-invoice-1.5-payable', str(path)]),
                        ('extended-totals', ['france-invoice-1.5-extended-totals', str(path)]),
                        ('multiseller-supplement', ['france-multiseller-1.5-check', str(path)]),
                        ('credit-reference', ['france-invoice-1.5-credit-reference', str(path)]),
                        ('group-structure', ['france-invoice-1.5-group-structure', str(path)]),
                        ('codelists', ['france-codelist-check', str(work / 'codelists.json'), index['codelistsSha256'], str(path)])]
            if sample['archivePath'].endswith('UC10_F202600004_MULTI-VENDEUR_EXTENDED-CTC-FR_CII_Commentee.xml'):
                item = {'example': number, 'kind': name, 'case': 'multi-seller-cii-views'}
                try:
                    result = subprocess.run(['dotnet', str(cli), 'france-multiseller-1.5-view', str(path)], capture_output=True, timeout=60)
                    payload = json.loads(result.stdout)
                    views = payload.get('Views', [])
                    if (result.returncode != 0 or payload.get('scope') != 'structured-intermediate-views' or len(views) < 2 or
                        any(not view.get('Details') or not view.get('TaxBreakdowns') or len(view.get('SourceSha256', '')) != 64 for view in views)):
                        item['error'] = 'Multi-seller views were not produced as expected'
                except (OSError, ValueError, subprocess.SubprocessError) as error:
                    item['error'] = type(error).__name__
                results.append(item)
            if sample['archivePath'].endswith('UC10_F202600004_MULTI-VENDEUR_EXTENDED-CTC-FR_UBL_Commentee.xml'):
                item = {'example': number, 'kind': name, 'case': 'multi-seller-ubl-views'}
                try:
                    cii_number = next(i for i, example in enumerate(index['examples']) if example['archivePath'].endswith('UC10_F202600004_MULTI-VENDEUR_EXTENDED-CTC-FR_CII_Commentee.xml'))
                    cii_path = work / 'examples' / f'{cii_number:03}.xml'
                    cii_root = ET.parse(cii_path).getroot()
                    ns = {'r': 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100', 'a': 'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100'}
                    gross = {}
                    for line in cii_root.findall('./r:SupplyChainTradeTransaction/a:IncludedSupplyChainTradeLineItem', ns):
                        if line.findtext('./a:AssociatedDocumentLineDocument/a:LineStatusReasonCode', namespaces=ns) == 'GROUP':
                            key = line.findtext('./a:AssociatedDocumentLineDocument/a:LineID', namespaces=ns)
                            value = line.findtext('./a:SpecifiedLineTradeSettlement/a:SpecifiedTradeSettlementLineMonetarySummation/a:GrandTotalAmount', namespaces=ns)
                            if key is None or value is None or key in gross:
                                raise ValueError('Missing or duplicate group amount')
                            gross[key] = value
                    gross_path = work / f'multi-gross-{number:03}.json'
                    gross_path.write_text(json.dumps(gross), encoding='utf-8')
                    try:
                        result = subprocess.run(['dotnet', str(cli), 'france-multiseller-1.5-view', str(path), '--group-gross=' + str(gross_path)], capture_output=True, timeout=60)
                        cii_result = subprocess.run(['dotnet', str(cli), 'france-multiseller-1.5-view', str(cii_path)], capture_output=True, timeout=60)
                        # BT-9 on a UBL invoice is the root DueDate; an unrelated
                        # PaymentDueDate must neither replace it nor create ambiguity.
                        ubl_root = ET.parse(path).getroot()
                        cbc = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
                        cac = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
                        for due in ubl_root.findall(cbc + 'DueDate'):
                            ubl_root.remove(due)
                        means = ubl_root.findall(cac + 'PaymentMeans')
                        if not means:
                            means = [ET.SubElement(ubl_root, cac + 'PaymentMeans')]
                        for payment in means:
                            for due in payment.findall(cbc + 'PaymentDueDate'):
                                payment.remove(due)
                        ET.SubElement(ubl_root, cbc + 'DueDate').text = '2026-12-10'
                        ET.SubElement(means[0], cbc + 'PaymentDueDate').text = '2026-12-11'
                        due_path = work / f'multi-due-{number:03}.xml'
                        ET.ElementTree(ubl_root).write(due_path, encoding='utf-8', xml_declaration=True)
                        due_result = subprocess.run(['dotnet', str(cli), 'france-multiseller-1.5-view', str(due_path), '--group-gross=' + str(gross_path)], capture_output=True, timeout=60)
                        due_payload = json.loads(due_result.stdout)
                        if due_result.returncode != 0 or not due_payload.get('Views') or any(view.get('DueDate') != '2026-12-10' for view in due_payload['Views']):
                            raise ValueError('UBL grouped view selected the wrong due date')
                        ET.SubElement(ubl_root, cbc + 'DueDate').text = '2026-12-10'
                        ET.ElementTree(ubl_root).write(due_path, encoding='utf-8', xml_declaration=True)
                        duplicate_due = subprocess.run(['dotnet', str(cli), 'france-multiseller-1.5-view', str(due_path), '--group-gross=' + str(gross_path)], capture_output=True, timeout=60)
                        if duplicate_due.returncode != 3:
                            raise ValueError('Duplicate UBL due date was accepted')
                        due_path.unlink(missing_ok=True)
                    finally:
                        gross_path.unlink(missing_ok=True)
                    payload, cii_payload = json.loads(result.stdout), json.loads(cii_result.stdout)
                    views, cii_views = payload.get('Views', []), cii_payload.get('Views', [])
                    keys = ('InvoiceId', 'InvoiceType', 'Framework', 'VatAmount', 'NetAmount', 'GrossAmount')
                    if (result.returncode != 0 or cii_result.returncode != 0 or len(views) < 2 or len(views) != len(cii_views) or
                        any(view.get(key) != cii_views[i].get(key) for i, view in enumerate(views) for key in keys) or
                        any(len(view.get('GroupGrossEvidenceSha256', '')) != 64 for view in views)):
                        item['error'] = 'CII and UBL multi-seller views did not agree'
                except (OSError, ValueError, KeyError, StopIteration, subprocess.SubprocessError) as error:
                    item['error'] = type(error).__name__
                results.append(item)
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
                        item['differentFields'] = sorted({key for side in ('SelfBilled', 'Inverse') for key in comparable
                                                          if payload[side][key] != cii_payload[side][key]})
                        item['lineFields'] = sorted({key for side in ('SelfBilled', 'Inverse')
                            for left, right in zip(payload[side]['Details'], cii_payload[side]['Details'])
                            for key in left if left[key] != right.get(key)})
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
                             cii_result.returncode == 0 and all(equal_uc13_field(key, payload[side][key], cii_payload[side][key]) for side in ('SelfBilled', 'Inverse') for key in comparable) and
                             len(main.get('SourceSha256', '')) == 64 and len(main.get('GroupGrossEvidenceSha256', '')) == 64 and
                             main['GroupGrossEvidenceSha256'] == inverse['GroupGrossEvidenceSha256'] and
                             main['Seller']['Id'] == inverse['Buyer']['Id'] and main['Buyer']['Id'] == inverse['Seller']['Id'] and
                             main['InvoiceType'] == '389' and inverse['InvoiceType'] == '380' and
                             len(main['Details']) > 0 and len(inverse['Details']) > 0)
                    item = {'example': number, 'kind': name, 'case': 'bidirectional-ubl-view', 'exit': result.returncode}
                    if not valid:
                        item['error'] = 'Bidirectional views were not produced as expected'
                        item['differentFields'] = sorted({key for side in ('SelfBilled', 'Inverse') for key in comparable
                                                          if payload[side][key] != cii_payload[side][key]})
                        item['lineFields'] = sorted({key for side in ('SelfBilled', 'Inverse')
                            for left, right in zip(payload[side]['Details'], cii_payload[side]['Details'])
                            for key in left if left[key] != right.get(key)})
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
                expected = expected_finding(number, label, source)
                if expected is not None:
                    code, severity, rule, status = expected
                    findings = [(i.get('Severity'), i.get('Rule')) for i in payload['Issues']]
                    if process.returncode != code or payload.get('Complete') is not (code == 2) or findings != [(severity, rule)]:
                        item['error'] = 'Expected exactly the documented rule, severity, completeness and exit code'
                    else:
                        item['status'] = status
                    if rule == 'BR-FR-MV-08':
                        results.append(group_control(number, path, name))
                elif process.returncode != 0:
                    item['error'] = 'Official example did not pass the focused check'
            except (OSError, ValueError, subprocess.SubprocessError) as error:
                item['error'] = type(error).__name__
            results.append(item)
    except (OSError, ET.ParseError, ValueError) as error:
        results.append({'example': number, 'case': 'setup', 'error': type(error).__name__})
    return results


def group_control(number, path, name):
    tree = ET.parse(path)
    supply_group_tags(tree.getroot())
    corrected = work / f'group-control-{number:03}.xml'
    gross_path = work / f'group-control-{number:03}.json'
    command = ['dotnet', str(cli), 'france-multiseller-1.5-check', str(corrected)]
    try:
        tree.write(corrected, encoding='utf-8', xml_declaration=True)
        if name == 'Invoice':
            # The matching CII source carries gross amounts that UBL 2.1 cannot express.
            paired = {28: 27, 31: 30, 34: 33}[number]
            cii = ET.parse(work / 'examples' / f'{paired:03}.xml')
            amounts = {}
            for line in cii.iter(RAM + 'IncludedSupplyChainTradeLineItem'):
                doc = line.find(RAM + 'AssociatedDocumentLineDocument')
                if doc.findtext(RAM + 'LineStatusReasonCode') == 'GROUP':
                    key = doc.findtext(RAM + 'LineID')
                    amount = line.findtext('./' + RAM + 'SpecifiedLineTradeSettlement/' +
                                           RAM + 'SpecifiedTradeSettlementLineMonetarySummation/' + RAM + 'GrandTotalAmount')
                    if not key or not amount or key in amounts:
                        raise ValueError('Ambiguous CII gross evidence')
                    amounts[key] = amount
            gross_path.write_text(json.dumps(amounts), encoding='utf-8')
            command.append('--group-gross=' + str(gross_path))
        result = subprocess.run(command, capture_output=True, timeout=60)
        payload = json.loads(result.stdout)
        item = {'example': number, 'kind': name, 'case': 'group-prefix-positive-control', 'exit': result.returncode}
        if result.returncode != 0 or payload.get('Complete') is not True or payload.get('Issues') != []:
            item['error'] = 'Restoring the group markers and gross evidence did not resolve the finding'
            item['rules'] = [i.get('Rule') for i in payload.get('Issues', [])]
        return item
    finally:
        corrected.unlink(missing_ok=True)
        gross_path.unlink(missing_ok=True)


# Keep resource use bounded while allowing slow cases to finish without serially
# consuming the entire job timeout. map preserves the official inventory order.
with ThreadPoolExecutor(max_workers=4) as executor:
    results = [item for example in executor.map(replay_example, enumerate(index['examples'])) for item in example]

# Add one synthetic negative per syntax using private official examples as inputs.
# No example data is included in the persisted result.
tested_syntaxes = set()
for number, sample in enumerate(index['examples']):
    path = work / 'examples' / f'{number:03}.xml'
    root_element = ET.parse(path).getroot()
    name = root_element.tag.split('}')[-1]
    if name not in ('CrossIndustryInvoice', 'Invoice', 'CreditNote') or name in tested_syntaxes:
        continue
    tested_syntaxes.add(name)
    if name == 'CrossIndustryInvoice':
        namespace = 'urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100'
        ram = 'urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100'
        parent = root_element.find(f'{{{namespace}}}ExchangedDocument')
        if parent is None:
            results.append({'example': number, 'case': 'field-cardinality-negative', 'error': 'Document group missing'})
            continue
        ET.SubElement(parent, f'{{{ram}}}IncludedNote')
        expected = 'AFNOR-CARDINALITY-BT-22'
    else:
        cac = 'urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2'
        for existing in list(root_element.findall(f'{{{cac}}}OrderReference')):
            root_element.remove(existing)
        ET.SubElement(root_element, f'{{{cac}}}OrderReference')
        expected = 'AFNOR-CARDINALITY-BT-13'
    mutated = work / f'cardinality-negative-{name}.xml'
    ET.ElementTree(root_element).write(mutated, encoding='utf-8', xml_declaration=True)
    item = {'example': number, 'kind': name, 'case': 'field-cardinality-negative'}
    try:
        process = subprocess.run(['dotnet', str(cli), 'france-invoice-1.5-cardinality', str(mutated)], capture_output=True, timeout=60)
        payload = json.loads(process.stdout)
        if process.returncode != 2 or not any(issue.get('Rule') == expected for issue in payload.get('Issues', [])):
            item['error'] = 'Expected field-cardinality finding was not returned'
    except (OSError, ValueError, subprocess.SubprocessError) as error:
        item['error'] = type(error).__name__
    results.append(item)

    # Remove the required quantity and net amount from one ordinary detail line.
    # GROUP lines can legitimately omit the billed quantity in the supplied examples.
    if name == 'CrossIndustryInvoice':
        transaction = root_element.find(f'{{{namespace}}}SupplyChainTradeTransaction')
        candidates = [] if transaction is None else transaction.findall(f'{{{ram}}}IncludedSupplyChainTradeLineItem')
        candidates = [line for line in candidates if line.findtext(f'{{{ram}}}AssociatedDocumentLineDocument/{{{ram}}}LineStatusReasonCode') != 'GROUP']
        delivery_path = f'{{{ram}}}SpecifiedLineTradeDelivery'
        quantity_tag = f'{{{ram}}}BilledQuantity'
        total_path = f'{{{ram}}}SpecifiedLineTradeSettlement/{{{ram}}}SpecifiedTradeSettlementLineMonetarySummation'
        amount_tag = f'{{{ram}}}LineTotalAmount'
    else:
        cbc = 'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2'
        candidates = root_element.findall(f'{{{cac}}}' + ('InvoiceLine' if name == 'Invoice' else 'CreditNoteLine'))
        delivery_path = '.'
        quantity_tag = f'{{{cbc}}}' + ('InvoicedQuantity' if name == 'Invoice' else 'CreditedQuantity')
        total_path = '.'
        amount_tag = f'{{{cbc}}}LineExtensionAmount'
    candidate = next((line for line in candidates if line.find(delivery_path) is not None and
                      line.find(delivery_path).find(quantity_tag) is not None and line.find(total_path) is not None and
                      line.find(total_path).find(amount_tag) is not None), None)
    line_item = {'example': number, 'kind': name, 'case': 'line-cardinality-negative'}
    if candidate is None:
        line_item['error'] = 'No mapped detail line with quantity and net amount'
    else:
        candidate.find(delivery_path).remove(candidate.find(delivery_path).find(quantity_tag))
        candidate.find(total_path).remove(candidate.find(total_path).find(amount_tag))
        line_mutated = work / f'line-cardinality-negative-{name}.xml'
        ET.ElementTree(root_element).write(line_mutated, encoding='utf-8', xml_declaration=True)
        try:
            process = subprocess.run(['dotnet', str(cli), 'france-invoice-1.5-cardinality', str(line_mutated)], capture_output=True, timeout=60)
            payload = json.loads(process.stdout)
            rules = {issue.get('Rule') for issue in payload.get('Issues', [])}
            if process.returncode != 2 or not {'AFNOR-CARDINALITY-BT-129', 'AFNOR-CARDINALITY-BT-131'} <= rules:
                line_item['error'] = 'Expected missing quantity and net amount findings were not returned'
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            line_item['error'] = type(error).__name__
    results.append(line_item)

(work / 'summary.json').write_text(json.dumps(results, indent=2) + '\n', encoding='utf-8')
failed = [item for item in results if 'error' in item]
incomplete = [item for item in results if item.get('status', '').startswith('incomplete')]
print('Private AFNOR 1.5 focused replay:', len(results), 'checks;', len(failed), 'failures;', len(incomplete), 'explicitly incomplete')
print('Expected MV-08 findings:', sum('rejected' in i.get('status', '') for i in results))
if failed:
    raise SystemExit(1)
