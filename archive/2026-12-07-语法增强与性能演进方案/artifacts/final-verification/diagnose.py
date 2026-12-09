import subprocess,json,time,os
from pathlib import Path
out=Path(__file__).resolve().parent;repo=out.parents[3];base=Path('/tmp/o8-head-baseline')
state={"status":"running","steps":[],"started":time.time()}
def save():
 p=out/'diagnosis.tmp';p.write_text(json.dumps(state,ensure_ascii=False,indent=2));p.replace(out/'diagnosis.json')
def run(name,args,cwd):
 row={"name":name,"args":args,"cwd":str(cwd),"started":time.time(),"log":name+'.log'};state['steps'].append(row);save()
 with (out/row['log']).open('w') as f:
  try:row['exit_code']=subprocess.run(args,cwd=cwd,stdout=f,stderr=subprocess.STDOUT,timeout=1200).returncode
  except subprocess.TimeoutExpired:row['exit_code']=124
 row['finished']=time.time();save()
common=['dotnet','test','Old8Lang.Tests/Old8Lang.Tests.csproj','--settings','Old8Lang.Tests/performance.runsettings']
flt=['--filter','FullyQualifiedName~MemoryUsage_ObjectRelease_MemoryReclaimed']
save()
for i in range(1,4):run('isolate-current-'+str(i),common+['--no-build']+flt,repo)
run('isolate-head-baseline',common+flt,base)
run('performance-full-confirmation',common+['--no-build','--logger','trx;LogFileName=performance-confirmation.trx','--results-directory',str(out/'trx-performance-confirmation')],repo)
state['status']='complete';state['finished']=time.time();save()
