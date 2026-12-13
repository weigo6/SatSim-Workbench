"""Resolve static sensor maps and native SatSim sky components before rendering."""
import hashlib
import json
import math
from pathlib import Path
import shutil

from settings import check, native, number


MODELS = {"moon": ("krisciunas-schaefer",), "twilight": ("patat",),
          "daytime": ("perez", "hosek-wilkie")}
MAPS = {
    "gainMap": ("fpa", "gain", "相对增益"),
    "biasMap": ("fpa", "bias", "像面偏置"),
    "darkMap": ("fpa", "dark_current", "暗电流"),
    "skyMap": ("background", "galactic", "天光面亮度"),
    "strayMap": ("background", "stray", "杂散光"),
}


def sky_settings(d, fpa, ground):
    mode = d.get("skyMode", "mag")
    area = (3600*fpa["x_fov"]/fpa["width"]) * (3600*fpa["y_fov"]/fpa["height"])
    exposure = fpa["time"]["exposure"]
    def scalar(key, label):
        try:
            return number(float(d[key]), label)
        except (ValueError, KeyError):
            raise ValueError(label + "需要有限数值") from None

    slots = []
    if mode == "json":
        bg = native(d["skyJson"])
        check(isinstance(bg, dict), "天光 JSON 需要 background 对象")
        bg = bg.get("background", bg)
        check(isinstance(bg, dict) and "galactic" in bg, "background 缺少 galactic")
        extra = set(bg) - {"galactic", "stray", "skyglow", *MODELS}
        check(not extra, "不支持的 background 字段 " + ", ".join(sorted(extra)))
    else:
        if mode == "map":
            slots.append("skyMap")
            mag = None
        elif mode == "mag":
            mag = scalar("sky","自然天光")
        elif mode == "luminance":
            luminance = scalar("skyLuminance", "V 波段亮度")
            check(luminance > 0, "亮度须大于 0 cd/m²")
            # Same V-band zero luminance as satsim.background.units.
            mag = -2.5 * math.log10(luminance / 1.096e5)
        else:
            check(mode in ("rate","dose"), "未知天光输入方式")
            rate = scalar("skyRate","光电子率") if mode == "rate" else scalar("skyDose","每帧光电子数") / exposure
            check(rate > 0, "自然天光光电子数须大于 0")
            mag = fpa["zeropoint"] - 2.5 * math.log10(rate / area)
        bg = {"galactic": mag}
        if d.get("skyglow","").strip():
            bg["skyglow"] = scalar("skyglow","含人工光的总面亮度")
        stray = d.get("strayMode","off")
        if stray == "map":
            slots.append("strayMap")
        elif stray == "rate":
            bg["stray"] = scalar("strayRate","杂散光")
        else:
            check(stray=="off","未知杂散光输入方式")
        for key in ("moon","twilight"):
            if d.get(key) == "true":
                bg[key] = {"mode": MODELS[key][0]}
        if d.get("daytime","none") != "none":
            bg["daytime"] = {"mode":d["daytime"]}

    if "skyMap" not in slots:
        number(bg["galactic"], "galactic")
    if "skyglow" in bg:
        number(bg["skyglow"], "skyglow")
    stray = bg.setdefault("stray", {"mode":"none"})
    if stray != {"mode":"none"}:
        number(stray, "杂散光 e⁻/px/s", 0)
    for key, options in MODELS.items():
        if key not in bg:
            continue
        model = bg[key]
        check(isinstance(model,dict) and set(model)=={"mode"} and model["mode"] in ("none","default",*options),
              "无效的地基背景模型 " + key)
        check(ground or model["mode"]=="none", "天基观测不支持 "+key+"，请关闭月光、晨昏和白昼模型")
    return bg, slots, area


def archive(job, source, slot, adapter, fpa):
    section, key, label = MAPS[slot]
    source = Path(source)
    suffix = source.suffix.lower()
    check(suffix in (".fits",".fit",".fts",".npy"), label+"图需要二维 FITS 或 NPY 文件")
    check(source.is_file(), label+"图文件不存在："+str(source))
    local = job / "calibration" / (key + suffix)
    local.parent.mkdir(exist_ok=True)
    shutil.copyfile(source, local)
    with local.open("rb") as stream:
        digest = hashlib.file_digest(stream,"sha256").hexdigest()
    # The array loader permits negative values only for bias. Magnitudes can
    # likewise be negative, so use that validation rule for brightness maps.
    args = dict(kind="bias" if key=="galactic" else key, filename=str(local), sha256=digest,
                height=fpa["height"], width=fpa["width"])
    try:
        array = adapter.load_calibration(**args)
    except Exception as exc:
        raise ValueError(f"{label}图读取失败，需要 {fpa['height']} 行 × {fpa['width']} 列的有限实数，增益、暗电流和杂散光不可为负。{exc}") from exc
    record = dict(path=local.relative_to(job).as_posix(), source=str(source), sha256=digest,
                  minimum=float(array.min()), maximum=float(array.max()), mean=float(array.mean(dtype="float64")))
    return array, record, {"$function":"load_calibration", "module":"exposure", "kwargs":args}


def prepare(d, job, cfg, adapter, save):
    fpa = cfg["fpa"]
    sky, slots, area = sky_settings(d, fpa, "lat" in cfg["geometry"]["site"])
    cfg["background"] = sky
    if d.get("calibration","off")=="on":
        enabled = [k for k in ("gainMap","biasMap","darkMap") if d.get(k,"").strip()]
        check(enabled, "已启用逐像素标定，请选择至少一张标定图")
        slots.extend(enabled)
    records, arrays = {}, {}
    replay = {k:v for k,v in d.items() if k not in ("engine","ephemeris","cache","catalog","output","python")}
    for slot in slots:
        check(d.get(slot,"").strip(), MAPS[slot][2]+"图路径为空")
        section, key, _ = MAPS[slot]
        source = job / d[slot]
        data, record, descriptor = archive(job, source, slot, adapter, fpa)
        cfg[section][key] = descriptor
        arrays[slot], records[slot] = data, record
        replay[slot] = record["path"]
    galactic = arrays.get("skyMap", sky["galactic"])
    brightest = records["skyMap"]["minimum"] if "skyMap" in records else galactic
    if "skyglow" in sky:
        check(sky["skyglow"] <= brightest, "含人工光的总星等不可大于自然天光星等，使用地图时须满足每一个像元")
    baseline = sky.get("skyglow", galactic)
    if "skyMap" in records and "skyglow" not in sky:
        baseline = baseline.astype("float64")
    rate = 10 ** ((fpa["zeropoint"] - baseline)/2.5) * area
    extra = arrays.get("strayMap", sky["stray"])
    rate = rate + (0 if isinstance(extra,dict) else extra)
    if hasattr(rate, "mean"):
        rate = float(rate.mean(dtype="float64"))
    dose = number(rate * fpa["time"]["exposure"],"每像元静态背景光电子数",0)
    meta = dict(width=fpa["width"], height=fpa["height"], pixelAreaArcsec2=area, maps=records,
                staticMeanElectrons=dose, mapCount=len(slots))
    save(job/"inputs.json",meta)
    if records:
        save(job/"replay.json", {"items":[dict(key=k,value=v) for k,v in replay.items()]})
    # Never evaluate a config function supplied by a user. Only these locally
    # generated descriptors are expanded, using already verified float arrays.
    save(job/"satsim-input.json",cfg)
    for slot, data in arrays.items():
        section, key, _ = MAPS[slot]
        cfg[section][key] = data
    return meta
