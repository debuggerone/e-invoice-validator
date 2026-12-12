#!/usr/bin/env python3
"""Replay a public historical FNFE CDAR example without publishing source XML."""
import json
import os
import hashlib
from pathlib import Path
from trusted_packages import run_cli
import subprocess
import sys
import xml.etree.ElementTree as ET
import zipfile

cli, package, archive, work = map(Path, sys.argv[1:])
work.mkdir(parents=True, exist_ok=True)
suffix = '/FNFE_RFE_INVOICE/Z.example/TEST/CDAR/UC1_F202500003_01-CDV-200_Deposee.xml'
with zipfile.ZipFile(archive) as source:
    names = [name for name in source.namelist() if name.endswith(suffix)]
    if len(names) != 1:
        raise ValueError('Historical CDAR example is missing or ambiguous')
    document = ET.fromstring(source.read(names[0]))
positive = work / 'positive.xml'
ET.ElementTree(document).write(positive, encoding='utf-8', xml_declaration=True)
ram = '{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
exchanged = next(element for element in document if element.tag.endswith('}ExchangedDocument'))
identifier = exchanged.find(ram + 'ID')
if identifier is None:
    raise ValueError('Historical CDAR example has no message identifier')
exchanged.remove(identifier)
negative = work / 'missing-message-id.xml'
ET.ElementTree(document).write(negative, encoding='utf-8', xml_declaration=True)
report = []

# Exercise the 1.4 composite as well as the original stylesheet. Each case
# changes one independently meaningful invoice-reference or party field.
for case, rule in (
    ('missing-reference', 'BR-FR-CDV-10'),
    ('missing-sender-role', 'BR-FR-CDV-06'),
    ('invalid-recipient-role', 'BR-FR-CDV-CL-04'),
    ('invalid-invoice-status', 'BR-FR-CDV-CL-06'),
    ('invalid-status-sender', 'AFNOR-1.4-CDAR-ACTORS'),
    ('invalid-status-issuer', 'AFNOR-1.4-CDAR-ACTORS'),
    ('invalid-status-recipient', 'AFNOR-1.4-CDAR-ACTORS'),
    ('invalid-processing-recipient', 'AFNOR-1.4-CDAR-ACTORS'),
):
    variant = ET.parse(positive)
    root = variant.getroot()
    doc = next(element for element in root if element.tag.endswith('}ExchangedDocument'))
    ack = next(element for element in root if element.tag.endswith('}AcknowledgementDocument'))
    reference = ack.find(ram + 'ReferenceReferencedDocument')
    if reference is None:
        raise ValueError('Historical CDAR reference is missing')
    if case == 'missing-reference':
        reference.remove(reference.find(ram + 'IssuerAssignedID'))
    elif case == 'missing-sender-role':
        sender = doc.find(ram + 'SenderTradeParty')
        sender.remove(sender.find(ram + 'RoleCode'))
    elif case == 'invalid-recipient-role':
        doc.find(ram + 'RecipientTradeParty').find(ram + 'RoleCode').text = 'INVALID'
    elif case == 'invalid-invoice-status':
        reference.find(ram + 'ProcessConditionCode').text = 'INVALID'
    elif case == 'invalid-status-sender':
        doc.find(ram + 'SenderTradeParty').find(ram + 'RoleCode').text = 'SE'
    elif case == 'invalid-status-issuer':
        doc.find(ram + 'IssuerTradeParty').find(ram + 'RoleCode').text = 'SE'
    else:
        doc.find(ram + 'RecipientTradeParty').find(ram + 'GlobalID').text = '123456789'
        if case == 'invalid-processing-recipient':
            reference.find(ram + 'ProcessConditionCode').text = '204'
    case_path = work / (case + '.xml')
    variant.write(case_path, encoding='utf-8', xml_declaration=True)
    options = []
    if case in ('invalid-status-sender', 'invalid-status-issuer', 'invalid-status-recipient', 'invalid-processing-recipient'):
        facts_path = work / 'sender-actor-evidence.json'
        facts_path.write_text(json.dumps({'inputSha256': hashlib.sha256(case_path.read_bytes()).hexdigest(),
            'references': {'1': {'identifier': reference.find(ram + 'IssuerAssignedID').text,
                'issueDate': None, 'sellerSiren': None, 'isB2b': True}}}), encoding='utf-8')
        options.append('--invoice-evidence=' + str(facts_path))
    result = run_cli(['dotnet', str(cli), 'france-cdar-1.4', str(package), str(case_path), *options], capture_output=True, timeout=90)
    payload = json.loads(result.stdout)
    if result.returncode != 2 or not any(issue.get('Rule') == rule and issue.get('Severity') == 'error' for issue in payload.get('Issues', [])):
        raise RuntimeError(f'{case}: expected rejection {rule}; got {result.returncode}')
    report.append({'case': case, 'exit': result.returncode})
    if case in ('invalid-status-sender', 'invalid-status-issuer', 'invalid-status-recipient', 'invalid-processing-recipient'):
        facts = json.loads(facts_path.read_text(encoding='utf-8'))
        facts['references']['1']['isB2b'] = False
        facts_path.write_text(json.dumps(facts), encoding='utf-8')
        other = run_cli(['dotnet', str(cli), 'france-cdar-1.4', str(package), str(case_path), *options], capture_output=True, timeout=90)
        other_payload = json.loads(other.stdout)
        if any(issue.get('Rule') == 'AFNOR-1.4-CDAR-ACTORS' for issue in other_payload.get('Issues', [])):
            raise RuntimeError('B2B actor rules must not be inferred for a different invoice scenario')

