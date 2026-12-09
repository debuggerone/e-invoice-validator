#!/usr/bin/env python3
"""Capture source/runtime IDs, code-list references and schema provenance as metadata.

Does not run schemas, stylesheets or project tests. No XPath expressions are published.
"""
import collections,hashlib,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
from inventory_metadata import publish
sha=lambda b:hashlib.sha256(b).hexdigest()
S='{http://purl.oclc.org/dsdl/schematron}';X='{http://www.w3.org/1999/XSL/Transform}';V='{http://purl.oclc.org/dsdl/svrl}'
out=Path('docs/validation/inventories');locks=json.loads(Path('resources/rule-packages.lock.json').read_text())['packages']

def source(data):
 tree=ET.fromstring(data);rules=collections.defaultdict(list);variables=[]
 for n in tree.iter(S+'let'):
  name=n.get('name','')
  if re.search('(?:CODE|LIST|CURRENCY)',name,re.I):variables.append(name)
 for pat in tree.iter(S+'pattern'):
  for r in pat.iter(S+'rule'):
   for e in r:
    if e.tag not in (S+'assert',S+'report'):continue
    rid=e.get('id')
    if rid:
     expression=e.get('test','')
     rules[rid].append({'severity':e.get('flag') or e.get('role'),'constant_true':expression.strip() in ('true()','true( )'),'variables':sorted(set(re.findall(r'\$([A-Za-z_][\w.-]*)',expression))),'code_list_ids':sorted(set(re.findall(r"cl\s*\[\s*@id\s*=\s*['\"]?(\d+)",expression))),'pattern':pat.get('id')})
 return rules,sorted(set(variables))

def compiled(data):
 root=ET.fromstring(data);rules=collections.defaultdict(list);anonymous=0;dynamic=0
 for n in root.iter():
  if n.tag not in (V+'failed-assert',V+'successful-report'):continue
  attrs={x.get('name'):''.join(x.itertext()).strip() for x in n.findall(X+'attribute') if x.get('name') in ('id','flag','role','test')}
  id=n.get('id') or attrs.get('id');flag=n.get('flag') or attrs.get('flag') or attrs.get('role')
  if id:rules[id].append({'severity':flag,'kind':n.tag.rsplit('}',1)[-1],'constant_true':(n.get('test') or attrs.get('test') or '').strip() in ('true()','true( )')})
  else:anonymous+=1
  if any(list(a) for a in n.findall(X+'attribute') if a.get('name')=='id'):dynamic+=1
 return rules,anonymous,dynamic

def comparison(src,run):
 return [{'id':id,'source':src.get(id,[]),'runtime':run.get(id,[]),'status':'both' if id in src and id in run else 'source_only' if id in src else 'runtime_only'} for id in sorted(set(src)|set(run))]

def zipasset(z,path):
 data=z.read(path);return {'path':path,'sha256':sha(data)},data
cen_source=Path('var/upstream/cen/source.zip');kosit=Path('var/upstream/xrechnung/xrechnung-3.0.2-validator-configuration-2026-08-31.zip');xr=Path('var/upstream/xrechnung/xrechnung-schematron-2.6.0.zip');ferd=Path('var/ZUGFeRD_2.5.2_DE.zip')
for p in (kosit,):
 expected=next(e for e in locks if e['name']==p.name)
 if sha(p.read_bytes())!=expected['sha256']:raise ValueError('locked package checksum differs: '+str(p))
