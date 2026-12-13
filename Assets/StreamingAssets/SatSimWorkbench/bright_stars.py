"""Build the interactive sky's bright-star cache from SSTRC7. No SatSim imports."""
import hashlib
import os
from pathlib import Path
import sys
import tempfile
import numpy as np

# SSTRC7 little-endian record. Magnitudes in millimagnitudes, angles in mas.
STAR = np.dtype([("ra", "<i4"), ("dec", "<i4"), ("motion", "V6"),
                 ("bands", "<i2", (18,)), ("unused", "V10")])


def build(root, cache):
    index = (root / "sstrc.acc").read_bytes()
    table = np.frombuffer(index, dtype="<u4").reshape(1800, 60, 2)
    signature = hashlib.sha256(index)
    files = []
    for i in range(1800):
        path = root / f"s{i:04}.cat"
        s = path.stat()
        if s.st_size != int(table[i, :, 1].sum()) * STAR.itemsize:
            raise ValueError(f"Index mismatch for {path.name}")
        files.append(path)
        signature.update(f"{s.st_size}:{s.st_mtime_ns}\n".encode())
    cache.mkdir(parents=True, exist_ok=True)
    out = cache / ("bright-v1-" + signature.hexdigest()[:24] + ".bin")
    if out.is_file() and out.stat().st_size > 0 and out.stat().st_size % 20 == 0:
        return out
    with tempfile.NamedTemporaryFile(dir=cache, delete=False) as tmp:
        name = Path(tmp.name)
    try:
        with name.open("wb") as stream:
            for i, path in enumerate(files):
                a = np.fromfile(path, dtype=STAR)
                bands = a["bands"]
                mag = bands[:, 0].copy()
                for j in (5, 8, 4, 3):
                    missing = mag >= 32000
                    if not missing.any():
                        break
                    mag[missing] = bands[missing, j]
                take = (mag <= 10500) & (mag >= -2000)
                b, v = bands[take, 3], bands[take, 4]
                bv = np.where((b < 32000) & (v < 32000), (b.astype(float)-v)/1000, 0.45)
                ra = np.deg2rad(a["ra"][take]/3600000.)
                dec = np.deg2rad(a["dec"][take]/3600000.)
                np.column_stack((np.cos(ra)*np.cos(dec), np.sin(ra)*np.cos(dec),
                                 np.sin(dec), mag[take]/1000., bv)).astype("<f4").tofile(stream)
                if i % 18 == 0:
                    print(i//18, flush=True)
        if not name.stat().st_size:
            raise ValueError("No bright stars")
        os.replace(name, out)
    finally:
        name.unlink(missing_ok=True)
    return out


if __name__ == "__main__":
    print(build(Path(sys.argv[1]), Path(sys.argv[2])), flush=True)