for path, expected in ((positive, 0), (negative, 2)):
    result = run_cli(['dotnet', str(cli), 'validate', str(package), '1.4.0.04', str(path)], capture_output=True, timeout=90)
    if result.returncode != expected:
        raise RuntimeError(f'{path.name}: expected {expected}, got {result.returncode}; stderr={result.stderr.decode(errors="replace")[:1000]}')
    report.append({'case': path.stem, 'exit': result.returncode})

# The 1.4 CLI must carry a separately supplied, invoice-bound history and
# policy through to the transition checks without replacing the baseline.
transition_root = ET.parse(positive).getroot()
transition_ack = next(element for element in transition_root if element.tag.endswith('}AcknowledgementDocument'))
transition_refs = transition_ack.findall(ram + 'ReferenceReferencedDocument')
if len(transition_refs) != 1:
    raise ValueError('Historical transition example must have exactly one reference')
transition_id = transition_refs[0].find(ram + 'IssuerAssignedID').text
transition_status = transition_refs[0].find(ram + 'ProcessConditionCode').text
history_path = work / 'transition-history.json'
policy_path = work / 'transition-policy.json'
history_path.write_text(json.dumps({'inputSha256': hashlib.sha256(positive.read_bytes()).hexdigest(),
    'subject': 'Invoice', 'priorByReference': {'1': {'invoiceReference': transition_id, 'previousStatus': '200'}}}), encoding='utf-8')
policy_path.write_text(json.dumps({'policyId': 'example', 'version': '1',
    'allowedSuccessors': {'200': ['210'] if transition_status != '210' else ['212']}}), encoding='utf-8')
transition = run_cli(['dotnet', str(cli), 'france-cdar-1.4', str(package), str(positive),
    '--transition-evidence=' + str(history_path), '--transition-policy=' + str(policy_path)], capture_output=True, timeout=90)
if not transition.stdout.strip():
    raise RuntimeError(f'Historical transition CLI returned {transition.returncode} without JSON: {transition.stderr.decode(errors="replace")[:1000]}')
transition_payload = json.loads(transition.stdout)
if transition.returncode != 2 or not any(issue.get('Rule') == 'FRANCE-CDAR-TRANSITION' and issue.get('Severity') == 'error' for issue in transition_payload.get('Issues', [])):
    raise RuntimeError('The 1.4 CLI did not preserve the independently established transition violation')
report.append({'case': 'bound-transition', 'exit': transition.returncode})
if os.environ.get('FRANCE_HISTORICAL_ONLY') == '1':
    (work / 'summary.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
    sys.exit(0)
combined = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(positive), '--other-recipient'], capture_output=True, timeout=90)
combined_payload = json.loads(combined.stdout)
if (combined.returncode not in (2, 3) or combined_payload['Full15CoverageEstablished'] or
        combined_payload.get('InputSha256') != hashlib.sha256(positive.read_bytes()).hexdigest()):
    raise RuntimeError('The partial AFNOR 1.5 CDAR composite must not claim full validation')
