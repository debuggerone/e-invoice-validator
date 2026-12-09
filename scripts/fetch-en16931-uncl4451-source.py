#!/usr/bin/env python3
"""Fetch pinned EUPL CEN rule source and its license for local provenance."""
import hashlib
import json
from pathlib import Path
import sys
import urllib.parse
import urllib.request

lock=json.loads((Path(__file__).resolve().parents[1]/'resources/en16931-uncl4451-source.lock.json').read_text(encoding='utf-8'))
target=Path(sys.argv[1])
target.mkdir(parents=True,exist_ok=True)
for entry in lock['files']:
    name=entry['name']
    url=urllib.parse.urlparse(entry['url'])
    if Path(name).name!=name or url.scheme!='https' or url.hostname!='raw.githubusercontent.com' or '/validation-1.3.17/' not in url.path:
        raise ValueError('Unsafe source')
    with urllib.request.urlopen(entry['url'],timeout=60) as response:
        if urllib.parse.urlsplit(response.geturl()).scheme!='https':
            raise ValueError('Source redirected outside HTTPS')
        data=response.read(entry['size']+1)
    if len(data)!=entry['size'] or hashlib.sha256(data).hexdigest()!=entry['sha256'] or hashlib.sha1(f"blob {len(data)}\0".encode()+data).hexdigest()!=entry['gitBlobSha1']:
        raise ValueError('Source checksum mismatch: '+name)
    (target/name).write_bytes(data)
