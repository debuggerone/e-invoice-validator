#!/usr/bin/env python3
"""Measure PHIVE's persistent JVM, registry setup and repeated validations."""
import hashlib,json,math,os,subprocess,sys,threading,time
from pathlib import Path
import psutil
jar,workload,native,out=sys.argv[1:];paths=json.loads(Path(workload).read_text());native_data=json.loads(Path(native).read_text()) if Path(native).is_file() else None;expected={x['InputSha256']:x['Valid'] for x in native_data['samples']} if native_data else {};out=Path(out);out.mkdir(parents=True,exist_ok=True);start=time.perf_counter();stderr=(out/'phive-warm.stderr').open('wb');proc=subprocess.Popen(['java','-jar',jar,'--persistent'],stdin=subprocess.PIPE,stdout=subprocess.PIPE,stderr=stderr,text=True,encoding='utf-8',bufsize=1);observed=psutil.Process(proc.pid);stop=threading.Event();resources={'rssBytes':0,'threads':0,'cpuMs':0.0}
def sample():
 while not stop.wait(.02):
  try:
   processes=[observed,*observed.children(recursive=True)];rss=threads=0;cpu=0.0
   for p in processes:
    try:
     rss+=p.memory_info().rss;threads+=p.num_threads();t=p.cpu_times();cpu+=t.user+t.system
    except (psutil.NoSuchProcess,psutil.AccessDenied):pass
   resources['rssBytes']=max(resources['rssBytes'],rss);resources['threads']=max(resources['threads'],threads);resources['cpuMs']=max(resources['cpuMs'],cpu*1000)
  except (psutil.NoSuchProcess,psutil.AccessDenied):pass
thread=threading.Thread(target=sample,daemon=True);thread.start();lines=[]
def receive(prefix):
 while True:
  line=proc.stdout.readline()
  if not line:raise RuntimeError('PHIVE exited before expected response')
  lines.append(line)
  if line.startswith(prefix):return line.strip()[len(prefix):]
def send(path):
 proc.stdin.write(str(Path(path).resolve())+'\n');proc.stdin.flush();elapsed,decision=receive('PHIVE_SAMPLE=').split('|')
 if decision not in ('valid','invalid'):raise RuntimeError('Invalid PHIVE response')
 return float(elapsed),decision=='valid'
try:
 registration_ms=float(receive('PHIVE_READY='));startup_ms=(time.perf_counter()-start)*1000
 cold_ms,cold_valid=send(paths[0])
 for path in paths:send(path)
 wall=time.perf_counter();samples=[]
 for i in range(12):
  path=paths[i%len(paths)];milliseconds,valid=send(path);digest=hashlib.sha256(Path(path).read_bytes()).hexdigest();samples.append({'iteration':i,'fixture':path,'sha256':digest,'milliseconds':milliseconds,'valid':valid,'nativeValid':expected.get(digest),'decisionMatches':None if digest not in expected else valid==expected[digest]})
 wall=time.perf_counter()-wall;values=sorted(x['milliseconds'] for x in samples);q=lambda v:values[max(0,math.ceil(v*len(values))-1)];result={'mode':'persistent-jvm-single-registry','startupMs':startup_ms,'registrationMs':registration_ms,'firstValidationMs':cold_ms,'firstValidationValid':cold_valid,'p50Ms':q(.5),'p95Ms':q(.95),'p99Ms':q(.99),'throughputPerSecond':len(samples)/wall,'resourceSampler':'psutil 7.0.0, 20ms sampled process tree; CPU is a lower bound','resources':resources,'samples':samples,'nativeReferenceAvailable':native_data is not None,'comparisonEligible':False,'reason':'Decision matching alone does not establish equal rule versions or diagnostics.','unavailableMetrics':['managed allocation','GC pause']};(out/'phive-warm-performance.json').write_text(json.dumps(result,indent=2)+'\n')
finally:
 stop.set();thread.join();proc.stdin.close()
 try:proc.wait(timeout=10)
 except subprocess.TimeoutExpired:proc.kill();proc.wait()
 (out/'phive-warm.stdout').write_text(''.join(lines));stderr.close()