timestamp_document = ET.parse(positive)
timestamp_ack = next(element for element in timestamp_document.getroot() if element.tag.endswith('}AcknowledgementDocument'))
for group in timestamp_ack.findall(ram + 'IssueDateTime'):
    timestamp_ack.remove(group)
timestamp_group = ET.SubElement(timestamp_ack, ram + 'IssueDateTime')
timestamp_value = ET.SubElement(timestamp_group, '{urn:un:unece:uncefact:data:standard:UnqualifiedDataType:100}DateTimeString', {'format': '204'})
timestamp_value.text = '20261210120000'
timestamp_path = work / 'timestamp-context.xml'
timestamp_document.write(timestamp_path, encoding='utf-8', xml_declaration=True)
for option, expected_severity in (('--status-time-cet', None), ('--status-time-not-cet', 'error')):
    result = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(timestamp_path), '--other-recipient', option], capture_output=True, timeout=90)
    payload = json.loads(result.stdout)
    matches = [issue for issue in payload.get('Issues', []) if issue.get('Stage') == 'france-cdar-1.5' and issue.get('Rule') == 'BR-FR-CDV-18']
    if (expected_severity is None and matches) or (expected_severity is not None and not any(issue.get('Severity') == expected_severity for issue in matches)):
        raise RuntimeError('The CDAR composite did not apply the supplied status time-basis evidence')
missing_context_document = ET.parse(negative)
missing_context_ack = next(element for element in missing_context_document.getroot() if element.tag.endswith('}AcknowledgementDocument'))
for reference in missing_context_ack.findall(ram + 'ReferenceReferencedDocument'):
    missing_context_ack.remove(reference)
missing_context_path = work / 'missing-id-and-reference.xml'
missing_context_document.write(missing_context_path, encoding='utf-8', xml_declaration=True)
missing_context = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(missing_context_path), '--other-recipient'], capture_output=True, timeout=90)
missing_context_result = json.loads(missing_context.stdout)
if missing_context.returncode != 2 or not any(issue.get('Rule') == 'BR-FR-CDV-03' and issue.get('Severity') == 'error' for issue in missing_context_result.get('Issues', [])):
    raise RuntimeError('A definite CDAR header violation was lost when the reference was missing')
report.append({'case': 'header-violation-with-missing-reference', 'exit': missing_context.returncode})
platform_document = ET.parse(positive)
guideline = platform_document.getroot().find('.//' + ram + 'GuidelineSpecifiedDocumentContextParameter/' + ram + 'ID')
if guideline is None:
    raise ValueError('Historical CDAR example has no guideline identifier')
guideline.text = 'urn.cpro.gouv.fr:1p0:CDV:einvoicingF2'
platform_path = work / 'platform-profile.xml'
platform_document.write(platform_path, encoding='utf-8', xml_declaration=True)
platform = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(platform_path), '--public-platform'], capture_output=True, timeout=90)
platform_result = json.loads(platform.stdout)
if (platform.returncode not in (2, 3) or platform_result.get('Full15CoverageEstablished') is not False or
        any(issue.get('Stage') == 'profile' for issue in platform_result.get('Issues', []))):
    raise RuntimeError('The public-platform CDAR profile was not selected explicitly')
report.append({'case': 'platform-profile-selection', 'exit': platform.returncode})
reporting_document = ET.parse(positive)
reporting_guideline = reporting_document.getroot().find('.//' + ram + 'GuidelineSpecifiedDocumentContextParameter/' + ram + 'ID')
if reporting_guideline is None:
    raise ValueError('Historical CDAR example has no guideline identifier')
reporting_guideline.text = 'urn.cpro.gouv.fr:1p0:CDV:ereportingF10'
acknowledgement = next(element for element in reporting_document.getroot() if element.tag.endswith('}AcknowledgementDocument'))
references = acknowledgement.findall(ram + 'ReferenceReferencedDocument')
if not references:
    raise ValueError('Historical CDAR example has no reference')
for reference in references[1:]:
    acknowledgement.remove(reference)
reference = references[0]
for tag, value in (('TypeCode', '304'), ('ProcessConditionCode', '300')):
    for old in reference.findall(ram + tag):
        reference.remove(old)
    ET.SubElement(reference, ram + tag).text = value