with zipfile.ZipFile(kosit) as k,zipfile.ZipFile(xr) as x,zipfile.ZipFile(ferd) as f:
 for syntax in ('ubl','cii'):
  for version in ('1.3.17','1.3.16'):
   package=Path(f'var/upstream/cen/en16931-{syntax}-{version}.zip')
   if version=='1.3.17':
    expected=next(e for e in locks if e['name']==package.name)
    if sha(package.read_bytes())!=expected['sha256']:raise ValueError('locked package checksum differs: '+str(package))
   with zipfile.ZipFile(package) as c:
    sch=f'schematron/preprocessed/EN16931-{syntax.upper()}-validation-preprocessed.sch';xslt=f'xslt/EN16931-{syntax.upper()}-validation.xslt';sa,sd=zipasset(c,sch);ra,rd=zipasset(c,xslt);sr,variables=source(sd);cr,anon,dyn=compiled(rd)
    if version=='1.3.17':
     profiles=[('en16931-ubl-invoice',27),('en16931-ubl-creditnote',28)] if syntax=='ubl' else [('en16931-cii',29)]
     for profile,issue in profiles:
      schema_prefix='resources/ubl/2.1/xsd/' if syntax=='ubl' else 'resources/cii/16b/xsd/'
      schema=[{'path':n,'sha256':sha(k.read(n))} for n in k.namelist() if n.startswith(schema_prefix) and n.endswith('.xsd')]
      entry=('resources/ubl/2.1/xsd/maindoc/UBL-Invoice-2.1.xsd' if issue==27 else 'resources/ubl/2.1/xsd/maindoc/UBL-CreditNote-2.1.xsd' if issue==28 else 'resources/cii/16b/xsd/CrossIndustryInvoice_100pD16B.xsd')
      publish(out/f'{profile}-source-runtime-1.3.17.json',{'profile':profile,'issue':issue,'archive_sha256':sha(package.read_bytes()),'source_url':f'https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/tag/validation-{version}','license':'EUPL-1.2 for CEN rule sources; see KoSIT package notices for syntax schemas','source_asset':sa,'runtime_asset':ra,'schema_package_sha256':sha(kosit.read_bytes()),'schema_entrypoint':entry,'schema_assets':schema,'schema_license_note':('UBL 2.1 schema headers identify OASIS copyright; bundled archive has no separate schema-specific license notice. Review OASIS terms under #96.' if syntax=='ubl' else 'UN/CEFACT D16B schema header contains copyright, redistribution and no-modification conditions; preserve notices and review under #96.'),'codelist_source':{'path':f'schematron/codelist/EN16931-{syntax.upper()}-codes.sch','sha256':sha(c.read(f'schematron/codelist/EN16931-{syntax.upper()}-codes.sch')),'named_variables':variables,'rule_ids':sorted(source(c.read(f'schematron/codelist/EN16931-{syntax.upper()}-codes.sch'))[0])},'anonymous_svrl_nodes':anon,'dynamic_ids':dyn,'rule_ids':comparison(sr,cr),'limitations':'ID matching is static; profile context and replay semantics require #81.'})
    else:
     p=f'resources/{syntax}/{"2.1" if syntax=="ubl" else "16b"}/xsl/EN16931-{syntax.upper()}-validation.xsl';_,bundled=zipasset(k,p);br,ba,bd=compiled(bundled)
     source_xr=f'schematron/{syntax}/XRechnung-{syntax.upper()}-validation.sch';xsl_xr=f'schematron/{syntax}/XRechnung-{syntax.upper()}-validation.xsl';runtime_xr=f'resources/xrechnung/3.0.2/xsl/XRechnung-{syntax.upper()}-validation.xsl'
     xsa,xsd=zipasset(x,source_xr);xa,xd=zipasset(x,xsl_xr);xra,xrd=zipasset(k,runtime_xr);xsr,xvars=source(xsd);xcr,xanon,xdyn=compiled(xrd)
     profiles=[('xrechnung-ubl-invoice',30),('xrechnung-ubl-creditnote',31)] if syntax=='ubl' else [('xrechnung-cii',32)]
     for profile,issue in profiles:
      scenario_inventory=json.loads((out/f'{profile}-2026-08-31.json').read_text());scenario=scenario_inventory['scenario']
      schema_assets=[a for a in scenario_inventory['assets'] if a['path'].endswith('.xsd')]
      publish(out/f'{profile}-source-runtime-2026-08-31.json',{'profile':profile,'issue':issue,'scenario':scenario,'kosit_archive_sha256':sha(kosit.read_bytes()),'schema_assets':schema_assets,'schema_license_note':('UBL 2.1 schema headers identify OASIS copyright; bundled archive has no separate schema-specific license notice. Review OASIS terms under #96.' if syntax=='ubl' else 'UN/CEFACT D16B schema headers contain copyright, redistribution and no-modification conditions; preserve notices and review under #96.'),'cen_source_release_sha256':sha(package.read_bytes()),'cen_source_url':f'https://github.com/ConnectingEurope/eInvoicing-EN16931/releases/tag/validation-{version}','cen_source_asset':sa,'cen_official_runtime_asset':ra,'cen_bundled_runtime':{'path':p,'sha256':sha(bundled)},'cen_compiled_identical':sha(rd)==sha(bundled),'cen_rule_ids':comparison(sr,br),'cen_anonymous_nodes':ba,'cen_dynamic_ids':bd,'xrechnung_schematron_url':'https://projekte.kosit.org/api/v4/projects/356/packages/maven/de/xeinkauf/xrechnung-3.0.2-schematron/2.6.0/xrechnung-3.0.2-schematron-2.6.0.zip','xrechnung_source_archive_sha256':sha(xr.read_bytes()),'xrechnung_source_license':'Apache-2.0 (LICENSE in source archive); KoSIT distribution bundles mixed third-party components','xrechnung_source_asset':xsa,'xrechnung_official_runtime_asset':xa,'xrechnung_bundled_runtime_asset':xra,'xrechnung_compiled_identical':sha(xd)==sha(xrd),'xrechnung_rule_ids':comparison(xsr,xcr),'xrechnung_anonymous_nodes':xanon,'xrechnung_dynamic_ids':xdyn,'codelist_source':{'path':'schematron/common.sch','sha256':sha(x.read('schematron/common.sch')),'source_named_variables':source(x.read('schematron/common.sch'))[1],'referenced_variables_by_rule':{rid:sorted(set(v for item in occurrences for v in item['variables'])) for rid,occurrences in xsr.items() if any(item['variables'] for item in occurrences)}},'limitations':'Static ID reconciliation only; schema entrypoints and severity overrides are in the linked scenario inventory, rule firing and effective coverage remain in #81.'})
 for i,profile,label in [(0,'minimum','MINIMUM'),(1,'basic-wl','BASIC-WL'),(2,'basic','BASIC'),(3,'comfort','EN16931'),(4,'extended','EXTENDED')]:
  dirs=['MINIMUM','BASICWL','BASIC','EN16931','EXTENDED'];base=f'Schema/{i}_Factur-X_1.09.2_{dirs[i]}/';sch=base+f'FACTUR-X_{label}.sch';sa,sd=zipasset(f,sch);sr,variables=source(sd);existing=json.loads((out/f'zugferd-{profile}-2.5.2.json').read_text());xs=next(a for a in existing['assets'] if a['key'].endswith('-4'));runtime=Path('var/upstream/zugferd/original-package')/xs['path'];cr,anon,dyn=compiled(runtime.read_bytes())
  publish(out/f'zugferd-{profile}-source-runtime-2.5.2.json',{'profile':profile,'archive_sha256':sha(ferd.read_bytes()),'license':'Apache-2.0 for FeRD technical schema and Schematron; other package contents may have different rights','source_asset':sa,'runtime_asset':xs,'source_named_codelist_variables':variables,'anonymous_svrl_nodes':anon,'dynamic_ids':dyn,'rule_ids':comparison(sr,cr)})
