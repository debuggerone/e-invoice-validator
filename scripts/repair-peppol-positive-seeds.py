#!/usr/bin/env python3
"""Materialize the targeted repair for project-authored Peppol positive seeds.

Only positive candidate references are changed. Rule-specific mutations and
all negative candidates remain available for independent replay.
"""
import hashlib,json,xml.etree.ElementTree as ET
from pathlib import Path
inv=Path('docs/validation/inventories');out=Path('tests/Conformance/generated/peppol-positive-repairs/xml');out.mkdir(parents=True,exist_ok=True)
a='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}';b='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}'
files=('business-field-static-candidates.json','scenario-business-static-candidates.json','ubl-cr-static-candidates.json','ubl-sr-static-candidates.json','ubl-sr-context-static-candidates.json','peppol-national-static-candidates.json','datatype-static-candidates.json','datatype-xsd-first-static-candidates.json')
replacements={}
def repaired(ref):
 path=Path(ref['path']);old=ref['sha256']
 if not path.is_file():return ref
 raw=path.read_bytes()
 if hashlib.sha256(raw).hexdigest()!=old:raise ValueError('Source hash mismatch: '+str(path))
 tree=ET.fromstring(raw);changed=False
 for role in ('AccountingSupplierParty','AccountingCustomerParty'):
  party=tree.find('./'+a+role+'/'+a+'Party')
  if party is None:continue
  for ident in party.findall('./'+a+'PartyIdentification/'+b+'ID'):
   if ident.get('schemeID')=='0088' and ident.text=='1234567890123':
    ep=party.find('./'+b+'EndpointID')
    if ep is not None and ep.get('schemeID')=='0088' and ep.text in ('5790000435968','5790000435975'):ident.text=ep.text;changed=True
    else:ident.text='5790000435968';changed=True
  if role=='AccountingSupplierParty' and party.find('./'+a+'Contact') is None:
   contact=ET.Element(a+'Contact');ET.SubElement(contact,b+'Name').text='Example contact';ET.SubElement(contact,b+'Telephone').text='+49 30 1234567';ET.SubElement(contact,b+'ElectronicMail').text='contact@example.invalid';party.append(contact);changed=True
 if not changed:return ref
 content=ET.tostring(tree,encoding='utf-8',xml_declaration=True);digest=hashlib.sha256(content).hexdigest();target=out/(digest+'.xml');target.write_bytes(content);new=dict(ref);new.update(path=str(target),sha256=digest);replacements[(str(path),old)]=(str(target),digest);return new
for name in files:
 path=inv/name
 if not path.exists():continue
 data=json.loads(path.read_text());changed=False
 for group in data.get('profiles',[]):
  if not group.get('profile','').startswith('peppol-bis-billing-'):continue
  for row in group.get('rules',[]):
   if row.get('status')!='pair_materialized_unverified' or not isinstance(row.get('positive'),dict):continue
   old=row['positive'];new=repaired(old)
   if new!=old:row['positive']=new;changed=True
 if changed:path.write_text(json.dumps(data,indent=2)+'\n')
index=inv/'peppol-scenario-rule-gaps-3.0.22.json';data=json.loads(index.read_text())
for group in data['profiles'].values():
 for row in group['rules']:
  for ref in row.get('local_positive',[]):
   replacement=replacements.get((ref['path'],ref['sha256']))
   if replacement:ref['path'],ref['sha256']=replacement
   else:
    new=repaired(ref)
    if new!=ref:ref.update(new)
index.write_text(json.dumps(data,indent=2)+'\n')
