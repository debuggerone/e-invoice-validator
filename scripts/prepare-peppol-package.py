#!/usr/bin/env python3
"""Create a local Peppol BIS Billing package from pinned CI inputs.

Input Schematron sources must have passed fetch-peppol-rules.py verification;
XSLT must be generated from those sources with the pinned compiler. UBL XSDs
come from the previously hash-verified KoSIT archive. Generated XSLT hashes
are local build fingerprints, not independent signatures of compiler output.
"""
import argparse
import os
import hashlib
import json
import re
from pathlib import Path
import shutil
import xml.etree.ElementTree as ET

VERSION=os.environ.get('PEPPOL_RULE_VERSION','3.0.22')
if VERSION not in ('3.0.22','3.1.0'): raise ValueError('Unsupported Peppol version')
SHARED=Path(__file__).resolve().parents[1]/('resources/peppol-3.1.0' if VERSION=='3.1.0' else 'resources/validation-rules/resources/validation-rules/peppol/3.0.22')


def main():
    parser=argparse.ArgumentParser(description=__doc__)
    parser.add_argument('extracted',type=Path)
    parser.add_argument('compiled_rules',type=Path)
    parser.add_argument('output',type=Path)
    parser.add_argument('--codelists',type=Path,required=True)
    parser.add_argument('--cen-source',type=Path,required=True)
    args=parser.parse_args()
    contract=json.loads((SHARED/'profile-contract.json').read_text(encoding='utf-8'))
    source_lock=json.loads((SHARED/'source-lock.json').read_text(encoding='utf-8'))
    if contract['contractVersion']!=1 or contract['standard']!='peppol' or contract['version']!=VERSION:
        raise ValueError('Unsupported shared Peppol contract')
    PEPPOL=source_lock['source']
    KOSIT=contract['provenance']['kositRelease']
    root=args.output.resolve()
    if root.exists(): raise ValueError('Output must not already exist')
    xsd=args.extracted.resolve()/'xrechnung-3.0.2-validator-configuration-2026-08-31/resources/ubl/2.1/xsd'
    rules=args.compiled_rules.resolve()
    if not xsd.is_dir(): raise FileNotFoundError('Missing verified UBL schemas')
    names=('CEN-EN16931-UBL.sch','PEPPOL-EN16931-UBL.sch','CEN-EN16931-UBL.xslt','PEPPOL-EN16931-UBL.xslt')
    if any(not (rules/name).is_file() for name in names): raise FileNotFoundError('Missing pinned Peppol sources or compiled rules')
    for entry in source_lock['files']:
        name=Path(entry['path']).name
        size,expected,expected_sha256=entry['size'],entry['gitBlobSha1'],entry['sha256']
        raw=(rules/name).read_bytes()
        if len(raw)!=size or hashlib.sha256(raw).hexdigest()!=expected_sha256 or hashlib.sha1(f'blob {size}\0'.encode()+raw).hexdigest()!=expected:
            raise ValueError('Peppol source does not match pinned Git blob: '+name)
    root.mkdir(parents=True)
    assets={}
    def copy(path,rel,source,license_name):
        if path.is_symlink(): raise ValueError('Linked source file is not supported')
        dst=root/rel
        dst.parent.mkdir(parents=True,exist_ok=True)
        shutil.copyfile(path,dst)
        assets[rel]=dict(path=rel,sha256=hashlib.sha256(dst.read_bytes()).hexdigest(),source=source,license=license_name,distribution='download')
    for path in sorted(xsd.rglob('*')):
        if path.is_file(): copy(path,(Path('syntax/ubl')/path.relative_to(xsd)).as_posix(),KOSIT,'See KoSIT package notices')
    for name in names: copy(rules/name,'rules/'+name,PEPPOL,'See upstream Peppol rule license')
    lock=json.loads((SHARED/'codelists.lock.json').read_text(encoding='utf-8'))
    codelist_names=[]
    for entry in lock['files']:
        rel=Path(entry['path'])
        if rel.is_absolute() or '..' in rel.parts or not rel.as_posix().startswith('structure/codelist/'):
            raise ValueError('Unsafe code list path')
        path=args.codelists/rel
        data=path.read_bytes()
        if len(data)!=entry['size'] or hashlib.sha256(data).hexdigest()!=entry['sha256']:
            raise ValueError('Code list checksum mismatch: '+str(rel))
        copy(path,rel.as_posix(),entry['url'],lock['license'])
        codelist_names.append(rel.as_posix())
    # BR-CL-08 embeds its UNCL4451 acceptance subset directly in the pinned
    # Schematron. Generate a local diagnostic asset; do not redistribute it.
    sch='{http://purl.oclc.org/dsdl/schematron}'
    rule_nodes=[node for node in ET.parse(rules/'CEN-EN16931-UBL.sch').getroot().iter(sch+'assert') if node.get('id')=='BR-CL-08']
    if len(rule_nodes)!=1:
        raise ValueError('Missing or ambiguous BR-CL-08 source')
    expression=rule_nodes[0].get('test','')
    match=re.search(r"contains\(\s*' ([A-Z0-9 ]+) '\s*,\s*substring-before",expression)
    if match is None:
        raise ValueError('Unsupported BR-CL-08 code list expression')
    codes=match.group(1).split()
    if not codes or len(codes)!=len(set(codes)) or any(not re.fullmatch(r'[A-Z0-9]{3}',code) for code in codes):
        raise ValueError('Malformed BR-CL-08 code list')
    derived='structure/codelist/UNCL4451-BR-CL-08-derived.txt'
    derived_path=root/derived
    derived_path.parent.mkdir(parents=True,exist_ok=True)
    derived_path.write_text('\n'.join(codes)+'\n',encoding='utf-8')
    assets[derived]=dict(path=derived,sha256=hashlib.sha256(derived_path.read_bytes()).hexdigest(),source=PEPPOL,license='Derived from pinned Peppol rule; see upstream terms',distribution='download')
    codelist_names.append(derived)
    cen_lock=json.loads((Path(__file__).resolve().parents[1]/'resources/en16931-uncl4451-source.lock.json').read_text(encoding='utf-8'))
    for entry in cen_lock['files']:
        candidate=args.cen_source/entry['name']
        raw=candidate.read_bytes()
        if len(raw)!=entry['size'] or hashlib.sha256(raw).hexdigest()!=entry['sha256']:
            raise ValueError('CEN source checksum mismatch: '+entry['name'])
        copy(candidate,'cen-provenance/'+entry['name'],entry['url'],'EUPL-1.2')
    cen_file=args.cen_source/'EN16931-UBL-validation-preprocessed.sch'
    cen_nodes=[node for node in ET.parse(cen_file).getroot().iter(sch+'assert') if node.get('id')=='BR-CL-08']
    if len(cen_nodes)!=1: raise ValueError('Missing or ambiguous CEN BR-CL-08 source')
    cen_match=re.search(r"contains\(\s*' ([A-Z0-9 ]+) '\s*,\s*substring-before",cen_nodes[0].get('test',''))
    if cen_match is None: raise ValueError('Unsupported CEN BR-CL-08 code list expression')
    cen_codes=cen_match.group(1).split()
    if not cen_codes or len(cen_codes)!=len(set(cen_codes)) or any(not re.fullmatch(r'[A-Z0-9]{3}',code) for code in cen_codes):
        raise ValueError('Malformed CEN BR-CL-08 code list')
    cen_derived='cen-provenance/UNCL4451-BR-CL-08-derived.txt'
    (root/cen_derived).write_text('\n'.join(cen_codes)+'\n',encoding='utf-8')
    cen_source=cen_lock['files'][0]['url']
    assets[cen_derived]=dict(path=cen_derived,sha256=hashlib.sha256((root/cen_derived).read_bytes()).hexdigest(),source=cen_source,license='EUPL-1.2; retain cen-provenance/LICENSE.txt',distribution='download')
    comparison=dict(peppolSource='rules/CEN-EN16931-UBL.sch',cenSource='cen-provenance/EN16931-UBL-validation-preprocessed.sch',
                    peppolOnly=sorted(set(codes)-set(cen_codes)),cenOnly=sorted(set(cen_codes)-set(codes)))
    (root/'cen-provenance/UNCL4451-source-comparison.json').write_text(json.dumps(comparison,indent=2)+'\n',encoding='utf-8')
    mapping_file=Path(__file__).resolve().parents[1]/'resources/peppol-codelist-rule-map.json'
    mapping=json.loads(mapping_file.read_text(encoding='utf-8'))
    source_rules={node.get('id') for node in ET.parse(rules/'CEN-EN16931-UBL.sch').getroot().iter(sch+'assert')}
    for entry in mapping['mappings']:
        if entry['list'] not in codelist_names or any(rule not in source_rules for rule in entry['rules']):
            raise ValueError('Code list mapping references unknown asset or rule')
    (root/'codelist-rule-map.json').write_text(json.dumps(mapping,indent=2)+'\n',encoding='utf-8')
    def key(path):
        if path not in assets: raise ValueError('Shared contract references missing asset: '+path)
        return 'a'+hashlib.sha256(path.encode('utf-8')).hexdigest()
    keyed_assets={key(path):asset for path,asset in assets.items()}
    profiles={}
    for name,profile in contract['profiles'].items():
        schema=profile['schema']
        schema_step=dict(id='xsd',type='xsd',artifact=key(schema),dependencies=[key(path) for path in assets if path.startswith(contract['schemaDependencyPrefix']) and path!=schema],preloadedSchemas=[key(path) for path in contract['preloadedSchemas']],trustedInternalDtdSchemas=[key(path) for path in contract['trustedInternalDtdSchemas']],resultFormat='schema-diagnostics',onFailure='stop')
        rule_steps=[dict(id=step['id'],type='xslt',artifact=key(step['artifact']),dependencies=[key(path) for path in codelist_names],resultFormat='svrl',onFailure='continue') for step in contract['ruleSteps']]
        profiles[name]=dict(syntax=profile['syntax'],documentIdentifiers=profile['documentIdentifiers'],processIdentifiers=profile['processIdentifiers'],steps=[schema_step,*rule_steps])
    (root/'manifest.json').write_text(json.dumps(dict(schemaVersion=1,standard=contract['standard'],version=contract['version'],artifacts=keyed_assets,profiles=profiles),indent=2)+'\n',encoding='utf-8')


if __name__=='__main__': main()
