#!/usr/bin/env python3
"""Generate bounded synthetic XML and label it with independent Expat parsing."""
import random
import sys
from pathlib import Path
from xml.parsers import expat

out = Path(sys.argv[1])
out.mkdir(parents=True, exist_ok=True)
rng = random.Random(8801)
namespace = 'urn:oasis:names:specification:ubl:schema:xsd:Invoice-2'
cbc = 'urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2'
for index in range(500):
    value = ''.join(rng.choice('abc012 &<>é') for _ in range(rng.randrange(0, 40)))
    value = value.replace('&', '&amp;').replace('<', '&lt;').replace('>', '&gt;')
    doc = f'<Invoice xmlns="{namespace}" xmlns:cbc="{cbc}"><cbc:ID>{value}</cbc:ID></Invoice>'
    mutation = index % 5
    if mutation == 1: doc = doc[:-rng.randrange(1, 15)]
    elif mutation == 2: doc = doc.replace('</cbc:ID>', '</cbc:Wrong>')
    elif mutation == 3: doc = doc.replace('<cbc:ID>', '<cbc:ID a="1" a="2">')
    elif mutation == 4: doc = doc.replace('</Invoice>', '</Invoice><extra/>')
    data = doc.encode('utf-8')
    parser = expat.ParserCreate(namespace_separator='|')
    try:
        parser.Parse(data, True)
        accepted = True
    except expat.ExpatError:
        accepted = False
    (out / f'{index:04}.bin').write_bytes(bytes([accepted]) + data)
