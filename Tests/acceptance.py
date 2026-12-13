"""End-to-end tests with the PyTorch SatSim interpreter and SSTRC7 catalog."""
from pathlib import Path
import subprocess
import json
import sys
import tempfile
from astropy.io import fits

src = Path(__file__).resolve().parents[1]/"Assets/StreamingAssets/SatSimWorkbench"
sys.path.insert(0,str(src))
from settings import read_form

base = read_form(src/"defaults.json")
root = src.parents[2]/"Verification"
root.mkdir(exist_ok=True)
run = Path(tempfile.mkdtemp(dir=root))
print(run,flush=True)
tle = "1 25544U 98067A   24001.50000000  .00010000  00000-0  18000-3 0  9999\n2 25544  51.6400  40.0000 0004000  80.0000 280.0000 15.50000000430000"
eph = dict(epoch=[2026,1,15,12,0,0], seconds_from_epoch=[-1,0,1,2],
           positions=[[7000,7.546*t,0] for t in [-1,0,1,2]], velocities=[[0,7.546,0]]*4)
cases = {
    "ground":dict(trackMode="fixed",az="180,180.005",x_fov="0.15",y_fov="0.15",threshold="10",targetMode="line",segmentation="true",boxes="true",frames="2",gap="0.25"),
    "space":dict(siteMode="twobody",targetMode="twobody",trackMode="rate",brightness="sphere",diameter="10",exposure="0.2"),
    "external":dict(cameraMode="json",siteMode="json",siteJson=json.dumps(eph),trackMode="json",targetMode="json",
                    targetJson=json.dumps([dict(mode="line",origin=[.3,.3],velocity=[0,2],mv=8),dict(mode="line",origin=[.6,.6],velocity=[1,0],mv=10)])),
    "tle":dict(siteMode="tle",siteTle=tle,utc="2024-01-01T12:00:00Z",psf="poppy",truth="false",stars="false"),
    "independent":dict(trackMode="sidereal",trackSource="twobody",render="fftconv2p"),
    "target_tle":dict(trackMode="rate",targetMode="tle",targetTle=tle,utc="2024-01-01T12:00:00Z",exposure="0.05"),
    "roundtrip":dict(siteMode="json",trackMode="json",targetMode="json",cameraMode="json"),
    "bad_track":dict(siteMode="twobody",trackMode="fixed"),
    "bad_orbit":dict(trackMode="rate"),
    "bad_psf":dict(psf="poppy",height="120"),
    "bad_json":dict(cameraMode="json",cameraJson='{"width":{"$function":"foo"}}'),
    "bad_catalog":dict(catalog=str(run/"missing")),
}
errors=[]
for name, params in cases.items():
    job=run/name
    job.mkdir()
    d={**base,"width":"192","height":"192",**params}
    if name=="roundtrip":
        raw=(run/"external"/"satsim-input.json").read_text(encoding="utf8")
        for k in ("siteJson","trackJson","targetJson","cameraJson"):
            d[k]=raw
    (job/"request.json").write_text(json.dumps({"items":[dict(key=k,value=v) for k,v in d.items()]}),encoding="utf8")
    try:
        with (job/"test.log").open("w") as log:
            proc=subprocess.run([sys.executable,"-I","-B","-X","utf8",str(src/"worker.py"),str(job)],cwd=job,stdout=log,stderr=subprocess.STDOUT,timeout=240)
        if name.startswith("bad_"):
            assert proc.returncode and (job/"error.txt").exists() and not (job/"result.json").exists()
        else:
            assert proc.returncode==0, (job/"test.log").read_text(encoding="utf8")[-900:]
            result=json.loads((job/"result.json").read_text(encoding="utf8"))
            assert result["torch"] and result["device"].startswith(("cpu","cuda"))
            frames=result["frames"]
            assert len(frames)==int(d["frames"])
            h=fits.getheader(job/"exposure/ImageFiles/exposure.0000.fits")
            assert ("SITEX" in h) == (d["siteMode"]!="ground")
            print(name, h["TRKMODE"],[(x["targets"],x["stars"],x["peak"]) for x in frames],flush=True)
            assert frames[0]["targets"] == (2 if name in ("external","roundtrip") else int(d["targetMode"]!="none"))
            if name=="external":
                assert frames[0]["width"]==640
            if name=="roundtrip":
                original=json.loads((run/"external"/"result.json").read_text(encoding="utf8"))["frames"][0]
                assert frames[0]["sha256"]==original["sha256"]
        print("PASS",name,flush=True)
    except Exception as e:
        print("FAIL",name,repr(e),flush=True)
        errors.append(name)
if errors:
    sys.exit(str(errors))
