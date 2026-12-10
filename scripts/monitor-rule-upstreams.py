#!/usr/bin/env python3
"""Compare official releases with pinned rules and write a reviewable update proposal."""
import argparse
import hashlib
import html
from html.parser import HTMLParser
import json
import os
from pathlib import Path
import re
from urllib.parse import quote, urlsplit
from urllib.request import Request, urlopen
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[1]
GITHUB_API = 'https://api.github.com'
MAX_BYTES = 16_000_000


def fetch(url, *, api=False):
    parsed = urlsplit(url)
    allowed = {'api.github.com', 'raw.githubusercontent.com', 'www.ferd-net.de',
               'fnfe-mpe.org', 'docs.peppol.eu'}
    if parsed.scheme != 'https' or parsed.hostname not in allowed or parsed.username or parsed.password:
        raise ValueError('Unapproved upstream URL: ' + url)
    headers = {'User-Agent': 'e-invoice-validator-rule-monitor', 'Accept': 'application/vnd.github+json' if api else '*/*'}
    token = os.environ.get('GH_TOKEN')
    if api and token:
        headers['Authorization'] = 'Bearer ' + token
    with urlopen(Request(url, headers=headers), timeout=45) as response:
        final = urlsplit(response.geturl())
        if final.scheme != 'https' or final.hostname not in allowed:
            raise ValueError('Unexpected upstream redirect')
        data = response.read(MAX_BYTES + 1)
    if len(data) > MAX_BYTES:
        raise ValueError('Upstream response exceeds limit')
    return data


def release(repository):
    return json.loads(fetch(f'{GITHUB_API}/repos/{repository}/releases/latest', api=True))


def version(text, pattern):
    versions = re.findall(pattern, html.unescape(re.sub(r'<[^>]+>', ' ', text)), re.IGNORECASE)
    if not versions:
        raise ValueError('No upstream version found for pattern: ' + pattern)
    return max(versions, key=lambda value: tuple(int(part) for part in value.split('.')))


class ReleasePage(HTMLParser):
    """Stable visible text and link inventory; ignore markup and dynamic scripts."""
    def __init__(self):
        super().__init__(convert_charrefs=True)
        self.hidden = 0
        self.text = []
        self.links = []
    def handle_starttag(self, tag, attrs):
        if tag in ('script', 'style', 'noscript'): self.hidden += 1
        if tag == 'a' and not self.hidden:
            href = dict(attrs).get('href')
            if href: self.links.append(href.strip())
    def handle_endtag(self, tag):
        if tag in ('script', 'style', 'noscript') and self.hidden: self.hidden -= 1
    def handle_data(self, data):
        if not self.hidden: self.text.extend(data.split())


def release_page_fingerprint(page):
    parser = ReleasePage()
    parser.feed(page.decode('utf-8'))
    payload = json.dumps({'text': ' '.join(parser.text), 'links': sorted(set(parser.links))},
                         ensure_ascii=False, sort_keys=True, separators=(',', ':')).encode()
    return hashlib.sha256(payload).hexdigest()


def schema_rules(data):
    if b'<!DOCTYPE' in data.upper():
        raise ValueError('DTD in upstream Schematron')
    root = ET.fromstring(data)
    result = {}
    for element in root.iter():
        local = element.tag.rsplit('}', 1)[-1]
        if local not in ('assert', 'report') or not element.get('id'):
            continue
        key = element.get('id')
        result.setdefault(key, []).append({'kind': local, 'test': element.get('test'),
                                           'flag': element.get('flag'), 'text': ' '.join(''.join(element.itertext()).split())})
    return result


def compare_schematron(old, new):
    before, after = schema_rules(old), schema_rules(new)
    return {'added': sorted(after.keys() - before.keys()),
            'removed': sorted(before.keys() - after.keys()),
            'changed': sorted(key for key in before.keys() & after.keys() if before[key] != after[key])}


def codelist_entries(data):
    if b'<!DOCTYPE' in data.upper():
        raise ValueError('DTD in upstream code list')
    root = ET.fromstring(data)
    entries = {}
    for code in root.iter():
        if code.tag.rsplit('}', 1)[-1] != 'Code':
            continue
        fields = {child.tag.rsplit('}', 1)[-1]: ' '.join(''.join(child.itertext()).split())
                  for child in code}
        identifier = fields.get('Id')
        if not identifier or identifier in entries:
            raise ValueError('Missing or duplicate code-list identifier')
        entries[identifier] = fields
    return entries


def compare_codelists(old, new):
    before, after = codelist_entries(old), codelist_entries(new)
    return {'added': sorted(after.keys() - before.keys()),
            'removed': sorted(before.keys() - after.keys()),
            'changed': sorted(key for key in before.keys() & after.keys() if before[key] != after[key])}


