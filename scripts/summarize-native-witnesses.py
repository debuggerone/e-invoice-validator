#!/usr/bin/env python3
"""Reconcile discovery observations with an inventory without claiming conformance.

A native observation is not a targeted positive/negative rule proof or an
independent reference comparison. Keep every unmatched inventory row visible.
"""
import argparse
import csv
import json
from pathlib import Path


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--inventory',type=Path,required=True)
    parser.add_argument('--results',type=Path,required=True)
    parser.add_argument('--output',type=Path,required=True)
    args=parser.parse_args()
    with args.inventory.open(newline='',encoding='utf-8') as stream:
        inventory=list(csv.DictReader(stream))
    required={'standard','version','profile','syntax','source','sha256','rule_id','ci_coverage'}
    if not inventory or not required.issubset(inventory[0]): raise ValueError('Missing inventory columns or rows')
    groups=[]
    for path in sorted(args.results.glob('*/manifest.json')):
        data=json.loads(path.read_text(encoding='utf-8'))
        if data.get('status')!='native-discovery-candidates': continue
        by_profile={}
        for case in data.get('cases',[]):
            profile=case['packageProfile']
            syntax=case['syntax']
            key=(profile,syntax)
            observed=by_profile.setdefault(key,set())
            for finding in case['diagnostics']:
                observed.add((Path(finding['source']).name,finding['sha256'].lower(),finding['rule']))
        for (profile,syntax), observed in sorted(by_profile.items()):
            standard=data['standard']
            # The CEN inventory has one UBL ruleset row set, while invoice and
            # credit note are separate registries. Report them separately.
            inventory_profile=('cii' if syntax=='CrossIndustryInvoice' else 'ubl') if standard.lower()=='en16931' else profile
            rows=[row for row in inventory if row['standard'].lower()==standard.lower() and row['version']==data['version'] and row['profile']==inventory_profile]
            matches=[]
            missing=[]
            for row in rows:
                key=(Path(row['source']).name,row['sha256'].lower(),row['rule_id'])
                (matches if key in observed else missing).append(row)
            groups.append({'discovery':str(path),'profile':profile,'syntax':syntax,
                           'observedCandidates':matches,'withoutObservedCandidate':missing,
                           'inventoryRows':len(rows),'unmatchedObserved':sorted([list(x) for x in observed if not any((Path(r['source']).name,r['sha256'].lower(),r['rule_id'])==x for r in rows)])})
    output={'status':'provisional-observations','groups':groups,
            'limitations':['Discovery may stop at its mutation budget.',
                           'Unmatched inventory rows remain unresolved, not proven unreachable.',
                           'Observed diagnostics do not establish positive-path coverage or independent reference parity.',
                           'Profiles without a valid baseline or any observation have no group and remain unresolved.']}
    args.output.parent.mkdir(parents=True,exist_ok=True)
    args.output.write_text(json.dumps(output,indent=2,ensure_ascii=False)+'\n',encoding='utf-8')


if __name__=='__main__': main()
