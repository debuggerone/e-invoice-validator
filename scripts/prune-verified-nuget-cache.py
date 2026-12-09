#!/usr/bin/env python3
"""Keep only reviewed public NuGet packages with verified archive and extracted bytes.

The global packages folder is never trusted merely because it was restored from
CI cache. Unknown, incomplete, modified or linked entries are removed so NuGet
can fetch them again; no project data, credentials or test results are cached.
"""
import hashlib,json,os,shutil,zipfile
from pathlib import Path
root=Path(os.environ['NUGET_PACKAGES']); index=json.loads(Path('resources/dependency-licenses/index.json').read_text())['packages'];checked=removed=0
if not root.exists():raise SystemExit(0)
def drop(path):
 global removed
 if path.is_symlink() or path.is_file():path.unlink()
 else:shutil.rmtree(path)
 removed+=1
for package in root.iterdir():
 if package.is_symlink() or not package.is_dir():drop(package);continue
 for version in package.iterdir():
  if version.is_symlink() or not version.is_dir():drop(version);continue
  identity=package.name.lower()+'/'+version.name.lower();expected=index.get(identity,{}).get('packageSha256');archive=version/(package.name.lower()+'.'+version.name.lower()+'.nupkg')
  try:
   if not expected or archive.is_symlink() or not archive.is_file() or hashlib.sha256(archive.read_bytes()).hexdigest()!=expected:raise ValueError('unknown or changed archive')
   with zipfile.ZipFile(archive) as z:
    entries={}
    for info in z.infolist():
     if info.is_dir():continue
     key=info.filename.lower()
     if key in entries:raise ValueError('ambiguous archive entry')
     entries[key]=info
    for file in version.rglob('*'):
     if file.is_symlink():raise ValueError('linked package entry')
     if not file.is_file():continue
     relative=file.relative_to(version).as_posix()
     if relative in (archive.name,archive.name+'.sha512','.nupkg.metadata'):continue
     info=entries.get(relative.lower())
     if info is None or hashlib.sha256(file.read_bytes()).digest()!=hashlib.sha256(z.read(info)).digest():raise ValueError('changed extracted entry')
    actual={p.relative_to(version).as_posix().lower() for p in version.rglob('*') if p.is_file()}
    for name in entries:
     if name.startswith(('lib/','runtimes/','build/','buildtransitive/','analyzers/','tools/','contentfiles/')) and name not in actual:raise ValueError('missing extracted entry')
   checked+=1
  except (OSError,ValueError,zipfile.BadZipFile,KeyError):drop(version)
 if not any(package.iterdir()):package.rmdir()
print(f'NuGet cache: {checked} reviewed packages retained; {removed} unknown or invalid entries removed.')
