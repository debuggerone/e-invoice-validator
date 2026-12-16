#!/usr/bin/env python3
"""Preflight every release package before publishing to NuGet.org.

A NuGet.org repository countersignature can change .signature.p7s; all other
package entries must be byte-identical. Existing packages must also have a valid
NuGet signature and NuGet.org must report the required account as an owner.
"""
import hashlib
import json
import os
import pathlib
import re
import subprocess
import sys
import urllib.error
import urllib.parse
import urllib.request
import xml.etree.ElementTree as ET
import zipfile

BASE_IDS = ('EInvoice.Validation', 'Peppol.Core', 'Peppol.Discovery', 'Peppol.Client', 'EInvoice.Validator.SDK')
V060_IDS = ('EInvoice.Edifact', 'EInvoice.Core', 'EInvoice.Pdf', 'EInvoice.Countries.France', 'EInvoice.Countries.France.Pdf', 'EInvoice.Validation.Abstractions', 'EInvoice.Validation.Engine', 'EInvoice.Schematron', 'EInvoice.Formats.Xml', 'EInvoice.Erp', 'EInvoice.Profiles', 'EInvoice.Testing')
OWNER = 'jochenschultz'
SOURCE = 'https://api.nuget.org/v3/index.json'
FLAT = 'https://api.nuget.org/v3-flatcontainer/'
SEARCH = 'https://azuresearch-usnc.nuget.org/query'
MAX_FILE = 200_000_000

def package_ids(version):
    core = version.split('-', 1)[0]
    numbers = tuple(int(part) for part in core.split('.'))
    if numbers >= (1, 2, 0):
        return package_ids('1.1.0') + ('EInvoice.KoSIT', 'EInvoice.Repair')
    if numbers >= (1, 1, 0):
        return BASE_IDS + V060_IDS + ('EInvoice.Countries.Poland', 'EInvoice.KSeF','EInvoice.Countries.Norway','EInvoice.Countries.Denmark','EInvoice.Countries.Belgium','EInvoice.Countries.Netherlands','EInvoice.Countries.Switzerland','EInvoice.Countries.Austria','EInvoice.FACe','EInvoice.Countries.Spain','EInvoice.ANAF','EInvoice.Countries.Romania','EInvoice.SdI','EInvoice.Countries.Italy','EInvoice.NAV','EInvoice.Countries.Hungary')
    return BASE_IDS + V060_IDS if numbers >= (0, 6, 0) else BASE_IDS

def fetch(url, missing_ok=False):
    request=urllib.request.Request(url,headers={'User-Agent':'e-invoice-validator-release/1.0','Cache-Control':'no-cache'})
    try:
        with urllib.request.urlopen(request,timeout=60) as response:
            if response.geturl().split('/')[2].lower() not in ('api.nuget.org','azuresearch-usnc.nuget.org'):
                raise ValueError('Unexpected NuGet redirect host')
            data=response.read(MAX_FILE+1)
            if len(data)>MAX_FILE: raise ValueError('NuGet response exceeds size limit')
            return data
    except urllib.error.HTTPError as error:
        if missing_ok and error.code==404:return None
        raise

def entries(path):
    result={}
    with zipfile.ZipFile(path) as archive:
        for entry in archive.infolist():
            name=entry.filename
            if name in result:raise ValueError('Duplicate ZIP entry: '+name)
            if name.startswith('/') or '\\' in name or '..' in pathlib.PurePosixPath(name).parts:
                raise ValueError('Unsafe ZIP entry: '+name)
            if entry.file_size>MAX_FILE:raise ValueError('Oversized ZIP entry: '+name)
            # NuGet.org adds a repository countersignature to the author signature.
            if name=='.signature.p7s':
                result[name]=None
            else:
                with archive.open(entry) as stream:
                    digest=hashlib.sha256();size=0
                    while True:
                        part=stream.read(1024*1024)
                        if not part:break
                        size+=len(part)
                        if size>MAX_FILE:raise ValueError('Oversized ZIP entry: '+name)
                        digest.update(part)
                result[name]=(size,digest.digest())
    return result

def package_identity(path):
    with zipfile.ZipFile(path) as archive:
        names=[n for n in archive.namelist() if '/' not in n and n.lower().endswith('.nuspec')]
        if len(names)!=1:raise ValueError('Expected exactly one root nuspec in '+str(path))
        data=archive.read(names[0])
    if len(data)>1_000_000 or b'<!DOCTYPE' in data.upper():raise ValueError('Invalid nuspec')
    root=ET.fromstring(data)
    metadata=next((x for x in root if x.tag.rsplit('}',1)[-1]=='metadata'),None)
    if metadata is None:raise ValueError('Missing nuspec metadata')
    def field(name):
        values=[x.text for x in metadata if x.tag.rsplit('}',1)[-1]==name]
        if len(values)!=1 or not values[0]:raise ValueError('Missing or ambiguous nuspec '+name)
        return values[0].strip()
    return field('id'),field('version')

