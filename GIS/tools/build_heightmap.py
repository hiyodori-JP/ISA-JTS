"""
Copernicus DEM GLO-30 (EPSG:4326) -> ISA JTS terrain tiles.

Projection: Transverse Mercator on WGS84, k0 = 1, centred on the map centre, so
map-centre = (0, 0) like ISA.Core.WorldSpace. +X east, +Z north (metres).

Output (out_dir):
  meta.json                      map size, tile layout, height range, projection, attribution
  tiles/h_{tx:03d}_{tz:03d}.r16  uint16 LE, res x res, row 0 = south edge, col 0 = west edge
  overview.png                   hillshade preview

usage: python -I build_heightmap.py <raw_dir> <out_dir> [--lat 43.1] [--lon 143.0]
       [--size 200000] [--tile 2000] [--res 257] [--overview 1001]
"""
import argparse, glob, json, math, os, re, struct, sys, zlib
import numpy as np
import tifffile

# ---------- WGS84 Transverse Mercator (Krueger series) ----------
A_WGS = 6378137.0
F_WGS = 1 / 298.257223563
N = F_WGS / (2 - F_WGS)
A_RECT = A_WGS / (1 + N) * (1 + N**2 / 4 + N**4 / 64)
ALPHA = [N/2 - 2*N**2/3 + 5*N**3/16, 13*N**2/48 - 3*N**3/5, 61*N**3/240]
BETA = [N/2 - 2*N**2/3 + 37*N**3/96, N**2/48 + N**3/15, 17*N**3/480]
DELTA = [2*N - 2*N**2/3 - 2*N**3, 7*N**2/3 - 8*N**3/5, 56*N**3/15]
TWO_SQRT_N = 2 * math.sqrt(N) / (1 + N)


def tm_forward_northing(lat_deg):
    """Northing (k0=1) of a point on the central meridian."""
    phi = math.radians(lat_deg)
    t = math.sinh(math.atanh(math.sin(phi)) - TWO_SQRT_N * math.atanh(TWO_SQRT_N * math.sin(phi)))
    xi_p = math.atan(t)
    xi = xi_p + sum(a * math.sin(2 * (j + 1) * xi_p) for j, a in enumerate(ALPHA))
    return A_RECT * xi


def tm_inverse(x, y, lon0_deg, n0):
    """x = easting from centre (m), y = northing from centre (m) -> lat, lon (deg)."""
    xi = (y + n0) / A_RECT
    eta = x / A_RECT
    xi_p = xi.copy()
    eta_p = eta.copy()
    for j, b in enumerate(BETA):
        k = 2 * (j + 1)
        xi_p -= b * np.sin(k * xi) * np.cosh(k * eta)
        eta_p -= b * np.cos(k * xi) * np.sinh(k * eta)
    chi = np.arcsin(np.sin(xi_p) / np.cosh(eta_p))
    phi = chi.copy()
    for j, d in enumerate(DELTA):
        phi += d * np.sin(2 * (j + 1) * chi)
    lam = math.radians(lon0_deg) + np.arctan2(np.sinh(eta_p), np.cos(xi_p))
    return np.degrees(phi), np.degrees(lam)


# ---------- TIFF (deflate + floating-point predictor) without imagecodecs ----------
def read_dem(path):
    with tifffile.TiffFile(path) as t:
        p = t.pages[0]
        if p.compression == 1 and p.predictor == 1:
            return p.asarray().astype(np.float32)
        if p.compression not in (8, 32946) or p.predictor not in (1, 3) or p.dtype != np.float32 or not p.is_tiled:
            return p.asarray().astype(np.float32)  # let tifffile try (may need imagecodecs)
        H, W = p.shape
        tw, tl = p.tilewidth, p.tilelength
        nx = (W + tw - 1) // tw
        out = np.zeros((H, W), np.float32)
        fh = t.filehandle
        for i, (off, cnt) in enumerate(zip(p.dataoffsets, p.databytecounts)):
            ty, tx = divmod(i, nx)
            fh.seek(off)
            raw = np.frombuffer(zlib.decompress(fh.read(cnt)), np.uint8).reshape(tl, tw * 4)
            if p.predictor == 3:
                acc = np.cumsum(raw, axis=1, dtype=np.uint8)           # undo byte differencing (mod 256)
                planes = acc.reshape(tl, 4, tw).transpose(0, 2, 1)     # MSB-first byte planes
                tile = np.ascontiguousarray(planes).view(">f4").reshape(tl, tw)
            else:
                tile = raw.view("<f4").reshape(tl, tw)
            y0, x0 = ty * tl, tx * tw
            h, w = min(tl, H - y0), min(tw, W - x0)
            out[y0:y0 + h, x0:x0 + w] = tile[:h, :w]
        return out


# ---------- DEM mosaic ----------
TILE_RE = re.compile(r"N(\d+)_00_E(\d+)_00_DEM\.tif$", re.I)


