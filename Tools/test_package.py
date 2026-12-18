"""Exercise the release builder without a Unity installation or a network connection."""

import hashlib
import io
import json
import shutil
import tarfile
import tempfile
import unittest
import zipfile
from pathlib import Path

import package as pack


class PackageTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.output = self.root / "dist"
        for folder in pack.FOLDERS:
            shutil.copytree(pack.ROOT / folder, self.root / folder)
            self.copy(folder + ".meta")
        for name in ("package.json", "package.json.meta", "LICENSE.txt", "LICENSE.txt.meta", "Pets.meta"):
            self.copy(name)
        self.info = pack.manifest(self.root)
        self.tag = "v" + self.info["version"]

    def copy(self, name):
        shutil.copyfile(pack.ROOT / name, self.root / name)

    def build(self, previous=None):
        return pack.build(self.root, self.output, self.tag, previous)

    def test_both_formats_match_source_including_every_meta(self):
        files = self.build()
        self.assertEqual(files, self.build(), "Building twice changed the output")
        listing = json.loads(files["index.json"])
        entry = listing["packages"][self.info["name"]]["versions"][self.info["version"]]
        zipped = files[entry["url"].rsplit("/", 1)[1]]
        self.assertEqual(entry.pop("zipSHA256"), hashlib.sha256(zipped).hexdigest())
        self.assertEqual(entry, self.info)
        self.assertEqual(len(files), 4)
        for name, data in files.items():
            self.assertEqual(data, (self.output / name).read_bytes())
            if name != "SHA256SUMS":
                self.assertIn(hashlib.sha256(data).hexdigest() + "  " + name,
                              files["SHA256SUMS"].decode().splitlines())

        expected = {"LICENSE.txt", "LICENSE.txt.meta"}
        for folder in pack.FOLDERS:
            expected.add(folder + ".meta")
            expected.update(p.relative_to(self.root).as_posix()
                            for p in (self.root / folder).rglob("*") if p.is_file())
        with zipfile.ZipFile(io.BytesIO(zipped)) as archive:
            self.assertCountEqual(archive.namelist(), expected | {"package.json", "package.json.meta"})
            for name in archive.namelist():
                self.assertEqual(archive.read(name), (self.root / name).read_bytes(), name)

        installed = {}
        with tarfile.open(fileobj=io.BytesIO(files[pack.UNITY_FILE]), mode="r:gz") as archive:
            entries = []
            for folder in (member for member in archive if member.isdir()):
                guid = folder.name
                entries.extend((guid, guid + "/pathname", guid + "/asset.meta"))
                path = archive.extractfile(guid + "/pathname").read().decode()
                relative = Path(path).relative_to("Assets/Lycanworks/Pets").as_posix()
                meta = archive.extractfile(guid + "/asset.meta").read()
                self.assertIn("guid: " + guid, meta.decode().splitlines())
                key = "Pets.meta" if relative == "." else relative + ".meta"
                self.assertNotIn(key, installed)
                installed[key] = meta
                if b"folderAsset: yes" not in meta:
                    entries.append(guid + "/asset")
                    installed[relative] = archive.extractfile(guid + "/asset").read()
            self.assertCountEqual(archive.getnames(), entries)
            self.assertTrue(all(item.isdir() or item.isfile() for item in archive))
        self.assertEqual(set(installed), expected | {"Pets.meta"})
        for name, data in installed.items():
            self.assertEqual(data, (self.root / name).read_bytes(), name)

    def test_changed_script_gets_a_new_import_timestamp(self):
        def times(data):
            with tarfile.open(fileobj=io.BytesIO(data), mode="r:gz") as archive:
                return {item.name: item.mtime for item in archive if item.isfile()}

        before = times(self.build()[pack.UNITY_FILE])
        script = self.root / "Editor/InteractionRig.cs"
        payload = script.read_bytes()
        # Same length, path, version and GUID. A reimport still needs to
        # invalidate this asset without disturbing the rest of the project.
        script.write_bytes(payload + b"// A\n")
        first = times(self.build()[pack.UNITY_FILE])
        script.write_bytes(payload + b"// B\n")
        second = times(self.build()[pack.UNITY_FILE])
        changed = {name for name in first if first[name] != second[name]}
        self.assertEqual(len(changed), 1)
        self.assertTrue(next(iter(changed)).endswith("/asset"))
        self.assertEqual(changed, {name for name in before if before[name] != first[name]})
        script.write_bytes(payload)
        self.assertEqual(before, times(self.build()[pack.UNITY_FILE]))

    def test_tag_and_download_url_must_match_version(self):
        for tag in ("v01.0.0", "v1", "latest", self.tag + "-test", self.tag + ".1"):
            with self.subTest(tag=tag), self.assertRaises(ValueError):
                pack.manifest(self.root, tag)
        self.info["url"] = self.info["url"].replace(".zip", "-other.zip")
        (self.root / "package.json").write_bytes(pack.formatted(self.info))
        with self.assertRaisesRegex(ValueError, "release URL"):
            self.build()

    def test_past_releases_remain_available(self):
        first = json.loads(self.build()["index.json"])
        with self.assertRaisesRegex(ValueError, "newer"):
            self.build(first)
        old = self.info["version"]
        major, minor, patch = pack.version_tuple(old)
        new = f"{major}.{minor}.{patch + 1}"
        self.tag = "v" + new
        self.info.update(version=new, url=self.info["url"].replace(old, new))
        (self.root / "package.json").write_bytes(pack.formatted(self.info))
        both = json.loads(self.build(first)["index.json"])
        versions = both["packages"][pack.PACKAGE]["versions"]
        self.assertEqual(set(versions), {old, new})
        self.assertEqual(versions[old], first["packages"][pack.PACKAGE]["versions"][old])
        first["id"] = "other"
        with self.assertRaisesRegex(ValueError, "Wrong previous"):
            self.build(first)

    def test_duplicate_missing_and_orphan_metadata_are_rejected(self):
        meta = self.root / "Runtime/PetCompanion.cs.meta"
        meta.write_bytes((self.root / "Runtime/PetFeature.cs.meta").read_bytes())
        with self.assertRaisesRegex(ValueError, "GUID"):
            self.build()
        meta.unlink()
        with self.assertRaisesRegex(ValueError, "Check"):
            self.build()
        self.copy("Runtime/PetCompanion.cs.meta")
        (self.root / "Editor/Unused.cs.meta").touch()
        with self.assertRaisesRegex(ValueError, "Orphan"):
            self.build()

    def test_model_files_cannot_enter_a_release(self):
        (self.root / "Runtime/Model.fbx").write_bytes(b"example")
        with self.assertRaisesRegex(ValueError, "Unexpected file"):
            self.build()

    def test_vpm_and_assembly_minimums_must_agree(self):
        self.info["vpmDependencies"]["com.vrchat.avatars"] = ">=1.0.0"
        (self.root / "package.json").write_bytes(pack.formatted(self.info))
        with self.assertRaisesRegex(ValueError, "dependency versions"):
            self.build()


if __name__ == "__main__":
    unittest.main()
