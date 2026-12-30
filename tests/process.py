from pathlib import Path
import os,subprocess,time,tempfile
with tempfile.TemporaryDirectory(prefix="process-",dir="build") as tmp:
    flag=Path(tmp)/'go'
    procs=[subprocess.Popen(['mono','build/Claim.exe',str(tmp),str(flag)], stdout=subprocess.PIPE, stderr=subprocess.PIPE) for _ in range(16)]
    time.sleep(.35)
    flag.touch()
    outputs=[]
    for p in procs:
        out,err=p.communicate(timeout=6)
        assert p.returncode==0,(out,err,p.returncode)
        outputs.append(out.strip().decode())
    assert outputs.count('RESERVED')==1 and outputs.count('DUPLICATE')==15
    print('PASS 16 simultaneous independent processes. Reserved once and rejected 15 duplicates.')
    r=subprocess.check_output(['mono','build/Claim.exe',str(tmp),str(flag)]).decode().strip()
    assert r=="DUPLICATE"
    print('PASS After restart duplicate still blocked.')
    f=list(Path(tmp).rglob("*.once"))
    assert len(f)==1 and f[0].read_text()=="2026-12-17 12:01:02"
    print('PASS Durable claim contains only the local scheduled timestamp.')
