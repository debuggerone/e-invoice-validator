#!/usr/bin/env python3
"""Run available official UBL rule-scoped examples for changed Peppol rules."""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path
import re
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
spec = importlib.util.spec_from_file_location('monitor', ROOT / 'scripts/monitor-rule-upstreams.py')
monitor = importlib.util.module_from_spec(spec)
spec.loader.exec_module(monitor)
V = '{http://difi.no/xsd/vefa/validator/1.0}'
SVRL = '{http://purl.oclc.org/dsdl/svrl}'
REPO = 'OpenPEPPOL/peppol-bis-invoice-3'


def matching_fixtures(rule, paths):
    # Match the full ID, allowing prefixes such as UBL-IN_ and numeric fixture
    # suffixes, but do not confuse R01 with R010.
    pattern = re.compile(r'(?<![A-Za-z0-9])' + re.escape(rule) + r'(?![A-Za-z0-9])', re.IGNORECASE)
    return [path for path in paths if pattern.search(Path(path).stem)]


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
    result = {'candidate': peppol['latest'], 'candidate_commit': peppol['candidate_commit'],
              'status': 'not_run', 'evidence_scope': 'partial', 'sources': [], 'fixtures': [], 'cases': [],
              'coverage': {'changed_or_added_rule_ids': changed_ids, 'tested_rule_ids': [],
                           'uncovered_rule_ids': changed_ids, 'missing_fixture_rule_ids': [],
                           'unsupported_fixture_rule_ids': [], 'codelists_tested': False,
                           'full_invoice_xsd': False, 'independent_engine_parity': False},
              'limitations': 'Official UBL Schematron snippet tests only; success does not prove context firing. Full invoice, XSD and independent engine parity remain pending.'}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    try:
        if not changed_ids:
            result['status'] = 'no_changed_rules'
            return
        commit = peppol['candidate_commit']
        tree = json.loads(monitor.fetch(f'{monitor.GITHUB_API}/repos/{REPO}/git/trees/{commit}?recursive=1', api=True))
        if tree.get('truncated'): raise ValueError('Incomplete candidate tree')
        blobs = {x['path']: x['sha'] for x in tree['tree'] if x['type'] == 'blob'}
        paths = sorted(path for path in blobs if path.startswith('rules/unit-UBL') and path.endswith('.xml'))
        work = args.output.parent / 'peppol-candidate'
        work.mkdir(parents=True, exist_ok=True)
        compiler = args.compiler / 'trunk/schematron/code'
        compiled = {}
        rules_by_source = {}
        for source in differences:
            ids = set(source['added']) | set(source['changed'])
            rules_by_source[source['path']] = ids
            if not ids: continue
            data = monitor.fetch(source['candidate_url'])
            monitor.verify_git_blob(data, source['candidate_git_blob'])
            if hashlib.sha256(data).hexdigest() != source['candidate_sha256']:
                raise ValueError('Candidate source SHA-256 mismatch')
            current = work / Path(source['path']).name
            current.write_bytes(data)
            for stage in ('iso_dsdl_include', 'iso_abstract_expand', 'iso_svrl_for_xslt2'):
                output = work / (Path(source['path']).stem + '-' + stage + '.xml')
                subprocess.run(['java', '-cp', str(args.saxon), 'net.sf.saxon.Transform', '-s:' + str(current),
                                '-xsl:' + str(compiler / (stage + '.xsl')), '-o:' + str(output)], check=True)
                current = output
            compiled[source['path']] = current
            result['sources'].append({'path': source['path'], 'sha256': source['candidate_sha256'],
                                      'git_blob': source['candidate_git_blob'], 'compiled_sha256': hashlib.sha256(current.read_bytes()).hexdigest()})
        selected = {path for rule in changed_ids for path in matching_fixtures(rule, paths)}
        fixture_cache = {}
        for path in sorted(selected):
            payload = monitor.fetch(f'https://raw.githubusercontent.com/{REPO}/{commit}/{path}')
            monitor.verify_git_blob(payload, blobs[path])
            if b'<!DOCTYPE' in payload.upper(): raise ValueError('DTD in candidate fixture')
            fixture_cache[path] = ET.fromstring(payload)
            result['fixtures'].append({'path': path, 'git_blob': blobs[path], 'sha256': hashlib.sha256(payload).hexdigest()})
        coverage = result['coverage']
        for rule in changed_ids:
            fixtures = matching_fixtures(rule, sorted(selected))
            if not fixtures:
                coverage['missing_fixture_rule_ids'].append(rule)
                continue
            before = len(result['cases'])
            source_paths = [path for path, ids in rules_by_source.items() if rule in ids]
            for path in fixtures:
                for index, case in enumerate(fixture_cache[path].findall(V + 'test')):
                    assertion = case.find(V + 'assert')
                    if assertion is None: continue
                    expected = [(child.tag.removeprefix(V), (child.text or '').strip()) for child in assertion if (child.text or '').strip() == rule]
                    documents = [child for child in case if child.tag != V + 'assert']
                    if len(expected) != 1 or len(documents) != 1 or expected[0][0] not in ('success', 'warning', 'error'):
                        continue
                    for source_path in source_paths:
                        key = hashlib.sha256((source_path + path + str(index)).encode()).hexdigest()
                        invoice = work / (key + '.xml')
                        invoice.write_bytes(ET.tostring(documents[0], encoding='utf-8', xml_declaration=True))
                        svrl = work / (key + '-svrl.xml')
                        subprocess.run(['java', '-cp', str(args.saxon), 'net.sf.saxon.Transform', '-s:' + str(invoice),
                                        '-xsl:' + str(compiled[source_path]), '-o:' + str(svrl)], check=True)
                        failures = [node for node in ET.parse(svrl).iter(SVRL + 'failed-assert') if node.get('id') == rule]
                        outcome = expected[0][0]
                        passed = not failures if outcome == 'success' else any(node.get('flag') == outcome or (outcome == 'error' and node.get('flag') == 'fatal') for node in failures)
                        result['cases'].append({'rule': rule, 'source': source_path, 'fixture': path, 'index': index,
                                                'input_sha256': hashlib.sha256(invoice.read_bytes()).hexdigest(),
                                                'expected': outcome, 'observed_flags': [x.get('flag') for x in failures], 'passed': passed})
            if len(result['cases']) == before:
                coverage['unsupported_fixture_rule_ids'].append(rule)
            else:
                coverage['tested_rule_ids'].append(rule)
        coverage['uncovered_rule_ids'] = sorted(set(changed_ids) - set(coverage['tested_rule_ids']))
        result['status'] = ('no_supported_examples' if not result['cases'] else
                            'partial_pass' if all(c['passed'] for c in result['cases']) else 'failed')
        if result['status'] == 'failed': raise ValueError('Candidate regression failed')
    except Exception as error:
        result['status'] = 'failed'
        result['error'] = str(error)
        raise
    finally:
        args.output.write_text(json.dumps(result, indent=2) + '\n')


if __name__ == '__main__': main()
