#!/usr/bin/env python3
"""Record provenance and SHA-256 for locally prepared FeRD examples, not XML bytes."""
import hashlib,json
from pathlib import Path
root=Path('var/upstream/zugferd/official-examples')
archive=Path('var/ZUGFeRD_2.5.2_DE.zip')
sha=lambda x:hashlib.sha256(x).hexdigest()
files=[{'path':str(p.relative_to(root)),'sha256':sha(p.read_bytes()),'profile_folder':p.relative_to(root).parts[0]} for p in sorted(root.rglob('*.xml'))]
if len(files)!=57:raise ValueError('Expected 57 extracted XML examples')
doc={'version':'2.5.2','source':'https://www.ferd-net.de/publikationen-produkte/publikationen/detailseite/zugferd-252-deutsch','archive_sha256':sha(archive.read_bytes()),'examples':files,'qualification':'Examples are retained locally under ignored var/ and are not validation evidence. Profile names derive from source directory names.'}
Path('docs/validation/inventories/zugferd-official-examples-2.5.2.json').write_text(json.dumps(doc,indent=2,ensure_ascii=False)+'\n')
