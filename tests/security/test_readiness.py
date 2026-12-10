import hashlib,json,os,socket,subprocess,tempfile,time,unittest,urllib.request,urllib.error
from pathlib import Path
ROOT=Path(__file__).resolve().parents[2]
class Readiness(unittest.TestCase):
 def test_valid_and_modified_assets_and_no_detail_disclosure(self):
  dotnet=os.environ.get('DOTNET_EXECUTABLE')
  if not dotnet: self.skipTest('DOTNET_EXECUTABLE is not configured')
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   root=Path(td)
   xsd=b'<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema"><xs:element name="invoice" type="xs:string"/></xs:schema>'
   xsl=b'<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>'
   (root/'schema.xsd').write_bytes(xsd);(root/'rules.xsl').write_bytes(xsl)
   def asset(path,data): return {'path':path,'sha256':hashlib.sha256(data).hexdigest(),'source':'https://example.org/rules','license':'test','distribution':'download'}
   manifest={'schemaVersion':1,'standard':'xrechnung','version':'test-version','artifacts':{'schema':asset('schema.xsd',xsd),'rules':asset('rules.xsl',xsl)},'profiles':{'test':{'syntax':'UblInvoice','documentIdentifiers':['test'],'steps':[{'id':'xsd','type':'xsd','artifact':'schema','resultFormat':'schema-diagnostics','onFailure':'stop'},{'id':'rules','type':'xslt','artifact':'rules','resultFormat':'svrl','onFailure':'continue'}]}}}
   (root/'manifest.json').write_text(json.dumps(manifest))
   with socket.socket() as sock:
    sock.bind(('127.0.0.1',0));port=sock.getsockname()[1]
   env=os.environ.copy();env.update(ASPNETCORE_URLS=f'http://127.0.0.1:{port}',EINVOICE_API_KEY='synthetic-key',EINVOICE_RULE_PACKAGE_PATH=str(root),EINVOICE_RULE_VERSION='test-version')
   proc=subprocess.Popen([dotnet,os.environ.get('EINVOICE_API_BINARY',str(ROOT/'src/EInvoice.Api/bin/Debug/net10.0/EInvoice.Api.dll'))],cwd=ROOT,env=env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
   def request():
    try:
     with urllib.request.urlopen(f'http://127.0.0.1:{port}/readyz',timeout=5) as r:return r.status,r.read().decode()
    except urllib.error.HTTPError as e:return e.code,e.read().decode()
   try:
    for i in range(100):
     try: status,body=request();break
     except urllib.error.URLError:
      if proc.poll() is not None:self.fail('API stopped during startup')
      time.sleep(.1)
    else:self.fail('API did not start')
    self.assertEqual(status,200);self.assertEqual(json.loads(body),{'status':'ready'})
    metrics_url=f'http://127.0.0.1:{port}/v1/invoices/metrics'
    with self.assertRaises(urllib.error.HTTPError) as denied: urllib.request.urlopen(metrics_url,timeout=5)
    self.assertEqual(denied.exception.code,401)
    with urllib.request.urlopen(urllib.request.Request(metrics_url,headers={'Authorization':'Bearer synthetic-key'}),timeout=5) as response:
     metrics=response.read().decode();self.assertIn('einvoice_webhook_delivery_attempts_total 0',metrics);self.assertNotIn('synthetic-key',metrics);self.assertNotIn(str(root),metrics)
    (root/'rules.xsl').write_text('tampered')
    status,body=request();self.assertEqual(status,503);self.assertEqual(json.loads(body),{'status':'not_ready'});self.assertNotIn(str(root),body)
   finally:
    proc.terminate();proc.wait(timeout=10)
if __name__=='__main__':unittest.main()
