#!/usr/bin/env python3
"""Reconcile a pinned Peppol currency list with its rule and source XML.

This produces source-to-source evidence only; it is not invoice conformance.
"""
import argparse
import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

PROJECT=Path(__file__).resolve().parents[1]
SCH='{http://purl.oclc.org/dsdl/schematron}'
CL='{urn:fdc:difi.no:2017:vefa:structure:CodeList-1}'


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--rules',type=Path,required=True)
    parser.add_argument('--codelists',type=Path,required=True)
    parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args()
    shared=PROJECT/'resources/validation-rules/resources/validation-rules/peppol/3.0.22'
    lock=json.loads((shared/'codelists.lock.json').read_text(encoding='utf-8'))
    candidates=[x for x in lock['files'] if x['path']=='structure/codelist/ISO4217_2015.xml']
    if len(candidates)!=1: raise ValueError('Missing unique pinned currency list')
    source=candidates[0]
    content=(args.codelists/source['path']).read_bytes()
    if len(content)!=source['size'] or hashlib.sha256(content).hexdigest()!=source['sha256']:
        raise ValueError('Currency list does not match pinned bytes')
    xml=ET.fromstring(content)
    if xml.tag!=CL+'CodeList' or xml.findtext(CL+'Identifier')!='ISO4217':
        raise ValueError('Unexpected currency list format')
    ids=[node.text for node in xml.findall(CL+'Code/'+CL+'Id')]
    if not ids or any(not item or not re.fullmatch('[A-Z]{3}',item) for item in ids) or len(ids)!=len(set(ids)):
        raise ValueError('Invalid or duplicate currency codes')
    rule_file=args.rules/'CEN-EN16931-UBL.sch'
    data=rule_file.read_bytes()
    rule_lock=json.loads((shared/'source-lock.json').read_text(encoding='utf-8'))
    pinned=[item for item in rule_lock['files'] if item['path']=='rules/sch/CEN-EN16931-UBL.sch']
    if len(pinned)!=1: raise ValueError('Missing unique pinned CEN rule source')
    expected=pinned[0]
    if len(data)!=expected['size'] or hashlib.sha256(data).hexdigest()!=expected['sha256'] or hashlib.sha1(f'blob {len(data)}\0'.encode()+data).hexdigest()!=expected['gitBlobSha1']:
        raise ValueError('Rule source is not the pinned Peppol blob')
    acceptance_path=PROJECT/'resources/peppol-3.0.22-currency-discrepancy.json'
    acceptance=json.loads(acceptance_path.read_text(encoding='utf-8'))
    if (acceptance['release']!='3.0.22' or rule_lock['version']!=acceptance['release'] or
        acceptance['commit']!=rule_lock['commit'] or acceptance['commit']!=lock['commit'] or
        acceptance['currencyList']!={'path':source['path'],'sha256':source['sha256']} or
        acceptance['ruleSource']!={'path':expected['path'],'sha256':expected['sha256']} or
        acceptance['rules']!=['BR-CL-03','BR-CL-04','BR-CL-05']):
        raise ValueError('Currency discrepancy acceptance does not match both pinned release sources')
    tree=ET.fromstring(data)
    findings={}
    for rule in ('BR-CL-03','BR-CL-04','BR-CL-05'):
        nodes=[node for node in tree.iter(SCH+'assert') if node.get('id')==rule]
        if len(nodes)!=1: raise ValueError('Missing or ambiguous rule '+rule)
        lists=re.findall(r"contains\(\s*' ([A-Z ]+) '\s*,",nodes[0].get('test',''))
        if len(lists)!=1: raise ValueError('Unsupported code list expression '+rule)
        codes=lists[0].split()
        if any(not re.fullmatch('[A-Z]{3}',code) for code in codes) or len(codes)!=len(set(codes)):
            raise ValueError('Invalid rule code list '+rule)
        findings[rule]=set(codes)
    # Materialize the rule's ordered data only in the ignored runtime area.
    # The source rule and upstream XML have both been verified against their pins.
    local_path=PROJECT/'var/generated/peppol-codelists/2026-Q4/ISO4217.txt'
    local_path.parent.mkdir(parents=True,exist_ok=True)
    local_path.write_text('\n'.join(sorted(findings['BR-CL-03']))+'\n',encoding='utf-8')
    local=local_path.read_text(encoding='utf-8').splitlines()
    if any(not re.fullmatch('[A-Z]{3}',code) for code in local) or len(local)!=len(set(local)):
        raise ValueError('Invalid local currency list')
    reference=set(ids)
    comparisons={rule:{'ruleCount':len(codes),'missingFromRule':sorted(reference-codes),'extraInRule':sorted(codes-reference)} for rule,codes in findings.items()}
    expected_difference=acceptance['expectedDifference']
    if expected_difference!={'missingFromRule':['STN'],'extraInRule':['STD']}:
        raise ValueError('The release-specific acceptance must describe only the STN/STD difference')
    local_difference={'missingFromRule':sorted(reference-set(local)),'extraInRule':sorted(set(local)-reference)}
    accepted=(local_difference==expected_difference and all(
        {'missingFromRule':item['missingFromRule'],'extraInRule':item['extraInRule']}==expected_difference
        for item in comparisons.values()))
    report={'source':source,'sourceVersion':xml.findtext(CL+'Version'),
            'sourceCount':len(reference),'localSha256':hashlib.sha256(local_path.read_bytes()).hexdigest(),
            'localCount':len(local),'missingLocally':sorted(reference-set(local)),'extraLocally':sorted(set(local)-reference),
            'rules':comparisons,'localProvenance':'Derived at runtime from the hash-verified BR-CL-03 source; not an independent transcription.',
            'ruleSource':expected,'release':rule_lock['version'],
            'rawValues':{'source':sorted(reference),'local':sorted(local),'rules':{rule:sorted(codes) for rule,codes in findings.items()}},
            'discrepancyAcceptance':{'path':str(acceptance_path.relative_to(PROJECT)),
                                     'sha256':hashlib.sha256(acceptance_path.read_bytes()).hexdigest(),
                                     'expectedDifference':expected_difference,'matchedExactly':accepted},
            'scope':'Code list reconciliation only; does not establish validator execution or conformance.'}
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8')
    if not accepted:
        raise SystemExit('Currency list differs from the exact pinned discrepancy; inspect reconciliation artifact')


if __name__=='__main__': main()
