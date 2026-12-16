#!/usr/bin/env python3
"""Measure actual one-shot external validators; retain non-equivalent results separately."""
import platform
import argparse,hashlib,importlib.util,json,math,os,subprocess,time,xml.etree.ElementTree as ET
import psutil
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('engine',choices=('kosit','mustang','rust','go','phive'));p.add_argument('workdir',type=Path);p.add_argument('package',type=Path);p.add_argument('workload',type=Path);p.add_argument('--native',type=Path,required=True);p.add_argument('--iterations',type=int,default=12);a=p.parse_args();a.workdir.mkdir(parents=True,exist_ok=True)
spec=importlib.util.spec_from_file_location('kosit',Path('scripts/compare-kosit.py'));kosit=importlib.util.module_from_spec(spec);spec.loader.exec_module(kosit);inputs=json.loads(a.workload.read_text());native=json.loads(a.native.read_text()) if a.native.is_file() else None;expected={x['InputSha256']:x['Valid'] for x in native['samples']} if native else {};samples=[]
for i in range(a.iterations):
 path=Path(inputs[i%len(inputs)]).resolve();digest=hashlib.sha256(path.read_bytes()).hexdigest();stdout_path=a.workdir/f'{i}.stdout';stderr_path=a.workdir/f'{i}.stderr'
 if a.engine=='kosit':
  reportdir=a.workdir/f'kosit-{i}';reportdir.mkdir();cmd=['java','-jar',str((a.workdir/'validator-1.6.3-standalone.jar').resolve()),'-s',str((a.package/'scenarios.xml').resolve()),'-r',str(a.package.resolve()),'-o',str(reportdir.resolve()),str(path)]
 elif a.engine=='mustang':cmd=['java','-jar',str((a.workdir/'Mustang-CLI-2.26.0.jar').resolve()),'--action','validate','--source',str(path)]
 elif a.engine=='phive':cmd=['java','-jar',str((a.workdir/'phive/target/phive-benchmark-adapter-1.0.0.jar').resolve()),str(path)]
 elif a.engine=='rust':cmd=[str((a.workdir/'rust-validator/bin/einvoice-validate').resolve()),'--rules','xrechnung','--format','json',str(path)]
 else:cmd=[str((a.workdir/'go-validator/einvoice-validate').resolve()),'-format','json','-skip-calculation',str(path)]
 start=time.perf_counter();max_rss=0;max_threads=0;cpu_ms=0.0
 with stdout_path.open('wb') as stdout,stderr_path.open('wb') as stderr:
  child=subprocess.Popen(cmd,stdout=stdout,stderr=stderr);observed=psutil.Process(child.pid)
  while child.poll() is None:
   if time.perf_counter()-start>180:
    child.kill();child.wait();raise TimeoutError('External validator timeout')
   try:
    processes=[observed,*observed.children(recursive=True)];rss=threads=0;cpu=0.0
    for process in processes:
     try:
      rss+=process.memory_info().rss;threads+=process.num_threads();times=process.cpu_times();cpu+=times.user+times.system
     except (psutil.NoSuchProcess,psutil.AccessDenied):pass
    max_rss=max(max_rss,rss);max_threads=max(max_threads,threads);cpu_ms=max(cpu_ms,cpu*1000)
   except (psutil.NoSuchProcess,psutil.AccessDenied):pass
   time.sleep(.02)
  exit_code=child.wait()
 elapsed=(time.perf_counter()-start)*1000
 result_stdout=stdout_path.read_text(errors='replace');rss=max_rss/1024;valid=None;error=None
 try:
  if a.engine=='kosit':valid,_,_=kosit.reference(reportdir/(path.stem+'-report.xml'))
  elif a.engine=='mustang':
   summary=ET.fromstring(result_stdout).find('summary');status=summary.get('status') if summary is not None else None
   if status not in ('valid','invalid'):raise ValueError('Missing Mustang decision')
   valid=status=='valid'
  elif a.engine=='phive':
   decisions=[line.removeprefix('PHIVE_DECISION=') for line in result_stdout.splitlines() if line.startswith('PHIVE_DECISION=')]
   if len(decisions)!=1 or decisions[0] not in ('valid','invalid'):raise ValueError('Missing PHIVE decision')
   valid=decisions[0]=='valid'
  elif a.engine=='rust':
   doc=json.loads(result_stdout)['documents'][0]
   if doc.get('error') or doc.get('stylesheet_errors') or doc.get('status') not in ('valid','invalid'):raise ValueError('Rust execution incomplete')
   valid=doc['status']=='valid'
  else:
   docs=json.loads(result_stdout)
   if len(docs)!=1 or docs[0].get('error'):raise ValueError('Go execution incomplete')
   valid=docs[0]['valid']
 except (ValueError,KeyError,IndexError,ET.ParseError) as exc:error=str(exc)
 samples.append({'iteration':i,'fixture':str(path),'sha256':digest,'exitCode':exit_code,'milliseconds':elapsed,'cpuMs':cpu_ms,'maxRssKiB':rss,'maxThreads':max_threads,'valid':valid,'nativeValid':expected.get(digest),'decisionMatches':None if digest not in expected or valid is None else valid==expected[digest],'error':error})
values=sorted(x['milliseconds'] for x in samples);q=lambda v:values[max(0,math.ceil(v*len(values))-1)];result={'engine':a.engine,'machine':platform.machine(),'platform':platform.platform(),'processors':os.cpu_count(),'concurrency':1,'cacheState':'fresh process','inputBytes':{str(x):Path(x).stat().st_size for x in inputs},'mode':'fresh-process-per-document','os':os.name,'resourceSampler':'psutil 7.0.0 (20ms sampled process tree; CPU is a lower bound)','iterations':a.iterations,'p50Ms':q(.5),'p95Ms':q(.95),'p99Ms':q(.99),'throughputPerSecond':1000*a.iterations/sum(values),'samples':samples,'nativeReferenceAvailable':native is not None,'comparisonEligible':False,'reason':'Decision agreement alone does not establish identical rules and diagnostics; Go explicitly skips calculation.','unavailableMetrics':['managed allocation','GC pauses','persistent warm validation']};(a.workdir/'external-performance.json').write_text(json.dumps(result,indent=2)+'\n')
def accepted_exit(sample):
 if a.engine=='mustang':
  # Mustang's CLI returns System.exit(-1), observed as 255 on Unix, for an
  # explicitly invalid document. Only accept it with a parsed invalid verdict.
  return sample['exitCode']==0 if sample['valid'] is True else sample['valid'] is False and sample['exitCode'] in (1,2,255)
 return sample['exitCode'] in (0,1,2)
if any(x['error'] or not accepted_exit(x) for x in samples):raise SystemExit('External validator did not produce usable results')
