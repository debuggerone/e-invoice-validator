"""Append a successful validation batch to the static, aggregate-only website history."""
import argparse
import hashlib
from html import escape
import json
from pathlib import Path
import re

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('version')
parser.add_argument('artifacts', type=Path)
parser.add_argument('matrix', type=Path)
args = parser.parse_args()
version = args.version
if not re.fullmatch(r'v\d+\.\d+\.\d+', version):
    raise ValueError('Expected a release version')
source = args.artifacts
destination = Path('website/evidence')
destination.mkdir(exist_ok=True)
digests = {}


def read(path):
    data = path.read_bytes()
    digests[path.relative_to(source).as_posix() if path.is_relative_to(source) else path.name] = hashlib.sha256(data).hexdigest()
    return json.loads(data)


run = read(source / 'run.json')
matrix = read(args.matrix)
if (run['name'] != 'Validation batch' or run['conclusion'] != 'success' or run['headSha'] != matrix['commit'] or
        str(run['databaseId']) != str(matrix['ci_run']) or not run['jobs'] or
        run['url'] != 'https://github.com/debuggerone/e-invoice-validator/actions/runs/' + str(run['databaseId'])):
    raise ValueError('Expected matching successful run and matrix')
cen = read(source / 'cen/comparison.json')
kosit = read(source / 'kosit-reference-comparison/comparison.json')
if not kosit or not cen['caseCount'] or cen['executionErrors'] or any('error' in row for row in kosit):
    raise ValueError('Incomplete reference evaluation')
evidence = dict(version=version, commit=run['headSha'], run=run['url'],
                jobs=[dict(name=j['name'], result=j['conclusion']) for j in run['jobs']],
                rules=matrix['status_counts'], profiles=len(matrix['profiles']), sources=digests,
                references={'CEN ' + cen['release']: [cen['caseCount'], cen['mismatchCount']],
                            'KoSIT 1.6.3': [len(kosit), sum(not row['match'] for row in kosit)]},
                versions={}, performance=[], external=[])
for standard in sorted({p['standard'] for p in matrix['profiles']}):
    replay = source / f'native-rule-witnesses-{standard}/corpus-replay.json'
    if replay.is_file():
        value = read(replay).get('version')
    elif version == 'v1.1.0' and run['databaseId'] == 49723286905:
        value = dict(en16931='1.3.17', xrechnung='2026-08-31', peppol='3.0.22', zugferd='2.5.2')[standard]
    else:
        value = None
    evidence['versions'][standard] = value
for folder in sorted(source.glob('performance-native-raw-*')):
    for workers in (1, 4):
        comparison = read(folder / f'comparison-{workers}.json')
        raw = read(folder / f'candidate-{workers}.json')
        if not comparison['diagnosticParity'] or not comparison['comparisonEligible'] or comparison['regressions']:
            raise ValueError('Ineligible performance data')
        evidence['performance'].append(dict(platform=raw['os'], framework=raw['framework'], workers=workers,
            count=len(raw['samples']), baselineCommit=comparison['baselineCommit'],
            baseline=comparison['baseline'], candidate=comparison['candidate']))
for path in sorted(source.glob('performance-external-*/external-performance.json')):
    raw = read(path)
    evidence['external'].append(dict(engine=raw['engine'], mode=raw['mode'], platform=raw['os'],
        samples=len(raw['samples']), agreements=sum(r['decisionMatches'] is True for r in raw['samples']),
        unavailable=sum(r['decisionMatches'] is None for r in raw['samples'])))
if len(evidence['performance']) != 4:
    raise ValueError('Missing paired platform observations')
target = destination / (version + '.json')
if target.exists():
    raise ValueError('Existing evidence is immutable')
target.write_text(json.dumps(evidence, indent=2, sort_keys=True) + '\n')
