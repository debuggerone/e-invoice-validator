#!/usr/bin/env python3
"""Replay public historical FNFE Factur-X examples and structural negatives."""
from pathlib import Path
from trusted_packages import run_cli
import subprocess
import sys
import json
import xml.etree.ElementTree as ET
import zipfile

cli, work, archive = map(Path, sys.argv[1:])
examples = {
    'basicwl': 'FX/BASICWL/Facture_F20260023-LE_FOURNISSEUR-POUR-LE_CLIENT_BASICWL_FX_CII_Commentee.xml',
    'en16931': 'FX/EN16931/UC1_F202500003_00-INV_20250701_EN16931_FX_CII_Commentee.xml',
    'extended': 'FX/EXTENDED/UC10_F202600004_MULTI-VENDEUR_EXTENDED_FX_CII_Commentee.xml',
}
with zipfile.ZipFile(archive) as source:
    for profile, suffix in examples.items():
        names = [name for name in source.namelist() if name.endswith('/' + suffix)]
        if len(names) != 1:
            raise ValueError('Historical invoice example is missing or ambiguous: ' + profile)
        root = ET.fromstring(source.read(names[0]))
        invoice = work / (profile + '.xml')
        ET.ElementTree(root).write(invoice, encoding='utf-8', xml_declaration=True)
        document = next(item for item in root if item.tag.endswith('}ExchangedDocument'))
        identifier = next(item for item in document if item.tag.endswith('}ID'))
        document.remove(identifier)
        invalid = work / (profile + '-missing-id.xml')
        ET.ElementTree(root).write(invalid, encoding='utf-8', xml_declaration=True)
        for path, expected in ((invoice, 0), (invalid, 2)):
            result = run_cli(['dotnet', str(cli), 'validate', str(work / profile), '1.4.0.04', str(path)], capture_output=True, timeout=90)
            if result.returncode != expected:
                raise RuntimeError(f'{profile}: expected {expected}, got {result.returncode}; stderr={result.stderr.decode(errors="replace")[:1000]}')
        combined = run_cli(['dotnet', str(cli), 'france-1.5-invoice', str(work / profile), str(invoice), '--other-processing'], capture_output=True, timeout=90)
        if combined.returncode not in (2, 3) or json.loads(combined.stdout)['Full15CoverageEstablished']:
            raise RuntimeError('The partial AFNOR 1.5 invoice composite must not claim full validation')
print('Historical French Factur-X profile replay completed.')
