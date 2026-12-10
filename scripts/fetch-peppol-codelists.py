#!/usr/bin/env python3
"""Download Peppol code lists pinned by commit, Git blob and SHA-256."""
import hashlib
import json
from pathlib import Path
import sys
import os
import urllib.parse
import urllib.request

version=os.environ.get('PEPPOL_RULE_VERSION','3.0.22')
if version not in ('3.0.22','3.1.0'): raise ValueError('Unsupported Peppol version')
shared='resources/peppol-3.1.0' if version=='3.1.0' else 'resources/validation-rules/resources/validation-rules/peppol/3.0.22'
lock=json.loads((Path(__file__).resolve().parents[1]/shared/'codelists.lock.json').read_text(encoding='utf-8'))
target=Path(sys.argv[1])
for entry in lock['files']:
    rel=Path(entry['path'])
    url=urllib.parse.urlparse(entry['url'])
    if rel.is_absolute() or '..' in rel.parts or not rel.as_posix().startswith('structure/codelist/'):
        raise ValueError('Unsafe code list path')
    if url.scheme!='https' or url.hostname!='raw.githubusercontent.com' or f"/{lock['commit']}/" not in url.path:
        raise ValueError('Unexpected code list source')
    with urllib.request.urlopen(entry['url'],timeout=30) as response:
        if urllib.parse.urlsplit(response.geturl()).scheme!='https':
            raise ValueError('Code list redirected outside HTTPS')
        data=response.read(entry['size']+1)
    if len(data)!=entry['size'] or hashlib.sha256(data).hexdigest()!=entry['sha256'] or hashlib.sha1(f"blob {len(data)}\0".encode()+data).hexdigest()!=entry['gitBlobSha1']:
        raise ValueError('Code list checksum mismatch: '+str(rel))
    dst=target/rel
    dst.parent.mkdir(parents=True,exist_ok=True)
    dst.write_bytes(data)
