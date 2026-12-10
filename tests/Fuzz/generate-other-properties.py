#!/usr/bin/env python3
"""Deterministic bounded synthetic mutations for the existing fuzz properties."""
import random
import sys
from pathlib import Path

corpus, output = map(Path, sys.argv[1:])
rng = random.Random(8802)
for target, seed_name, count in (('mime', 'minimal.mime', 100), ('manifest', 'traversal', 100),
                                 ('manifest-json', 'zugferd.json', 100), ('pdf', 'minimal.pdf', 20)):
    seed = (corpus / target / seed_name).read_bytes()
    dest = output / target
    dest.mkdir(parents=True, exist_ok=True)
    for index in range(count):
        data = bytearray(seed)
        for _ in range(1 + index % 4):
            operation = rng.randrange(3)
            pos = rng.randrange(len(data) + 1)
            if operation == 0 and pos < len(data): del data[pos]
            elif operation == 1 and pos < len(data): data[pos] ^= 1 << rng.randrange(8)
            else: data[pos:pos] = bytes([rng.randrange(256)])
        (dest / f'{index:04}.bin').write_bytes(data)
