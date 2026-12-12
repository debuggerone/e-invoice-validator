#!/usr/bin/env python3
"""Replay historical French CII and UBL profiles and their partial 1.5 composites."""
import json
import hashlib
import os
from pathlib import Path
from trusted_packages import run_cli
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

cli, work, archive = map(Path, sys.argv[1:])
failures = []
with zipfile.ZipFile(archive) as source:
    for syntax in ('cii', 'ubl'):
        try:
            mode = syntax.upper()
            suffix = '/Z.example/TEST/' + mode + '/EXTENDED-CTC-FR/UC10_F202600004_MULTI-VENDEUR_EXTENDED-CTC-FR_' + mode + '_Commentee.xml'
            names = [name for name in source.namelist() if name.endswith(suffix)]
            if len(names) != 1:
                raise ValueError('Historical CTC example is missing or ambiguous')
            root = ET.fromstring(source.read(names[0]))
            invoice = work / ('ctc-' + syntax + '.xml')
            ET.ElementTree(root).write(invoice, encoding='utf-8', xml_declaration=True)
            container = next(item for item in root if item.tag.endswith('}ExchangedDocument')) if syntax == 'cii' else root
            identifier = next(item for item in container if item.tag.endswith('}ID'))
            container.remove(identifier)
            invalid = work / ('ctc-' + syntax + '-missing-id.xml')
            ET.ElementTree(root).write(invalid, encoding='utf-8', xml_declaration=True)
        except (ValueError, StopIteration, KeyError, OSError, ET.ParseError) as error:
            failures.append(f'{syntax}: setup: {type(error).__name__}')
            continue
        for path, expected, label in ((invoice, 0, 'valid'), (invalid, 2, 'missing-id')):
            try:
                result = run_cli(['dotnet', str(cli), 'validate', str(work / ('ctc-' + syntax)), '1.4.0.04', str(path)], capture_output=True, timeout=90)
                if result.returncode != expected:
                    failures.append(f'{syntax} {label}: expected exit {expected}, got {result.returncode}')
            except (OSError, subprocess.SubprocessError) as error:
                failures.append(f'{syntax} {label}: {type(error).__name__}')
        # The release's historical 1.4 replay is independent of the optional
        # future-edition composite checks below.
        if os.environ.get('FRANCE_HISTORICAL_ONLY') == '1':
            continue
        try:
            composite = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / ('ctc-' + syntax)), str(invoice), '--other-processing'], capture_output=True, timeout=90)
            payload = json.loads(composite.stdout)
            if (composite.returncode not in (2, 3) or payload.get('Full15CoverageEstablished') is not False or
                    payload.get('Outcome') not in ('rejected', 'incomplete') or len(payload.get('BaselineManifestSha256', '')) != 64 or
                    payload.get('InputSha256') != hashlib.sha256(invoice.read_bytes()).hexdigest()):
                failures.append(f'{syntax}: partial 1.5 composite did not preserve its coverage status and package identity')
        except (OSError, ValueError, subprocess.SubprocessError) as error:
            failures.append(f'{syntax} composite: {type(error).__name__}')
        if syntax == 'cii':
            try:
                ram = '{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
                doc = ET.fromstring(invoice.read_bytes())
                ids = [line.find(ram + 'AssociatedDocumentLineDocument').findtext(ram + 'LineID')
                       for line in doc.iter(ram + 'IncludedSupplyChainTradeLineItem')]
                if not ids or any(not line_id for line_id in ids) or len(ids) != len(set(ids)):
                    raise ValueError('Line IDs are missing or ambiguous')
                evidence = work / 'ctc-cii-vat-inclusive-context.json'
                evidence.write_text(json.dumps({line_id: {'usesVatInclusiveMethod': False} for line_id in ids}), encoding='utf-8')
                precision = work / 'ctc-cii-currency-precision.json'
                precision.write_text(json.dumps({'schemaVersion': 2, 'standard': 'afnor-xp-z12-012-currency-precision',
                    'version': '1.5', 'sourceArchiveSha256': '0' * 64, 'validFrom': '2026-11-15', 'validUntilExclusive': '2027-05-15', 'minorUnits': {'EUR': 2}}), encoding='utf-8')
                precision_hash = hashlib.sha256(precision.read_bytes()).hexdigest()
                command = ['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-cii'), str(invoice), '--other-processing',
                           '--vat-inclusive-lines=' + str(evidence), '--currency-precision-list=' + str(precision), '--currency-precision-sha256=' + precision_hash, '--validation-date=2026-12-11']
                result = run_cli(command, capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if payload.get('CurrencyPrecisionDescriptorSha256') != precision_hash or any('VAT-inclusive line calculations require bound method evidence' in (i.get('Message') or '') for i in payload.get('Issues', [])):
                    failures.append('cii composite: precision descriptor or line method evidence was not applied')
                evidence.write_text('{"L1":{"usesVatInclusiveMethod":true,"usesVatInclusiveMethod":false}}', encoding='utf-8')
                duplicate = run_cli(command, capture_output=True, timeout=90)
                if duplicate.returncode != 3:
                    failures.append('cii composite: duplicate VAT-inclusive context field was not rejected')
            except (OSError, ValueError, AttributeError, subprocess.SubprocessError) as error:
                failures.append(f'cii line context: {type(error).__name__}')
        if syntax == 'ubl':
            try:
                # Inclusive amounts are external evidence because UBL 2.1 has no
                # assigned paths in the supplied annex. The hash binds them to input.
                evidence_invoice = work / 'ctc-ubl-external-inclusive.xml'
                evidence_invoice.write_text('''<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cac="urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2"><cbc:CustomizationID>urn:cen.eu:en16931:2017#conformant#urn.cpro.gouv.fr:1p0:extended-ctc-fr</cbc:CustomizationID><cbc:ID>INV-1</cbc:ID><cbc:DocumentCurrencyCode>EUR</cbc:DocumentCurrencyCode><cac:InvoiceLine><cbc:ID>L1</cbc:ID><cbc:InvoicedQuantity unitCode="C62">2</cbc:InvoicedQuantity><cbc:LineExtensionAmount currencyID="EUR">10.00</cbc:LineExtensionAmount><cac:Item><cac:ClassifiedTaxCategory><cbc:Percent>20</cbc:Percent><cac:TaxScheme><cbc:ID>VAT</cbc:ID></cac:TaxScheme></cac:ClassifiedTaxCategory></cac:Item><cac:Price><cbc:BaseQuantity unitCode="C62">1</cbc:BaseQuantity></cac:Price></cac:InvoiceLine></Invoice>''', encoding='utf-8')
                evidence_path = work / 'ctc-ubl-external-inclusive.json'
                source_hash = hashlib.sha256(evidence_invoice.read_bytes()).hexdigest()
                evidence_path.write_text(json.dumps({'L1': {'usesVatInclusiveMethod': True, 'vatCharged': True,
                    'ublAmounts': {'inputSha256': source_hash, 'currencyCode': 'EUR', 'lineAmount': '12.00', 'unitPrice': '6.10', 'adjustmentAmounts': []}}}), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(evidence_invoice),
                                         '--other-processing', '--vat-inclusive-lines=' + str(evidence_path)], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if not any(i.get('Rule') == 'BR-FREXT-18' and i.get('Severity') == 'warning' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: external inclusive evidence warning was not emitted')
                evidence_path.write_text(evidence_path.read_text(encoding='utf-8').replace(source_hash, '0' * 64), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(evidence_invoice),
                                         '--other-processing', '--vat-inclusive-lines=' + str(evidence_path)], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if any(i.get('Rule') == 'BR-FREXT-18' and i.get('Severity') == 'warning' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: mismatched input hash was accepted')
                # The UBL group-gross check is incomplete without external evidence. A
                # separate, complete routing-ID check must still establish rejection.
                document = ET.fromstring(invoice.read_bytes())
                cac = '{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}'
                cbc = '{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
                identifier = next(p.find(cbc + 'ID') for p in document.iter(cac + 'PartyIdentification') if p.find(cbc + 'ID') is not None)
                identifier.set('schemeID', '0224')
                identifier.text = 'a' * 101
                invalid_routing = work / 'ctc-ubl-invalid-routing.xml'
                ET.ElementTree(document).write(invalid_routing, encoding='utf-8', xml_declaration=True)
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invalid_routing), '--other-processing'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or payload.get('Outcome') != 'rejected' or not any(i.get('Rule') == 'BR-FR-26' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: a completed routing violation was lost beside an incomplete group check')
                # The historical schema must not suppress a current independent
                # violation, even when it rejects an unknown element first.
                ET.SubElement(document, '{urn:example:unsupported}Unknown')
                old_schema_failure = work / 'ctc-ubl-old-schema-failure.xml'
                ET.ElementTree(document).write(old_schema_failure, encoding='utf-8', xml_declaration=True)
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(old_schema_failure), '--other-processing'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if (result.returncode != 2 or payload.get('Outcome') != 'rejected' or
                        not any(i.get('Rule') == 'BR-FR-26' for i in payload.get('Issues', [])) or
                        not any((i.get('Stage') or '').startswith('baseline:') for i in payload.get('Issues', []))):
                    failures.append('ubl composite: historical schema failure suppressed a current routing violation')
                document = ET.fromstring(invoice.read_bytes())
                for note in document.findall(cbc + 'Note'):
                    document.remove(note)
                ET.SubElement(document, cbc + 'Note').text = '#SUR#legal information'
                ET.SubElement(document, cbc + 'Note').text = '#AAI#unclassified'
                classified_invoice = work / 'ctc-ubl-classified-notes.xml'
                ET.ElementTree(document).write(classified_invoice, encoding='utf-8', xml_declaration=True)
                classifications = work / 'ctc-ubl-note-meanings.json'
                classifications.write_text(json.dumps({'0': 'LegalInformation'}), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(classified_invoice),
                                         '--other-processing', '--note-meanings=' + str(classifications)], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or not any(i.get('Rule') == 'BR-FR-07' and i.get('Severity') == 'error' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: classified note violation was lost when another note was unclassified')
                document = ET.fromstring(invoice.read_bytes())
                for note in document.findall(cbc + 'Note'):
                    document.remove(note)
                for code in ('PMT', 'PMD', 'AAB'):
                    ET.SubElement(document, cbc + 'Note').text = '#' + code + '#reviewed text'
                reviewed_invoice = work / 'ctc-ubl-reviewed-notes.xml'
                ET.ElementTree(document).write(reviewed_invoice, encoding='utf-8', xml_declaration=True)
                note_evidence = work / 'ctc-ubl-required-note-content.json'
                note_evidence.write_text(json.dumps({'PMT': True}), encoding='utf-8')
                command = ['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(reviewed_invoice),
                           '--other-processing', '--required-note-content=' + str(note_evidence)]
                result = run_cli(command, capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if not any('review is missing or ambiguous' in (i.get('Message') or '') for i in payload.get('Issues', [])):
                    failures.append('ubl composite: missing note review was not reported as incomplete')
                note_evidence.write_text(json.dumps({'PMT': True, 'PMD': False, 'AAB': True}), encoding='utf-8')
                result = run_cli(command, capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or not any(i.get('Rule') == 'BR-FR-05' and 'reviewed invoice note' in (i.get('Message') or '') for i in payload.get('Issues', [])):
                    failures.append('ubl composite: negative mandatory-note review was not reported')
                document = ET.fromstring(reviewed_invoice.read_bytes())
                document.findall(cbc + 'Note')[0].text = '#PMT#' + ('A' * 1025)
                long_note_invoice = work / 'ctc-ubl-overlong-note.xml'
                ET.ElementTree(document).write(long_note_invoice, encoding='utf-8', xml_declaration=True)
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(long_note_invoice), '--other-processing'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or not any(i.get('Rule') == 'AFNOR-1.5-LENGTH-BT-22' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: overlong invoice note was not rejected')
                document = ET.fromstring(invoice.read_bytes())
                document.find(cbc + 'InvoiceTypeCode').text = '389'
                buyer = document.find(cac + 'AccountingCustomerParty').find(cac + 'Party')
                endpoint = buyer.find(cbc + 'EndpointID')
                if endpoint is None:
                    endpoint = ET.SubElement(buyer, cbc + 'EndpointID')
                endpoint.text = '123456789_12345678900012'
                chorus_invoice = work / 'ctc-ubl-chorus-unknown-directory.xml'
                ET.ElementTree(document).write(chorus_invoice, encoding='utf-8', xml_declaration=True)
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(chorus_invoice),
                                         '--other-processing', '--chorus-pro'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or not any(i.get('Rule') == 'BR-FR-CPRO-51' and i.get('Severity') == 'error' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: unsupported Chorus Pro type was lost without directory evidence')
                for legal in buyer.findall(cac + 'PartyLegalEntity'):
                    buyer.remove(legal)
                legal = ET.SubElement(buyer, cac + 'PartyLegalEntity')
                ET.SubElement(legal, cbc + 'CompanyID').text = '123456789'
                ET.ElementTree(document).write(chorus_invoice, encoding='utf-8', xml_declaration=True)
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(chorus_invoice),
                                         '--other-processing', '--chorus-pro', '--chorus-buyer-siren=123456789'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if (result.returncode != 2 or not any(i.get('Rule') == 'BR-FR-CPRO-51' for i in payload.get('Issues', [])) or
                        any(i.get('Rule') == 'BR-FR-CPRO-55' for i in payload.get('Issues', [])) or
                        any('buyer SIREN is missing or ambiguous' in (i.get('Message') or '') for i in payload.get('Issues', []))):
                    failures.append('ubl composite: supplied buyer SIREN was not bound to the legal identifier')
                document = ET.fromstring(invoice.read_bytes())
                seller = document.find(cac + 'AccountingSupplierParty').find(cac + 'Party')
                buyer = document.find(cac + 'AccountingCustomerParty').find(cac + 'Party')
                for party in (seller, buyer):
                    for endpoint in party.findall(cbc + 'EndpointID'):
                        party.remove(endpoint)
                ET.SubElement(buyer, cbc + 'EndpointID').text = 'first'
                ET.SubElement(buyer, cbc + 'EndpointID').text = 'second'
                lifecycle_invoice = work / 'ctc-ubl-ambiguous-lifecycle.xml'
                ET.ElementTree(document).write(lifecycle_invoice, encoding='utf-8', xml_declaration=True)
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(lifecycle_invoice),
                                         '--other-processing', '--expect-statuses'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if (result.returncode != 2 or not any(i.get('Rule') == 'BR-FR-13' and i.get('Severity') == 'error' for i in payload.get('Issues', [])) or
                        any(i.get('Rule') == 'BR-FR-12' and i.get('Severity') == 'error' for i in payload.get('Issues', []))):
                    failures.append('ubl composite: ambiguous buyer address suppressed or corrupted lifecycle findings')
                document = ET.fromstring(invoice.read_bytes())
                for category in document.iter():
                    for reason in category.findall(cbc + 'TaxExemptionReasonCode'):
                        if reason.text == 'VATEX-FR-FRANCHISE':
                            category.remove(reason)
                franchise_invoice = work / 'ctc-ubl-unknown-franchise.xml'
                ET.ElementTree(document).write(franchise_invoice, encoding='utf-8', xml_declaration=True)
                command = ['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(franchise_invoice), '--other-processing']
                result = run_cli(command, capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if not any('franchise status was not supplied' in (i.get('Message') or '') for i in payload.get('Issues', [])):
                    failures.append('ubl composite: absent franchise context was not reported')
                result = run_cli(command + ['--seller-not-franchise'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if any('franchise status was not supplied' in (i.get('Message') or '') for i in payload.get('Issues', [])):
                    failures.append('ubl composite: supplied non-franchise status was not applied')
                context = work / 'ctc-ubl-business-context.json'
                invoice_root = ET.fromstring(invoice.read_bytes())
                payment_dates = invoice_root.findall(cbc + 'DueDate') + [date for means in invoice_root.findall(cac + 'PaymentMeans') for date in means.findall(cbc + 'PaymentDueDate')]
                has_due_date = any((date.text or '').strip() and len(date) == 0 for date in payment_dates)
                levels = [invoice_root] + invoice_root.findall(cac + 'InvoiceLine') + invoice_root.findall(cac + 'CreditNoteLine')
                delivery_dates = [date for level in levels for delivery in level.findall(cac + 'Delivery') for date in delivery.findall(cbc + 'ActualDeliveryDate')]
                delivery_dates += [date for period in invoice_root.findall(cac + 'InvoicePeriod') for date in list(period) if date.tag in (cbc + 'StartDate', cbc + 'EndDate')]
                has_delivery_date = any((date.text or '').strip() and len(date) == 0 for date in delivery_dates)
                context.write_text(json.dumps({'validationDate': '2027-09-01', 'isGoodsSupply': True,
                                               'deliveryAddressDiffers': True}), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invoice),
                                         '--other-processing', '--business-context=' + str(context)], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or not any(i.get('Rule') == 'BR-FR-14' and i.get('Severity') == 'error' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: supplied business-context violation was not reported')
                context.write_text(json.dumps({'validationDate': '2027-09-01', 'hasPaymentDueDate': not has_due_date,
                                               'hasDeliveryDateOrPeriod': has_delivery_date, 'lineSellers': []}), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invoice),
                                         '--other-processing', '--business-context=' + str(context)], capture_output=True, timeout=90)
                if result.returncode != 3:
                    failures.append('ubl composite: conflicting payment due-date context was accepted')
                context.write_text(json.dumps({'validationDate': '2027-09-01', 'hasPaymentDueDate': has_due_date,
                                               'hasDeliveryDateOrPeriod': not has_delivery_date, 'lineSellers': []}), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invoice),
                                         '--other-processing', '--business-context=' + str(context)], capture_output=True, timeout=90)
                if result.returncode != 3:
                    failures.append('ubl composite: conflicting delivery date context was accepted')
                context.write_text(json.dumps({'validationDate': '2027-09-01', 'invoiceType': '999', 'hasPaymentDueDate': False,
                                               'hasDeliveryDateOrPeriod': False, 'lineSellers': []}), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invoice),
                                         '--other-processing', '--business-context=' + str(context)], capture_output=True, timeout=90)
                if result.returncode != 3:
                    failures.append('ubl composite: mismatched business-context document type was accepted')
                context.write_text('{"validationDate":"2027-09-01","hasPaymentDueDate":false,"hasPaymentDueDate":true,"hasDeliveryDateOrPeriod":false,"lineSellers":[]}', encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invoice),
                                         '--other-processing', '--business-context=' + str(context)], capture_output=True, timeout=90)
                if result.returncode != 3:
                    failures.append('ubl composite: duplicate business-context fields were accepted')
                classifications.write_text('{"0":"LegalInformation","0":"Other"}', encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invoice),
                                         '--other-processing', '--note-meanings=' + str(classifications)], capture_output=True, timeout=90)
                if result.returncode != 3:
                    failures.append('ubl composite: duplicate note classifications were accepted')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invoice),
                                         '--other-processing', '--duplicate'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or not any(i.get('Rule') == 'BR-FR-CO-02' and i.get('Severity') == 'error' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: supplied duplicate was lost when date context was missing')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(invoice),
                                         '--other-processing', '--invoice-date=1900-01-01'], capture_output=True, timeout=90)
                if result.returncode != 3:
                    failures.append('ubl composite: mismatched externally supplied invoice date was accepted')
                document = ET.fromstring(invoice.read_bytes())
                for existing_location in document.iter(cac + 'DeliveryLocation'):
                    for existing_id in existing_location.findall(cbc + 'ID'):
                        if existing_id.get('schemeID') == '0009':
                            existing_location.remove(existing_id)
                delivery = ET.SubElement(document, cac + 'Delivery')
                location = ET.SubElement(delivery, cac + 'DeliveryLocation')
                ET.SubElement(location, cbc + 'ID', {'schemeID': '0009'}).text = '12345678900001'
                # Missing SIREN evidence makes this business supplement incomplete;
                # a separate violation found by that same supplement remains decisive.
                bad_identifier = next(p.find(cbc + 'ID') for p in document.iter(cac + 'PartyIdentification') if p.find(cbc + 'ID') is not None)
                bad_identifier.set('schemeID', '0224')
                bad_identifier.text = 'a' * 101
                delivery_invoice = work / 'ctc-ubl-delivery-siret.xml'
                ET.ElementTree(document).write(delivery_invoice, encoding='utf-8', xml_declaration=True)
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(delivery_invoice), '--other-processing'], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or payload.get('Outcome') != 'rejected' or not any(i.get('Rule') == 'BR-FR-26' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: incomplete delivery context suppressed an independent business violation')
                delivery_sirens = work / 'ctc-ubl-delivery-sirens.json'
                delivery_sirens.write_text(json.dumps({'12345678900001': '987654321'}), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(delivery_invoice),
                                         '--other-processing', '--delivery-sirens=' + str(delivery_sirens)], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode != 2 or not any(i.get('Rule') == 'BR-FR-09' and i.get('Severity') == 'error' for i in payload.get('Issues', [])):
                    failures.append('ubl composite: delivery SIREN mismatch was not reported')
                delivery_sirens.write_text(json.dumps({'12345678900001': '123456789'}), encoding='utf-8')
                result = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / 'ctc-ubl'), str(delivery_invoice),
                                         '--other-processing', '--delivery-sirens=' + str(delivery_sirens)], capture_output=True, timeout=90)
                payload = json.loads(result.stdout)
                if result.returncode not in (2, 3) or any(i.get('Rule') == 'BR-FR-09' and i.get('Severity') == 'error' and 'delivery SIRET' in (i.get('Message') or '') for i in payload.get('Issues', [])):
                    failures.append('ubl composite: matching delivery SIREN was incorrectly rejected')
            except (OSError, ValueError, StopIteration, ET.ParseError, subprocess.SubprocessError) as error:
                failures.append(f'ubl composite routing: {type(error).__name__}')
for failure in failures:
    print(failure, file=sys.stderr)
print('Historical EXTENDED-CTC-FR CII and UBL replay:', len(failures), 'failures')
if failures:
    raise SystemExit(1)
