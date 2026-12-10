#!/usr/bin/env python3
"""Reject wrong-run, incomplete or overstated conformance inventory artifacts."""
import json
import re
import sys
from collections import Counter
from pathlib import Path

STATUSES = ('verified', 'replay_matched', 'unsupported', 'unresolved', 'unreachable', 'not_applicable')


def fail(message):
    raise ValueError(message)


def digest(value):
    return isinstance(value, str) and re.fullmatch(r'[0-9a-f]{64}', value) is not None


def verify(data, run, commit):
    if data.get('schema_version') != 1 or data.get('ci_run') != run or data.get('commit') != commit:
        fail('Inventory identity mismatch')
    profiles = data.get('profiles', [])
    if len(profiles) != 18 or {x.get('standard') for x in profiles} != {'en16931', 'xrechnung', 'zugferd', 'peppol'}:
        fail('Incomplete profile inventory')
    counts = Counter()
    for profile in profiles:
        for rule in profile['rules']:
            status = rule['status']
            if status not in STATUSES:
                fail('Unsupported rule status')
            counts[status] += 1
            evidence = rule.get('native_replay')
            fixtures = rule.get('fixtures', [])
            marked = [f for f in fixtures if f.get('verified') is True]
            if status not in ('verified', 'replay_matched'):
                if evidence or marked:
                    fail('Unresolved rule claims verification')
                continue
            if not isinstance(evidence, dict) or evidence.get('ci_run') != run or evidence.get('commit') != commit:
                fail('Missing native replay provenance')
            scope = evidence.get('scope')
            if scope == 'native_replay_only':
                if status != 'verified':
                    fail('Invalid native replay scope for status')
                positive_hash, negative_hash = evidence.get('positive_sha256'), evidence.get('negative_sha256')
                severity = evidence.get('severity')
            elif scope == 'native_replay_report':
                if evidence.get('report') != 'corpus-replay.json' or not digest(evidence.get('report_sha256')):
                    fail('Missing native replay report provenance')
                positive = evidence.get('positive_evidence')
                negative = evidence.get('negative_evidence')
                if not isinstance(positive, dict) or not isinstance(negative, dict):
                    fail('Missing native replay report evidence')
                positive_hash = positive.get('documentSha256')
                negative_hash = negative.get('documentSha256') or negative.get('sha256')
                severity = negative.get('severity')
                positive_fixture = any(f.get('expected') == 'positive' and f.get('sha256') == positive_hash for f in fixtures)
                kind = positive.get('kind')
                complete_positive = (kind == 'complete-valid-positive' and positive_fixture and
                                     positive.get('profile') == profile.get('document_identifier') and positive.get('complete') is True)
                reused_positive = (kind != 'complete-valid-positive' and all(positive.get(k) for k in ('documentSha256', 'stylesheetSha256', 'activePattern', 'firedRuleContext')))
                special_positive = positive_fixture and kind in ('source-and-runtime-context-conflict', 'cvd-separate-classification-locations')
                if not digest(positive_hash) or not (complete_positive or reused_positive or special_positive):
                    fail('Invalid positive replay evidence')
                negative_fixture = next((f for f in fixtures if f.get('expected') == 'negative' and f.get('sha256') == negative_hash), None)
                if not digest(negative_hash) or not negative_fixture or not ((negative.get('rule') == rule.get('id') and severity == negative_fixture.get('expected_severity')) or negative.get('kind') == 'cvd-separate-classification-locations'):
                    fail('Invalid negative replay evidence')
                complete_pair = (complete_positive and negative.get('kind') == 'complete-rule-diagnostic' and
                                 negative.get('profile') == profile.get('document_identifier') and negative.get('complete') is True and
                                 negative.get('rule') == rule.get('id') and severity == negative_fixture.get('expected_severity'))
                if (status == 'verified') != bool(complete_pair):
                    fail('Replay evidence does not support status')
                if status == 'replay_matched':
                    if marked:
                        fail('Replay matched rule claims fixture verification')
                    continue
            else:
                fail('Unsupported native replay scope')
            if not digest(positive_hash) or not digest(negative_hash):
                fail('Invalid native replay fixture hash')
            pos = [f for f in marked if f.get('expected') == 'positive' and f.get('sha256') == positive_hash]
            neg = [f for f in marked if f.get('expected') == 'negative' and f.get('sha256') == negative_hash and f.get('expected_severity') == severity]
            if not pos or not neg or len(marked) != len(pos) + len(neg):
                fail('Native replay fixture mismatch')
    if any(data.get('status_counts', {}).get(status) != counts[status] for status in STATUSES):
        fail('Inventory count mismatch')


def main():
    if len(sys.argv) != 4:
        raise SystemExit('Usage: verify-conformance-matrix.py FILE RUN_ID COMMIT')
    try:
        verify(json.loads(Path(sys.argv[1]).read_text()), sys.argv[2], sys.argv[3])
    except ValueError as exc:
        raise SystemExit(str(exc)) from exc
    print('Conformance inventory identity and status claims verified')


if __name__ == '__main__':
    main()
