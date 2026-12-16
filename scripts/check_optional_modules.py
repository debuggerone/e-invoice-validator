"""Verify both frameworks in standalone optional packs, outside the publishing manifest."""
from hashlib import sha256
from pathlib import Path
import sys
import xml.etree.ElementTree as ET
from zipfile import ZipFile

for name, expected in [('EInvoice.Repair', {'EInvoice.Formats.Xml'}), ('EInvoice.KoSIT', set())]:
    contents = []
    for folder in sys.argv[1:]:
        archive, = Path(folder).glob(name + '.*.nupkg')
        with ZipFile(archive) as package:
            paths = package.namelist()
            if len(paths) != len(set(paths)) or 'README.md' not in paths:
                raise ValueError(f'Invalid archive members for {name}')
            metadata = ET.fromstring(package.read(name + '.nuspec'))
            if metadata.findtext('.//{*}id') != name:
                raise ValueError('Package ID mismatch')
            for target in ('net10.0', 'net11.0'):
                if f'lib/{target}/{name}.dll' not in paths:
                    raise ValueError(f'Missing {target} assembly')
                group, = metadata.findall(f".//{{*}}group[@targetFramework='{target}']")
                if {x.attrib['id'] for x in group} != expected:
                    raise ValueError('Unreviewed dependency change')
            contents.append({path: sha256(package.read(path)).hexdigest() for path in paths})
    if len(contents) != 2 or contents[0] != contents[1]:
        raise ValueError('Optional module pack mismatch')
    print(name, 'reproducible package contents and expected dependencies')
