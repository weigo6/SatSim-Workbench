"""Translate the UI snapshot into a static SatSim 0.27.2 configuration."""
import json
import math
import re
from datetime import datetime, timezone
from pathlib import Path


def read_form(path):
    return {x["key"]: x["value"] for x in json.loads(Path(path).read_text(encoding="utf-8-sig"))["items"]}


def check(ok, message):
    if not ok:
        raise ValueError(message)


def utc(value):
    try:
        t = datetime.fromisoformat(value.replace("Z", "+00:00"))
        check(t.tzinfo is not None, "UTC")
        t = t.astimezone(timezone.utc)
        return [t.year, t.month, t.day, t.hour, t.minute, t.second + t.microsecond / 1e6]
    except ValueError:
        raise ValueError("时间应带时区，例如 2026-01-15T12:00:00Z") from None


def number(v, key, low=-math.inf, high=math.inf):
    check(type(v) in (int, float) and math.isfinite(v) and low <= v <= high, f"{key} 数值无效或超出范围")
    return v


def vector(v, n, key):
    check(isinstance(v, list) and len(v) == n, f"{key} 需要 {n} 个分量")
    return [number(x, key) for x in v]


def series(s):
    return [float(x) for x in re.split(r"[,，\s]+", s.strip())]


def native(s):
    def guard(o):
        for k in o:
            check(not k.startswith("$") and k not in ("module", "filename", "file", "path", "pipeline", "function", "generator"),
                  "仅支持静态数据，禁止脚本与外部资源引用：" + k)
        return o
    result = json.loads(s)
    # Full static configurations may carry their own catalog path. Only the
    # local catalog selected by the workbench may be used.
    if isinstance(result, dict) and "geometry" in result:
        result["geometry"].pop("stars", None)
    result = json.loads(json.dumps(result), object_hook=guard)
    json.dumps(result, allow_nan=False)
    return result


def merge(base, patch):
    for k, v in patch.items():
        if k in base and isinstance(base[k], dict) and isinstance(v, dict) and k != "psf":
            merge(base[k], v)
        else:
            base[k] = v


def orbit(o, allowed, label):
    if "tle1" in o:
        o["tle"] = [o.pop("tle1"), o.pop("tle2")]
    keys = set(o).intersection(("tle", "position", "positions", "lat"))
    check(len(keys) == 1, label + " 需要唯一的轨道或站址定义")
    kind = {"tle":"tle", "position":"twobody", "positions":"ephemeris", "lat":"ground"}[keys.pop()]
    check(kind in allowed, label + " 不支持 " + kind)
    if kind == "ground":
        number(o["lat"], "纬度", -90, 90)
        number(o["lon"], "经度", -180, 180)
        number(o.get("alt", 0), "海拔 km")
    elif kind == "tle":
        from sgp4.api import Satrec
        a, b = o["tle"]
        check(a.startswith("1 ") and b.startswith("2 ") and min(len(a), len(b)) >= 68 and a[2:7] == b[2:7],
              label + " 需要同一卫星的标准两行 TLE")
        sat = Satrec.twoline2rv(a, b)
        check(sat.error == 0 and sat.no_kozai > 0, label + " TLE 无效")
    else:
        vector(o["epoch"], 6, "epoch")
        if kind == "twobody":
            check(math.hypot(*vector(o["position"], 3, "位置")) > 0, "位置不能为零")
            vector(o["velocity"], 3, "速度")
        else:
            ts = o["seconds_from_epoch"]
            check(len(ts) >= 4 and len(ts) == len(o["positions"]) == len(o["velocities"]) and
                  all(number(a,"t") < number(b,"t") for a,b in zip(ts,ts[1:])), "星历需要至少四个时间递增且对应的样本")
            for row in o["positions"] + o["velocities"]:
                vector(row, 3, "星历")
    return kind


