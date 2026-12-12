import base64,hashlib,json,os,socket,subprocess,tempfile,time,unittest,urllib.request,urllib.error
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
   queue=root/'queue';queue.mkdir()
   env=os.environ.copy();env.update(ASPNETCORE_URLS=f'http://127.0.0.1:{port}',EINVOICE_API_KEY='synthetic-key',EINVOICE_RULE_PACKAGE_PATH=str(root),EINVOICE_RULE_VERSION='test-version',EINVOICE_WEBHOOK_URL='https://example.invalid/webhook',EINVOICE_WEBHOOK_KEY_BASE64=base64.b64encode(b'a'*32).decode(),EINVOICE_WEBHOOK_OUTBOX_PATH=str(queue),EINVOICE_WEBHOOK_MAX_PENDING='1',EINVOICE_API_MAX_CONCURRENT_REQUESTS='1')
   framework=os.environ.get('EINVOICE_TEST_FRAMEWORK','net10.0')
   if framework not in ('net10.0','net11.0'): self.fail('Unsupported test target framework')
   proc=subprocess.Popen([dotnet,os.environ.get('EINVOICE_API_BINARY',str(ROOT/'src/EInvoice.Api/bin/Debug'/framework/'EInvoice.Api.dll'))],cwd=ROOT,env=env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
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
     metrics=response.read().decode();self.assertIn('einvoice_webhook_delivery_attempts_total 0',metrics);self.assertIn('einvoice_rule_package_info{version="test-version"} 1',metrics);self.assertNotIn('synthetic-key',metrics);self.assertNotIn(str(root),metrics)
    # Same-syntax downloads preserve original XML bytes and must not claim UTF-8.
    source=('<?xml version="1.0" encoding="utf-16"?>'
      '<Invoice xmlns="urn:oasis:names:specification:ubl:schema:xsd:Invoice-2" xmlns:cbc="urn:oasis:names:specification:ubl:schema:xsd:CommonBasicComponents-2">'
      '<cbc:ID>INV-1</cbc:ID><cbc:DocumentDescription>unmapped</cbc:DocumentDescription></Invoice>').encode('utf-16')
    def convert(query):
     req=urllib.request.Request(f'http://127.0.0.1:{port}/v1/invoices/convert?{query}',data=source,headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
     # The single admission slot can be released just after the response reaches the client.
     for attempt in range(20):
      try: return urllib.request.urlopen(req,timeout=10)
      except urllib.error.HTTPError as error:
       if error.code != 503 or error.headers.get('Retry-After') != '1' or attempt == 19: raise
       error.close();time.sleep(.05)
    with convert('target=UblInvoice') as response:
     self.assertEqual(response.headers.get('Content-Type'),'application/xml')
     self.assertEqual(response.read(),source)
    with convert('target=UblInvoice&format=json') as response:
     report=json.load(response);self.assertEqual(base64.b64decode(report['xml']),source);self.assertEqual(report['losses'],[])
    with self.assertRaises(urllib.error.HTTPError) as rejected: convert('target=CrossIndustryInvoice')
    self.assertEqual(rejected.exception.code,422)
    self.assertTrue(json.load(rejected.exception)['losses'])
    with convert('target=CrossIndustryInvoice&allowLossy=true&format=json') as response:
     report=json.load(response);self.assertTrue(report['losses']);self.assertTrue(base64.b64decode(report['xml']))
    with self.assertRaises(urllib.error.HTTPError) as invalid: convert('target=UblInvoice&format=other')
    self.assertEqual(invalid.exception.code,400)
    # An unused broken stylesheet proves the real worker prewarms only on opt-in.
    # The ordinary request selects no profile and therefore never compiles it.
    worker_root=root/'worker-prewarm-package';worker_root.mkdir()
    (worker_root/'schema.xsd').write_bytes(xsd)
    broken=b'<xsl:stylesheet xmlns:xsl="http://www.w3.org/1999/XSL/Transform" version="3.0"><xsl:template match="/"><xsl:unknown/></xsl:template></xsl:stylesheet>'
    (worker_root/'rules.xsl').write_bytes(broken)
    worker_manifest=json.loads(json.dumps(manifest));worker_manifest['artifacts']['rules']['sha256']=hashlib.sha256(broken).hexdigest()
    (worker_root/'manifest.json').write_text(json.dumps(worker_manifest))
    worker_dll=ROOT/'src/EInvoice.Validation.Worker/bin/Debug'/framework/'EInvoice.Validation.Worker.dll'
    if os.environ.get('EINVOICE_API_BINARY'):
     worker_dll=ROOT/'src/EInvoice.Validation.Worker/bin/Release'/framework/'EInvoice.Validation.Worker.dll'
    xml=b'<unknown/>'
    metadata=json.dumps({'PackageRoot':str(worker_root),'Version':'test-version','XmlLength':len(xml)}).encode()
    framed=len(metadata).to_bytes(4,'big')+metadata+xml
    def run_worker(prewarm):
     worker_env=os.environ.copy();worker_env.pop('EINVOICE_PREWARM_RULES',None)
     if prewarm: worker_env['EINVOICE_PREWARM_RULES']='true'
     return subprocess.run([dotnet,str(worker_dll)],input=framed,env=worker_env,stdout=subprocess.PIPE,stderr=subprocess.PIPE,timeout=30)
    self.assertEqual(run_worker(False).returncode,0)
    self.assertNotEqual(run_worker(True).returncode,0)
    queued=queue/('0'*32+'.json');queued.write_text('{}')
    time.sleep(5.1)
    status,body=request();self.assertEqual(status,503);self.assertEqual(json.loads(body),{'status':'not_ready'})
    validation=urllib.request.Request(f'http://127.0.0.1:{port}/v1/invoices/validate',data=b'<invoice>1</invoice>',headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
    with self.assertRaises(urllib.error.HTTPError) as full: urllib.request.urlopen(validation,timeout=5)
    self.assertEqual(full.exception.code,503);self.assertNotIn(str(root),full.exception.read().decode())
    queued.unlink();time.sleep(5.1);self.assertEqual(request()[0],200)
    (root/'rules.xsl').write_text('tampered');time.sleep(5.1)
    status,body=request();self.assertEqual(status,503);self.assertEqual(json.loads(body),{'status':'not_ready'});self.assertNotIn(str(root),body)
    if os.name != 'nt':
     # Leave an authenticated request in the body reader, initiate graceful stop,
     # then finish the request. The process must drain it before exiting.
     (root/'rules.xsl').write_bytes(xsl)
     time.sleep(5.1)
     self.assertEqual(request()[0],200)
     body=b'<invoice>1</invoice>'
     with socket.create_connection(('127.0.0.1',port),timeout=5) as client:
      client.settimeout(10)
      client.sendall((f'POST /v1/invoices/inspect HTTP/1.1\r\nHost: localhost\r\nAuthorization: Bearer synthetic-key\r\nContent-Type: application/xml\r\nContent-Length: {len(body)}\r\nConnection: close\r\n\r\n').encode()+body[:1])
      time.sleep(.5)
      overloaded=urllib.request.Request(f'http://127.0.0.1:{port}/v1/invoices/inspect',data=body,headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
      with self.assertRaises(urllib.error.HTTPError) as busy: urllib.request.urlopen(overloaded,timeout=5)
      self.assertEqual(busy.exception.code,503)
      self.assertEqual(busy.exception.headers.get('Retry-After'),'1')
      busy.exception.close()
      self.assertEqual(request()[0],200)
      proc.terminate()
      time.sleep(.3)
      self.assertIsNone(proc.poll(),'API exited before the admitted request drained')
      client.sendall(body[1:])
      response=b''
      while True:
       chunk=client.recv(65536)
       if not chunk: break
       response+=chunk
      self.assertTrue(response.startswith(b'HTTP/1.1 '),response)
     proc.wait(timeout=10)
     self.assertEqual(proc.returncode,0)
   finally:
    proc.terminate();proc.wait(timeout=10)
if __name__=='__main__':unittest.main()
