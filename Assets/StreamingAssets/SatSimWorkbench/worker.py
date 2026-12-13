"""Isolated local worker. Only the final result.json marks a completed run."""
import sys
import logging
import os
import json
import traceback
import hashlib
from pathlib import Path
from datetime import datetime, timezone
from time import monotonic

HERE = Path(__file__).resolve().parent
sys.path.insert(0, str(HERE))
from sensor_inputs import prepare
from settings import read_form, build, check


def save(path, data):
    tmp = path.with_suffix(".tmp")
    tmp.write_text(json.dumps(data, ensure_ascii=False, indent=2, allow_nan=False), encoding="utf-8")
    tmp.replace(path)


def setup(d, job):
    defaults = json.loads((HERE/"paths.json").read_text(encoding="utf-8-sig"))
    # Unity supplies resolved paths. Standalone checks use the same layout.
    root = HERE.parents[2]
    skyfield = os.getenv("SATSIM_SKYFIELD_LOAD_DIR")
    bsp = Path(d.get("ephemeris") or (Path(skyfield)/"de421.bsp" if skyfield else defaults["ephemeris"]))
    catalog = d.get("catalog") or os.getenv("SATSIM_SSTR7_PATH") or defaults["catalog"]
    bsp = (root / bsp).resolve()
    d["catalog"] = str((root / catalog).resolve())
    check(bsp.is_file() and bsp.name.lower()=="de421.bsp", "请选择 DE421 星历文件 de421.bsp")
    cache = root / (d.get("cache") or defaults["cache"] or job.parent / ".cache")
    os.environ.update(SATSIM_SKYFIELD_LOAD_DIR=str(bsp.parent),
                      NUMBA_CACHE_DIR=str(cache/"numba"), MPLCONFIGDIR=str(cache/"matplotlib"))
    import exposure
    return exposure


def run(job, check_only=False):
    started = monotonic()
    d = read_form(job / "request.json")
    adapter = setup(d, job)
    cfg = build(d, adapter)
    save(job / "progress.json", {"message": "正在载入 PyTorch 与 SatSim"})
    engine, np, provenance = adapter.engine(int(d["seed"]))
    inputs = prepare(d, job, cfg, adapter, save)
    if check_only:
        return
    from astropy.io import fits
    from astropy.time import Time
    from PIL import Image
    import tifffile
    fpa = cfg["fpa"]
    t = fpa["time"]
    n = fpa["num_frames"]
    warnings = []
    class TargetWarnings(logging.Handler):
        def emit(self, record):
            if "Skipping target" in record.getMessage():
                warnings.append(record.getMessage())
    watch = TargetWarnings(logging.WARNING)
    logger = logging.getLogger("satsim.satsim")
    logger.addHandler(watch)

    backgrounds = {}
    class Writer(adapter.ExposureWriter):
        def task(self, function, kwargs, tag=None):
            if warnings:
                raise ValueError(warnings[0])
            if tag and kwargs.get("ground_truth"):
                backgrounds[kwargs["frame_num"]] = {
                    key: float(np.mean(value, dtype=np.float64))
                    for key,value in kwargs["ground_truth"].items() if key.startswith("background_")}
            super().task(function, kwargs, tag)
            if tag:
                i = kwargs["frame_num"] + 1
                save(job / "progress.json", {"message":f"曝光 {i} / {n} 帧"})
    save(job / "progress.json", {"message":f"正在计算光学响应与星场 · {n} 帧"})
    try:
        engine.gen_images(cfg, device=provenance["device"], output_dir=str(job), queue=Writer(), set_name="exposure")
    finally:
        logger.removeHandler(watch)
    root = job / "exposure"
    frames = []
    start = Time(datetime.fromisoformat(d["utc"].replace("Z","+00:00")).astimezone(timezone.utc))
    for i in range(n):
        stem = f"exposure.{i:04d}"
        image = root / "ImageFiles" / (stem + ".fits")
        ann = root / "Annotations" / stem
        labels = json.loads(Path(str(ann)+".json").read_text(encoding="utf-8"))["data"]["objects"]
        targets = [x for x in labels if x["class_name"] == "Satellite"]
        stars = sum(x["class_name"] == "Star" for x in labels)
        preview = root / "AnnotatedImages" / (stem + ".jpg")
        with Image.open(preview) as jpg:
            jpg.verify()
        with fits.open(image, memmap=False) as hdus:
            hdus.verify("exception")
            data, h = hdus[0].data, hdus[0].header
            check(data.shape == (fpa["height"], fpa["width"]) and np.isfinite(data).all(), "FITS 尺寸或像素无效")
            check(abs((Time(h["DATE-OBS"])-start).sec-i*(t["exposure"]+t["gap"])) < 2e-5 and
                  abs(h["EXPTIME"]-t["exposure"]) < 1e-6, "FITS 曝光时序异常")
            for k in ("CRVAL1", "CRVAL2", "CRPIX1", "CRPIX2"):
                check(np.isfinite(h[k]), "缺少有效 WCS")
            if d["enhance"] == "true":
                adapter.save_enhanced_preview(data, preview.with_name(stem+"_enhanced.jpg"), targets if cfg["sim"]["show_obs_boxes"] else [])
            layers = [".tiff"] if cfg["sim"]["save_ground_truth"] else []
            if cfg["sim"]["save_segmentation"]:
                layers.extend(["_object_segmentation.tiff","_star_segmentation.tiff"])
            for suffix in layers:
                with tifffile.TiffFile(str(ann)+suffix) as tif:
                    check(len(tif.pages)>0 and tif.pages[0].shape[-2:]==data.shape, "TIFF 尺寸异常")
            frames.append(dict(stem=stem, backgroundMean=backgrounds.get(i, {}),
                               skyElectrons=backgrounds.get(i,{}).get("background_pe",-1), utc=h["DATE-OBS"], width=data.shape[1], height=data.shape[0],
                               ra=float(h["CRVAL1"]), dec=float(h["CRVAL2"]), peak=float(data.max()),
                               median=float(np.median(data)), stars=stars, targets=len(targets),
                               sha256=hashlib.sha256(image.read_bytes()).hexdigest()))
    save(job / "result.json", dict(**provenance, seed=int(d["seed"]), frames=frames, inputs=inputs,
                                  enhanced=d["enhance"]=="true", seconds=round(monotonic()-started,2)))


if __name__ == "__main__":
    folder = Path(sys.argv[1]).resolve()
    import threading
    def cancel_watch():
        from time import sleep
        while True:
            if (folder/"cancel.flag").exists():
                os._exit(2)
            sleep(0.2)
    threading.Thread(target=cancel_watch,daemon=True).start()
    logging.basicConfig(level=logging.WARNING)
    try:
        run(folder, "--check" in sys.argv)
    except Exception as exc:
        traceback.print_exc()
        (folder/"error.txt").write_text(f"{type(exc).__name__} · {exc}", encoding="utf-8")
        sys.exit(1)
