"""Preserve notices from the authenticated FNFE source archive."""

import hashlib
import json
import re


def record_asset_notice(entries, path, source_path, data):
    # Preserve notices verbatim; absence of an inline notice is not a license grant.
    try:
        text = data.decode('utf-8-sig')
    except UnicodeDecodeError:
        text = ''
    comments = re.findall(r'<!--(.*?)-->', text, flags=re.DOTALL)
    notices = [comment for comment in comments if re.search(
        r'copyright|licen[cs]e|all rights reserved', comment, flags=re.IGNORECASE)]
    entries.append({'path': path, 'sourcePath': source_path,
                    'sha256': hashlib.sha256(data).hexdigest(),
                    'embeddedNotices': notices})


def write_asset_notices(bundle, entries):
    payload = {'repositoryLicense': 'FNFE-REPOSITORY-LICENSE.txt',
               'note': 'An empty embeddedNotices list does not establish asset license terms.',
               'assets': sorted(entries, key=lambda entry: entry['path'])}
    (bundle / 'upstream-notices' / 'asset-notices.json').write_text(
        json.dumps(payload, ensure_ascii=False, indent=2) + '\n', encoding='utf-8')


def preserve_repository_license(source, commit, bundle):
    name = f'France_RFE-{commit}/LICENSE'
    matches = [item for item in source.infolist() if item.filename == name]
    if len(matches) != 1 or matches[0].file_size > 100_000:
        raise ValueError('Missing, duplicate or oversized FNFE license')
    notice = bundle / 'upstream-notices'
    notice.mkdir()
    (notice / 'FNFE-REPOSITORY-LICENSE.txt').write_bytes(source.read(matches[0]))
