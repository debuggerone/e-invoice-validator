"""Keep source expressions in ignored project data; publish stable fingerprints only."""
import hashlib,json
from pathlib import Path
PRIVATE=Path('var/validation/private-inventories')
SENSITIVE={'context','contexts','template_match','sourceContext','presenceChild','match'}

def compact(value):
 if isinstance(value,list):return [compact(v) for v in value]
 if not isinstance(value,dict):return value
 out={}
 for key,item in value.items():
  if key in SENSITIVE:
   raw=json.dumps(item,ensure_ascii=False,sort_keys=True,separators=(',',':')).encode()
   out[key+'_sha256']=hashlib.sha256(raw).hexdigest()
  elif key=='reason' and isinstance(item,str) and (': {' in item or ': /' in item):
   reason,detail=item.split(': ',1);out[key]=reason;out['detail_sha256']=hashlib.sha256(detail.encode()).hexdigest()
  elif key=='reasons' and isinstance(item,list):
   out[key]=[compact({'reason':x})['reason'] for x in item]
  else:out[key]=compact(item)
 return out

def publish(path,doc):
 path=Path(path);PRIVATE.mkdir(parents=True,exist_ok=True)
 (PRIVATE/path.name).write_text(json.dumps(doc,indent=2,ensure_ascii=False)+'\n')
 path.write_text(json.dumps(compact(doc),indent=2,ensure_ascii=False)+'\n')

def load(path):
 path=Path(path);private=PRIVATE/path.name
 return json.loads((private if private.exists() else path).read_text())
