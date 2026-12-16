#!/usr/bin/env python3
"""Compare paired benchmark reports; never treat mismatched semantics as speedups."""
import argparse,json,math,platform,sys
from performance_quality import match
from pathlib import Path
p=argparse.ArgumentParser();p.add_argument('baseline',type=Path);p.add_argument('candidate',type=Path);p.add_argument('--output',type=Path,required=True);p.add_argument('--max-ratio',type=float,default=2.0);p.add_argument('--gc-pause-floor-ms',type=float,default=20);a=p.parse_args()
old=json.loads(a.baseline.read_text());new=json.loads(a.candidate.read_text())
def quantile(values,q):
 values=sorted(values);return values[max(0,math.ceil(q*len(values))-1)]
def summary(r):
 times=[x['Milliseconds'] for x in r['samples']]
 return {'p50Ms':quantile(times,.5),'p95Ms':quantile(times,.95),'p99Ms':quantile(times,.99),'throughputPerSecond':r['throughputPerSecond'],'allocBytesPerDocument':r['allocatedBytes']/r['iterations'],'gcPauseMs':r['gcPauseMs'],'cpuMsPerDocument':r['cpuMs']/r['iterations'],'peakRssBytes':r['peakRssBytes'],'peakThreads':r['peakThreads'],'coldInitializationMs':r['coldInitializationMs'],'coldFirstValidationMs':r['coldFirstValidationMs']}
def decisions(r):return sorted((x['Iteration'],x['InputSha256'],x['Valid'],x['DiagnosticsSha256']) for x in r['samples'])
if old['version']!=new['version'] or old['iterations']!=new['iterations'] or old['concurrency']!=new['concurrency']:raise SystemExit('Incomparable workload, version or concurrency')
quality = match(old, new)
stable = all(row["eligible"] for side in quality.values() for row in side.values())
before,after=summary(old),summary(new);same=decisions(old)==decisions(new);regressions=[]
for metric in ('p50Ms','p95Ms','p99Ms','allocBytesPerDocument','cpuMsPerDocument','peakRssBytes','peakThreads','coldInitializationMs','coldFirstValidationMs'):
 if before[metric]>0 and after[metric]>before[metric]*a.max_ratio:regressions.append({'metric':metric,'baseline':before[metric],'candidate':after[metric]})
if after['throughputPerSecond']*a.max_ratio<before['throughputPerSecond']:regressions.append({'metric':'throughputPerSecond','baseline':before['throughputPerSecond'],'candidate':after['throughputPerSecond']})
if after['gcPauseMs']>max(a.gc_pause_floor_ms,before['gcPauseMs']*a.max_ratio):regressions.append({'metric':'gcPauseMs','baseline':before['gcPauseMs'],'candidate':after['gcPauseMs']})
result={'schemaVersion':1,'baselineCommit':'9ad4858b','thresholdRatio':a.max_ratio,'gcPauseFloorMs':a.gc_pause_floor_ms,'diagnosticParity':same,'comparisonEligible':same and stable,'sampleQuality':quality,'baseline':before,'candidate':after,'regressions':regressions,'caveats':['Cold results are process-local; OS caches are not cleared.','RSS and thread counts are sampled process peaks; GC pause is process-wide.','No speed comparison is valid when diagnostic fingerprints differ.']}
a.output.write_text(json.dumps(result,indent=2)+'\n')
if not same or not stable or regressions:sys.exit(1)
