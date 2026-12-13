"""Workbench support for SatSim 0.27.2. All resource paths come from the local path settings."""
import hashlib
import math
import os
from pathlib import Path
import random


def load_calibration(filename, sha256, kind, height, width):
    """SatSim $function used by the saved input configuration."""
    import numpy as np
    from astropy.io import fits

    path = Path(filename)
    with path.open("rb") as stream:
        digest = hashlib.sha256()
        for block in iter(lambda: stream.read(1024 * 1024), b""):
            digest.update(block)
        if digest.hexdigest() != sha256:
            raise ValueError(f"{kind}: calibration checksum mismatch: {path}")
        stream.seek(0)
        if path.suffix.lower() == ".npy":
            data = np.load(stream, allow_pickle=False)
        elif path.suffix.lower() in (".fits", ".fit", ".fts"):
            data = fits.getdata(stream, ext=0, memmap=False)
        else:
            raise ValueError(f"{kind}: expected a FITS or NPY calibration file")
    if not isinstance(data, np.ndarray) or data.shape != (height, width) or data.dtype.kind not in "fiu":
        raise ValueError(f"{kind}: expected a numeric calibration image ({height}, {width}): {path}")
    data = np.ascontiguousarray(data, dtype=np.float32)
    if not np.isfinite(data).all() or (kind != "bias" and data.min() < 0):
        raise ValueError(f"{kind}: non-finite or invalid calibration pixel: {path}")
    return data


def optical_psf(frame):
    optics = frame.get("optics", {"mode": "gaussian"})
    if optics["mode"] == "gaussian":
        eod = frame["eod"]
        if not 0 < eod < 1:
            raise ValueError("Gaussian EOD must be between zero and one")
        return {"mode": "gaussian", "eod": eod}
    if optics["mode"] != "poppy":
        raise ValueError("Unknown optical PSF mode")
    diameter, ratio, wavelength = (optics[key] for key in ("apertureMm", "obscurationRatio", "wavelengthNm"))
    if (any(type(v) not in (float, int) or not math.isfinite(v) for v in (diameter, ratio, wavelength))
            or diameter <= 0 or wavelength <= 0 or not 0 <= ratio < 1):
        raise ValueError("Invalid POPPY aperture, obscuration or wavelength")
    # SatSim passes x_ifov to POPPY as the angular scale for both axes.
    if not math.isclose(frame["tanWidth"] / frame["width"], frame["tanHeight"] / frame["height"], rel_tol=1e-5):
        raise ValueError("POPPY requires equal X/Y angular pixel scales")
    radius = diameter * 0.0005
    pupil = [{"type": "CircularAperture", "kwargs": {"radius": radius}}]
    if ratio:
        pupil.append({"type": "SecondaryObscuration", "kwargs": {"secondary_radius": radius * ratio,
                                                                 "n_supports": 0}})
    return {"mode": "poppy", "optical_system": [{"type": "CompoundAnalyticOptic", "opticslist": pupil}],
            "wavelengths": [wavelength * 1e-9], "weights": [1.0]}