identifier = reference.find(ram + 'IssuerAssignedID')
if identifier is None:
    identifier = ET.SubElement(reference, ram + 'IssuerAssignedID')
identifier.text = 'reporting-transmission-1'
for period in reference.findall(ram + 'ValiditySpecifiedPeriod'):
    reference.remove(period)
reporting_path = work / 'reporting-period.xml'
reporting_document.write(reporting_path, encoding='utf-8', xml_declaration=True)
periods_path = work / 'reporting-periods.json'
periods_path.write_text(json.dumps({'reporting-transmission-1': {'start': '2026-01-01', 'end': '2026-01-31'}}), encoding='utf-8')
reporting = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(reporting_path), '--other-recipient',
                            '--status-subject=reporting-in', '--reporting-periods=' + str(periods_path)], capture_output=True, timeout=90)
reporting_result = json.loads(reporting.stdout)
if reporting.returncode != 2 or not any(issue.get('Rule') == 'FR-PPF-G7-35' for issue in reporting_result.get('Issues', [])):
    raise RuntimeError('The CDAR composite did not apply supplied reporting-period context')
report.append({'case': 'reporting-period-context', 'exit': reporting.returncode})
reference_context_path = work / 'cdar-reference-context.json'
reference_context = {'inputSha256': hashlib.sha256(reporting_path.read_bytes()).hexdigest(), 'subject': 'EReportingIn',
                     'references': {'1': {'identifier': 'other-transmission', 'referencedDate': '2026-01-01',
                                          'reportingPeriod': {'start': '2026-01-01', 'end': '2026-01-31'}}}}
reference_context_path.write_text(json.dumps(reference_context), encoding='utf-8')
context_result = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(reporting_path), '--other-recipient',
                          '--status-subject=reporting-in', '--reference-context=' + str(reference_context_path)], capture_output=True, timeout=90)
context_payload = json.loads(context_result.stdout)
if context_result.returncode != 2 or not any(issue.get('Rule') == 'FR-PPF-G7-23' and issue.get('Severity') == 'error' for issue in context_payload.get('Issues', [])):
    raise RuntimeError('The CDAR CLI did not bind the referenced transmission evidence')
report.append({'case': 'reporting-reference-context', 'exit': context_result.returncode})
reference_context_path.write_text(json.dumps(reference_context).replace('"identifier": "other-transmission"', '"identifier": "one", "identifier": "two"'), encoding='utf-8')
duplicate_context = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(reporting_path), '--other-recipient',
                             '--status-subject=reporting-in', '--reference-context=' + str(reference_context_path)], capture_output=True, timeout=90)
if duplicate_context.returncode != 3:
    raise RuntimeError('Duplicate CDAR reference evidence must be rejected as a technical failure')
ambiguous = ET.SubElement(acknowledgement, ram + 'ReferenceReferencedDocument')
ET.SubElement(ambiguous, ram + 'TypeCode').text = '304'
ET.SubElement(ambiguous, ram + 'ProcessConditionCode').text = '300'
reporting_document.write(reporting_path, encoding='utf-8', xml_declaration=True)
partial = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(reporting_path), '--other-recipient',
                          '--status-subject=reporting-in', '--reporting-periods=' + str(periods_path)], capture_output=True, timeout=90)
partial_result = json.loads(partial.stdout)
if partial.returncode != 2 or not any(issue.get('Rule') == 'FR-PPF-G7-35' and issue.get('Severity') == 'error' for issue in partial_result.get('Issues', [])):
    raise RuntimeError('A definite reporting-period violation was lost when another reference was ambiguous')
report.append({'case': 'reporting-period-partial-context', 'exit': partial.returncode})
for issue_date in reference.findall(ram + 'FormattedIssueDateTime'):
    reference.remove(issue_date)
