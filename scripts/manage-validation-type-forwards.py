#!/usr/bin/env python3
"""Maintain compatibility forwards for validation types moved to modular assemblies."""
import argparse
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]
files = [root / 'src/EInvoice.Validation.Abstractions/ValidationContracts.cs',
         root / 'src/EInvoice.Validation.Abstractions/ProfileIdentity.cs',
         root / 'src/EInvoice.Validation/XmlInputLimits.cs', root / 'src/EInvoice.Validation/Validator.cs',
         root / 'src/EInvoice.Validation/ValidationTelemetry.cs', root / 'src/EInvoice.Validation/SaxonSchematron.cs']
target = root / 'src/EInvoice.Validation/TypeForwards.cs'
pattern = re.compile(r'^public (?:(?:sealed|static|partial|abstract|readonly|ref)\s+)*(?:class|record|struct|interface|enum)\s+(\w+)(.*)$')
names = set()
for path in files:
    text = path.read_text(encoding='utf-8')
    namespace = re.search(r'^namespace\s+([\w.]+)\s*;', text, re.MULTILINE)
    if not namespace:
        raise ValueError(f'Expected a file-scoped namespace: {path}')
    for line in text.splitlines():
        if not line.startswith('public '):
            continue
        match = pattern.match(line)
        if not match or match[1] in ('class', 'struct') or match[2].lstrip().startswith('<'):
            raise ValueError(f'Unsupported public declaration; update the forward generator: {path}')
        names.add(namespace[1] + '.' + match[1])
expected = ('// Preserve validation assembly-qualified public types after module extraction.\n'
            'using System.Runtime.CompilerServices;\n\n' +
            ''.join(f'[assembly: TypeForwardedTo(typeof(global::{name}))]\n' for name in sorted(names)))
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--write', action='store_true', help='Update the checked-in forward declarations')
args = parser.parse_args()
if args.write:
    target.write_text(expected, encoding='utf-8')
elif not target.is_file() or target.read_text(encoding='utf-8') != expected:
    raise SystemExit('Validation forwards are stale; run scripts/manage-validation-type-forwards.py --write')
