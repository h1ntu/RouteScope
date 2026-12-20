"""Release-package checks using text placeholders, no project EXE or network access."""
import hashlib
import json
from pathlib import Path
import tempfile
import unittest
from unittest.mock import patch

import stage_release as release


class StagingTest(unittest.TestCase):
    def setUp(self):
        self.tmp = tempfile.TemporaryDirectory()
        self.addCleanup(self.tmp.cleanup)
        self.root = Path(self.tmp.name)
        self.build = self.root / "b"
        self.out = self.root / "dist"
        self.cache = self.root / "web"
        self.nuget = self.root / "packages"
        self.cache.mkdir()
        (self.root / "src").mkdir()
        (self.root / "tools").mkdir()
        (self.build / "app").mkdir(parents=True)
        self.dummy = b"inert text fixture; not a Windows executable\n"
        (self.build / "app/TunnelLab.exe").write_bytes(self.dummy)
        for name in ("LICENSE", "src/LICENSE.txt", "THIRD_PARTY_NOTICES.md"):
            (self.root / name).write_bytes(("test " + name).encode())
        review = json.loads((release.ROOT / "tools/release-licenses.json").read_text())
        self.ver = review["versions"].copy()
        self.assets = {}
        for kind, (project, pkg) in release.PACKS.items():
            ver = self.ver[kind]
            (self.nuget / pkg.lower() / ver).mkdir(parents=True)
            a = self.assets.setdefault(project, {"libraries": {}, "packageFolders": {str(self.nuget): {}},
                "project": {"frameworks": {"net10.0-windows": {"downloadDependencies": []}}}})
            if kind == "compiler":
                a["libraries"][f"{pkg}/{ver}"] = {"type": "package"}
            else:
                a["project"]["frameworks"]["net10.0-windows"]["downloadDependencies"].append({"name": pkg, "version": f"[{ver}, {ver}]"})
        for project in self.assets:
            self.asset_file(project).parent.mkdir(parents=True)
            self.asset_file(project).write_text(json.dumps(self.assets[project]))
        for name, (kind, member) in release.PACK_FILES.items():
            data = name.encode()
            (self.nuget / release.PACKS[kind][1].lower() / self.ver[kind] / member).write_bytes(data)
            review["pack_files"][name] = hashlib.sha256(data).hexdigest()
        for name in review["web"]:
            b = name.encode()
            (self.cache / name).write_bytes(b)
            review["web"][name]["sha256"] = hashlib.sha256(b).hexdigest()
        (self.root / "tools/release-licenses.json").write_text(json.dumps(review))

    def asset_file(self, project):
        return self.build / "build/obj" / project / "project.assets.json"

    def stage(self):
        with patch.object(release, "urlopen", side_effect=AssertionError("unexpected network")):
            release.stage(self.build, self.out, self.cache, root=self.root)

    def test_complete_zip_inventory_and_all_hashes(self):
        self.stage()
        expected = {"TunnelLab.exe", "LICENSE", "LICENSE-SilentBless.txt", "THIRD_PARTY_NOTICES.md",
                    "LICENSE-SOURCES.json", "SHA256SUMS.txt", *release.WEB_NAMES, *release.PACK_FILES}
        self.assertEqual({p.name for p in self.out.iterdir()}, {"TunnelLab.exe", "Documents"})
        docs = self.out / "Documents"
        self.assertEqual({p.name for p in docs.iterdir()}, expected - {"TunnelLab.exe"})
        self.assertEqual((self.out / "TunnelLab.exe").read_bytes(), self.dummy)
        self.assertEqual((docs / "LICENSE-SilentBless.txt").read_bytes(), (self.root / "src/LICENSE.txt").read_bytes())
        self.assertEqual((docs / "LICENSE").read_bytes(), (self.root / "LICENSE").read_bytes())
        sums = (docs / "SHA256SUMS.txt").read_text().splitlines()
        hashed = {name: h for h, name in (line.split("  ", 1) for line in sums)}
        self.assertEqual(len(sums), len(expected) - 1)
        self.assertEqual(set(hashed), {"TunnelLab.exe"} | {"Documents/" + name for name in expected - {"SHA256SUMS.txt", "TunnelLab.exe"}})
        for name, h in hashed.items():
            self.assertEqual(h, hashlib.sha256((self.out / name).read_bytes()).hexdigest())
        origins = json.loads((docs / "LICENSE-SOURCES.json").read_text())
        self.assertEqual(len(origins), len(release.WEB_NAMES) + len(release.PACK_FILES))
        self.assertEqual(origins["LICENSE-NativeAOT.txt"]["package"], release.PACKS["aot"][1])

    def test_web_text_is_pinned(self):
        (self.cache / "NOTICE-WPF.txt").write_bytes(b"incorrect")
        with self.assertRaisesRegex(ValueError, "changed"):
            self.stage()
        self.assertFalse(self.out.exists())

    def test_nuget_bytes_are_pinned(self):
        p = self.nuget / release.PACKS["desktop"][1].lower() / self.ver["desktop"] / "LICENSE"
        p.write_bytes(b"incorrect")
        with self.assertRaisesRegex(ValueError, "NuGet"):
            self.stage()
        self.assertFalse(self.out.exists())

    def test_missing_helper_assets_does_not_infer_version(self):
        self.asset_file("TunnelLabLauncher").unlink()
        with self.assertRaises(FileNotFoundError):
            self.stage()
        self.assertFalse(self.out.exists())

    def test_reject_unreviewed_version(self):
        a = self.assets["TunnelLabLauncher"]
        pkg = release.PACKS["compiler"][1]
        a["libraries"] = {f"{pkg}/99.0.99": {"type": "package"}}
        (self.nuget / pkg.lower() / "99.0.99").mkdir()
        self.asset_file("TunnelLabLauncher").write_text(json.dumps(a))
        with self.assertRaisesRegex(ValueError, "Review licenses"):
            self.stage()
        self.assertFalse(self.out.exists())

    def test_ambiguous_restored_versions(self):
        a = self.assets["TunnelLab"]
        a["libraries"][release.PACKS["runtime"][1] + "/99.0.99"] = {"type": "package"}
        self.asset_file("TunnelLab").write_text(json.dumps(a))
        with self.assertRaisesRegex(ValueError, "ambiguous"):
            self.stage()

    def test_no_overwrite(self):
        self.out.mkdir()
        (self.out / "keep").write_text("old")
        with self.assertRaisesRegex(ValueError, "already exist"):
            self.stage()
        self.assertEqual((self.out / "keep").read_text(), "old")

    def test_missing_notice_is_not_silently_skipped(self):
        (self.cache / "NOTICE-WinForms.txt").unlink()
        with self.assertRaises(FileNotFoundError):
            self.stage()
        self.assertFalse(self.out.exists())

    def test_missing_exe_does_not_leave_partial_dist(self):
        (self.build / "app/TunnelLab.exe").unlink()
        with self.assertRaises(FileNotFoundError):
            self.stage()
        self.assertFalse(self.out.exists())


if __name__ == "__main__":
    unittest.main()
