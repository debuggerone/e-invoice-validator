#!/usr/bin/env python3
"""Run paired local API processes; compare full HTTP validation and diagnostics."""
import concurrent.futures,hashlib,json,math,os,subprocess,sys,time,urllib.request
from pathlib import Path
baseline,candidate,package,workload,out=sys.argv[1:];paths=json.loads(Path(workload).read_text());out=Path(out);out.mkdir(parents=True,exist_ok=True)
def run(binary,port,label):
 env=os.environ.copy();env.update(ASPNETCORE_URLS=f'http://127.0.0.1:{port}',EINVOICE_API_KEY='local-benchmark-only-key',EINVOICE_RULE_PACKAGE_PATH=package,EINVOICE_RULE_VERSION='2026-08-31');log=(out/(label+'.log')).open('wb');proc=subprocess.Popen(['dotnet',binary],env=env,stdout=log,stderr=subprocess.STDOUT);start=time.perf_counter()
 try:
  for _ in range(300):
   if proc.poll() is not None:raise RuntimeError('API exited before readiness')
   try:
    with urllib.request.urlopen(f'http://127.0.0.1:{port}/healthz',timeout=1):break
   except OSError:time.sleep(.1)
  else:raise RuntimeError('API readiness timed out')
  startup=(time.perf_counter()-start)*1000
  def request(i):
   path=paths[i%len(paths)];payload=Path(path).read_bytes();req=urllib.request.Request(f'http://127.0.0.1:{port}/v1/invoices/validate',data=payload,headers={'Authorization':'Bearer local-benchmark-only-key','Content-Type':'application/xml'},method='POST');t=time.perf_counter()
   with urllib.request.urlopen(req,timeout=180) as response:body=json.load(response)
   elapsed=(time.perf_counter()-t)*1000
   if not body.get('complete'):raise RuntimeError('Incomplete HTTP result')
   issues=sorted((x.get('stage'),x.get('rule') or '',x.get('severity')) for x in body['issues']);return {'iteration':i,'fixture':path,'inputSha256':hashlib.sha256(payload).hexdigest(),'milliseconds':elapsed,'valid':body['isValid'],'diagnostics':issues}
  cold=request(0)
  for i in range(3):request(i)
  wall=time.perf_counter()
  with concurrent.futures.ThreadPoolExecutor(max_workers=4) as pool:samples=list(pool.map(request,range(40)))
  wall=time.perf_counter()-wall
  status=Path(f'/proc/{proc.pid}/status').read_text();rows={line.split(':',1)[0]:line.split(':',1)[1].strip() for line in status.splitlines() if ':' in line};stat=Path(f'/proc/{proc.pid}/stat').read_text().rsplit(')',1)[1].split();cpu_ms=(int(stat[11])+int(stat[12]))*1000/os.sysconf('SC_CLK_TCK');values=sorted(x['milliseconds'] for x in samples);quantile=lambda q:values[max(0,math.ceil(q*len(values))-1)];return {'startupMs':startup,'firstRequestMs':cold['milliseconds'],'p50Ms':quantile(.5),'p95Ms':quantile(.95),'p99Ms':quantile(.99),'wallMs':wall*1000,'throughputPerSecond':len(samples)/wall,'cpuMs':cpu_ms,'rssHighWater':rows.get('VmHWM'),'threadsAtEnd':rows.get('Threads'),'samples':samples}
 finally:
  proc.terminate()
  try:proc.wait(timeout=10)
  except subprocess.TimeoutExpired:proc.kill();proc.wait()
  log.close()
old=run(baseline,18081,'baseline-http');new=run(candidate,18082,'candidate-http');compare=lambda r:[(x['iteration'],x['inputSha256'],x['valid'],x['diagnostics']) for x in r['samples']];parity=compare(old)==compare(new)
def p95(r):
 v=sorted(x['milliseconds'] for x in r['samples']);return v[int(len(v)*.95)-1]
result={'baselineCommit':'9ad4858b','parity':parity,'eligible':parity,'baseline':old,'candidate':new,'thresholdRatio':2.0,'regression':p95(new)>2*p95(old) or new['throughputPerSecond']*2<old['throughputPerSecond'],'limitations':['Single-host local HTTP; no production network or TLS.','Server RSS is process high-water; child processes are excluded.']};(out/'http-comparison.json').write_text(json.dumps(result,indent=2)+'\n')
if not parity or result['regression']:sys.exit(1)