reporting_guideline.text = 'urn.cpro.gouv.fr:1p0:CDV:invoice'
reference.find(ram + 'TypeCode').text = '380'
reference.find(ram + 'ProcessConditionCode').text = '200'
ambiguous.find(ram + 'TypeCode').text = '380'
ambiguous.find(ram + 'ProcessConditionCode').text = '200'
reporting_document.write(reporting_path, encoding='utf-8', xml_declaration=True)
dates_path = work / 'invoice-dates.json'
sellers_path = work / 'seller-ids.json'
dates_path.write_text(json.dumps({'reporting-transmission-1': '2026-01-01'}), encoding='utf-8')
sellers_path.write_text(json.dumps({'reporting-transmission-1': 'not-the-seller'}), encoding='utf-8')
referenced = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(reporting_path), '--other-recipient',
                             '--invoice-dates=' + str(dates_path), '--seller-ids=' + str(sellers_path)], capture_output=True, timeout=90)
referenced_result = json.loads(referenced.stdout)
rules = {issue.get('Rule') for issue in referenced_result.get('Issues', []) if issue.get('Severity') == 'error'}
if referenced.returncode != 2 or not {'FR-PPF-G7-31', 'BR-FR-CDV-13'} <= rules:
    raise RuntimeError('The CDAR composite did not apply supplied per-invoice date and seller context')
report.append({'case': 'per-invoice-context', 'exit': referenced.returncode})
reason_document = ET.parse(positive)
reason_ack = next(element for element in reason_document.getroot() if element.tag.endswith('}AcknowledgementDocument'))
reason_references = reason_ack.findall(ram + 'ReferenceReferencedDocument')
for extra in reason_references[1:]:
    reason_ack.remove(extra)
reason_reference = reason_references[0]
for tag in ('IssuerAssignedID', 'ProcessConditionCode', 'SpecifiedDocumentStatus'):
    for old in reason_reference.findall(ram + tag):
        reason_reference.remove(old)
ET.SubElement(reason_reference, ram + 'IssuerAssignedID').text = 'context-invoice'
ET.SubElement(reason_reference, ram + 'ProcessConditionCode').text = '210'
detail = ET.SubElement(reason_reference, ram + 'SpecifiedDocumentStatus')
ET.SubElement(detail, ram + 'ReasonCode').text = 'CMD_ERR'
ET.SubElement(detail, ram + 'SequenceNumeric').text = '1'
reason_path = work / 'reason-context.xml'
reason_document.write(reason_path, encoding='utf-8', xml_declaration=True)
evidence_path = work / 'reason-evidence.json'
evidence_path.write_text(json.dumps({'inputSha256': hashlib.sha256(reason_path.read_bytes()).hexdigest(), 'events': [
    {'referenceId': 'context-invoice', 'sequence': '1', 'reasonCode': 'CMD_ERR', 'orderProvidedBeforeInvoicing': True}
]}), encoding='utf-8')
reason_result = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(reason_path), '--other-recipient',
                                '--reason-evidence=' + str(evidence_path), '--timestamp-not-cet'], capture_output=True, timeout=90)
reason_payload = json.loads(reason_result.stdout)
if (reason_result.returncode != 2 or
        any(issue.get('Rule') == 'AFNOR-1.5-CDAR-REASON-CONTEXT' for issue in reason_payload.get('Issues', [])) or
        not any(issue.get('Rule') == 'BR-FR-CDV-18' and issue.get('Severity') == 'error' for issue in reason_payload.get('Issues', []))):
    raise RuntimeError('CDAR CLI did not apply document-bound reason and timestamp evidence')
report.append({'case': 'reason-and-time-evidence', 'exit': reason_result.returncode})
history_document = ET.parse(reason_path)
history_guideline = history_document.getroot().find('.//' + ram + 'GuidelineSpecifiedDocumentContextParameter/' + ram + 'ID')
if history_guideline is None:
    raise ValueError('Historical CDAR example has no guideline identifier')
history_guideline.text = 'urn.cpro.gouv.fr:1p0:CDV:ereportingF10'
history_ack = next(element for element in history_document.getroot() if element.tag.endswith('}AcknowledgementDocument'))
history_reference = history_ack.find(ram + 'ReferenceReferencedDocument')
history_reference.find(ram + 'ProcessConditionCode').text = '300'
history_type = history_reference.find(ram + 'TypeCode')
if history_type is None:
    history_type = ET.SubElement(history_reference, ram + 'TypeCode')
