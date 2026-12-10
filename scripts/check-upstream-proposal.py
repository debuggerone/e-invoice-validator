#!/usr/bin/env python3
"""Print whether an upstream candidate differs from the merged review report."""
import importlib.util
import json
from pathlib import Path
import sys

spec = importlib.util.spec_from_file_location('upstream_monitor', Path(__file__).with_name('monitor-rule-upstreams.py'))
monitor = importlib.util.module_from_spec(spec)
spec.loader.exec_module(monitor)
current = json.loads(Path(sys.argv[1]).read_text())
documented_path = Path(sys.argv[2])
documented = json.loads(documented_path.read_text()) if documented_path.is_file() else None
print('true' if monitor.needs_proposal(current, documented) else 'false')
