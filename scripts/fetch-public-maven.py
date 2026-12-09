#!/usr/bin/env python3
"""Fetch pinned public artifacts from Maven Central, then its GCS mirror.

The GCS mirror documents its Maven Central sync at
https://maven-central.storage.googleapis.com/index.html. Artifacts are accepted
only by repository-pinned SHA-256, regardless of the responding source.
"""
import hashlib, os, sys, time, urllib.error, urllib.request
from pathlib import Path
ARTIFACTS={
 'saxon':('net/sf/saxon/Saxon-HE/10.9/Saxon-HE-10.9.jar','491d8edf4ec811d15c2b2417b007218b9b938f15e4dfbad004025beb4e70e960'),
 # GitHub release v1.6.3 asset SHA-256: same published standalone artifact.
 'kosit':('org/kosit/validator/1.6.3/validator-1.6.3-standalone.jar','799e64befca97d4080e03608c80b85dd5a5ecc5f4ae4f35d1116ec2855b9a7c9'),
 'mustang':('org/mustangproject/Mustang-CLI/2.26.0/Mustang-CLI-2.26.0.jar','42d7868cb68264874a7b8cab4c3587b03b23ccc7cd72373da917f66758bb9736'),
}
SOURCES=('https://repo.maven.apache.org/maven2/', 'https://maven-central.storage-download.googleapis.com/maven2/')
if len(sys.argv)!=3 or sys.argv[1] not in ARTIFACTS:raise SystemExit('Usage: fetch-public-maven.py {saxon|kosit|mustang} OUTPUT')
relative,digest=ARTIFACTS[sys.argv[1]];output=Path(sys.argv[2]);output.parent.mkdir(parents=True,exist_ok=True);temp=output.with_name(output.name+'.partial')
for base in SOURCES:
 for attempt in range(3):
  try:
   with urllib.request.urlopen(urllib.request.Request(base+relative,headers={'User-Agent':'e-invoice-validator-ci/1'}),timeout=120) as response,temp.open('wb') as out:
    h=hashlib.sha256();size=0
    while chunk:=response.read(1024*1024):
     size+=len(chunk)
     if size>200_000_000:raise ValueError('artifact exceeds size limit')
     h.update(chunk);out.write(chunk)
   if h.hexdigest()!=digest:raise ValueError('pinned SHA-256 mismatch')
   os.replace(temp,output);print('Verified',sys.argv[1],'from',base,'SHA-256',digest);raise SystemExit(0)
  except (OSError,ValueError) as error:
   temp.unlink(missing_ok=True);print('Fetch failed:',base,type(error).__name__,str(error),file=sys.stderr)
   if attempt<2:time.sleep(2**attempt)
raise SystemExit('All pinned public Maven sources failed')