history_type.text = '304'
history_detail = history_reference.find(ram + 'SpecifiedDocumentStatus')
history_detail.find(ram + 'ReasonCode').text = 'REJ_INC'
ET.SubElement(history_detail, ram + 'ProcessConditionCode').text = '301'
history_path = work / 'historical-reason.xml'
history_document.write(history_path, encoding='utf-8', xml_declaration=True)
history_evidence = work / 'historical-reason-evidence.json'
history_evidence.write_text(json.dumps({'inputSha256': hashlib.sha256(history_path.read_bytes()).hexdigest(), 'events': [
    {'referenceId': 'context-invoice', 'sequence': '1', 'reasonCode': 'REJ_INC', 'emittedByPublicPlatform': True,
     'anomalyKind': 'functional', 'anomalySource': 'flow10', 'errorMessageMatchesSubject': True}
]}), encoding='utf-8')
history_result = run_cli(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(history_path), '--other-recipient',
                                 '--status-subject=reporting-in', '--sender-not-public-platform',
                                 '--reason-evidence=' + str(history_evidence)], capture_output=True, timeout=90)
history_payload = json.loads(history_result.stdout)
history_errors = {issue.get('Rule') for issue in history_payload.get('Issues', []) if issue.get('Severity') == 'error'}
if history_result.returncode != 2 or not {'FR-PPF-G7-19', 'FR-PPF-G7-29'} <= history_errors:
    raise RuntimeError('CDAR CLI did not apply the historical event sender and anomaly context')
report.append({'case': 'historical-reason-evidence', 'exit': history_result.returncode})
sender_policy_path = work / 'sender-policy-evidence.json'
sender_policy_path.write_text(json.dumps({'inputSha256': hashlib.sha256(history_path.read_bytes()).hexdigest(), 'events': [
    {'referenceId': 'context-invoice', 'sequence': '1', 'reasonCode': 'REJ_INC', 'emittedByPublicPlatform': False,
     'senderReasonPolicyId': 'sender-policy-1', 'senderReasonListComplete': True, 'senderAllowedReasonCodes': []}
]}), encoding='utf-8')
sender_policy_result = subprocess.run(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(history_path), '--other-recipient',
                                       '--status-subject=reporting-in', '--sender-not-public-platform',
                                       '--reason-evidence=' + str(sender_policy_path)], capture_output=True, timeout=90)
sender_policy_payload = json.loads(sender_policy_result.stdout)
sender_policy_errors = {issue.get('Rule') for issue in sender_policy_payload.get('Issues', []) if issue.get('Severity') == 'error'}
if sender_policy_result.returncode != 2 or 'CDAR-SENDER-REASON-POLICY' not in sender_policy_errors or 'FR-PPF-G7-19' in sender_policy_errors:
    raise RuntimeError('CDAR CLI did not distinguish the authenticated sender policy from AFNOR reasons')
report.append({'case': 'historical-sender-policy', 'exit': sender_policy_result.returncode})
history_detail.remove(history_detail.find(ram + 'ReasonCode'))
reasonless_path = work / 'reasonless-anomaly.xml'
history_document.write(reasonless_path, encoding='utf-8', xml_declaration=True)
reasonless_evidence = work / 'reasonless-anomaly-evidence.json'
reasonless_evidence.write_text(json.dumps({'inputSha256': hashlib.sha256(reasonless_path.read_bytes()).hexdigest(), 'events': [
    {'referenceId': 'context-invoice', 'sequence': '1', 'anomalyKind': 'functional', 'anomalySource': 'flow10'}
]}), encoding='utf-8')
reasonless_result = subprocess.run(['dotnet', str(cli), 'france-1.5-cdar', str(package), str(reasonless_path), '--other-recipient',
                                    '--status-subject=reporting-in', '--reason-evidence=' + str(reasonless_evidence)], capture_output=True, timeout=90)
reasonless_payload = json.loads(reasonless_result.stdout)
if reasonless_result.returncode != 2 or not any(issue.get('Rule') == 'FR-PPF-G7-29' and issue.get('Severity') == 'error' for issue in reasonless_payload.get('Issues', [])):
    raise RuntimeError('CDAR CLI did not apply detail-bound anomaly evidence without a reason code')
report.append({'case': 'reasonless-anomaly-evidence', 'exit': reasonless_result.returncode})
(work / 'summary.json').write_text(json.dumps(report, indent=2) + '\n', encoding='utf-8')
