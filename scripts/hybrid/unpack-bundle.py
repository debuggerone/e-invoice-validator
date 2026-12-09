#!/usr/bin/env python3
"""Extract a pre-verified ZIP or tar bundle without links, traversal or unbounded expansion."""
import os
from pathlib import Path, PurePosixPath
import shutil
import sys
import tarfile
import zipfile

archive = Path(sys.argv[1])
target = Path(sys.argv[2]).resolve()
target.mkdir(mode=0o700, parents=True, exist_ok=True)
limit = 2_000_000_000
size = 0

def destination(name):
    p = PurePosixPath(name)
    if p.is_absolute() or not p.parts or any(x in ("", ".", "..") for x in p.parts) or "\\" in name:
        raise ValueError("unsafe bundle path")
    result = target.joinpath(*p.parts)
    if not result.resolve().is_relative_to(target):
        raise ValueError("bundle path escapes destination")
    return result

def copy_file(name, source, length, mode):
    global size
    size += length
    if length < 0 or size > limit:
        raise ValueError("bundle expansion limit exceeded")
    output = destination(name)
    output.parent.mkdir(mode=0o700, parents=True, exist_ok=True)
    with output.open("xb") as out:
        shutil.copyfileobj(source, out, length=1024 * 1024)
    os.chmod(output, 0o700 if mode & 0o111 else 0o600)

if zipfile.is_zipfile(archive):
    with zipfile.ZipFile(archive) as source:
        for item in source.infolist():
            mode = (item.external_attr >> 16) & 0xffff
            if (mode & 0o170000) == 0o120000:
                raise ValueError("bundle links are not allowed")
            if item.is_dir():
                destination(item.filename.rstrip("/")).mkdir(mode=0o700, parents=True, exist_ok=True)
            else:
                with source.open(item) as data:
                    copy_file(item.filename, data, item.file_size, mode)
else:
    with tarfile.open(archive, "r:*") as source:
        for item in source:
            if item.isdir():
                destination(item.name.rstrip("/")).mkdir(mode=0o700, parents=True, exist_ok=True)
            elif item.isfile():
                data = source.extractfile(item)
                if data is None:
                    raise ValueError("missing bundle content")
                with data:
                    copy_file(item.name, data, item.size, item.mode)
            else:
                raise ValueError("bundle links and special files are not allowed")
