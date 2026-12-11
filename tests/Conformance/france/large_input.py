#!/usr/bin/env python3
"""Exercise the opt-in large XML path using a generated invoice in private CI storage."""
from pathlib import Path
import json
from trusted_packages import run_cli
import subprocess
import sys
import xml.etree.ElementTree as ET

cli, work = map(Path, sys.argv[1:])
root = ET.parse(work / 'base-cii.xml').getroot()
ram = '{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
agreements = list(root.iter(ram + 'ApplicableHeaderTradeAgreement'))
if len(agreements) != 1:
    raise SystemExit('Expected exactly one header trade agreement')
agreement = agreements[0]
reference = ET.Element(ram + 'AdditionalReferencedDocument')
ET.SubElement(reference, ram + 'IssuerAssignedID').text = 'LARGE-ATTACHMENT'
ET.SubElement(reference, ram + 'TypeCode').text = '916'
ET.SubElement(reference, ram + 'AttachmentBinaryObject', {
    'mimeCode': 'application/pdf', 'filename': 'attachment.pdf'
}).text = 'LARGEATTACHMENTMARKER'
# AdditionalReferencedDocument precedes these remaining agreement elements in CII.
following = {'RequisitionerReferencedDocument', 'BuyerAgentTradeParty',
             'PurchaseConditionsReferencedDocument', 'SpecifiedProcuringProject',
             'UltimateCustomerOrderReferencedDocument', 'PricingBaseApplicableLogisticsLocation'}
position = next((index for index, element in enumerate(agreement)
                 if element.tag.rsplit('}', 1)[-1] in following), len(agreement))
agreement.insert(position, reference)
source = ET.tostring(root, encoding='utf-8', xml_declaration=True)
marker = b'LARGEATTACHMENTMARKER'
if source.count(marker) != 1:
    raise SystemExit('Attachment marker missing or ambiguous')
before, after = source.split(marker)
large = work / 'large-cii.xml'
with large.open('wb') as output:
    output.write(before)
    # A multiple of four is valid base64 and decodes to an actual large attachment.
    remaining = (95_000_000 - len(before) - len(after)) // 4 * 4
    if remaining <= 0:
        raise SystemExit('Source fixture is unexpectedly large')
    while remaining:
        chunk = min(remaining, 1_000_000)
        output.write(b'A' * chunk)
        remaining -= chunk
    output.write(after)

result = run_cli(['dotnet', str(cli), 'validate', str(work / 'base-cii'), '1.4.0.04', str(large), '--large-input'],
                        capture_output=True, timeout=600)
if result.returncode != 0:
    raise SystemExit(f'Large French invoice was not accepted: exit {result.returncode}: '
                     f'{result.stderr.decode(errors="replace")[:2000]} {result.stdout.decode(errors="replace")[:2000]}')
payload = json.loads(result.stdout)
if not payload.get('Complete') or not payload.get('IsValid'):
    raise SystemExit('Large invoice validation was incomplete or invalid')

oversized = work / 'oversized-cii.xml'
with oversized.open('wb') as output:
    output.truncate(100_000_001)
result = run_cli(['dotnet', str(cli), 'validate', str(work / 'base-cii'), '1.4.0.04', str(oversized), '--large-input'],
                        capture_output=True, timeout=30)
if result.returncode == 0:
    raise SystemExit('An input exceeding the configured hard limit was accepted')
print('Large French XML with an embedded attachment accepted with explicit limits; oversized input rejected.')
