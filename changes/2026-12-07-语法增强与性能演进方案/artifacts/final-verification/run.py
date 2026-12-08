import subprocess,json,time,hashlib,os
from pathlib import Path
repo=Path(__file__).resolve().parents[4]
out=Path(__file__).resolve().parent
os.chdir(repo)
state={"status":"running","pid":os.getpid(),"head":subprocess.check_output(["git","rev-parse","HEAD"]).decode().strip(),"started":time.time(),"steps":[]}
def save():
 tmp=out/"status.tmp";tmp.write_text(json.dumps(state,ensure_ascii=False,indent=2));tmp.replace(out/"status.json")
def run(name,args,cwd=repo,timeout=5400):
 step={"name":name,"args":args,"cwd":str(cwd),"started":time.time(),"log":name+".log"};state["steps"].append(step);save()
 with (out/step["log"]).open("w") as f:
  try:step["exit_code"]=subprocess.run(args,cwd=cwd,stdout=f,stderr=subprocess.STDOUT,timeout=timeout).returncode
  except subprocess.TimeoutExpired:step["exit_code"]=124
  except Exception as e:f.write(str(e));step["exit_code"]=-1
 step["finished"]=time.time();save();return step["exit_code"]==0
save()
build_ok=run("build-debug",["dotnet","build","Old8Lang.sln","--nologo","-v","minimal"])
if build_ok:
 run("build-release",["dotnet","build","Old8Lang.sln","-c","Release","--nologo","-v","minimal"])
 for name in ["syntax","interpreter","compiler","vm"]:
  if not run("suite-"+name,["bash","run_"+name+"_tests.sh","--no-build"],repo/"TestFiles"):break
 run("xunit-default",["dotnet","test","Old8Lang.Tests/Old8Lang.Tests.csproj","--no-build","--logger","trx;LogFileName=default.trx","--results-directory",str(out/"trx-default")])
 run("architecture",["dotnet","test","Old8Lang.Tests/Old8Lang.Tests.csproj","--no-build","--filter","FullyQualifiedName~Old8Lang.Tests.Architecture","--logger","trx;LogFileName=architecture.trx","--results-directory",str(out/"trx-architecture")])
 run("performance-full",["dotnet","test","Old8Lang.Tests/Old8Lang.Tests.csproj","--no-build","--settings","Old8Lang.Tests/performance.runsettings","--logger","trx;LogFileName=performance.trx","--results-directory",str(out/"trx-performance")])
 run("p2p3-benchmark",["dotnet","run","--no-build","-c","Release","--project","Old8Lang.Benchmarks","--","--p2p3-report","--warmup","3","--rounds","9","--out",str(out/"p2p3")])
state["status"]="passed" if len(state["steps"])==10 and all(s.get("exit_code")==0 for s in state["steps"]) else "failed"
state["finished"]=time.time();save()
