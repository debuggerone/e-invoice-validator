#!/usr/bin/env python3
"""Replay official PINT examples and compare Java/SaxonCS without publishing XML."""
import json
from pathlib import Path
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

dotnet, cli, jp_package, aunz_package, sg_package, my_package, ae_package, om_package, ae_sb_package, om_sb_package, jp_archive, aunz_archive, sg_archive, my_archive, ae_archive, om_archive, ae_sb_archive, om_sb_archive, saxon, phive, output = map(Path, sys.argv[1:])
output.mkdir(parents=True, exist_ok=True)
fixtures = [
    ('jp-invoice', jp_package, jp_archive, '1.1.3', 'trn-invoice/example/Japan PINT Invoice UBL Example.xml'),
    ('jp-creditnote', jp_package, jp_archive, '1.1.3', 'trn-invoice/example/Japan PINT Invoice UBL Example.xml'),
    ('aunz-invoice', aunz_package, aunz_archive, '1.1.3', 'trn-invoice/example/PINT_AUNZ_invoice.xml'),
    ('aunz-creditnote', aunz_package, aunz_archive, '1.1.3', 'trn-creditnote/example/AU Credit note.xml'),
    ('sg-invoice', sg_package, sg_archive, '1.4.1', 'trn-invoice/example/PINT-SG INV example 02 - full valid invoice 1.xml'),
    ('sg-creditnote', sg_package, sg_archive, '1.4.1', 'trn-invoice/example/PINT-SG CN example 01 - Credit Note.xml'),
    ('my-invoice', my_package, my_archive, '1.3.1', 'trn-invoice/example/Invoice-Sample-SA_1.3.0.xml'),
    ('my-creditnote', my_package, my_archive, '1.3.1', 'trn-invoice/example/CreditNote-Sample-SA_1.3.0.xml'),
    ('ae-invoice', ae_package, ae_archive, '1.0.5', 'trn-invoice/example/Standard tax invoice.xml'),
    ('ae-creditnote', ae_package, ae_archive, '1.0.5', 'trn-creditnote/example/Standard tax credit Note.xml'),
    ('om-invoice', om_package, om_archive, '1.0.1', 'trn-invoice/example/FullInvoice.xml'),
    ('om-creditnote', om_package, om_archive, '1.0.1', 'trn-creditnote/example/StandardCN.xml'),
    ('ae-sb-invoice', ae_sb_package, ae_sb_archive, '1.0.5', 'trn-invoice/example/Self Billing.xml'),
    ('ae-sb-creditnote', ae_sb_package, ae_sb_archive, '1.0.5', 'trn-creditnote/example/Self billing tax credit note.xml'),
    ('om-sb-invoice', om_sb_package, om_sb_archive, '1.0.1', 'trn-invoice/example/SelfBilledInvoice.xml'),
    ('om-sb-creditnote', om_sb_package, om_sb_archive, '1.0.1', 'trn-creditnote/example/Self-BillingCN.xml'),
]
cbc = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
cac = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
svrl = '{http://purl.oclc.org/dsdl/svrl}'
report = []
for name, package, archive, version, member in fixtures:
    try:
        with zipfile.ZipFile(archive) as source:
            data = source.read(member)
        if name == 'jp-creditnote':
            # The official Japan archive contains no standalone credit-note example.
            # Derive one from its invoice and compare the outcome with phive.
            derived = ET.fromstring(data)
            if (derived.tag != '{urn:oasis:names:specification:ubl:schema:xsd:Invoice-2}Invoice'
                    or len(derived.findall(cbc + 'InvoiceTypeCode')) != 1
                    or not derived.findall(cac + 'InvoiceLine')):
                raise ValueError('Japan invoice example has an unexpected structure')
            derived.tag = '{urn:oasis:names:specification:ubl:schema:xsd:CreditNote-2}CreditNote'
            for child in list(derived):
                if child.tag == cbc + 'DueDate':
                    derived.remove(child)
                elif child.tag == cbc + 'InvoiceTypeCode':
                    child.tag = cbc + 'CreditNoteTypeCode'
                    child.text = '381'
                elif child.tag == cac + 'InvoiceLine':
                    child.tag = cac + 'CreditNoteLine'
                    for quantity in child.findall(cbc + 'InvoicedQuantity'):
                        quantity.tag = cbc + 'CreditedQuantity'
                elif child.tag == cac + 'ProjectReference':
                    # UBL 2.1 CreditNote has no header ProjectReference element.
                    derived.remove(child)
            # CreditNote places originator references after contract, attachment,
            # and statement references, unlike Invoice.
            originators = derived.findall(cac + 'OriginatorDocumentReference')
            for originator in originators:
                derived.remove(originator)
            insertion = next((i for i, child in enumerate(derived) if child.tag in (cac + 'Signature', cac + 'AccountingSupplierParty')), len(derived))
            for originator in originators:
                derived.insert(insertion, originator)
                insertion += 1
            data = ET.tostring(derived, encoding='utf-8', xml_declaration=True)
        original = output / (name + '-positive.xml')
        original.write_bytes(data)
        document = ET.fromstring(data)
        wrong_process = ET.fromstring(data)
        process_identifier = wrong_process.find(cbc + 'ProfileID')
        if process_identifier is None:
            raise ValueError('Selected official example has no process identifier')
        process_identifier.text = 'urn:example:wrong-process'
        wrong_process_path = output / (name + '-wrong-process.xml')
        ET.ElementTree(wrong_process).write(wrong_process_path, encoding='utf-8', xml_declaration=True)
        alternative_process_path = None
        alternative_spec_path = None
        if name.startswith('jp-'):
            alternative = ET.fromstring(data)
            alternative.find(cbc + 'ProfileID').text = 'urn:fdc:peppol.eu:2017:poacc:billing:01:1.0'
            alternative_process_path = output / (name + '-alternative-process.xml')
            ET.ElementTree(alternative).write(alternative_process_path, encoding='utf-8', xml_declaration=True)
            alternative_specification = ET.fromstring(data)
            specification_identifier = alternative_specification.find(cbc + 'CustomizationID')
            if specification_identifier is None:
                raise ValueError('Japan invoice example has no specification identifier')
            specification_identifier.text = 'urn:fdc:peppol:jp:billing:3.0'
            alternative_spec_path = output / (name + '-alternative-specification.xml')
            ET.ElementTree(alternative_specification).write(alternative_spec_path, encoding='utf-8', xml_declaration=True)
        identifier = document.find(cbc + 'ID')
        if identifier is None:
            raise ValueError('Selected official example has no invoice identifier')
        document.remove(identifier)
        negative = output / (name + '-missing-id.xml')
        ET.ElementTree(document).write(negative, encoding='utf-8', xml_declaration=True)
    except (OSError, KeyError, ValueError, ET.ParseError, zipfile.BadZipFile) as error:
        report.append({'profile': name, 'case': 'setup', 'error': type(error).__name__})
        continue
    cases = [(original, 0, 'valid'), (negative, 2, 'missing-id'), (wrong_process_path, 3, 'wrong-process')]
    if alternative_process_path is not None:
        cases.append((alternative_process_path, 0, 'alternative-process'))
    if alternative_spec_path is not None:
        cases.append((alternative_spec_path, 0, 'alternative-specification'))
    for path, expected, label in cases:
        item = {'profile': name, 'case': label, 'expectedExit': expected}
        if name == 'jp-creditnote':
            item['fixtureOrigin'] = 'derived-from-official-japan-invoice'
        errors = []
        try:
            process = subprocess.run([str(dotnet), str(cli), 'validate', str(package), version, str(path)],
                                     capture_output=True, timeout=90)
            item['actualExit'] = process.returncode
            result = json.loads(process.stdout)
            item['outcome'] = result.get('outcome')
            item['rules'] = [issue.get('Rule') or issue.get('Stage') for issue in result.get('Issues', [])][:100]
            reference = subprocess.run(['java', '-Xmx1g', '-jar', str(phive), name, str(path)], capture_output=True, timeout=90, check=True)
            decisions = [line for line in reference.stdout.decode(errors='replace').splitlines() if line.startswith('PHIVE_DECISION=')]
            if len(decisions) != 1:
                raise ValueError('Missing independent phive decision')
            item['phiveOutcome'] = decisions[0].split('=', 1)[1]
            if item['phiveOutcome'] != ('valid' if expected == 0 else 'invalid'):
                errors.append('Independent phive outcome differs from the expected outcome')
                # Inputs here are public examples and synthetic mutations.
                item['phiveDiagnostics'] = reference.stderr.decode(errors='replace')[:8000]
            expected_outcome = 'valid' if expected == 0 else 'rejected' if expected == 2 else 'incomplete'
            if process.returncode != expected or item['outcome'] != expected_outcome:
                errors.append('Unexpected validator result')
                item['diagnostics'] = [{'rule': issue.get('Rule'), 'stage': issue.get('Stage'), 'message': issue.get('Message')} for issue in result.get('Issues', [])][:20]
            elif expected == 0:
                transaction = 'creditnote' if name.endswith('creditnote') and name != 'jp-creditnote' else 'invoice'
                java_findings = []
                for index, stylesheet in enumerate(('PINT-UBL-validation-preprocessed.xslt', 'PINT-jurisdiction-aligned-rules.xslt')):
                    sheet = package / 'pint' / ('trn-' + transaction) / 'schematron' / stylesheet
                    report_file = output / (name + '-' + str(index) + '.svrl.xml')
                    subprocess.run(['java', '-Xmx1g', '-cp', str(saxon), 'net.sf.saxon.Transform',
                                    '-s:' + str(path), '-xsl:' + str(sheet), '-o:' + str(report_file)],
                                   capture_output=True, timeout=90, check=True)
                    for finding in ET.parse(report_file).getroot().iter():
                        if finding.tag not in (svrl + 'failed-assert', svrl + 'successful-report'):
                            continue
                        flag = finding.get('flag', finding.get('role', '')).lower()
                        severity = 'warning' if flag in ('warning', 'warn') else 'information' if flag in ('information', 'info') else 'error'
                        java_findings.append((index, finding.get('id'), severity))
                managed_findings = [(i['StylesheetIndex'], i['Rule'], i['Severity']) for i in result['Issues'] if i['Stage'] == 'schematron']
                if sorted(java_findings, key=str) != sorted(managed_findings, key=str):
                    errors.append('Java Saxon and SaxonCS findings differ')
                    item['javaFindings'] = java_findings
                    item['managedFindings'] = managed_findings
        except (OSError, ValueError, KeyError, ET.ParseError, subprocess.SubprocessError) as error:
            errors.append(type(error).__name__)
        if errors:
            item['error'] = '; '.join(errors)
            item['errors'] = errors
        report.append(item)
(output / 'summary.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
failed = [item for item in report if 'error' in item]
print('PINT replay:', len(report), 'cases;', len(failed), 'failures')
if failed:
    raise SystemExit(1)