def geometry(d, start):
    def state(prefix, mode):
        if mode == "tle":
            return {"tle": [v.strip() for v in d[prefix+"Tle"].splitlines() if v.strip()]}
        check(mode == "twobody", "请选择轨道类型")
        return dict(position=series(d[prefix+"Position"]), velocity=series(d[prefix+"Velocity"]),
                    epoch=utc(d[prefix+"Epoch"] or d["utc"]))

    mode = d["siteMode"]
    if mode == "ground":
        site = dict(lat=float(d["lat"]), lon=float(d["lon"]), alt=float(d["alt"]))
    elif mode == "json":
        raw = native(d["siteJson"])
        site = raw.get("geometry", raw).get("site", raw)
        site = {k:v for k,v in site.items() if k not in ("track", "gimbal", "time")}
    else:
        site = state("site", mode)
    kind = orbit(site, ("ground","tle","twobody","ephemeris"), "观测者")

    mode = d["targetMode"]
    obs = []
    if mode == "json":
        raw = native(d["targetJson"])
        if isinstance(raw, dict):
            raw = raw.get("geometry", raw).get("obs", raw)
            raw = raw.get("list", [raw])
        check(isinstance(raw, list), "obs.list 需要数组")
        obs = raw
    elif mode != "none":
        obj = dict(mode=mode, name=d["targetName"])
        if mode == "line":
            obj.update(origin=series(d["origin"]), velocity=series(d["speed"]))
        else:
            obj.update(state("target", mode))
        if mode != "line" and d["brightness"] == "sphere":
            obj["model"] = dict(mode="lambertian_sphere", diameter=float(d["diameter"]), albedo=float(d["albedo"]))
        else:
            obj["mv"] = float(d["mv"])
        obs.append(obj)
    for o in obs:
        m = o["mode"]
        if m in ("tle","twobody","ephemeris"):
            orbit(o, [m], "成像目标")
        elif m in ("line","line-polar"):
            vector(o["origin"], 2, "起点")
            vector(o["velocity"], 2, "速度")
        elif m == "gc":
            for k in ("epoch","heading","velocity",*(("az","el") if "az" in o else ("ra","dec"))):
                check(k in o, "大圆目标缺少 " + k)
        elif m == "observation":
            for k in ("ra", "dec", "time"):
                check(k in o, "观测目标缺少 " + k)
        else:
            raise ValueError("不支持的成像目标模式 " + str(m))
        if "model" in o:
            model = o["model"]
            check(model["mode"] == "lambertian_sphere", "支持 lambertian_sphere 光度模型")
            number(model["albedo"], "反照率", 0, 1)
            number(model.get("diameter",model.get("size")), "直径", 1e-12)
        elif "mv" in o:
            number(o["mv"], "星等")
        else:
            number(o.get("pe"), "目标光电子率 pe 或星等 mv", 0)

    mode = d["trackMode"]
    roll = float(d["roll"])
    if mode == "json":
        raw = native(d["trackJson"])
        parent = raw.get("geometry", raw)
        parent = parent.get("site", parent)
        track = parent.get("track", parent)
        roll = parent.get("gimbal", {}).get("rotation", roll)
    elif mode in ("radec", "fixed"):
        track = dict(mode=mode)
        for k in (("ra","dec") if mode == "radec" else ("az","el")):
            a = series(d[k])
            track[k] = a[0] if len(a) == 1 else a
    else:
        if d["trackSource"] == "target":
            check(obs and obs[0]["mode"] in ("tle","twobody"), "跟踪需要首个目标为 TLE / 二体，或选择独立轨道")
            track = {k:v for k,v in obs[0].items() if k in ("tle","position","velocity","epoch","name")}
        else:
            track = state("track", d["trackSource"])
        track["mode"] = mode
    mode = track["mode"]
    if mode in ("radec", "fixed"):
        check(mode != "fixed" or kind == "ground", "方位 / 仰角只适用于地基观测者")
        ns = set()
        for k in (("ra","dec") if mode == "radec" else ("az","el")):
            a = track[k]
            if not isinstance(a,list):
                a = [a]
            check(len(a) > 0 and (mode != "fixed" or len(a) <= 2), k+" 序列长度无效")
            for v in a:
                number(v,k,0,360) if k in ("ra","az") else number(v,k,-90,90)
            if len(a) > 1:
                ns.add(len(a))
            else:
                track[k] = a[0]
        check(len(ns) <= 1, "赤经与赤纬序列长度不匹配")
    else:
        check(mode in ("rate","sidereal","rate-sidereal"), "不支持的跟踪方式")
        orbit(track, ["tle","twobody"], "跟踪轨道")
    site.update(track=track, gimbal={"rotation":number(roll,"滚转")})
    return dict(time=start, site=site, obs=dict(mode="list", list=obs))


