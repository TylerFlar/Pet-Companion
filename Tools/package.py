"""Build the Unity and Creator Companion downloads using Python 3.10+."""

from __future__ import annotations

import argparse
import gzip
import hashlib
import io
import json
import re
import tarfile
import zipfile
from pathlib import Path

ROOT = Path(__file__).resolve().parents[1]
ASSETS = "Assets/Lycanworks/Pets"
PACKAGE = "dev.lycanworks.pet-companion"
UNITY_FILE = "Pet-Companion.unitypackage"
FOLDERS = ("Editor", "Runtime", "Setup")
VERSION = re.compile(r"(?:0|[1-9]\d*)(?:\.(?:0|[1-9]\d*)){2}")


def require(condition, message):
    if not condition:
        raise ValueError(message)


def version_tuple(version):
    require(VERSION.fullmatch(version), f"Expected a stable major.minor.patch version, got {version!r}")
    return tuple(map(int, version.split(".")))


def digest(data):
    return hashlib.sha256(data).hexdigest()


def formatted(value):
    return (json.dumps(value, indent=2, ensure_ascii=False) + "\n").encode()


def manifest(root, tag=None):
    package = json.loads((root / "package.json").read_bytes())
    version = package["version"]
    version_tuple(version)
    require(package["name"] == PACKAGE and package["license"] == "MIT", "Unexpected package ID or licence")
    require(package["author"]["name"] and package["author"]["email"], "Missing VPM author")
    require("zipSHA256" not in package, "zipSHA256 belongs in the listing")
    require(tag is None or tag == "v" + version, f"Tag must match package.json (v{version})")
    url = package["url"]
    require(re.fullmatch(r"https://github\.com/[\w.-]+/[\w.-]+/releases/download/v" +
                         re.escape(f"{version}/{PACKAGE}-{version}.zip"), url),
            "Update the release URL and filename to match package.json")
    return package


def sources(root, package):
    """Map asset GUIDs to their Unity paths, metadata and optional file contents."""
    registry = {}
    names = set()
    seen = set()
    definitions = set()
    for base in FOLDERS:
        folder = root / base
        require(folder.is_dir(), f"Missing {base}")
        for entry in (folder, *folder.rglob("*")):
            relative = entry.relative_to(root).as_posix()
            require(not entry.is_symlink(), f"Symlink in package: {relative}")
            if relative.endswith(".meta"):
                require(entry.is_file() and entry.with_suffix("").exists(), f"Orphan metadata: {relative}")
                continue
            require(entry.is_dir() or entry.suffix in (".cs", ".asmdef"), f"Unexpected file: {relative}")
            names.add(relative)
    names.add("LICENSE.txt")
    require({"Runtime/PetCompanion.cs", "Runtime/PetFeature.cs", "Editor/PetPlugin.cs",
             "Setup/Editor/PetInstallation.cs"} <= names, "Missing a required component")
    for rel in ["", *sorted(names), "package.json"]:
        path = root / rel
        meta = root / ((rel or "Pets") + ".meta")
        require(meta.is_file() and not path.is_symlink() and not meta.is_symlink(), f"Check {meta.name}")
        raw = meta.read_bytes()
        ids = re.findall(rb"^guid: ([a-f0-9]{32})\r?$", raw, flags=re.M)
        require(len(ids) == 1, f"Check GUID in {meta.name}")
        guid = ids[0].decode()
        require(guid not in seen and guid != "0" * 32, f"Duplicate or empty GUID in {meta.name}")
        seen.add(guid)
        directory = path.is_dir()
        require(directory == (b"folderAsset: yes" in raw), f"Wrong folder metadata: {meta.name}")
        data = None if directory else path.read_bytes()
        require(directory or data, f"Empty asset: {rel}")
        if rel.endswith(".asmdef"):
            asm = json.loads(data)
            require(asm["name"] not in definitions, f"Duplicate assembly in {rel}")
            definitions.add(asm["name"])
            minimums = {v["name"]: v["expression"] for v in asm["versionDefines"]}
            deps = package["vpmDependencies"]
            require(minimums.keys() == deps.keys() and
                    all(deps[k].split()[0] == ">=" + v for k, v in minimums.items()),
                    f"Check the dependency versions in {rel} and package.json")
        if rel != "package.json":
            registry[guid] = (rel, raw, data)
    require(definitions == {"Lycanworks.Pets", "Lycanworks.Pets.Editor", "Lycanworks.Pets.Setup"},
            "Check the three assembly definitions")
    return registry


