#!/usr/bin/env python3
"""Classify syntax selection of each rule context without publishing its XPath.

This records static document-root applicability; other rule predicates and
runtime firing remain conditional. No schema or stylesheet is executed.
"""
import collections,hashlib,json,re,zipfile
from pathlib import Path
from xml.etree import ElementTree as ET
S='{http://purl.oclc.org/dsdl/schematron}'
out=Path('docs/validation/inventories');sha=lambda b:hashlib.sha256(b).hexdigest()

def parts(expr):
 result=[];start=0;depth=0;quote=None
 for i,c in enumerate(expr):
  if quote:
   if c==quote:quote=None
  elif c in ("'",'"'):quote=c
  elif c in '([':depth+=1
  elif c in ')]':depth-=1
  elif c=='|' and depth==0:result.append(expr[start:i].strip());start=i+1
 result.append(expr[start:].strip());return result

def branch_scope(expr):
 # Only a constraining root or terminal UBL line element can prove a document kind.
 expr=expr.strip();root=re.match(r'^/?(?:ubl|ubl-invoice|invoice|in):Invoice(?:\b|/|\[)',expr)
 credit=re.match(r'^/?(?:cn|ubl-creditnote|creditnote):CreditNote(?:\b|/|\[)',expr)
 if root:return {'invoice'}
 if credit:return {'creditnote'}
 if re.match(r'^/?/?cac:InvoiceLine(?:\b|/|\[)',expr):return {'invoice'}
 if re.match(r'^/?/?cac:CreditNoteLine(?:\b|/|\[)',expr):return {'creditnote'}
 return {'invoice','creditnote'}

def collect(data,syntax):
 rules=collections.defaultdict(list);tree=ET.fromstring(data)
 for pat in tree.iter(S+'pattern'):
  for rule in pat.iter(S+'rule'):
   context=rule.get('context','');scopes={'cii'} if syntax=='cii' else set().union(*(branch_scope(p) for p in parts(context)))
   for e in rule:
    if e.tag not in (S+'assert',S+'report') or not e.get('id'):continue
    rules[e.get('id')].append({'syntax_scope':sorted(scopes),'context_sha256':sha(context.encode()),'predicate_sha256':sha(e.get('test','').encode()),'source_severity':e.get('flag') or e.get('role'),'kind':e.tag.rsplit('}',1)[-1]})
 return rules

def build(profile,syntax,assets,scenario=None):
 grouped=collections.defaultdict(list)
 for family,path,data in assets:
  for id,occ in collect(data,syntax).items():
   grouped[(family,id)].extend([{**x,'source_asset':path,'source_sha256':sha(data)} for x in occ])
 wanted='cii' if syntax=='cii' else 'creditnote' if profile.endswith('creditnote') else 'invoice'
 rows=[]
 for (family,id),occ in sorted(grouped.items()):
  scope=set().union(*(set(x['syntax_scope']) for x in occ))
  status='cii_syntax' if scope=={'cii'} else 'shared_invoice_creditnote' if scope=={'invoice','creditnote'} else 'invoice_only' if scope=={'invoice'} else 'creditnote_only'
  rows.append({'id':id,'source_family':family,'document_scope':status,'selected_for_profile':wanted in scope,'occurrences':occ,'condition':'Context and predicate fingerprints identify the rule; country, profile and other conditional predicates still control actual firing.'})
 return {'profile':profile,'scenario':scenario,'rule_ids':rows,'classification_policy':'A recognized root or UBL line context restricts syntax; all other source contexts conservatively apply to both UBL document types. This does not claim that runtime predicates will fire.'}

cen=Path('var/upstream/cen');xr=Path('var/upstream/xrechnung/xrechnung-schematron-2.6.0.zip');scenarios=json.loads((out/'xrechnung-all-scenarios-2026-08-31.json').read_text())['scenarios'];peppol=Path('var/upstream/peppol')
for syntax in ('ubl','cii'):
 with zipfile.ZipFile(cen/f'en16931-{syntax}-1.3.17.zip') as z:
  path=f'schematron/preprocessed/EN16931-{syntax.upper()}-validation-preprocessed.sch';data=z.read(path)
  for suffix in (('ubl-invoice','ubl-creditnote') if syntax=='ubl' else ('cii',)):
   profile='en16931-'+suffix; (out/f'{profile}-applicability-1.3.17.json').write_text(json.dumps(build(profile,syntax,[('cen',path,data)]),indent=2)+'\n')
 with zipfile.ZipFile(cen/f'en16931-{syntax}-1.3.16.zip') as z,zipfile.ZipFile(xr) as x:
  cp=f'schematron/preprocessed/EN16931-{syntax.upper()}-validation-preprocessed.sch';xp=f'schematron/{syntax}/XRechnung-{syntax.upper()}-validation.sch';assets=[('cen',cp,z.read(cp)),('xrechnung',xp,x.read(xp))]
  for s in scenarios:
   if not s['syntax'].startswith(syntax):continue
   suffix=re.sub('[^a-z0-9]+','-',s['name'].lower()).strip('-');profile='xrechnung-'+s['syntax'];
   (out/f'xrechnung-{suffix}-applicability-2026-08-31.json').write_text(json.dumps(build(profile,syntax,assets,{'name':s['name'],'document_identifiers':s['document_identifiers'],'rule_assets':s['rule_assets'],'severity_overrides':s['severity_overrides']}),indent=2)+'\n')
assets=[('cen','rules/sch/CEN-EN16931-UBL.sch',(peppol/'CEN-EN16931-UBL.sch').read_bytes()),('peppol','rules/sch/PEPPOL-EN16931-UBL.sch',(peppol/'PEPPOL-EN16931-UBL.sch').read_bytes())]
for kind in ('invoice','creditnote'):
 profile='peppol-bis-billing-'+kind;(out/f'{profile}-applicability-3.0.22.json').write_text(json.dumps(build(profile,'ubl',assets),indent=2)+'\n')
