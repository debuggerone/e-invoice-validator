#!/usr/bin/env python3
"""Focused synthetic CLI checks for French external evidence integration."""
import hashlib
import json
from pathlib import Path
import subprocess
import sys
import tempfile

dotnet, cli = sys.argv[1:]
Path('var').mkdir(exist_ok=True)


def digest(data):
    return hashlib.sha256(data).hexdigest()


def run(*args):
    result = subprocess.run([dotnet, cli, *map(str, args)], capture_output=True, text=True, timeout=30)
    try:
        value = json.loads(result.stdout)
    except ValueError as exc:
        raise AssertionError('CLI did not return a JSON result: ' + result.stderr[:500]) from exc
    return result.returncode, value


def errors(result, rule):
    return [issue for issue in result.get('Issues', []) if issue.get('Rule') == rule and issue.get('Severity') == 'error']


with tempfile.TemporaryDirectory(prefix='fr-evidence-cli-', dir='var') as temporary:
    root = Path(temporary)
    transaction = b'<Report><ReportDocument><IssueDateTime><DateTimeString>20261210123000</DateTimeString></IssueDateTime><Sender><Id schemeId="0238">1234</Id><RoleCode>WK</RoleCode></Sender></ReportDocument><TransactionsReport><Transactions><CategoryCode>TMA1</CategoryCode><TransactionsCurrency>EUR</TransactionsCurrency><TaxExclusiveAmount>100</TaxExclusiveAmount><TaxSubtotal><TaxPercent>20</TaxPercent><TaxableAmount>100</TaxableAmount></TaxSubtotal></Transactions></TransactionsReport></Report>'
    payment = transaction.replace(b'TransactionsReport', b'PaymentsReport')
    tx = root / 'transaction.xml'
    pay = root / 'payment.xml'
    tx.write_bytes(transaction)
    pay.write_bytes(payment)
    creation = {'inputSha256': digest(transaction), 'localTimestamp': '20261210123000', 'senderScheme': '0238', 'senderId': '1234', 'generatedByIssuingPlatform': True, 'generatedAtCreation': False}
    margin = {'inputSha256': digest(transaction), 'byGroup': {'0': {'currencyCode': 'EUR', 'totalTaxableMargin': '101', 'rates': [{'rate': '20', 'taxableMargin': '100'}]}}}
    creation_path, margin_path = root / 'creation.json', root / 'margin.json'
    creation_path.write_text(json.dumps(creation))
    margin_path.write_text(json.dumps(margin))
    _, result = run('france-transaction-reporting-1.5-composite', tx, '--control-date=2026-12-11', '--other-declaration', '--creation-context=' + str(creation_path), '--margin-context=' + str(margin_path))
    assert errors(result, 'FR-PPF-G7-40') and errors(result, 'FR-PPF-G1-57')
    creation_path.write_text(json.dumps(creation | {'inputSha256': digest(payment)}))
    _, result = run('france-payment-reporting-1.5-composite', pay, '--control-date=2026-12-11', '--creation-context=' + str(creation_path))
    assert errors(result, 'FR-PPF-G7-40')
    creation_path.write_text(json.dumps(creation))
    _, result = run('france-payment-reporting-1.5-composite', pay, '--control-date=2026-12-11', '--creation-context=' + str(creation_path))
    assert not errors(result, 'FR-PPF-G7-40') and any(i.get('Rule') == 'FR-PPF-G7-40' and i.get('Severity') == 'information' for i in result['Issues'])
    margin_path.write_text('{"inputSha256":"' + digest(transaction) + '","byGroup":{"0":{},"00":{}}}')
    _, result = run('france-transaction-reporting-1.5-composite', tx, '--control-date=2026-12-11', '--other-declaration', '--margin-context=' + str(margin_path))
    assert result.get('error') == 'InvalidDataException'
    margin_path.write_text('{"inputSha256":"' + digest(transaction) + '","byGroup":{"0":{"currencyCode":"EUR","totalTaxableMargin":"100","rates":[{"rate":"20","rate":"10","taxableMargin":"100"}]}}}')
    _, result = run('france-transaction-reporting-1.5-composite', tx, '--control-date=2026-12-11', '--other-declaration', '--margin-context=' + str(margin_path))
    assert result.get('error') == 'InvalidDataException'
    creation_path.write_text('{"inputSha256":"' + digest(transaction) + '","inputSha256":"' + digest(transaction) + '"}')
    _, result = run('france-transaction-reporting-1.5-composite', tx, '--control-date=2026-12-11', '--other-declaration', '--creation-context=' + str(creation_path))
    assert result.get('error') == 'InvalidDataException'

    registration_path = root / 'registration.json'
    registration = {'inputSha256': digest(transaction), 'byGroup': {'0': {'seller': {'subjectToFrenchVat': True}, 'aggregateIsB2C': True, 'aggregateSellerSirenPresent': False}}}
    registration_path.write_text(json.dumps(registration))
    _, result = run('france-transaction-reporting-1.5-composite', tx, '--control-date=2026-12-11', '--other-declaration', '--registration-context=' + str(registration_path))
    assert errors(result, 'FR-PPF-G1-69')
    registration['byGroup']['0']['aggregateSellerSiren'] = '123456789'
    registration_path.write_text(json.dumps(registration))
    _, result = run('france-transaction-reporting-1.5-composite', tx, '--control-date=2026-12-11', '--other-declaration', '--registration-context=' + str(registration_path))
    assert not errors(result, 'FR-PPF-G1-69')
    registration_path.write_text('{"inputSha256":"' + digest(transaction) + '","byGroup":{"0":{"aggregateSellerSirenPresent":true,"aggregateSellerSirenPresent":false}}}')
    _, result = run('france-transaction-reporting-1.5-composite', tx, '--control-date=2026-12-11', '--other-declaration', '--registration-context=' + str(registration_path))
    assert result.get('error') == 'InvalidDataException'
    bound = transaction.replace(b'</ReportDocument>', b'<Issuer><Id schemeId="0002">123456789</Id><RoleCode>SE</RoleCode></Issuer></ReportDocument>')
    bound_path = root / 'bound-transaction.xml'
    bound_path.write_bytes(bound)
    binding = {'inputSha256': digest(bound), 'byGroup': {'0': {'seller': {'subjectToFrenchVat': True, 'reportedSirenKnownToInsee': False, 'assessedSiren': '123456789'}, 'aggregateIsB2C': True, 'aggregateSellerBinding': {'source': 'issuer'}}}}
    registration_path.write_text(json.dumps(binding))
    _, result = run('france-transaction-reporting-1.5-composite', bound_path, '--control-date=2026-12-11', '--other-declaration', '--registration-context=' + str(registration_path))
    assert errors(result, 'FR-PPF-G1-69')
    binding['byGroup']['0']['seller']['assessedSiren'] = '987654321'
    registration_path.write_text(json.dumps(binding))
    _, result = run('france-transaction-reporting-1.5-composite', bound_path, '--control-date=2026-12-11', '--other-declaration', '--registration-context=' + str(registration_path))
    assert not errors(result, 'FR-PPF-G1-69')
    registration_path.write_text('{"inputSha256":"' + digest(bound) + '","byGroup":{"00":{"aggregateIsB2C":true}}}')
    _, result = run('france-transaction-reporting-1.5-composite', bound_path, '--control-date=2026-12-11', '--other-declaration', '--registration-context=' + str(registration_path))
    assert result.get('error') == 'InvalidDataException'
    registration_path.write_text('{"inputSha256":"' + digest(bound) + '","byGroup":{"0":{"aggregateSellerBinding":{"source":"issuer","source":"invoiceSeller","invoiceGroupIndex":0}}}}')
    _, result = run('france-transaction-reporting-1.5-composite', bound_path, '--control-date=2026-12-11', '--other-declaration', '--registration-context=' + str(registration_path))
    assert result.get('error') == 'InvalidDataException'

    package = Path('var/ci/france-smoke/cdar')
    manifest_hash = '6cddca1367d1d5b276f41c3d3ff0d292f53d50a62644ccae565f2ba4c366be69'
    cdar = b'<r:CrossDomainAcknowledgementAndResponse xmlns:r="urn:un:unece:uncefact:data:standard:CrossDomainAcknowledgementAndResponse:100" xmlns:a="urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100" xmlns:u="urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>urn.cpro.gouv.fr:1p0:CDV:einvoicingF2</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext><r:ExchangedDocument><a:IssueDateTime><u:DateTimeString format="204">20261210123000</u:DateTimeString></a:IssueDateTime><a:SenderTradeParty><a:GlobalID schemeID="0238">1234</a:GlobalID><a:RoleCode>WK</a:RoleCode></a:SenderTradeParty></r:ExchangedDocument><r:AcknowledgementDocument><a:TypeCode>23</a:TypeCode><a:IssueDateTime><u:DateTimeString format="204">20261210123000</u:DateTimeString></a:IssueDateTime><a:ReferenceReferencedDocument><a:TypeCode>380</a:TypeCode><a:ReferenceTypeCode>urn.cpro.gouv.fr:1p0:CDV:einvoicingF2</a:ReferenceTypeCode><a:ProcessConditionCode>212</a:ProcessConditionCode></a:ReferenceReferencedDocument></r:AcknowledgementDocument></r:CrossDomainAcknowledgementAndResponse>'
    cdar_path = root / 'cdar.xml'
    cdar_path.write_bytes(cdar)
    time_path, paris_path = root / 'time.json', root / 'paris.json'
    time = {'inputSha256': digest(cdar), 'statusTimestamp': '20261210123000', 'isPublicPlatformExchange': True, 'usesCet': False, 'usesParisTime': True}
    time_path.write_text(json.dumps(time))
    paris_path.write_text(json.dumps({'message': True, 'status': True}))
    def cdar_run(*options):
        return run('france-1.5-cdar', package, cdar_path, '--public-platform', '--manifest-sha256=' + manifest_hash, '--status-time-context=' + str(time_path), '--paris-timestamps=' + str(paris_path), *options)[1]
    reference = root / 'reference.json'
    def check_reference(data):
        reference.write_text(data, encoding='utf-8')
        return run('france-1.5-cdar', package, cdar_path, '--public-platform',
                   '--manifest-sha256=' + manifest_hash, '--status-subject=invoice',
                   '--reference-context=' + str(reference))

    valid = json.dumps({'inputSha256': digest(cdar), 'subject': 'Invoice', 'references': {'1': {'identifier': 'INV'}}})
    assert 'Issues' in check_reference(valid.ljust(1_000_000))[1]
    for malformed in [valid.replace('"1":', '"01":'), valid.replace('"1":', '"0":'),
                      valid.replace('"identifier":', '"identifier":"A","identifier":'),
                      '[]', 'null', 'true', '1', '"bad"', valid.ljust(1_000_001)]:
        code, result = check_reference(malformed)
        assert code == 3 and result == {'outcome': 'incomplete', 'error': 'InvalidDataException'}, result
    code, result = check_reference('{"a":' + '[' * 8 + '0' + ']' * 8 + '}')
    assert code == 3 and result['outcome'] == 'incomplete' and 'Json' in result['error']
    result = cdar_run()
    assert not errors(result, 'BR-FR-CDV-18') and any(i.get('Rule') == 'BR-FR-CDV-18' and i.get('Severity') == 'information' for i in result['Issues'])
    assert not errors(cdar_run('--status-time-cet'), 'BR-FR-CDV-18')
    paris_path.write_text(json.dumps({'message': False, 'status': True}))
    result = cdar_run()
    assert errors(result, 'FR-PPF-G7-06') and not errors(result, 'BR-FR-CDV-18')
    time_path.write_text(json.dumps(time | {'usesParisTime': False}))
    paris_path.write_text(json.dumps({'message': True, 'status': False}))
    assert errors(cdar_run(), 'BR-FR-CDV-18')
    time_path.write_text(json.dumps(time | {'inputSha256': '0' * 64, 'usesParisTime': False}))
    assert not errors(cdar_run(), 'BR-FR-CDV-18')
    time_path.write_text('{"inputSha256":"' + digest(cdar) + '","usesCet":true,"usesCet":false}')
    assert cdar_run().get('error') == 'InvalidDataException'

print('French external evidence CLI cases passed.')
