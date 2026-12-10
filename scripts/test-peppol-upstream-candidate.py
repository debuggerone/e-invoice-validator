#!/usr/bin/env python3
"""Compile and execute official Peppol 3.1.0 R058 examples for review evidence."""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('monitor', ROOT / 'scripts/monitor-rule-upstreams.py')
monitor = importlib.util.module_from_spec(spec)
spec.loader.exec_module(monitor)
V = '{http://difi.no/xsd/vefa/validator/1.0}'
SVRL = '{http://purl.oclc.org/dsdl/svrl}'
RULE = 'PEPPOL-COMMON-R058'


def main():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--proposal', type=Path, required=True)
    p.add_argument('--compiler', type=Path, required=True)
    p.add_argument('--saxon', type=Path, required=True)
    p.add_argument('--output', type=Path, required=True)
    args = p.parse_args()
    peppol = next(x for x in json.loads(args.proposal.read_text())['sources'] if x['family'] == 'peppol')
    differences = peppol['schematron_diffs']
    changed_ids = sorted({rule for item in differences for category in ('added', 'changed') for rule in item[category]})
    result = {'candidate': peppol['latest'], 'candidate_commit': peppol['candidate_commit'], 'rule': RULE,
              'status': 'not_run', 'evidence_scope': 'partial',
              'coverage': {'changed_or_added_rule_ids': changed_ids, 'tested_rule_ids': [],
                           'uncovered_rule_ids': changed_ids, 'codelists_tested': False,
                           'full_invoice_xsd': False, 'independent_engine_parity': False},
              'limitations': 'Official Schematron snippet tests only; full invoice, XSD and independent engine parity remain pending.', 'cases': []}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    try:
        if peppol['latest'] != '3.1.0':
            result['status'] = 'needs_candidate_specific_tests'
            return
        source = next(x for x in peppol['schematron_diffs'] if x['path'] == 'rules/sch/PEPPOL-EN16931-UBL.sch')
        if RULE not in source['added']:
            raise ValueError('Expected added candidate rule is absent')
        data = monitor.fetch(source['candidate_url'])
        monitor.verify_git_blob(data, source['candidate_git_blob'])
        if hashlib.sha256(data).hexdigest() != source['candidate_sha256']:
            raise ValueError('Candidate source SHA-256 mismatch')
        commit = peppol['candidate_commit']
        repo = 'OpenPEPPOL/peppol-bis-invoice-3'
        tree = json.loads(monitor.fetch(f'{monitor.GITHUB_API}/repos/{repo}/git/trees/{commit}?recursive=1', api=True))
        if tree.get('truncated'): raise ValueError('Incomplete candidate tree')
        fixture_path = 'rules/unit-UBL-PEPPOL/PEPPOL-COMMON-R058.xml'
        fixture_blob = next(x['sha'] for x in tree['tree'] if x['path'] == fixture_path and x['type'] == 'blob')
        fixture = monitor.fetch(f'https://raw.githubusercontent.com/{repo}/{commit}/{fixture_path}')
        monitor.verify_git_blob(fixture, fixture_blob)
        result.update(source_sha256=source['candidate_sha256'], fixture_path=fixture_path,
                      fixture_sha256=hashlib.sha256(fixture).hexdigest(), fixture_git_blob=fixture_blob)
        work = args.output.parent / 'peppol-candidate-r058'
        work.mkdir(parents=True, exist_ok=True)
        source_path = work / 'rules.sch'
        source_path.write_bytes(data)
        compiler = args.compiler / 'trunk/schematron/code'
        current = source_path
        for stage in ('iso_dsdl_include', 'iso_abstract_expand', 'iso_svrl_for_xslt2'):
            output = work / (stage + '.xml')
            subprocess.run(['java', '-cp', str(args.saxon), 'net.sf.saxon.Transform', '-s:' + str(current),
                            '-xsl:' + str(compiler / (stage + '.xsl')), '-o:' + str(output)], check=True)
            current = output
        result['compiled_sha256'] = hashlib.sha256(current.read_bytes()).hexdigest()
        for index, case in enumerate(ET.fromstring(fixture).findall(V + 'test')):
            assertion = case.find(V + 'assert')
            expected = [(child.tag.removeprefix(V), (child.text or '').strip()) for child in assertion if (child.text or '').strip() == RULE]
            documents = [child for child in case if child.tag != V + 'assert']
            if len(expected) != 1 or len(documents) != 1 or expected[0][0] not in ('success', 'warning', 'error'):
                raise ValueError('Unsupported upstream test case')
            invoice = work / f'case-{index}.xml'
            invoice.write_bytes(ET.tostring(documents[0], encoding='utf-8', xml_declaration=True))
            svrl = work / f'case-{index}-svrl.xml'
            subprocess.run(['java', '-cp', str(args.saxon), 'net.sf.saxon.Transform', '-s:' + str(invoice),
                            '-xsl:' + str(current), '-o:' + str(svrl)], check=True)
            failures = [node for node in ET.parse(svrl).iter(SVRL + 'failed-assert') if node.get('id') == RULE]
            outcome = expected[0][0]
            passed = not failures if outcome == 'success' else any(node.get('flag') == outcome or (outcome == 'error' and node.get('flag') == 'fatal') for node in failures)
            result['cases'].append({'index': index, 'input_sha256': hashlib.sha256(invoice.read_bytes()).hexdigest(),
                                    'expected': outcome, 'observed_flags': [x.get('flag') for x in failures], 'passed': passed})
        if not result['cases'] or not any(c['expected'] == 'success' for c in result['cases']) or not any(c['expected'] != 'success' for c in result['cases']):
            raise ValueError('Candidate test requires positive and negative examples')
        result['status'] = 'partial_pass' if all(c['passed'] for c in result['cases']) else 'failed'
        if result['status'] == 'failed': raise ValueError('Candidate regression failed')
        result['coverage']['tested_rule_ids'] = [RULE]
        result['coverage']['uncovered_rule_ids'] = [rule for rule in changed_ids if rule != RULE]
    except Exception as error:
        result['status'] = 'failed'
        result['error'] = str(error)
        raise
    finally:
        args.output.write_text(json.dumps(result, indent=2) + '\n')


if __name__ == '__main__': main()
