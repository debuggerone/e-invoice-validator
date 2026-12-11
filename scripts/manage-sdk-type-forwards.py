#!/usr/bin/env python3
"""Maintain umbrella forwards for public top-level types owned by the extracted modules."""
import argparse
import re
from pathlib import Path

root = Path(__file__).resolve().parents[1]
sdk = root / 'src/EInvoice.SDK'
target = sdk / 'Properties/TypeForwards.cs'
declaration = re.compile(r'^public (?:(?:sealed|static|partial|abstract|readonly|ref)\s+)*(?:class|record|struct|interface|enum)\s+(\w+)(.*)$')
names = set()
for directory in ('Invoices', 'Hybrid', 'France'):
    for path in sorted((sdk / directory).glob('*.cs')):
        if path.name in ('InvoiceIssuer.cs', 'ValidatedInvoiceWriter.cs'):
            continue
        content = path.read_text(encoding='utf-8')
        namespace = re.search(r'^namespace\s+([\w.]+)\s*;', content, re.MULTILINE)
        if not namespace:
            raise ValueError(f'Expected a file-scoped namespace: {path}')
        for line in content.splitlines():
            if not line.startswith('public '):
                continue
            match = declaration.match(line)
            if not match or match[1] in ('class', 'struct') or match[2].lstrip().startswith('<'):
                raise ValueError(f'Unsupported public declaration; update the forward generator: {path}')
            names.add(namespace[1] + '.' + match[1])
expected = ('// Preserve existing EInvoice.SDK assembly-qualified public types after module extraction.\n'
            'using System.Runtime.CompilerServices;\n\n' +
            ''.join(f'[assembly: TypeForwardedTo(typeof(global::{name}))]\n' for name in sorted(names)))
parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument('--write', action='store_true', help='Update the checked-in forward declarations')
args = parser.parse_args()
if args.write:
    target.write_text(expected, encoding='utf-8')
elif not target.is_file() or target.read_text(encoding='utf-8') != expected:
    raise SystemExit('SDK forwards are stale; run scripts/manage-sdk-type-forwards.py --write')