def build_unity(assets):
    """Reproduce the GUID layout created by AssetDatabase.ExportPackage."""
    buf = io.BytesIO()
    with gzip.GzipFile(fileobj=buf, mode="wb", mtime=0, compresslevel=9) as stream:
        with tarfile.open(fileobj=stream, mode="w", format=tarfile.USTAR_FORMAT) as archive:
            for guid, (rel, meta, data) in sorted(assets.items()):
                folder = tarfile.TarInfo(guid)
                folder.type, folder.mode = tarfile.DIRTYPE, 0o755
                archive.addfile(folder)
                pathname = (ASSETS + ("/" + rel if rel else "")).encode()
                for name, payload in [("asset", data), ("asset.meta", meta), ("pathname", pathname)]:
                    if payload is None:
                        continue
                    header = tarfile.TarInfo(guid + "/" + name)
                    # Unity preserves the archive's modification times. With a
                    # single timestamp an upgrade can replace a script on disk
                    # without rebuilding its DLL. Give changed files distinct,
                    # repeatable timestamps, rounded to whole FAT time steps.
                    token = int.from_bytes(hashlib.sha256(payload).digest()[:4], "big")
                    header.mtime = 946684800 + 2 * (token & 0x0FFFFFFF)
                    header.size = len(payload)
                    archive.addfile(header, io.BytesIO(payload))
    return buf.getvalue()


def build_vpm(root, assets):
    files = {name: (root / name).read_bytes() for name in ("package.json", "package.json.meta")}
    for rel, raw, data in assets.values():
        if not rel:
            continue  # Unity owns the package root in Packages/.
        files[rel + ".meta"] = raw
        if data is not None:
            files[rel] = data
    buf = io.BytesIO()
    with zipfile.ZipFile(buf, "w") as archive:
        for name, data in sorted(files.items()):
            item = zipfile.ZipInfo(name)
            item.create_system = 3
            item.external_attr = 0o100644 << 16
            archive.writestr(item, data, compress_type=zipfile.ZIP_DEFLATED, compresslevel=9)
    return buf.getvalue()

def listing(package, archive, previous=None):
    version = package["version"]
    base = package["url"].split("/releases/")[0]
    url = base + "/releases/latest/download/index.json"
    versions = {}
    if previous is not None:
        require(previous["id"] == PACKAGE and previous["url"] == url, "Wrong previous listing")
        versions.update(previous["packages"][PACKAGE]["versions"])
        require(versions, "Previous listing has no versions")
        for old, info in versions.items():
            require(version_tuple(old) < version_tuple(version), f"Release must be newer than {old}")
            require(info["name"] == PACKAGE and info["version"] == old and
                    info["url"] == f"{base}/releases/download/v{old}/{PACKAGE}-{old}.zip" and
                    re.fullmatch(r"[a-f0-9]{64}", info["zipSHA256"]), f"Check previous version {old}")
    versions[version] = dict(package, zipSHA256=digest(archive))
    return {
        "name": f"Lycanworks • {package['displayName']}",
        "id": PACKAGE,
        "author": package["author"]["name"],
        "url": url,
        "packages": {PACKAGE: {"versions": versions}},
    }


def build(root, dest, tag=None, previous=None):
    package = manifest(root, tag)
    assets = sources(root, package)
    vpm = build_vpm(root, assets)
    files = {
        UNITY_FILE: build_unity(assets),
        package["url"].rsplit("/", 1)[1]: vpm,
        "index.json": formatted(listing(package, vpm, previous)),
    }
    checksums = "".join(f"{digest(content)}  {name}\n" for name, content in sorted(files.items()))
    files["SHA256SUMS"] = checksums.encode()
    dest.mkdir(parents=True, exist_ok=True)
    for name, data in files.items():
        (dest / name).write_bytes(data)
    return files


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--tag", help="Check that a release tag matches package.json")
    parser.add_argument("--previous", type=Path, help="Carry forward older releases from this VPM index.json")
    parser.add_argument("--out", type=Path, default=ROOT / "dist")
    args = parser.parse_args()
    previous = json.loads(args.previous.read_bytes()) if args.previous else None
    output = build(ROOT, args.out, args.tag, previous)
    for filename, data in output.items():
        print(f"{filename} ({len(data)} bytes)")