class Mosaic:
    def __init__(self, raw_dir):
        files = sorted(glob.glob(os.path.join(raw_dir, "*.tif")))
        if not files:
            sys.exit(f"no .tif in {raw_dir}")
        tiles = {}
        for f in files:
            m = TILE_RE.search(os.path.basename(f))
            if m:
                tiles[(int(m.group(1)), int(m.group(2)))] = f
        lats = [k[0] for k in tiles]
        lons = [k[1] for k in tiles]
        self.lat_min, self.lat_max = min(lats), max(lats) + 1
        self.lon_min, self.lon_max = min(lons), max(lons) + 1
        first = next(iter(tiles.values()))
        with tifffile.TiffFile(first) as t:
            ny, nx = t.pages[0].shape
            print("sample tile", os.path.basename(first), "shape", (ny, nx),
                  "raster type", t.pages[0].geotiff_tags.get("GTRasterTypeGeoKey") if t.pages[0].geotiff_tags else None)
        self.ppd_y, self.ppd_x = ny, nx  # pixels per degree (tile = 1 deg)
        H = (self.lat_max - self.lat_min) * ny
        W = (self.lon_max - self.lon_min) * nx
        self.data = np.zeros((H, W), np.float32)  # missing tiles = sea level
        for (la, lo), f in tiles.items():
            arr = read_dem(f)
            if arr.shape != (ny, nx):
                sys.exit(f"{f}: shape {arr.shape} != {(ny, nx)}")
            arr[~np.isfinite(arr)] = 0
            arr[arr < -1000] = 0
            r0 = (self.lat_max - (la + 1)) * ny  # row 0 = north
            c0 = (lo - self.lon_min) * nx
            self.data[r0:r0 + ny, c0:c0 + nx] = arr
            print(f"  loaded N{la} E{lo}  min {arr.min():.1f}  max {arr.max():.1f}")

    def sample(self, lat, lon):
        """Bilinear sample; PixelIsPoint: pixel (r, c) at lat_max - r/ppd, lon_min + c/ppd."""
        fr = (self.lat_max - lat) * self.ppd_y
        fc = (lon - self.lon_min) * self.ppd_x
        H, W = self.data.shape
        inside = (fr >= 0) & (fr <= H - 1) & (fc >= 0) & (fc <= W - 1)
        fr = np.clip(fr, 0, H - 1.000001)
        fc = np.clip(fc, 0, W - 1.000001)
        r0 = fr.astype(np.int64)
        c0 = fc.astype(np.int64)
        tr = (fr - r0).astype(np.float32)
        tc = (fc - c0).astype(np.float32)
        d = self.data
        v = (d[r0, c0] * (1 - tr) * (1 - tc) + d[r0, c0 + 1] * (1 - tr) * tc +
             d[r0 + 1, c0] * tr * (1 - tc) + d[r0 + 1, c0 + 1] * tr * tc)
        return np.where(inside, v, 0).astype(np.float32), inside


# ---------- PNG ----------
def write_png(path, img):
    h, w = img.shape[:2]
    ch = 1 if img.ndim == 2 else img.shape[2]
    raw = b"".join(b"\x00" + img[y].tobytes() for y in range(h))
    def chunk(t, d):
        return struct.pack(">I", len(d)) + t + d + struct.pack(">I", zlib.crc32(t + d) & 0xffffffff)
    ctype = {1: 0, 3: 2}[ch]
    with open(path, "wb") as f:
        f.write(b"\x89PNG\r\n\x1a\n")
        f.write(chunk(b"IHDR", struct.pack(">IIBBBBB", w, h, 8, ctype, 0, 0, 0)))
        f.write(chunk(b"IDAT", zlib.compress(raw, 6)))
        f.write(chunk(b"IEND", b""))


