#!/usr/bin/env python3
import os
from pathlib import Path
import re

for name in ("qpdf", "verapdf", "java"):
    expected = os.environ[name.upper() + "_VERSION"]
    report = Path("var/runtime/hybrid", name + "-version.txt").read_text(encoding="utf-8", errors="replace")
    if not re.search(r"(?<![A-Za-z0-9._+-])" + re.escape(expected) + r"(?![A-Za-z0-9._+-])", report):
        raise SystemExit(name + " version did not match the pinned value")
