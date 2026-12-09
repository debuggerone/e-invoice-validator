#!/usr/bin/env python3
"""Create a portable EN 16931 package from previously verified extracted archives.

Input archives must first be verified against resources/rule-packages.lock.json.
The UBL/CII syntax schemas are from the pinned KoSIT configuration, while the
business rules are CEN EN 16931 1.3.17. This script does not download assets.
"""
import argparse
import hashlib
import json
from pathlib import Path
import shutil

PARENT = 'https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/tag/validation-1.3.17'
KOSIT = 'https://github.com/itplr-kosit/validator-configuration-xrechnung/releases/tag/v2026-08-31'
IDENTITY = 'urn:cen.eu:en16931:2017'
PROCESS = 'urn:cen.eu:en16931:2017'


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('extracted', type=Path)
    parser.add_argument('output', type=Path)
    args = parser.parse_args()
    extracted, output = args.extracted.resolve(), args.output.resolve()
    if output.exists():
        raise ValueError('Output must not already exist')
    kosit = extracted / 'xrechnung-3.0.2-validator-configuration-2026-08-31' / 'resources'
    sources = [('cen/ubl', extracted / 'en16931-ubl-1.3.17' / 'xslt', PARENT, 'EUPL-1.2'),
               ('cen/cii', extracted / 'en16931-cii-1.3.17' / 'xslt', PARENT, 'EUPL-1.2'),
               ('syntax/ubl', kosit / 'ubl/2.1/xsd', KOSIT, 'See KoSIT package notices'),
               ('syntax/cii', kosit / 'cii/16b/xsd', KOSIT, 'See KoSIT package notices')]
    for _, source, _, _ in sources:
        if not source.is_dir():
            raise FileNotFoundError('Missing verified input directory: ' + str(source))
    output.mkdir(parents=True)
    artifacts = {}
    for prefix, source, provenance, license_name in sources:
        for path in sorted(source.rglob('*')):
            if not path.is_file():
                continue
            if path.is_symlink():
                raise ValueError('Linked source file is not supported: ' + str(path))
            rel = (Path(prefix) / path.relative_to(source)).as_posix()
            destination = output / rel
            destination.parent.mkdir(parents=True, exist_ok=True)
            shutil.copyfile(path, destination)
            artifacts[rel] = dict(path=rel, sha256=hashlib.sha256(destination.read_bytes()).hexdigest(),
                                  source=provenance, license=license_name, distribution='download')
    profiles = {}
    for syntax, key, schema, sheet in [
        ('UblInvoice', 'invoice', 'syntax/ubl/maindoc/UBL-Invoice-2.1.xsd', 'cen/ubl/EN16931-UBL-validation.xslt'),
        ('UblCreditNote', 'creditnote', 'syntax/ubl/maindoc/UBL-CreditNote-2.1.xsd', 'cen/ubl/EN16931-UBL-validation.xslt'),
        ('CrossIndustryInvoice', 'cii', 'syntax/cii/CrossIndustryInvoice_100pD16B.xsd', 'cen/cii/EN16931-CII-validation.xslt')]:
        if schema not in artifacts or sheet not in artifacts:
            raise ValueError('Missing required package entry point for ' + key)
        signature = 'syntax/ubl/common/UBL-xmldsig-core-schema-2.1.xsd'
        xsd_step = dict(id='xsd', type='xsd', artifact=schema, resultFormat='schema-diagnostics', onFailure='stop')
        schema_prefix = 'syntax/cii/' if syntax == 'CrossIndustryInvoice' else 'syntax/ubl/'
        xsd_step['dependencies'] = [name for name in artifacts if name.startswith(schema_prefix) and name != schema]
        if syntax != 'CrossIndustryInvoice':
            if signature not in artifacts:
                raise ValueError('Missing UBL signature schema')
            xsd_step.update(preloadedSchemas=[signature], trustedInternalDtdSchemas=[signature])
        prefix = 'cen/cii/' if syntax == 'CrossIndustryInvoice' else 'cen/ubl/'
        dependencies = [name for name in artifacts if name.startswith(prefix) and name != sheet]
        steps = [xsd_step, dict(id='en16931', type='xslt', artifact=sheet,
                                dependencies=dependencies, resultFormat='svrl', onFailure='continue')]
        profiles[key] = dict(syntax=syntax, documentIdentifiers=[IDENTITY], steps=steps)
        if syntax != 'CrossIndustryInvoice':
            profiles[key + '-process'] = dict(syntax=syntax, documentIdentifiers=[IDENTITY], processIdentifiers=[PROCESS], steps=steps)
    (output / 'manifest.json').write_text(json.dumps(dict(schemaVersion=1, standard='en16931', version='1.3.17',
                                                          artifacts=artifacts, profiles=profiles), indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    main()
