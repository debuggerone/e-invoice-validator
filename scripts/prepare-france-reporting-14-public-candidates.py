#!/usr/bin/env python3
"""Prepare pinned public Peppol code-list snapshots as non-exhaustive 1.4 candidates, offline."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
ARCHIVE_HASH = '8728ce11486d4aa6db24c6fd653ba0c655f0fc47f8d6f69b065f2922cc595467'
COMMIT = '35f81dfd97a01043af84e4c546686fd6ff824877'
BASE = 'https://raw.githubusercontent.com/OpenPEPPOL/peppol-bis-invoice-3/' + COMMIT + '/structure/codelist/'
SOURCES = {
    'currency': ('ISO4217_2015.xml', 'c349388cb3c474d13db4fd6ec6c8e44dd6d8d366c7664790a0f5a4a679bb392d', 178),
    'country': ('ISO3166-1_Alpha2.xml', 'c4f2f980f5e143894e76ab9f6412b4780fb5b313ca66cfa955967acf73135603', 251),
    'unit': ('UNECERec20-11e.xml', '4a15a2b6312819fecdda6610796586fcfc81d4909497e4b7600bdf050accbf94', 2162),
}
NS = '{urn:fdc:difi.no:2017:vefa:structure:CodeList-1}'


def read_pinned(path, digest, maximum):
    if path.is_symlink() or not path.is_file() or path.stat().st_size > maximum:
        raise ValueError('Missing, linked or oversized input')
    data = path.read_bytes()
    if len(data) > maximum or hashlib.sha256(data).hexdigest() != digest:
        raise ValueError('Input identity mismatch')
    return data


def unique_object(pairs):
    result = {}
    for key, value in pairs:
        if key in result: raise ValueError('Duplicate descriptor property')
        result[key] = value
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('source_directory', type=Path, help='Local directory containing the three pinned XML snapshots')
    parser.add_argument('output', type=Path, help='New candidate descriptor below project-local var/')
    parser.add_argument('--compare-annex', type=Path, help='Optional local 1.4 annex candidate descriptor')
    parser.add_argument('--annex-sha256', help='Independently protected SHA-256 of that descriptor')
    args = parser.parse_args()
    var = (ROOT / 'var').resolve()
    output = args.output.resolve()
    if not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Output must be a new file below project-local var/')
    if (args.compare_annex is None) != (args.annex_sha256 is None):
        raise ValueError('Annex comparison requires both path and SHA-256')
    lists = {}
    for name, (filename, digest, expected_count) in SOURCES.items():
        data = read_pinned(args.source_directory / filename, digest, 1_000_000)
        if b'<!DOCTYPE' in data.upper() or b'<!ENTITY' in data.upper():
            raise ValueError('DTD and entity declarations are prohibited')
        root = ET.fromstring(data)
        if root.tag != NS + 'CodeList': raise ValueError('Unexpected public code-list root')
        values = []
        for entry in root.findall(NS + 'Code'):
            ids = entry.findall(NS + 'Id')
            if len(ids) != 1 or ids[0].text is None or list(ids[0]) or ids[0].attrib:
                raise ValueError('Ambiguous public code identifier')
            code = ids[0].text.strip()
            if not re.fullmatch(r'[A-Za-z0-9][A-Za-z0-9._/+:-]{0,127}', code):
                raise ValueError('Unexpected public code identifier')
            values.append(code)
        if len(values) != expected_count or len(set(values)) != expected_count:
            raise ValueError('Unexpected or duplicate public code inventory')
        # A pinned release proves its bytes, not currency, completeness, or redistribution rights.
        lists[name] = {'source': BASE + filename, 'values': sorted(values), 'complete': False}
    if args.compare_annex is not None:
        if not re.fullmatch(r'[A-Fa-f0-9]{64}', args.annex_sha256): raise ValueError('Invalid annex descriptor SHA-256')
        raw = read_pinned(args.compare_annex, args.annex_sha256.lower(), 16_000_000)
        candidate = json.loads(raw, object_pairs_hook=unique_object)
        if not isinstance(candidate, dict) or candidate.get('schemaVersion') != 1 or candidate.get('standard') != 'afnor-xp-z12-012' or candidate.get('version') != '1.4' or candidate.get('sourceArchiveSha256') != ARCHIVE_HASH:
            raise ValueError('Annex descriptor is not bound to the pinned 1.4 archive')
        annex_lists = candidate.get('lists')
        if not isinstance(annex_lists, dict): raise ValueError('Invalid annex lists')
        for name, entry in lists.items():
            other = annex_lists.get(name)
            if not isinstance(other, dict) or not isinstance(other.get('values'), list) or not all(isinstance(v, str) for v in other['values']):
                raise ValueError('Missing or invalid annex candidate list')
            left, right = set(entry['values']), set(other['values'])
            print(f'{name}: public={len(left)} annex={len(right)} only-public={len(left - right)} only-annex={len(right - left)}')
    descriptor = {'schemaVersion': 1, 'standard': 'afnor-xp-z12-012', 'version': '1.4',
                  'sourceArchiveSha256': ARCHIVE_HASH, 'lists': lists}
    raw = (json.dumps(descriptor, ensure_ascii=False, indent=2) + '\n').encode('utf-8')
    output.parent.mkdir(parents=True, exist_ok=True)
    with output.open('xb') as stream: stream.write(raw)
    print('Prepared non-exhaustive public snapshots. Independently protect descriptor SHA-256:', hashlib.sha256(raw).hexdigest())
    print('No list is marked complete; no code-list data are downloaded or uploaded.')


if __name__ == '__main__':
    main()
