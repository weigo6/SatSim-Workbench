"""Run with the configured SatSim environment. Generate small synthetic, non-instrument example maps."""
import json
from pathlib import Path
import subprocess
import sys
import tempfile

import numpy as np
from astropy.io import fits
import tifffile

root = Path(__file__).resolve().parents[1]
src = root/"Assets/StreamingAssets/SatSimWorkbench"
sys.path.insert(0,str(src))
from settings import read_form
from worker import save
base = read_form(src/"defaults.json")
base.update(width="128",height="96",x_fov="0.4",y_fov="0.3",exposure="2")
(root/"Verification").mkdir(exist_ok=True)
run = Path(tempfile.mkdtemp(prefix="sensor-",dir=root/"Verification"))
print(run,flush=True)
maps = run/"标定文件"
maps.mkdir()
y,x = np.indices((96,128),dtype=np.float32)
gain = .9+x/635
bias = 30-y
dark = .1+y/200
sky = 21.+x/127
stray = 2+y/32
np.save(maps/"gain.npy",gain)
np.save(maps/"dark.npy",dark)
np.save(maps/"stray.npy",stray)
fits.writeto(maps/"bias.fits",bias)
fits.writeto(maps/"sky.fit",sky)
bad=gain.copy()
bad[0,0]=np.nan
np.save(maps/"bad.npy",bad)
np.save(maps/"negative.npy",-dark)

def form(d):
    return {"items":[dict(key=k,value=v) for k,v in d.items()]}

cal=dict(calibration="on",gainMap=str(maps/"gain.npy"),biasMap=str(maps/"bias.fits"),darkMap=str(maps/"dark.npy"),
         skyMode="map",skyMap=str(maps/"sky.fit"),strayMode="map",strayMap=str(maps/"stray.npy"))

def case(name,render=False,bad=False,**updates):
    d=dict(base,**updates)
    job=run/name
    job.mkdir()
    save(job/"request.json",form(d))
    with (job/"engine.log").open("w") as log:
        code=subprocess.run([sys.executable,"-B","-I","-X","utf8",str(src/"worker.py"),str(job)]+([] if render else ["--check"]),
                            cwd=job,stdout=log,stderr=subprocess.STDOUT,timeout=150).returncode
    if bad:
        assert code and (job/"error.txt").exists() and not (job/"satsim-input.json").exists(),name
        print("REJECT",name,(job/"error.txt").read_text(encoding="utf8")[:60],flush=True)
        return
    assert code==0,(job/"engine.log").read_text(encoding="utf8")[-1500:]
    meta=json.loads((job/"inputs.json").read_text(encoding="utf8"))
    print("OK",name,meta["mapCount"],meta["staticMeanElectrons"],flush=True)
    if not render:
        return meta
    path=job/"exposure/Annotations/exposure.0000.tiff"
    with tifffile.TiffFile(path) as tif:
        fields=json.loads(tif.pages[0].description)["ImageDescription"].split(",")
        truth=dict(zip(fields,tif.asarray()))
    print("  PE", {k:round(float(v.mean()),5) for k,v in truth.items() if k.startswith("background")},flush=True)
    return truth

def same(a,b):
    np.testing.assert_allclose(a,b,rtol=1e-5,atol=1e-5)

truth=case("maps",True,**cal)
for k,v in {"gain":gain,"bias_pe":bias,"dark_current_pe":dark*2,"background_natural_pe":10**((18-sky)/2.5)*11.25**2*2,
            "background_stray_pe":stray*2}.items():
    same(truth[k],v)
same(truth["background_pe"],truth["background_natural_pe"]+truth["background_stray_pe"])
assert (run/"maps/replay.json").exists()
assert len(list((run/"maps/calibration").iterdir()))==5
print("PASS sensor planes",flush=True)

for key,value in [("mag",{"sky":"22"}),("rate",{"skyRate":str(11.25**2*10**(-1.6))}),
                  ("dose",{"skyDose":str(2*11.25**2*10**(-1.6))}),
                  ("luminance",{"skyLuminance":str(1.096e5*10**(-8.8))})]:
    meta=case(key,skyMode=key,**value)
    same(meta["staticMeanElectrons"],2*11.25**2*10**(-1.6))
same(case("external",cameraMode="json",cameraJson='{"time":{"exposure":3}}',skyMode="rate",skyRate="2",sky="")["staticMeanElectrons"],6.)
case("empty",bad=True,calibration="on")
case("negative",bad=True,calibration="on",gainMap=str(maps/"negative.npy"))
case("nan",bad=True,calibration="on",biasMap=str(maps/"bad.npy"))
case("shape",bad=True,width="129",**cal)
case("darken",bad=True,skyglow="23")
case("orbital",bad=True,siteMode="twobody",moon="true")
case("jsonbad",bad=True,skyMode="json",skyJson='{"galactic":22,"daytime":{"mode":"invalid"}}')
case("disabled",gainMap=str(maps/"bad.npy"),skyMap=str(maps/"absent.npy"))
skycase=case("skyglow",True,skyMode="json",skyJson='{"background":{"galactic":22,"skyglow":20,"stray":1.5}}')
same(skycase["background_pe"],2*(11.25**2*10**(-.8)+1.5))
same(skycase["background_skyglow_pe"],2*11.25**2*(10**(-.8)-10**(-1.6)))
for name,when,daytime,layer in [
    ("sun","2026-01-15T04:00:00Z","hosek-wilkie","daytime"),
    ("perez","2026-01-15T04:00:00Z","perez","daytime"),
    ("dusk","2026-01-15T09:45:00Z","hosek-wilkie","twilight"),
    ("moon","2026-01-03T15:00:00Z","none","moon")]:
    truth=case(name,True,trackMode="fixed",utc=when,daytime=daytime,twilight="true",moon="true",exposure="0.01")
    assert truth["background_"+layer+"_pe"].mean()>0,name
print("PASS all sensor and sky checks",flush=True)
