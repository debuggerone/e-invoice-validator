#!/usr/bin/env python3
"""Build a local Self-Billing package from pinned official sources."""
import argparse
import hashlib
import importlib.util
import json
from pathlib import Path, PurePosixPath
import subprocess
import tempfile
import urllib.parse
import urllib.request

ROOT = Path(__file__).resolve().parents[1]

spec = importlib.util.spec_from_file_location('pint', ROOT / 'scripts/prepare-pint-package.py')
pint = importlib.util.module_from_spec(spec)
spec.loader.exec_module(pint)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('ubl_archive', type=Path)
    parser.add_argument('compiler_checkout', type=Path)
    parser.add_argument('saxon_jar', type=Path)
    parser.add_argument('output', type=Path)
    parser.add_argument('--edition', choices=('3.0.2', '3.1.0'), default='3.0.2')
    args = parser.parse_args()
    lock = json.loads((ROOT / f'resources/peppol-self-billing-{args.edition}/sources.json').read_text())
    if lock['version'] != args.edition:
        raise ValueError('Self-Billing lock edition mismatch')
    output = args.output.resolve()
    var = (ROOT / 'var').resolve()
    if not output.is_relative_to(var) or output == var or output.exists():
        raise ValueError('Output must be a new directory below project-local var/')
    compiler = args.compiler_checkout.resolve()
    if subprocess.check_output(['git', '-C', str(compiler), 'rev-parse', 'HEAD'], text=True).strip() != lock['compilerCommit'] or subprocess.check_output(['git', '-C', str(compiler), 'status', '--porcelain', '--untracked-files=all'], text=True).strip():
        raise ValueError('Compiler checkout is not clean at the pinned commit')
    saxon = args.saxon_jar.resolve()
    if hashlib.sha256(saxon.read_bytes()).hexdigest() != lock['saxonSha256']:
        raise ValueError('Saxon checksum mismatch')
    output.parent.mkdir(parents=True, exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='.self-billing-', dir=output.parent) as temporary:
        tmp = Path(temporary)
        root = tmp / 'bundle'
        root.mkdir()
        assets = {}
        def put(rel, data, source, license_name):
            path = root / rel
            path.parent.mkdir(parents=True, exist_ok=True)
            path.write_bytes(data)
            key = 'a' + hashlib.sha256(rel.encode()).hexdigest()
            assets[key] = {'path': rel, 'sha256': hashlib.sha256(data).hexdigest(), 'source': source, 'license': license_name, 'distribution': 'download'}
            return key
        with pint.verified_archive(args.ubl_archive, lock['ublSha256']) as archive:
            prefix = 'resources/ubl/2.1/xsd/'
            names = sorted(item.filename for item in archive.infolist() if item.filename.startswith(prefix) and item.filename.endswith('.xsd'))
            if not names or len(names) > 200:
                raise ValueError('Unexpected UBL schema inventory')
            for name in names:
                rel = PurePosixPath(name[len(prefix):])
                if rel.is_absolute() or '..' in rel.parts or any(':' in part or '\\' in part for part in rel.parts):
                    raise ValueError('Unsafe schema path')
                put('syntax/ubl/' + rel.as_posix(), pint.member(archive, name), lock['ublArchive'], 'See upstream KoSIT and UBL terms')
        for item in lock['files']:
            with urllib.request.urlopen(item['url'], timeout=60) as response:
                if urllib.parse.urlsplit(response.geturl()).scheme != 'https':
                    raise ValueError('Rule source redirected outside HTTPS')
                data = response.read(item['size'] + 1)
            if len(data) != item['size'] or hashlib.sha256(data).hexdigest() != item['sha256']:
                raise ValueError('Rule source checksum mismatch: ' + item['name'])
            source = tmp / item['name']
            source.write_bytes(data)
            put('rules/' + item['name'], data, item['url'], item.get('notice', 'See upstream Peppol and CEN terms'))
            for stage in ('iso_dsdl_include', 'iso_abstract_expand', 'iso_svrl_for_xslt2'):
                target = tmp / (item['name'] + '.' + stage + '.xml')
                subprocess.run(['java', '-cp', str(saxon), 'net.sf.saxon.Transform', '-s:' + str(source),
                    '-xsl:' + str(compiler / 'trunk/schematron/code' / (stage + '.xsl')), '-o:' + str(target)], check=True)
                source = target
            put('rules/' + item['name'][:-4] + '.xslt', source.read_bytes(), item['url'], 'Derived from upstream Peppol and CEN rules; see upstream terms')
        paths = {a['path']: key for key, a in assets.items()}
        schemas = [path for path in paths if path.startswith('syntax/ubl/')]
        profiles = {}
        for name, syntax, ubl in [('invoice', 'UblInvoice', 'Invoice'), ('creditnote', 'UblCreditNote', 'CreditNote')]:
            schema = 'syntax/ubl/maindoc/UBL-' + ubl + '-2.1.xsd'
            extra = 'syntax/ubl/common/UBL-xmldsig-core-schema-2.1.xsd'
            steps = [{'id': 'xsd', 'type': 'xsd', 'artifact': paths[schema], 'dependencies': [paths[p] for p in schemas if p != schema], 'preloadedSchemas': [paths[extra]], 'trustedInternalDtdSchemas': [paths[extra]], 'resultFormat': 'schema-diagnostics', 'onFailure': 'stop'}]
            for rule, ident in [('CEN-EN16931-UBL', 'cen'), ('PEPPOL-EN16931-UBL-SB', 'self-billing')]:
                steps.append({'id': ident, 'type': 'xslt', 'artifact': paths['rules/' + rule + '.xslt'], 'dependencies': [], 'resultFormat': 'svrl', 'onFailure': 'continue'})
            profiles[name] = {'syntax': syntax, 'documentIdentifiers': ['urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:selfbilling:3.0'], 'processIdentifiers': ['urn:fdc:peppol.eu:2017:poacc:selfbilling:01:1.0'], 'steps': steps}
        (root / 'manifest.json').write_text(json.dumps({'schemaVersion': 1, 'standard': 'peppol-self-billing', 'version': lock['version'], 'artifacts': assets, 'profiles': profiles}, indent=2) + '\n')
        root.rename(output)
    print('Prepared Self-Billing', lock['version'], 'under project-local var/')

if __name__ == '__main__':
    main()
