"""Render public evidence solely from the aggregate, versioned JSON archive."""
from html import escape
import json
from pathlib import Path

root = Path('website/evidence')
header = '''<!doctype html><html lang="en"><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1">
<title>Validation evidence · E-Invoice Validator</title><link rel="stylesheet" href="../assets/site.css">
<main style="max-width:68rem;margin:3rem auto;padding:1rem;overflow:auto"><a href="../en/">E-Invoice Validator</a>'''
footer = '</main></html>\n'


def table(names, rows):
    return '<table><thead><tr>' + ''.join('<th>'+escape(x)+'</th>' for x in names) + '</tr></thead><tbody>' + ''.join(
        '<tr>' + ''.join('<td>'+escape(str(x))+'</td>' for x in row) + '</tr>' for row in rows) + '</tbody></table>'


history = [header, '<h1>Validation evidence</h1><p>Choose a release to inspect its rule coverage, reference comparisons and measured performance.</p>']
for index, path in enumerate(sorted(root.glob('v*.json'), key=lambda p: tuple(map(int,p.stem[1:].split('.'))), reverse=True)):
    data = json.loads(path.read_text())
    version = escape(path.stem)
    history.append(f'<p><a href="{version}.html">{version}</a> · ' + ('Latest recorded release' if not index else 'Historical release') + '</p>')
    html = [header, f'<h1>Validation evidence · {version}</h1>', f'<p><a href="./">History</a> · <a href="{version}.json">JSON</a> · ',
            f'<a href="{escape(data["run"])}">CI run</a> · <code>{escape(data["commit"][:12])}</code></p>',
            '<h2>Rule evidence</h2>', table(['Standard', 'Version'], ((k, v or 'Unavailable') for k,v in data['versions'].items())),
            f'<p>{data["profiles"]} profiles. Verified counts require positive and negative observations. Replay matches include indirect evidence.</p>',
            table(['Classification', 'Rule identities'], data['rules'].items()), '<h2>Reference comparisons</h2>',
            table(['Reference', 'Cases', 'Differences'], ((k,*v) for k,v in data['references'].items())),
            '<h2>Native validation</h2><p>Measurements use matching diagnostic fingerprints against the pinned baseline. Timing varies by runner and input.</p>',
            table(['OS', 'Workers', 'Samples', 'Cold first (ms)', 'Warm p50 (ms)', 'Warm p95 (ms)', 'Documents/s'],
                  ((r['platform'],r['workers'],r['count'],*(round(r['candidate'][key],2) for key in ['coldFirstValidationMs','p50Ms','p95Ms','throughputPerSecond'])) for r in data['performance'])),
            '<h2>Other engines</h2><p>These observations compare decisions on repeated inputs. Rule versions and diagnostic semantics vary.</p>',
            table(['Engine','Platform','Samples','Decisions matching native','Unavailable'], ((r['engine'],r['platform'],r['samples'],r['agreements'],r['unavailable']) for r in data['external'])),
            '<h2>Platform and workflow results</h2>',table(['Job','Result'], ((j['name'],j['result']) for j in data['jobs'])),
            '<p><a href="https://github.com/debuggerone/e-invoice-validator/blob/main/docs/release-evidence.md">Reproduce the measurements</a></p>',footer]
    path.with_suffix('.html').write_text(''.join(html))
(root / 'index.html').write_text(''.join(history)+footer)