def owners(package_id):
    query=urllib.parse.urlencode({'q':'packageid:'+package_id,'prerelease':'true','take':'100','semVerLevel':'2.0.0'})
    payload=json.loads(fetch(SEARCH+'?'+query))
    matches=[p for p in payload['data'] if p.get('id','').casefold()==package_id.casefold()]
    if len(matches)>1:raise ValueError('Ambiguous NuGet search result: '+package_id)
    if not matches:return None
    value=matches[0].get('owners')
    if isinstance(value,str):value=[value]
    if not isinstance(value,list) or not all(isinstance(v,str) for v in value):raise ValueError('NuGet owners unavailable: '+package_id)
    return {v.casefold() for v in value}

def main():
    folder=pathlib.Path(sys.argv[1]).resolve(); version=sys.argv[2]
    # Reject forms whose normalization could change the URL or version identity.
    if not re.fullmatch(r'(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-[0-9A-Za-z]+(?:[.-][0-9A-Za-z]+)*)?',version):
        raise ValueError('Release version must be a normalized three-component SemVer')
    release_ids=package_ids(version)
    api_key=os.environ.get('NUGET_API_KEY','')
    if not api_key:raise ValueError('NuGet API key is missing')
    release_mode=os.environ.get('RELEASE_MODE')
    if release_mode not in ('author-signature','github-attestation'):
        raise ValueError('Select the verified release mode before publishing')
    packages={}
    for path in folder.glob('*.nupkg'):
        name,actual_version=package_identity(path)
        if name not in release_ids or name in packages or actual_version.lower()!=version.lower():raise ValueError('Unexpected or duplicate local package: '+name)
        if release_mode=='author-signature':
            if '.signature.p7s' not in entries(path):raise ValueError('Missing NuGet author signature: '+name)
            subprocess.run(['dotnet','nuget','verify',str(path),'--all'],check=True)
        else:
            subprocess.run(['gh','attestation','verify',str(path),'--repo','debuggerone/e-invoice-validator',
                            '--signer-workflow','debuggerone/e-invoice-validator/.github/workflows/release.yml'],check=True)
        packages[name]=path
    if set(packages)!=set(release_ids):raise ValueError('Release does not contain the required package IDs for its version')
    work=folder.parent/'nuget-preflight';work.mkdir(parents=True,exist_ok=True)
    todo=[]
    # Finish the entire preflight before sending any publish request.
    for name in release_ids:
        package_id=name.lower(); index_raw=fetch(FLAT+package_id+'/index.json',missing_ok=True)
        found_owners=owners(name)
        if found_owners is not None and OWNER.casefold() not in found_owners:
            raise ValueError('NuGet package owner does not include '+OWNER+': '+name)
        if index_raw is not None and found_owners is None:
            raise ValueError('NuGet package exists but owner cannot be confirmed: '+name)
        versions=[] if index_raw is None else json.loads(index_raw)['versions']
        if not any(v.lower()==version.lower() for v in versions):
            todo.append(name);print(name+': version available for publication',flush=True);continue
        remote=fetch(FLAT+package_id+'/'+version.lower()+'/'+package_id+'.'+version.lower()+'.nupkg')
        remote_path=work/(package_id+'.nupkg');remote_path.write_bytes(remote)
        subprocess.run(['dotnet','nuget','verify',str(remote_path),'--all'],check=True)
        local_entries=entries(packages[name]);remote_entries=entries(remote_path)
        if '.signature.p7s' not in remote_entries:
            raise ValueError('Expected NuGet.org repository signature: '+name)
        local_entries.pop('.signature.p7s',None);remote_entries.pop('.signature.p7s')
        if local_entries!=remote_entries:raise ValueError('Published version has different package content: '+name)
        print(name+': confirmed owner and identical package content; skipping existing version',flush=True)
    for name in todo:
        print('Publishing '+name+' '+version,flush=True)
        # No --skip-duplicate: a concurrent upload or ownership conflict must fail.
        pushed=subprocess.run(['dotnet','nuget','push',str(packages[name]),'--source',SOURCE,'--api-key',api_key])
        if pushed.returncode:
            raise SystemExit('NuGet push failed for '+name)

if __name__=='__main__':main()