def build(d, adapter):
    def flag(k):
        check(d[k] in ("true","false"), k+" 应为布尔值")
        return d[k] == "true"
    external = d["cameraMode"] == "json"
    camera = read_form(Path(__file__).with_name("defaults.json")) if external else d
    start = utc(d["utc"])
    frame = {k:float(camera[k]) for k in ("exposure","zeropoint","readNoise","darkCurrent","gain","fullWell","fpaBias","a2dBias")}
    frame.update(ra=0, dec=0, roll=0, utc=d["utc"], catalog=d["catalog"], sky=22.0,
                 width=int(camera["width"]), height=int(camera["height"]),
                 tanWidth=math.radians(float(camera["x_fov"])), tanHeight=math.radians(float(camera["y_fov"])),
                 starAnnotationThreshold=float(d["threshold"]), saveGroundTruth=flag("truth"),
                 saveSegmentation=flag("segmentation"), saveStarAnnotations=flag("stars"), showObservationBoxes=flag("boxes"),
                 rendering=dict(mode=d["render"],spatialOversampling=int(d["osf"]),padding=int(d["padding"]),
                                epsf={"kernelSize":int(d["kernel"]) if d["render"]=="epsf" else 17}))
    if camera["psf"] == "poppy":
        frame["optics"] = dict(mode="poppy", **{k:float(camera[k]) for k in ("apertureMm","obscurationRatio","wavelengthNm")})
    else:
        frame["eod"] = float(camera["eod"])
    cfg = adapter.make_config(frame)
    sim, fpa = cfg["sim"], cfg["fpa"]
    sim.update(temporal_osf="auto" if d["temporal"]=="auto" else int(d["temporal"]),
               enable_earth_shadow=flag("shadow"), enable_light_transit=flag("light"),
               enable_deflection=flag("deflect"), enable_stellar_aberration=flag("aberration"),
               star_catalog_query_mode="frame")
    if sim["temporal_osf"] != "auto":
        check(sim["temporal_osf"] > 0, "时间过采样必须为正整数或 auto")
    fpa["time"]["gap"] = float(camera["gap"])
    fpa["num_frames"] = int(camera["frames"])
    fpa.update(flip_left_right=False, flip_up_down=False)
    if external:
        patch = native(d["cameraJson"])
        patch = patch.get("fpa", patch)
        check(any(k in fpa for k in patch), "未找到 fpa 字段")
        merge(fpa, patch)
    for k in ("width","height","num_frames"):
        check(type(fpa[k]) is int and fpa[k] > 0, k+" 应为正整数")
    for k in ("x_fov","y_fov"):
        number(fpa[k],k,1e-12)
    number(fpa["time"]["gap"], "帧间空档",0)
    number(fpa["time"]["exposure"], "曝光时间",1e-12)
    # Normalize JSON integers before automatic star-motion sampling.
    for k in ("exposure","gap"):
        fpa["time"][k] = float(fpa["time"][k])
    for k in ("x_fov","y_fov","bias","gain","dark_current","zeropoint"):
        fpa[k] = float(fpa[k])
    number(fpa["a2d"]["gain"], "转换增益",1e-12)
    number(fpa["a2d"]["fwc"], "满阱",1e-12)
    number(fpa["noise"]["read"], "读出噪声",0)
    number(fpa["dark_current"], "暗电流",0)
    if fpa["psf"]["mode"] == "poppy":
        check(math.isclose(fpa["x_fov"]/fpa["width"], fpa["y_fov"]/fpa["height"], rel_tol=1e-5), "POPPY 要求相同的双轴角像素尺度")
    check(fpa["psf"]["mode"] in ("poppy","gaussian","none"), "未知 PSF 模式")
    if fpa["psf"]["mode"] == "gaussian":
        check(0 < fpa["psf"]["eod"] < 1, "EOD 必须介于 0 和 1 之间")
    cfg["geometry"].update(geometry(d, start))
    number(int(d["seed"]), "随机种子",0,4294967295)
    json.dumps(cfg, allow_nan=False)
    return cfg
