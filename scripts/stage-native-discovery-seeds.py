#!/usr/bin/env python3
"""Stage only redistributable repository seeds for profile-specific CI discovery."""
import argparse,hashlib,json,re,xml.etree.ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest()
C='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';RSM='{urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100}';RAM='{urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100}'
p=argparse.ArgumentParser();p.add_argument('--standard',required=True,choices=('en16931','xrechnung','zugferd','peppol'));p.add_argument('--output',type=Path,required=True);a=p.parse_args()
if a.output.exists():raise FileExistsError(a.output)
a.output.mkdir(parents=True);specs=[]
UBL={'invoice':Path('tests/Conformance/generated/peppol-bis-billing/codelist-static/ISO4217_2015-success.xml'),'creditnote':Path('tests/Conformance/generated/peppol-bis-billing/codelist-static/UNCL1001-cn-success.xml')}
if a.standard=='en16931':
 specs=[('en16931-ubl-invoice','en16931-ubl-invoice','invoice','urn:cen.eu:en16931:2017'),('en16931-ubl-creditnote','en16931-ubl-creditnote','creditnote','urn:cen.eu:en16931:2017'),('en16931-cii','en16931-cii','cii','urn:cen.eu:en16931:2017')]
elif a.standard=='xrechnung':
 scenarios=json.loads(Path('docs/validation/inventories/xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios']
 for s in scenarios:
  syntax='creditnote' if s['syntax']=='ubl-creditnote' else 'invoice' if s['syntax']=='ubl-invoice' else 'cii'
  standard='xrechnung-'+s['syntax'];label=re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-')
  specs.append((label,standard,syntax,s['document_identifiers'][0]))
elif a.standard=='zugferd':
 profiles=[('minimum','urn:factur-x.eu:1p0:minimum'),('basic-wl','urn:factur-x.eu:1p0:basicwl'),('basic','urn:cen.eu:en16931:2017#compliant#urn:factur-x.eu:1p0:basic'),('comfort','urn:cen.eu:en16931:2017'),('extended','urn:cen.eu:en16931:2017#conformant#urn:factur-x.eu:1p0:extended')]
 specs=[('zugferd-'+name,'zugferd-'+name,'cii',identity) for name,identity in profiles]
else:
 specs=[('peppol-bis-billing-invoice','peppol-bis-billing','invoice','urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0'),('peppol-bis-billing-creditnote','peppol-bis-billing','creditnote','urn:cen.eu:en16931:2017#compliant#urn:fdc:peppol.eu:2017:poacc:billing:3.0')]
summary=[]
for label,profile,syntax,identity in specs:
 directory=a.output/label;directory.mkdir();seeds=[];seen=set()
 if syntax!='cii':candidates=[UBL[syntax]]
 elif profile.startswith('zugferd-'):candidates=[Path('tests/Conformance/generated')/profile/'positive.xml']
 elif profile=='en16931-cii':candidates=[Path('tests/fixtures/en16931-cii/reference-candidate.xml')]
 else:candidates=[Path('tests/Conformance/generated/xrechnung-cii/baseline.xml')]
 base=Path('tests/Conformance/generated')/profile
 # Include project-authored, complete positive candidates that activate extra
 # groups (tax breakdowns, payment, code lists and invoice periods).
 for corpus in ('rule-complex','rule-direct','rule-presence','vefa-adapted','codelist-static'):
  candidates += sorted((base/corpus).glob('*-success*.xml'))
 for src in candidates:
  document=ET.fromstring(src.read_bytes())
  local=document.tag.rsplit('}',1)[-1]
  if syntax=='invoice' and local!='Invoice' or syntax=='creditnote' and local!='CreditNote' or syntax=='cii' and local!='CrossIndustryInvoice':continue
  field=document.find(C+'CustomizationID') if syntax!='cii' else document.find('./'+RSM+'ExchangedDocumentContext/'+RAM+'GuidelineSpecifiedDocumentContextParameter/'+RAM+'ID')
  if field is None:raise ValueError('Synthetic seed lacks profile identity: '+str(src))
  field.text=identity
  if syntax!='cii':
   process=document.find(C+'ProfileID')
   if process is not None:process.text='urn:fdc:peppol.eu:2017:poacc:billing:01:1.0' if a.standard in ('peppol','xrechnung') else 'urn:cen.eu:en16931:2017'
  data=ET.tostring(document,encoding='utf-8',xml_declaration=True);digest=sha(data)
  if digest in seen:continue
  seen.add(digest);name='synthetic-'+digest[:16]+'.xml';(directory/name).write_bytes(data);seeds.append({'path':name,'sha256':digest,'project_seed':str(src)})
 gap_path=Path('docs/validation/inventories')/(profile+'-rule-gaps.json')
 gap=json.loads(gap_path.read_text())
 targets=sorted({r['id'] for r in gap['rules'] if r.get('id')})
 (directory/'targets.json').write_text(json.dumps(targets,indent=2)+'\n')
 summary.append({'folder':label,'inventory_profile':profile,'inventory_file':str(gap_path),'syntax':syntax,'document_identifier':identity,'target_count':len(targets),'seeds':seeds})
(a.output/'selection.json').write_text(json.dumps({'standard':a.standard,'profiles':summary,'qualification':'Staged XML uses project-authored and explicitly licensed adapted repository fixtures; validity and rule contexts remain to be established by the native run.'},indent=2)+'\n')
