#!/usr/bin/env python3
"""Generate synthetic rule-targeted Peppol common identifier candidates."""
import json,hashlib,copy,importlib.util,xml.etree.ElementTree as ET
from pathlib import Path
sha=lambda x:hashlib.sha256(x).hexdigest();spec=importlib.util.spec_from_file_location('ubl',Path('scripts/materialize-peppol-codelist-documents.py'));ubl=importlib.util.module_from_spec(spec);spec.loader.exec_module(ubl);s='{http://purl.oclc.org/dsdl/schematron}';source_path=Path('var/upstream/peppol/PEPPOL-EN16931-UBL.sch');data=source_path.read_bytes();lock=json.loads(Path('resources/validation-rules/resources/validation-rules/peppol/3.0.22/source-lock.json').read_text());source=next(x for x in lock['files'] if x['path'].endswith('/PEPPOL-EN16931-UBL.sch'))
if sha(data)!=source['sha256']:raise ValueError('Pinned source hash mismatch')
rules={}
for node in ET.fromstring(data).iter(s+'rule'):
 for assertion in node.findall(s+'assert'):
  if assertion.get('id'):rules[assertion.get('id')]=(node,assertion)
cases={'040':('0088','5790000435968','5790000435969'),'041':('0192','123456785','123456780'),'042':('0184','DK12345678','DK1234'),'052':('0096','1234567890','123'),'053':('0198','DK12345678','12345678'),'043':('0208','0123456749','0123456700'),'044':('0201','ABC123','AB!'),'045':('0210','12345678901','ABC'),'046':('9907','12345678901','ABC'),'047':('0211','12345678901','IT00000000001'),'049':('0007','5560160680','5560160681'),'050':('0151','51824753556','51824753557'),'054':('0106','12345678','123'),'055':('0190','12345678901234567890','123'),'056-1':('9944','NL123456789B01','NL123'),'057':('0217','123456789012','123')}
path=Path('docs/validation/inventories/peppol-national-static-candidates.json');report=json.loads(path.read_text());xml_dir=Path('tests/Conformance/generated/peppol-national-rule-corpus/xml');xml_dir.mkdir(parents=True,exist_ok=True)
for group in report['profiles']:
 kind=group['kind']
 for rid,(scheme,valid,invalid) in cases.items():
  rule='PEPPOL-COMMON-R'+rid;context,assertion=rules[rule];pos=ubl.seed(kind);party=pos.find(ubl.q(ubl.C,'AccountingSupplierParty')+'/'+ubl.q(ubl.C,'Party'));endpoint=party.find(ubl.q(ubl.B,'EndpointID'));
  if rid=='057':
   identification=ET.Element(ubl.q(ubl.C,'PartyIdentification'));ubl.add(identification,ubl.B,'ID',valid,schemeID=scheme);ubl.insert_before(party,identification,ubl.q(ubl.C,'PartyName'));neg=copy.deepcopy(pos);next(n for n in neg.findall(ubl.q(ubl.C,'AccountingSupplierParty')+'/'+ubl.q(ubl.C,'Party')+'/'+ubl.q(ubl.C,'PartyIdentification')+'/'+ubl.q(ubl.B,'ID')) if n.get('schemeID')==scheme).text=invalid
  else:
   endpoint.set('schemeID',scheme);endpoint.text=valid;neg=copy.deepcopy(pos);neg.find(ubl.q(ubl.C,'AccountingSupplierParty')+'/'+ubl.q(ubl.C,'Party')+'/'+ubl.q(ubl.B,'EndpointID')).text=invalid
  refs=[]
  for doc in (pos,neg):
   content=ET.tostring(doc,encoding='utf-8',xml_declaration=True);digest=sha(content);target=xml_dir/(digest+'.xml');target.write_bytes(content);refs.append({'path':str(target),'sha256':digest})
  refs[1]['severity']='warning' if assertion.get('flag')=='warning' else 'error';row={'id':rule,'status':'pair_materialized_unverified','source_path':source['path'],'source_sha256':source['sha256'],'context_sha256':sha(context.get('context','').encode()),'predicate_sha256':sha(assertion.get('test','').encode()),'positive':refs[0],'negative':refs[1],'qualification':'Project-authored full UBL documents; scheme-specific check and schema validity await CI (#81).'};group['rules']=[r for r in group['rules'] if r['id']!=rule];group['rules'].append(row)
path.write_text(json.dumps(report,indent=2)+'\n')