def hillshade(h, spacing):
    gz, gx = np.gradient(h, spacing)
    nx, nz, ny = -gx, -gz, np.ones_like(h)
    l = np.array([-0.5, 0.5, 0.7]); l /= np.linalg.norm(l)  # light from NW
    shade = (nx * l[0] + nz * l[1] + ny * l[2]) / np.sqrt(nx**2 + nz**2 + 1)
    shade = np.clip(shade, 0, 1)
    sea = h <= 0.5
    t = np.clip(h / 1500.0, 0, 1)
    base = np.stack([0.35 + 0.45 * t, 0.55 + 0.15 * t, 0.30 + 0.30 * t], -1)
    rgb = base * (0.35 + 0.65 * shade[..., None])
    rgb[sea] = [0.15, 0.30, 0.50]
    return (np.clip(rgb, 0, 1) * 255).astype(np.uint8)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument("raw_dir"); ap.add_argument("out_dir")
    ap.add_argument("--lat", type=float, default=43.1)
    ap.add_argument("--lon", type=float, default=143.0)
    ap.add_argument("--size", type=float, default=200000)
    ap.add_argument("--tile", type=float, default=2000)
    ap.add_argument("--res", type=int, default=257)
    ap.add_argument("--hmin", type=float, default=-100)
    ap.add_argument("--hmax", type=float, default=2400)
    ap.add_argument("--overview", type=int, default=1001)
    ap.add_argument("--skip-tiles", action="store_true")
    ap.add_argument("--far-tile", type=float, default=16000)  # = 8 near tiles, so near tiles align with far hole cells
    ap.add_argument("--far-res", type=int, default=257)
    a = ap.parse_args()

    tiles_per_side = int(round(a.size / a.tile))
    n0 = tm_forward_northing(a.lat)
    half = a.size / 2
    mos = Mosaic(a.raw_dir)
    os.makedirs(os.path.join(a.out_dir, "tiles"), exist_ok=True)

    # overview
    ov = a.overview
    xs = np.linspace(-half, half, ov)
    X, Y = np.meshgrid(xs, xs)  # row 0 = south
    la, lo = tm_inverse(X, Y, a.lon, n0)
    hov, inside = mos.sample(la, lo)
    print(f"overview: lat {la.min():.3f}..{la.max():.3f} lon {lo.min():.3f}..{lo.max():.3f}  "
          f"h {hov.min():.1f}..{hov.max():.1f}  outside-DEM {(~inside).mean()*100:.2f}%")
    write_png(os.path.join(a.out_dir, "overview.png"), hillshade(hov, a.size / (ov - 1))[::-1])

    # tiles: one row of tiles (along X) at a time
    hmin_seen, hmax_seen = 1e9, -1e9
    step = a.tile / (a.res - 1)
    if not a.skip_tiles:
        for tz in range(tiles_per_side):
            z0 = -half + tz * a.tile
            zs = z0 + np.arange(a.res) * step
            xs = -half + np.arange(tiles_per_side * (a.res - 1) + 1) * step
            X, Y = np.meshgrid(xs, zs)
            la, lo = tm_inverse(X, Y, a.lon, n0)
            h, _ = mos.sample(la, lo)
            hmin_seen = min(hmin_seen, float(h.min())); hmax_seen = max(hmax_seen, float(h.max()))
            q = np.clip((h - a.hmin) / (a.hmax - a.hmin), 0, 1)
            q = np.round(q * 65535).astype("<u2")
            for tx in range(tiles_per_side):
                c0 = tx * (a.res - 1)
                q[:, c0:c0 + a.res].tofile(os.path.join(a.out_dir, "tiles", f"h_{tx:03d}_{tz:03d}.r16"))
            print(f"\rtile row {tz + 1}/{tiles_per_side}", end="", flush=True)
        print()

    # far tiles (distant terrain): far_tile x far_tile metres, far_res samples
    far_n = int(math.ceil(a.size / a.far_tile - 1e-9))  # far grid may extend past the map edge
    fstep = a.far_tile / (a.far_res - 1)
    os.makedirs(os.path.join(a.out_dir, "far"), exist_ok=True)
    for fz in range(far_n):
        for fx in range(far_n):
            xs = -half + fx * a.far_tile + np.arange(a.far_res) * fstep
            zs = -half + fz * a.far_tile + np.arange(a.far_res) * fstep
            X, Y = np.meshgrid(xs, zs)
            la, lo = tm_inverse(X, Y, a.lon, n0)
            h, _ = mos.sample(la, lo)
            q = np.round(np.clip((h - a.hmin) / (a.hmax - a.hmin), 0, 1) * 65535).astype("<u2")
            q.tofile(os.path.join(a.out_dir, "far", f"f_{fx:02d}_{fz:02d}.r16"))
    print("far tiles", far_n, "x", far_n)

    meta = {
        "name": "Hokkaido Central-East",
        "mapSize": a.size, "tileSize": a.tile, "tilesPerSide": tiles_per_side,
        "heightmapResolution": a.res, "heightMin": a.hmin, "heightMax": a.hmax,
        "heightSeenMin": None if a.skip_tiles else hmin_seen, "heightSeenMax": None if a.skip_tiles else hmax_seen,
        "tileFile": "tiles/h_{tx:03d}_{tz:03d}.r16",
        "farTileSize": a.far_tile, "farTilesPerSide": far_n, "farResolution": a.far_res,
        "farTileFile": "far/f_{fx:02d}_{fz:02d}.r16", "rowOrder": "row0=south,col0=west,uint16LE",
        "projection": {"type": "TransverseMercator", "ellipsoid": "WGS84", "k0": 1.0,
                       "lat0": a.lat, "lon0": a.lon, "originAtMapCentre": True},
        "source": "Copernicus DEM GLO-30",
        "attribution": "Produced using Copernicus WorldDEM-30 (c) DLR e.V. 2010-2014 and (c) Airbus Defence "
                       "and Space GmbH 2014-2018 provided under COPERNICUS by the European Union and ESA; "
                       "all rights reserved.",
    }
    with open(os.path.join(a.out_dir, "meta.json"), "w", encoding="utf-8") as f:
        json.dump(meta, f, indent=2, ensure_ascii=False)
    print("done", a.out_dir)


if __name__ == "__main__":
    main()
