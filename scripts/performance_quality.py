"""Reject incomplete or unstable matched benchmark inputs before publishing comparisons."""
from collections import defaultdict
import math
from statistics import median


def measure(report):
    rows = report['samples']
    if not rows or len(rows) != report['iterations'] or sorted(row['Iteration'] for row in rows) != list(range(len(rows))):
        raise ValueError('Missing or duplicated samples')
    fixtures = defaultdict(list)
    for row in rows:
        value = row['Milliseconds']
        if not math.isfinite(value) or value <= 0:
            raise ValueError('Invalid timing')
        fixtures[row['InputSha256']].append(value)
    quality = {}
    for digest, samples in sorted(fixtures.items()):
        midpoint = median(samples)
        dispersion = median(abs(x - midpoint) for x in samples) / midpoint
        quality[digest] = dict(count=len(samples), medianMs=midpoint, relativeMad=dispersion,
                               eligible=len(samples) >= 5 and dispersion <= .75)
    return quality


def match(old, new):
    if any(old[key] != new[key] for key in ('version', 'iterations', 'concurrency', 'framework', 'os', 'processors')):
        raise ValueError('Different machine, runtime, rule or workload')
    return {'baseline': measure(old), 'candidate': measure(new)}
