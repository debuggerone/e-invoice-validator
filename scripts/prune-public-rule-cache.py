#!/usr/bin/env python3
"""Discard changed cached public ZIPs; the fetcher verifies and replaces them."""
import hashlib,json
from pathlib import Path
root=Path('var/ci/downloads');entries=json.loads(Path('resources/rule-packages.lock.json').read_text())['packages']
for item in entries:
 path=root/item['name']
 if path.is_symlink():path.unlink();continue
 if path.is_file() and (path.stat().st_size!=item['size'] or hashlib.sha256(path.read_bytes()).hexdigest()!=item['sha256']):
  path.unlink();print('Discarded invalid cached public archive:',item['name'])
