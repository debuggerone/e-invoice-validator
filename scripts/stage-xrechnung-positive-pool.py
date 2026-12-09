"""Stage pinned KoSIT examples only in the private CI replay workspace."""
import argparse
import hashlib
import importlib.util
from pathlib import Path

parser = argparse.ArgumentParser(description=__doc__)
parser.add_argument("archive", type=Path)
parser.add_argument("directory", type=Path)
args = parser.parse_args()
data = args.archive.read_bytes()
if len(data) != 5586900 or hashlib.sha256(data).hexdigest() != "1e81ef7563e0fa04c0e0b0631318a7e0843a3c0beb57d83ef95ac0c4a095e3d7":
    raise ValueError("Unexpected KoSIT testsuite artifact")
spec = importlib.util.spec_from_file_location("kosit", Path(__file__).with_name("compare-kosit.py"))
kosit = importlib.util.module_from_spec(spec)
spec.loader.exec_module(kosit)
args.directory.mkdir(parents=True, exist_ok=True)
kosit.extract_official(args.archive, args.directory)
