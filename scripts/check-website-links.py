#!/usr/bin/env python3
"""Check local website links and assets without contacting external services."""
from html.parser import HTMLParser
from pathlib import Path
from urllib.parse import unquote, urlsplit

root = (Path(__file__).resolve().parents[1] / 'website').resolve()
errors = []
class Links(HTMLParser):
    def __init__(self, source):
        super().__init__()
        self.source = source
    def handle_starttag(self, tag, attrs):
        for name, value in attrs:
            if name not in ('href', 'src') or not value:
                continue
            url = urlsplit(value)
            if url.scheme or url.netloc or not url.path:
                continue
            if url.path.startswith('/'):
                errors.append(f'{self.source}: absolute local path {value}')
                continue
            target = (self.source.parent / unquote(url.path)).resolve()
            if not target.is_relative_to(root):
                errors.append(f'{self.source}: path outside website: {value}')
            elif not (target / 'index.html' if target.is_dir() else target).is_file():
                errors.append(f'{self.source}: missing {value}')

for source in root.rglob('*.html'):
    parser = Links(source)
    parser.feed(source.read_text(encoding='utf-8'))
if errors:
    raise SystemExit('\n'.join(errors))
print('Website local links and assets exist.')
