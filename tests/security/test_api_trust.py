import concurrent.futures,hashlib,json,os,shutil,socket,subprocess,tempfile,time,unittest,urllib.request,urllib.error
from pathlib import Path

ROOT=Path(__file__).resolve().parents[2]

@unittest.skipIf(os.name=='nt','Worker-wrapper integration runs on Unix')
class ProductionRuleTrust(unittest.TestCase):
 def test_signed_worker_and_fail_closed(self):
  dotnet=os.environ.get('DOTNET_EXECUTABLE')
  if not dotnet: self.skipTest('DOTNET_EXECUTABLE is not configured')
  framework=os.environ.get('EINVOICE_TEST_FRAMEWORK','net10.0')
  configuration=os.environ.get('EINVOICE_TEST_CONFIGURATION','Debug')
  api=Path(os.environ.get('EINVOICE_API_BINARY',str(ROOT/'src/EInvoice.Api/bin'/configuration/framework/'EInvoice.Api.dll')))
  worker=ROOT/'src/EInvoice.Validation.Worker/bin'/configuration/framework/'EInvoice.Validation.Worker.dll'
  with tempfile.TemporaryDirectory(dir=ROOT/'var') as td:
   root=Path(td); package=root/'rules';package.mkdir()
   ns='urn:un:unece:uncefact:data:standard:CrossIndustryInvoice:100'
   ram='urn:un:unece:uncefact:data:standard:ReusableAggregateBusinessInformationEntity:100'
   xsd=f'<xs:schema xmlns:xs="http://www.w3.org/2001/XMLSchema" targetNamespace="{ns}" elementFormDefault="qualified"><xs:element name="CrossIndustryInvoice"><xs:complexType><xs:sequence><xs:any namespace="##targetNamespace" processContents="skip" minOccurs="0" maxOccurs="unbounded"/></xs:sequence></xs:complexType></xs:element></xs:schema>'.encode()
   xsl=b'<xsl:stylesheet version="3.0" xmlns:xsl="http://www.w3.org/1999/XSL/Transform" xmlns:svrl="http://purl.oclc.org/dsdl/svrl"><xsl:template match="/"><svrl:schematron-output/></xsl:template></xsl:stylesheet>'
   (package/'schema.xsd').write_bytes(xsd);(package/'rules.xsl').write_bytes(xsl)
   def asset(path,data): return {'path':path,'sha256':hashlib.sha256(data).hexdigest(),'source':'https://example.org/rules','license':'test','distribution':'download'}
   manifest={'schemaVersion':1,'standard':'zugferd','version':'test','artifacts':{'schema':asset('schema.xsd',xsd),'rules':asset('rules.xsl',xsl)},'profiles':{'test':{'syntax':'CrossIndustryInvoice','documentIdentifiers':['test'],'steps':[{'id':'xsd','type':'xsd','artifact':'schema','resultFormat':'schema-diagnostics','onFailure':'stop'},{'id':'rules','type':'xslt','artifact':'rules','resultFormat':'svrl','onFailure':'continue'}]}}}
   manifest_path=package/'manifest.json';manifest_path.write_text(json.dumps(manifest))
   def run(*args): subprocess.run(args,check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
   private=root/'private.pem'; public=root/'public.pem'; proof=root/'manifest.sig'
   run('openssl','genpkey','-algorithm','RSA','-pkeyopt','rsa_keygen_bits:2048','-out',str(private))
   run('openssl','pkey','-in',str(private),'-pubout','-out',str(public))
   run('openssl','dgst','-sha256','-sign',str(private),'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-out',str(proof),str(manifest_path))
   bubblewrap=shutil.which('bwrap')
   if not bubblewrap: self.fail('Bubblewrap is required for the production trust integration test')
   # Mount only a disposable worker/runtime tree; no checkout, trust key or API secrets.
   worker_root=root/'worker-root';worker_root.mkdir()
   runtime=Path(dotnet).resolve().parent
   shutil.copy2(runtime/'dotnet',worker_root/'dotnet')
   shutil.copytree(runtime/'host',worker_root/'host')
   (worker_root/'shared').mkdir()
   shutil.copytree(runtime/'shared'/'Microsoft.NETCore.App',worker_root/'shared'/'Microsoft.NETCore.App')
   shutil.copytree(worker.parent,worker_root/'app')
   launcher=worker_root/'worker'; launcher_text='#!/bin/sh\nexec '+__import__('shlex').quote(str(worker_root/'dotnet'))+' '+__import__('shlex').quote(str(worker_root/'app'/worker.name))+'\n'; launcher.write_text(launcher_text);launcher.chmod(0o700)
   with socket.socket() as sock:
    sock.bind(('127.0.0.1',0));port=sock.getsockname()[1]
   env=os.environ.copy();env.update(ASPNETCORE_URLS=f'http://127.0.0.1:{port}',EINVOICE_API_KEY='synthetic-key',EINVOICE_RULE_PACKAGE_PATH=str(package),EINVOICE_RULE_VERSION='test',EINVOICE_TRUST_MODE='production',EINVOICE_RULE_PUBLIC_KEY_PATH=str(public),EINVOICE_RULE_SIGNATURE_PATH=str(proof),EINVOICE_VALIDATION_WORKER=str(launcher),EINVOICE_VALIDATION_BWRAP=bubblewrap,EINVOICE_VALIDATION_WORKER_ROOT=str(worker_root))
   def start(config): return subprocess.Popen([dotnet,str(api)],cwd=ROOT,env=config,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL)
   def rejects(config):
    p=start(config)
    try: self.assertNotEqual(p.wait(timeout=15),0)
    finally:
     if p.poll() is None: p.kill();p.wait()
   missing=env.copy();missing.pop('EINVOICE_RULE_PUBLIC_KEY_PATH');rejects(missing)
   missing=env.copy();missing.pop('EINVOICE_VALIDATION_WORKER');rejects(missing)
   bad=env.copy();bad['EINVOICE_MAX_VALIDATION_BYTES']='100000001';rejects(bad)
   bad=env.copy();bad['EINVOICE_MAX_MODEL_BYTES']='100000001';rejects(bad)
   bad=env.copy();bad['EINVOICE_MAX_BATCH_JSON_BYTES']='100000001';rejects(bad)
   bad=env.copy();bad['EINVOICE_HYBRID_TIMEOUT_SECONDS']='3601';rejects(bad)
   bad=env.copy();bad['EINVOICE_MAX_HYBRID_INDEX_BYTES']='100000001';rejects(bad)
   bad=env.copy();bad['EINVOICE_MAX_HYBRID_ATTACHMENTS']='10001';rejects(bad)
   bad=env.copy();bad['EINVOICE_VALIDATION_WORKING_SET_BYTES']='64000000';bad['EINVOICE_VALIDATION_MANAGED_HEAP_BYTES']='64000001';rejects(bad)
   bad=env.copy();bad['EINVOICE_VALIDATION_TIMEOUT_SECONDS']='3601';rejects(bad)
   missing=env.copy();missing.pop('EINVOICE_RULE_SIGNATURE_PATH');rejects(missing)
   missing=env.copy();missing.pop('EINVOICE_VALIDATION_BWRAP');rejects(missing)
   missing=env.copy();missing.pop('EINVOICE_VALIDATION_WORKER_ROOT');rejects(missing)
   bad=env.copy();bad['EINVOICE_VALIDATION_BWRAP']=str(root/'missing-bwrap');rejects(bad)
   bad=env.copy();bad['EINVOICE_VALIDATION_WORKER_ROOT']=str(root/'missing-worker-root');rejects(bad)
   bad=env.copy();bad['EINVOICE_VALIDATION_WORKER_ROOT']=str(package);rejects(bad)
   in_package=package/'public.pem';in_package.write_bytes(public.read_bytes())
   bad=env.copy();bad['EINVOICE_RULE_PUBLIC_KEY_PATH']=str(in_package);rejects(bad)
   alias=root/'package-alias';alias.symlink_to(package,target_is_directory=True)
   bad=env.copy();bad['EINVOICE_RULE_PUBLIC_KEY_PATH']=str(alias/'public.pem');rejects(bad)
   key_link=root/'public-link.pem';key_link.symlink_to(public)
   bad=env.copy();bad['EINVOICE_RULE_PUBLIC_KEY_PATH']=str(key_link);rejects(bad)
   sig_link=root/'signature-link';sig_link.symlink_to(proof)
   bad=env.copy();bad['EINVOICE_RULE_SIGNATURE_PATH']=str(sig_link);rejects(bad)
   invalid=root/'bad.sig'; data=bytearray(proof.read_bytes());data[0]^=1;invalid.write_bytes(data)
   bad=env.copy();bad['EINVOICE_RULE_SIGNATURE_PATH']=str(invalid);rejects(bad)
   process=start(env)
   try:
    url=f'http://127.0.0.1:{port}'
    for _ in range(150):
     try:
      with urllib.request.urlopen(url+'/readyz',timeout=1) as response:
       if response.status==200: break
     except (urllib.error.URLError,TimeoutError): pass
     if process.poll() is not None: self.fail('Signed API failed to start')
     time.sleep(.1)
    else: self.fail('Signed API did not become ready')
    invoice=f'<r:CrossIndustryInvoice xmlns:r="{ns}" xmlns:a="{ram}"><r:ExchangedDocumentContext><a:GuidelineSpecifiedDocumentContextParameter><a:ID>test</a:ID></a:GuidelineSpecifiedDocumentContextParameter></r:ExchangedDocumentContext></r:CrossIndustryInvoice>'.encode()
    def validate():
     request=urllib.request.Request(url+'/v1/invoices/validate',data=invoice,headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
     with urllib.request.urlopen(request,timeout=30) as response: return json.load(response)
    valid=validate();self.assertTrue(valid['complete']);self.assertTrue(valid['isValid'])
    original=manifest_path.read_bytes();manifest_path.write_bytes(original+b' ')
    changed=validate();self.assertFalse(changed['complete']);self.assertFalse(changed['isValid'])
    manifest_path.write_bytes(original)
    (package/'schema.xsd').write_bytes(xsd+b' ')
    changed_asset=validate();self.assertFalse(changed_asset['complete']);self.assertFalse(changed_asset['isValid'])
    (package/'schema.xsd').write_bytes(xsd)
    launcher.unlink()
    unavailable=validate();self.assertFalse(unavailable['complete']);self.assertFalse(unavailable['isValid'])
   finally:
    if process.poll() is None: process.terminate();process.wait(timeout=15)
   # A configured sandbox that cannot launch must never fall back to the worker directly.
   launcher.write_text(launcher_text);launcher.chmod(0o700)
   # A deliberately small host limit exercises the same API-to-worker boundary
   # without allocating a 100 MB test document.
   limited_env=env.copy();limited_env.update(EINVOICE_MAX_VALIDATION_BYTES='1024', EINVOICE_MAX_MODEL_BYTES='1024', EINVOICE_MAX_BATCH_JSON_BYTES='1024')
   limited_process=start(limited_env)
   try:
    for _ in range(150):
     try:
      with urllib.request.urlopen(url+'/readyz',timeout=1) as response:
       if response.status==200: break
     except (urllib.error.URLError,TimeoutError): pass
     if limited_process.poll() is not None: self.fail('API failed to start for input limit probe')
     time.sleep(.1)
    else: self.fail('API did not start for input limit probe')
    exact=invoice.ljust(1024,b' ')
    request=urllib.request.Request(url+'/v1/invoices/validate',data=exact,headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
    with urllib.request.urlopen(request,timeout=30) as response:
     self.assertTrue(json.load(response)['isValid'])
    request=urllib.request.Request(url+'/v1/invoices/validate',data=exact+b' ',headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
    with self.assertRaises(urllib.error.HTTPError) as rejected:
     urllib.request.urlopen(request,timeout=30)
    self.assertEqual(rejected.exception.code,413)
    for route in ('/v1/invoices/inspect','/v1/invoices/convert?target=CrossIndustryInvoice'):
     request=urllib.request.Request(url+route,data=exact,headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
     try:
      with urllib.request.urlopen(request,timeout=30) as response: self.assertEqual(response.status,200)
     except urllib.error.HTTPError as error:
      # The synthetic rule fixture need not contain a complete invoice model;
      # an in-range parse/conversion failure still proves it passed admission.
      self.assertEqual(error.code,422)
     request=urllib.request.Request(url+route,data=exact+b' ',headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/xml'},method='POST')
     with self.assertRaises(urllib.error.HTTPError) as rejected: urllib.request.urlopen(request,timeout=30)
     self.assertEqual(rejected.exception.code,413)
    batch=b'{"documents":[]}'.ljust(1024,b' ')
    request=urllib.request.Request(url+'/v1/invoices/issue-xml-batch',data=batch,headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/json'},method='POST')
    with urllib.request.urlopen(request,timeout=30) as response: self.assertEqual(response.status,200)
    request=urllib.request.Request(url+'/v1/invoices/issue-xml-batch',data=batch+b' ',headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/json'},method='POST')
    with self.assertRaises(urllib.error.HTTPError) as rejected: urllib.request.urlopen(request,timeout=30)
    self.assertEqual(rejected.exception.code,413)
   finally:
    if limited_process.poll() is None: limited_process.terminate();limited_process.wait(timeout=15)
   failed_env=env.copy();failed_env['EINVOICE_VALIDATION_BWRAP']=shutil.which('false')
   failed_process=start(failed_env)
   try:
    for _ in range(150):
     try:
      with urllib.request.urlopen(url+'/readyz',timeout=1) as response:
       if response.status==200: break
     except (urllib.error.URLError,TimeoutError): pass
     if failed_process.poll() is not None: self.fail('API failed to start with sandbox failure probe')
     time.sleep(.1)
    else: self.fail('API did not start for sandbox failure probe')
    rejected=validate();self.assertFalse(rejected['complete']);self.assertFalse(rejected['isValid'])
   finally:
    if failed_process.poll() is None: failed_process.terminate();failed_process.wait(timeout=15)
   # Signed activation metadata is pinned to a durable monotonic scope and exercised in the sandbox.
   scope='api-test'; metadata=root/'activation.json'; activation_sig=root/'activation.sig'; state=root/'activation.state'; smoke=root/'activation-smoke.xml'
   smoke.write_bytes(invoice)
   metadata.write_text(json.dumps({'Scope':scope,'Sequence':1,'Standard':'zugferd','Version':'test',
    'ManifestSha256':hashlib.sha256(manifest_path.read_bytes()).hexdigest(),
    'Profile':{'Syntax':2,'SpecificationId':'test','ProcessId':None},
    'ValidFrom':'2020-01-01T00:00:00Z','ValidUntil':'2099-01-01T00:00:00Z'}))
   run('openssl','dgst','-sha256','-sign',str(private),'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-out',str(activation_sig),str(metadata))
   state.write_bytes(b'EIVACT01'+hashlib.sha256(scope.encode()).digest())
   active_env=env.copy();active_env.update(EINVOICE_ACTIVATION_SCOPE=scope,EINVOICE_ACTIVATION_METADATA_PATH=str(metadata),
    EINVOICE_ACTIVATION_SIGNATURE_PATH=str(activation_sig),EINVOICE_ACTIVATION_KEY_PATH=str(public),
    EINVOICE_ACTIVATION_STATE_PATH=str(state),EINVOICE_ACTIVATION_SMOKE_XML_PATH=str(smoke),
    EINVOICE_ACTIVATION_UPDATE_ROOT=str(root),EINVOICE_ACTIVATION_UPDATE_PATH=str(root/'update.json'))
   shared_store=root/'shared-store';shared_store.mkdir(mode=0o700)
   active_env['EINVOICE_IDEMPOTENCY_PATH']=str(shared_store)
   incomplete=active_env.copy();incomplete.pop('EINVOICE_ACTIVATION_SIGNATURE_PATH');rejects(incomplete)
   active=start(active_env)
   try:
    for _ in range(300):
     try:
      with urllib.request.urlopen(url+'/readyz',timeout=1) as response:
       if response.status==200: break
     except (urllib.error.URLError,TimeoutError): pass
     if active.poll() is not None: self.fail('API rejected signed activation or isolated smoke validation')
     time.sleep(.1)
    else: self.fail('API did not become ready after signed activation')
    result=validate();self.assertTrue(result['complete']);self.assertTrue(result['isValid']);self.assertEqual(result['ruleActivationSequence'],1)
    smoke_dll=ROOT/'tests/Smoke/bin'/configuration/framework/'Smoke.dll'
    cli_dll=ROOT/'src/EInvoice.Cli/bin'/configuration/framework/'EInvoice.Cli.dll'
    erp_input=root/'erp.json'
    run(dotnet,str(smoke_dll),'--export-erp-json',str(ROOT/'tests/Conformance/generated/xrechnung-cii/positive-complete.xml'),str(erp_input))
    erp=json.loads(erp_input.read_text());erp['document']['customizationId']='test';erp['document']['processId']=None
    erp_input.write_text(json.dumps(erp,separators=(',',':')))
    ordinary_env=active_env.copy();ordinary_env.pop('EINVOICE_IDEMPOTENCY_KEY',None);ordinary_env.pop('EINVOICE_IDEMPOTENCY_MODE',None)
    ordinary_output=root/'ordinary-issued.xml'
    ordinary_run=subprocess.run([dotnet,str(cli_dll),'issue-xml',str(package),'test',str(erp_input),str(ordinary_output)],cwd=ROOT,env=ordinary_env,stdout=subprocess.PIPE,stderr=subprocess.PIPE,text=True,timeout=90)
    self.assertEqual(ordinary_run.returncode,0,ordinary_run.stderr[:2000])
    batch_input=root/'ordinary-batch.json';batch_output=root/'ordinary-batch-result.json'
    batch_input.write_text(json.dumps({'documents':[{'correlationId':'valid','invoice':erp},{'correlationId':'bad','invoice':{}}]},separators=(',',':')))
    batch_run=subprocess.run([dotnet,str(cli_dll),'issue-xml-batch',str(package),'test',str(batch_input),str(batch_output)],cwd=ROOT,env=ordinary_env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=90)
    self.assertEqual(batch_run.returncode,2)
    self.assertEqual([item['outcome'] for item in json.loads(batch_output.read_text())['documents']],['valid','rejected'])
    doctor=subprocess.run([dotnet,str(cli_dll),'doctor',str(package)],cwd=ROOT,env=ordinary_env,check=True,stdout=subprocess.PIPE,stderr=subprocess.DEVNULL,timeout=90)
    doctor_report=json.loads(doctor.stdout)
    self.assertTrue(doctor_report['activationAuthorized']);self.assertEqual(doctor_report['profileSnapshot'],'authorized-active')
    self.assertEqual(doctor_report['ruleActivationSequence'],1);self.assertEqual(len(doctor_report['profiles']),1)
    self.assertEqual(doctor_report['profiles'][0]['specificationId'],'test')
    def capabilities():
     request=urllib.request.Request(url+'/v1/invoices/capabilities',headers={'Authorization':'Bearer synthetic-key'})
     with urllib.request.urlopen(request,timeout=30) as response: return json.load(response)
    active_caps=capabilities()
    self.assertEqual(active_caps['profileSnapshot'],'authorized-active');self.assertEqual(active_caps['ruleVersion'],'test')
    self.assertEqual(active_caps['profiles'],doctor_report['profiles']);self.assertFalse(active_caps['profiles'][0]['ignoreProcessId'])
    legacy_env=ordinary_env.copy();legacy_env['EINVOICE_IDEMPOTENCY_KEY']='unsafe-legacy'
    legacy_output=root/'unsafe-legacy.xml'
    refused=subprocess.run([dotnet,str(cli_dll),'issue-xml',str(package),'test',str(erp_input),str(legacy_output)],cwd=ROOT,env=legacy_env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=90)
    self.assertNotEqual(refused.returncode,0);self.assertFalse(legacy_output.exists())
    # Activated HTTP issuance must not accept legacy replay, including PDF routes
    # when their tools are absent. The filter runs before endpoint processing.
    for route in ('issue-xml','issue-xml-batch','issue-pdf?profile=EN%2016931','issue-existing-pdf?profile=EN%2016931'):
     request=urllib.request.Request(url+'/v1/invoices/'+route,data=b'{}',headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/json','Idempotency-Key':'legacy-api'},method='POST')
     with self.assertRaises(urllib.error.HTTPError) as rejected_key: urllib.request.urlopen(request,timeout=30)
     self.assertEqual(rejected_key.exception.code,400)
     self.assertEqual(rejected_key.exception.headers.get('Cache-Control'),'no-store')
     self.assertIn('shared-v1',json.load(rejected_key.exception)['title']);rejected_key.exception.close()
    ordinary_request=urllib.request.Request(url+'/v1/invoices/issue-xml',data=erp_input.read_bytes(),headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/json'},method='POST')
    with urllib.request.urlopen(ordinary_request,timeout=60) as response:
     self.assertEqual(response.headers.get('Cache-Control'),'no-store');self.assertEqual(response.read(),ordinary_output.read_bytes())
    cli_env=active_env.copy();cli_env.update(EINVOICE_IDEMPOTENCY_MODE='shared-v1',EINVOICE_IDEMPOTENCY_KEY='activated-share')
    cli_output=root/'issued.xml'
    subprocess.run([dotnet,str(cli_dll),'issue-xml',str(package),'test',str(erp_input),str(cli_output)],cwd=ROOT,env=cli_env,check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=90)
    def shared_request(key):
     return urllib.request.Request(url+'/v1/invoices/issue-xml',data=erp_input.read_bytes(),headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/json','Idempotency-Key':key,'Idempotency-Mode':'shared-v1'},method='POST')
    with urllib.request.urlopen(shared_request('activated-share'),timeout=60) as response:
     self.assertEqual(response.headers.get('Idempotency-Replayed'),'true');self.assertEqual(response.read(),cli_output.read_bytes())
    with urllib.request.urlopen(shared_request('activated-http-first'),timeout=60) as response:
     self.assertEqual(response.headers.get('Idempotency-Replayed'),'false');http_output=response.read()
    replay_env=cli_env.copy();replay_env['EINVOICE_IDEMPOTENCY_KEY']='activated-http-first'
    replay_output=root/'replayed.xml'
    subprocess.run([dotnet,str(cli_dll),'issue-xml',str(package),'test',str(erp_input),str(replay_output)],cwd=ROOT,env=replay_env,check=True,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=90)
    self.assertEqual(http_output,replay_output.read_bytes())
    package2=root/'rules-v2';shutil.copytree(package,package2)
    updated_manifest=dict(manifest);updated_manifest['version']='test2';manifest2=package2/'manifest.json';manifest2.write_text(json.dumps(updated_manifest))
    proof2=root/'manifest-v2.sig';run('openssl','dgst','-sha256','-sign',str(private),'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-out',str(proof2),str(manifest2))
    meta2=root/'activation-v2.json';meta2.write_text(json.dumps({'Scope':scope,'Sequence':2,'Standard':'zugferd','Version':'test2',
     'ManifestSha256':hashlib.sha256(manifest2.read_bytes()).hexdigest(),'Profile':{'Syntax':2,'SpecificationId':'test','ProcessId':None},
     'ValidFrom':'2020-01-01T00:00:00Z','ValidUntil':'2099-01-01T00:00:00Z'}))
    sig2=root/'activation-v2.sig';run('openssl','dgst','-sha256','-sign',str(private),'-sigopt','rsa_padding_mode:pss','-sigopt','rsa_pss_saltlen:digest','-out',str(sig2),str(meta2))
    update={'PackageRoot':str(package2),'PackageSignaturePath':str(proof2),'MetadataPath':str(meta2),'MetadataSignaturePath':str(sig2)}
    with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:
     ongoing=[pool.submit(validate) for _ in range(4)]
     pending=root/'update.tmp';pending.write_text(json.dumps(update));pending.replace(root/'update.json')
     for _ in range(90):
      try: result=validate()
      except urllib.error.HTTPError as error:
       if error.code!=503: raise
       error.close();time.sleep(1);continue
      if result['ruleActivationSequence']==2: break
      time.sleep(1)
     else: self.fail('API did not atomically activate the signed update')
     for request in ongoing:
      pinned=request.result(timeout=30);self.assertTrue(pinned['isValid']);self.assertIn(pinned['ruleActivationSequence'],(1,2))
    self.assertTrue(result['isValid']);self.assertEqual(result['ruleVersion'],'test2')
    updated_caps=capabilities()
    self.assertEqual(updated_caps['ruleVersion'],'test2');self.assertEqual(updated_caps['ruleActivationSequence'],2)
    self.assertEqual([profile['version'] for profile in updated_caps['profiles']],['test2'])
    request=urllib.request.Request(url+'/v1/invoices/issue-xml',data=erp_input.read_bytes(),headers={'Authorization':'Bearer synthetic-key','Content-Type':'application/json','Idempotency-Key':'legacy-api'},method='POST')
    with self.assertRaises(urllib.error.HTTPError) as legacy_after_update: urllib.request.urlopen(request,timeout=30)
    self.assertEqual(legacy_after_update.exception.code,400);legacy_after_update.exception.close()
    with self.assertRaises(urllib.error.HTTPError) as changed_context: urllib.request.urlopen(shared_request('activated-share'),timeout=60)
    self.assertEqual(changed_context.exception.code,409);changed_context.exception.close()
    stale=root/'stale.xml'
    failed=subprocess.run([dotnet,str(cli_dll),'issue-xml',str(package),'test',str(erp_input),str(stale)],cwd=ROOT,env=cli_env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=90)
    self.assertNotEqual(failed.returncode,0);self.assertFalse(stale.exists())
    failed=subprocess.run([dotnet,str(cli_dll),'issue-xml',str(package),'test',str(erp_input),str(stale)],cwd=ROOT,env=ordinary_env,stdout=subprocess.DEVNULL,stderr=subprocess.DEVNULL,timeout=90)
    self.assertNotEqual(failed.returncode,0);self.assertFalse(stale.exists())
    active.terminate();active.wait(timeout=15);active=start(active_env)
    for _ in range(300):
     try:
      with urllib.request.urlopen(url+'/readyz',timeout=1) as response:
       if response.status==200: break
     except (urllib.error.URLError,TimeoutError): pass
     if active.poll() is not None: self.fail('API did not restore the last authorized rule version')
     time.sleep(.1)
    else: self.fail('API did not become ready after rule update restart')
    self.assertEqual(validate()['ruleActivationSequence'],2)
    with state.open('ab') as damaged: damaged.write(b'\x00')
    with self.assertRaises(urllib.error.HTTPError) as raised: validate()
    self.assertEqual(raised.exception.code,503)
    raised.exception.close()
    with self.assertRaises(urllib.error.HTTPError) as unavailable: capabilities()
    self.assertEqual(unavailable.exception.code,503);unavailable.exception.close()
   finally:
    if active.poll() is None: active.terminate();active.wait(timeout=15)
   rejects(active_env)
