#!/usr/bin/env python3
"""Keep the intended duplicate legal field while avoiding duplicate seller/buyer names."""
import copy,hashlib,json,xml.etree.ElementTree as ET
from pathlib import Path
source=Path('docs/validation/inventories/ubl-sr-static-candidates.json');data=json.loads(source.read_text());out=Path('tests/Conformance/generated/ubl-sr-single-name-variants/xml');out.mkdir(parents=True,exist_ok=True);cac='{urn:oasis:names:specification:ubl:schema:xsd:CommonAggregateComponents-2}';cbc='{urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2}';profiles=[]
for group in data['profiles']:
 rows=[]
 for row in group['rules']:
  rid=row['id']
  if rid not in ('UBL-SR-11','UBL-SR-14','UBL-SR-17') or row.get('status')!='pair_materialized_unverified':continue
  previous=row['negative'];file=Path(previous['path']);raw=file.read_bytes()
  if hashlib.sha256(raw).hexdigest()!=previous['sha256']:raise ValueError('Source witness hash mismatch: '+str(file))
  tree=ET.fromstring(raw);role='AccountingCustomerParty' if rid=='UBL-SR-17' else 'AccountingSupplierParty';entities=tree.findall('./'+cac+role+'/'+cac+'Party/'+cac+'PartyLegalEntity')
  if len(entities)<2:raise ValueError('Missing duplicated PartyLegalEntity: '+str(file))
  for entity in entities[1:]:
   for name in entity.findall(cbc+'RegistrationName'):entity.remove(name)
  payload=ET.tostring(tree,encoding='utf-8',xml_declaration=True);digest=hashlib.sha256(payload).hexdigest();target=out/(digest+'.xml');target.write_bytes(payload);item=copy.deepcopy(row);item['negative']={'path':str(target),'sha256':digest,'severity':previous['severity']};item['qualification']='Rule-targeted negative retains two legal identifiers/forms but one RegistrationName. XSD validity and actual diagnostics await central replay; no rule execution is claimed.';rows.append(item)
 if rows:profiles.append({k:v for k,v in group.items() if k!='rules'}|{'rules':rows})
Path('docs/validation/inventories/ubl-sr-single-name-variants.json').write_text(json.dumps({'schema_version':1,'profiles':profiles},indent=2)+'\n')