def make_config(frame):
    render = frame["rendering"]
    mode = render["mode"]
    sampling = render["spatialOversampling"]
    padding = render["padding"]
    if mode not in ("epsf", "fftconv2p") or sampling < 1 or padding < 0:
        raise ValueError("请检查渲染模式、空间过采样和边缘填充")
    rendering = {"mode":mode, "spacial_osf":sampling, "padding":padding}
    if mode == "epsf":
        k = render["epsf"]["kernelSize"]
        if k <= 0 or not k % 2:
            raise ValueError("ePSF 核宽须为正奇数")
        rendering["epsf"] = {"kernel_size":k}
    if min(frame["width"], frame["height"]) <= 0:
        raise ValueError("探测器尺寸须为正整数")
    catalog = Path(frame["catalog"])
    if not (catalog/"sstrc.acc").is_file() or (catalog/"sstrc.acc").stat().st_size != 1800*60*8:
        raise ValueError("SSTRC7 索引无效，请检查星表目录")
    detector = {"gain":1, "bias":frame["fpaBias"], "dark_current":frame["darkCurrent"]}
    a2d_bias = frame["a2dBias"]
    ground_truth = frame["saveGroundTruth"]
    segmentation = frame["saveSegmentation"]
    show_observation_boxes = frame["showObservationBoxes"]
    save_star_annotations = frame["saveStarAnnotations"]
    threshold = frame["starAnnotationThreshold"]
    return {
        "version": 1,
        "sim": {**rendering, "temporal_osf": 1,
                "enable_profiler": True, "apply_star_wrap_around": False, "samples": 1,
                "save_ground_truth": ground_truth, "save_jpeg": True, "save_movie": False,
                "save_czml": False, "save_segmentation": segmentation,
                "show_obs_boxes": show_observation_boxes, "show_star_boxes": False,
                "save_star_annotations": save_star_annotations, "star_annotation_threshold": threshold},
        "fpa": {"width": frame["width"], "height": frame["height"],
                "x_fov": math.degrees(frame["tanWidth"]),
                "y_fov": math.degrees(frame["tanHeight"]),
                "flip_left_right": False, "flip_up_down": False,
                **detector,
                "zeropoint": frame["zeropoint"],
                "a2d": {"response": "linear", "dtype": "uint16", "fwc": frame["fullWell"],
                        "gain": frame["gain"], "bias": a2d_bias},
                "noise": {"read": frame["readNoise"], "electronic": 0},
                "psf": optical_psf(frame),
                "time": {"exposure": frame["exposure"], "gap": 0}, "num_frames": 1},
        "background": {"stray": {"mode": "none"}, "galactic": frame["sky"]},
        "geometry": {"stars":{"mode":"sstr7", "path":str(catalog), "motion":{"mode":"none"}}},
    }


def save_enhanced_preview(data, path, observations=()):
    import numpy as np
    from PIL import Image

    # The upper side of the background still carries noise information when
    # the detector clips more than half its pixels to zero.
    median, upper, white = np.percentile(data, [50, 84, 99.99])
    sigma = upper - median
    black = median + 3 * sigma
    if white <= black:  # Sparse stars can fall outside the percentile range.
        white = float(data.max())
        if white <= black:
            black = float(data.min())
    if white > black:
        span = max(white - black, 8 * sigma)
        scaled = np.clip((data.astype(np.float32) - black) / span, 0, 1)
        preview = np.rint(255 * np.arcsinh(5 * scaled) / np.arcsinh(5)).astype(np.uint8)
    else:
        preview = np.zeros(data.shape, dtype=np.uint8)
    if observations:
        from skimage.draw import rectangle_perimeter

        height, width = preview.shape
        pad = 5  # Match the padding in SatSim's original JPEG.
        for observation in observations:
            top_left = (observation["y_min"] * height - pad, observation["x_min"] * width - pad)
            bottom_right = (observation["y_max"] * height + pad, observation["x_max"] * width + pad)
            rows, columns = rectangle_perimeter(top_left, end=bottom_right, shape=preview.shape)
            preview[rows, columns] = 255
    Image.fromarray(preview).save(path, quality=95)


class ExposureWriter:
    """Synchronous output queue so that write errors propagate to the job."""
    def task(self, function, kwargs, tag=None):
        function(**kwargs)

    def has_tag(self, tag):
        return False


def engine(seed):
    """Load the PyTorch fork from the selected interpreter, never from a plan."""
    os.environ["MPLBACKEND"] = "Agg"
    try:
        import numpy as np
        import torch
        import satsim
        from satsim.util import resolve_device
        from astropy.utils import iers
    except ImportError as exc:
        raise RuntimeError(f"请在所选 Python 环境安装 PyTorch 版 SatSim 0.27.2 及其依赖。{exc}") from exc
    if satsim.__version__ != "0.27.2":
        raise RuntimeError("请安装 weigo6/satsim 的 PyTorch 版 0.27.2")
    iers.conf.auto_download = False
    device = resolve_device(os.getenv("SATSIM_DEVICE", "auto"))
    if device.type == "cpu":
        torch.set_num_threads(min(8, os.cpu_count() or 1))
    random.seed(seed)
    np.random.seed(seed)
    torch.manual_seed(seed)
    return satsim, np, {"version": satsim.__version__, "torch": torch.__version__, "device": str(device)}
