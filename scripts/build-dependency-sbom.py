#!/usr/bin/env python3
"""Build a deterministic CycloneDX inventory of restored production project packages."""
import argparse, base64, json
from pathlib import Path
from urllib.parse import quote

PROJECTS=['EInvoice.Validation','EInvoice.Validation.Abstractions','EInvoice.Validation.Engine','EInvoice.Schematron','EInvoice.Formats.Xml','EInvoice.Erp','EInvoice.Profiles','EInvoice.Testing','EInvoice.Core','EInvoice.Pdf','EInvoice.Countries.France','EInvoice.Countries.France.Pdf','EInvoice.SDK','EInvoice.Edifact','EInvoice.Countries.Poland','EInvoice.KSeF','EInvoice.Countries.Norway','EInvoice.Countries.Denmark','EInvoice.Countries.Belgium','EInvoice.Countries.Netherlands','EInvoice.Countries.Switzerland','EInvoice.Countries.Austria','EInvoice.FACe','EInvoice.Countries.Spain','EInvoice.ANAF','EInvoice.Countries.Romania','EInvoice.SdI','EInvoice.Countries.Italy','EInvoice.NAV','EInvoice.Countries.Hungary','EInvoice.KoSIT','EInvoice.Repair','EInvoice.Api','EInvoice.Cli','EInvoice.Hybrid.Limiter','EInvoice.Validation.Worker','Peppol.Core','Peppol.Discovery','Peppol.Client']
def build(root):
    components={}; edges={}
    for project in PROJECTS:
        path=root/'src'/project/'obj'/'project.assets.json'
        data=json.loads(path.read_text(encoding='utf-8'))
        packages={name:entry for name,entry in data['libraries'].items() if entry.get('type')=='package'}
        for name,entry in packages.items():
            package,version=name.rsplit('/',1)
            digest=base64.b64decode(entry['sha512'],validate=True).hex()
            ref='pkg:nuget/'+quote(package,safe='')+'@'+quote(version,safe='')
            component={'type':'library','bom-ref':ref,'name':package,'version':version,'purl':ref,'hashes':[{'alg':'SHA-512','content':digest}]}
            if ref in components and components[ref]!=component: raise ValueError('Package hash differs between project restores: '+name)
            components[ref]=component
        for target in data['targets'].values():
            by_id={key.rsplit('/',1)[0].lower():key for key in target if key in packages}
            for name,entry in target.items():
                if name not in packages: continue
                package,version=name.rsplit('/',1); ref='pkg:nuget/'+quote(package,safe='')+'@'+quote(version,safe='')
                deps=edges.setdefault(ref,set())
                for dep in entry.get('dependencies',{}):
                    if dep.lower() in by_id:
                        identity=by_id[dep.lower()]; dname,dversion=identity.rsplit('/',1)
                        deps.add('pkg:nuget/'+quote(dname,safe='')+'@'+quote(dversion,safe=''))
    if not components: raise ValueError('No restored NuGet dependencies')
    return {'bomFormat':'CycloneDX','specVersion':'1.5','version':1,'metadata':{'tools':{'components':[{'type':'application','name':'e-invoice-validator dependency inventory'}]}},'components':[components[x] for x in sorted(components)],'dependencies':[{'ref':x,'dependsOn':sorted(edges[x])} for x in sorted(edges)]}
if __name__=='__main__':
    parser=argparse.ArgumentParser(); parser.add_argument('--root',type=Path,default=Path('.')); parser.add_argument('--output',type=Path,required=True); a=parser.parse_args()
    a.output.write_text(json.dumps(build(a.root),indent=2,ensure_ascii=False)+'\n',encoding='utf-8')