def verify_git_blob(data, expected):
    actual = hashlib.sha1(f'blob {len(data)}\0'.encode() + data).hexdigest()
    if actual != expected:
        raise ValueError('Upstream content does not match Git blob')


def peppol_codelist_diffs(repository, baseline, candidate):
    def tree(ref):
        data = json.loads(fetch(f'{GITHUB_API}/repos/{repository}/git/trees/{quote(ref, safe="")}?recursive=1', api=True))
        if data.get('truncated'):
            raise ValueError('Upstream tree response is incomplete')
        return {entry['path']: entry['sha'] for entry in data['tree']
                if entry.get('type') == 'blob' and entry['path'].startswith('structure/codelist/')
                and entry['path'].endswith('.xml')}
    old, new = tree(baseline), tree(candidate)
    result = []
    for path in sorted(old.keys() | new.keys()):
        if old.get(path) == new.get(path):
            continue
        row = {'path': path, 'baseline_git_blob': old.get(path), 'candidate_git_blob': new.get(path)}
        for label, ref, existing in (('baseline', baseline, old), ('candidate', candidate, new)):
            if path not in existing:
                continue
            url = f'https://raw.githubusercontent.com/{repository}/{quote(ref, safe="")}/{path}'
            payload = fetch(url)
            verify_git_blob(payload, existing[path])
            row[label+'_sha256'] = hashlib.sha256(payload).hexdigest()
            row[label+'_url'] = url
            row[label+'_entries'] = codelist_entries(payload)
        before, after = row.pop('baseline_entries', {}), row.pop('candidate_entries', {})
        row['added'] = sorted(after.keys() - before.keys())
        row['removed'] = sorted(before.keys() - after.keys())
        row['changed'] = sorted(key for key in before.keys() & after.keys() if before[key] != after[key])
        result.append(row)
    return result


def candidate_identity(item):
    """Identity of observed upstream content, independent of review/status metadata."""
    identity = {'latest': item.get('latest'), 'source': item.get('source')}
    if item.get('family') in ('zugferd', 'factur-x'):
        identity['page'] = item.get('source_page_semantic_sha256')
    elif item.get('family') == 'peppol':
        identity['commit'] = item.get('candidate_commit')
        identity['schematron'] = sorted((x['path'], x.get('candidate_sha256')) for x in item.get('schematron_diffs', []))
        identity['codelists'] = sorted((x['path'], x.get('candidate_sha256')) for x in item.get('code_list_diffs', []))
    else:
        identity['assets'] = sorted((x['name'], x.get('url'), x.get('size'), x.get('upstream_digest')) for x in item.get('assets', []))
    return identity


def needs_proposal(current, documented):
    """Compare with the merged review report, not only the active production version."""
    if documented is None:
        return any(item['changed'] for item in current['sources'])
    old = {item['family']: item for item in documented['sources']}
    for item in current['sources']:
        previous = old.get(item['family'])
        if previous is None:
            if item['changed']: return True
        elif candidate_identity(item) != candidate_identity(previous):
            return True
    return False


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('--output', type=Path, required=True)
    parser.add_argument('--previous-report', type=Path, help='Previously recorded review proposal for same-version correction detection')
    args = parser.parse_args()
    locked = json.loads((ROOT / 'resources/rule-packages.lock.json').read_text())['packages']
    peppol_lock = json.loads((ROOT / 'resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text())
    records = []
    previous = {}
    if args.previous_report is not None:
        previous = {item['family']: item for item in json.loads(args.previous_report.read_text())['sources']}
    for family, repository in (
        ('en16931', 'ConnectingEurope/eInvoicing-EN16931'),
        ('xrechnung', 'itplr-kosit/validator-configuration-xrechnung'),
        ('peppol', 'OpenPEPPOL/peppol-bis-invoice-3'),
    ):
        current = release(repository)
        baseline = (peppol_lock['version'] if family == 'peppol' else
                    next(package['version'] for package in locked if package['family'] == family))
        item = {'family': family, 'baseline': baseline, 'latest': current['tag_name'],
                'published_at': current['published_at'], 'source': current['html_url'],
                'changed': current['tag_name'].removeprefix('v') != baseline.removeprefix('v'),
                'assets': [{'name': asset['name'], 'url': asset['browser_download_url'],
                            'size': asset['size'], 'upstream_digest': asset.get('digest')}
                           for asset in current.get('assets', [])]}
        if family in ('en16931', 'xrechnung') and not item['changed']:
            known = {package['name']: package for package in locked if package['family'] == family}
            upstream = {asset['name']: asset for asset in item['assets']}
            changed_assets = []
            for name, original in known.items():
                current_asset = upstream.get(name)
                if current_asset is None:
                    changed_assets.append({'name': name, 'reason': 'pinned asset absent from latest release'})
                elif current_asset['size'] != original['size'] or (current_asset['upstream_digest'] and
                        current_asset['upstream_digest'].lower() != 'sha256:' + original['sha256']):
                    changed_assets.append({'name': name, 'reason': 'upstream release metadata differs from pinned asset',
                                           'pinned_sha256': original['sha256'],
                                           'upstream_digest': current_asset['upstream_digest']})
            item['changed_assets'] = changed_assets
            item['changed'] = bool(changed_assets)
        if family == 'peppol':
            commit = json.loads(fetch(f"{GITHUB_API}/repos/{repository}/commits/{quote(current['tag_name'], safe='')}", api=True))['sha']
            if not re.fullmatch(r'[0-9a-f]{40}', commit):
                raise ValueError('Invalid upstream commit identity')
            item['candidate_commit'] = commit
            candidate_tree = json.loads(fetch(f'{GITHUB_API}/repos/{repository}/git/trees/{commit}?recursive=1', api=True))
            if candidate_tree.get('truncated'):
                raise ValueError('Upstream tree response is incomplete')
            candidate_blobs = {entry['path']: entry['sha'] for entry in candidate_tree['tree'] if entry.get('type') == 'blob'}
            item['schematron_diffs'] = []
            for entry in peppol_lock['files']:
                old = fetch(entry['url'])
                if len(old) != entry['size'] or hashlib.sha256(old).hexdigest() != entry['sha256']:
                    raise ValueError('Pinned Peppol source no longer matches its digest')
                new_url = f"https://raw.githubusercontent.com/{repository}/{commit}/{entry['path']}"
                new = fetch(new_url)
                verify_git_blob(new, candidate_blobs[entry['path']])
                candidate_sha256 = hashlib.sha256(new).hexdigest()
                item['schematron_diffs'].append({'path': entry['path'], 'baseline_sha256': entry['sha256'],
                                                 'candidate_sha256': candidate_sha256, 'candidate_git_blob': candidate_blobs[entry['path']],
                                                 'candidate_url': new_url, **compare_schematron(old, new)})
                if candidate_sha256 != entry['sha256']:
                    item['changed'] = True
            item['code_list_diffs'] = peppol_codelist_diffs(repository, peppol_lock['commit'], commit)
            if item['code_list_diffs']:
                item['changed'] = True
        records.append(item)
    for family, url, pattern, baseline, license_note in (
        ('zugferd', 'https://www.ferd-net.de/downloads/veroeffentlichungen',
         r'ZUGFeRD[\s-]+(\d+\.\d+(?:\.\d+)?)', '2.5.2', 'Review the FeRD package terms before redistribution.'),
        ('factur-x', 'https://fnfe-mpe.org/factur-x/factur-x_en/',
         r'Factur-X[\s-]+(\d+\.\d+(?:\.\d+)?)', '1.09.2', 'Review the FNFE-MPE package terms before redistribution.'),
    ):
        page = fetch(url)
        latest = version(page.decode('utf-8'), pattern)
        semantic_hash = release_page_fingerprint(page)
        old = previous.get(family, {})
        comparable = old.get('latest') == latest and bool(old.get('source_page_semantic_sha256'))
        correction = comparable and (old['source_page_semantic_sha256'] != semantic_hash or old.get('same_version_page_change') is True)
        records.append({'family': family, 'baseline': baseline, 'latest': latest, 'source': url,
                        'source_page_sha256': hashlib.sha256(page).hexdigest(),
                        'source_page_semantic_sha256': semantic_hash,
                        'same_version_page_change': correction if comparable else None,
                        'same_version_check': 'compared' if comparable else 'no comparable previous page fingerprint',
                        'same_version_limitations': 'Detects changes in visible page text or links, not replacement of a package at an unchanged URL.',
                        'license': license_note, 'changed': latest != baseline or correction})
    report = {'schema_version': 1, 'sources': records,
              'regression_status': 'pending: candidate rules must be imported and run through the integrated validation batch',
              'activation': 'manual review and explicit version registration required'}
    args.output.parent.mkdir(parents=True, exist_ok=True)
    args.output.write_text(json.dumps(report, indent=2, ensure_ascii=False) + '\n', encoding='utf-8')
    print('Upstream changes:', ', '.join(item['family'] for item in records if item['changed']) or 'none')


if __name__ == '__main__':
    main()
