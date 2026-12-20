"""Stage the already-built Windows ZIP payload; never start a project executable."""
import argparse
import hashlib
import json
from pathlib import Path
import re
import shutil
import tempfile
from urllib.request import urlopen

ROOT = Path(__file__).resolve().parents[1]
PACKS = {
    "runtime": ("TunnelLab", "Microsoft.NETCore.App.Runtime.win-x64"),
    "desktop": ("TunnelLab", "Microsoft.WindowsDesktop.App.Runtime.win-x64"),
    "aot": ("TunnelLabLauncher", "Microsoft.NETCore.App.Runtime.NativeAOT.win-x64"),
    "compiler": ("TunnelLabLauncher", "runtime.win-x64.Microsoft.DotNet.ILCompiler"),
}
PACK_FILES = {
    "LICENSE-Runtime.txt": ("runtime", "LICENSE.TXT"),
    "THIRD-PARTY-NOTICES.TXT": ("runtime", "THIRD-PARTY-NOTICES.TXT"),
    "LICENSE-Desktop.txt": ("desktop", "LICENSE"),
    "NOTICE-ILCompiler.txt": ("compiler", "THIRD-PARTY-NOTICES.TXT"),
    "LICENSE-NativeAOT.txt": ("aot", "LICENSE.TXT"),
    "THIRD-PARTY-NOTICES-NativeAOT.txt": ("aot", "THIRD-PARTY-NOTICES.TXT"),
}
WEB_NAMES = {"NOTICE-WPF.txt", "NOTICE-WinForms.txt", "MICROSOFT-DOTNET-LIBRARY.htm", "MICROSOFT-WINDOWS-SDK.md"}


def digest(data):
    return hashlib.sha256(data).hexdigest()


def resolve(assets, package):
    # NuGet records PackageDownload in project.frameworks and normal PackageReference
    # in libraries. Do not infer the helper's pack from the desktop SDK version.
    key = package.casefold()
    versions = {name.rsplit("/", 1)[1] for name, entry in assets["libraries"].items()
                if name.rpartition("/")[0].casefold() == key and entry.get("type") == "package"}
    for framework in assets["project"]["frameworks"].values():
        for dep in framework.get("downloadDependencies", []):
            if dep["name"].casefold() == key:
                m = re.fullmatch(r"\[(\d+\.\d+\.\d+)(?:,\s*\1)?\]", dep["version"])
                if not m:
                    raise ValueError(f"Expected an exact restored version for {package}: {dep['version']}")
                versions.add(m[1])
    if len(versions) != 1:
        raise ValueError(f"Missing or ambiguous restored version for {package}: {sorted(versions)}")
    version = versions.pop()
    if not re.fullmatch(r"\d+\.\d+\.\d+", version):
        raise ValueError(f"Unreviewed package version: {package}/{version}")
    for folder in assets["packageFolders"]:
        path = Path(folder) / key / version
        if path.is_dir():
            return version, path
    raise ValueError(f"Missing restored directory for {package}/{version}")


def web_file(name, source, cache):
    # Cache files contain the final bytes (not an entire Microsoft Learn site).
    if cache is not None:
        return (cache / name).read_bytes()
    with urlopen(source["url"], timeout=35) as response:
        raw = response.read(2_000_001)
    if len(raw) > 2_000_000:
        raise ValueError(f"Oversized upstream document: {name}")
    if name == "MICROSOFT-WINDOWS-SDK.md":
        # Drop only Learn's mutable YAML/front matter. Preserve the article's legal
        # wording, links and Markdown; standardise the outer and Windows newlines.
        halves = re.split(br"\r?\n---\r?\n", raw, maxsplit=1)
        if not raw.startswith(b"---") or len(halves) != 2:
            raise ValueError("Expected official Windows SDK Markdown, not HTML")
        raw = halves[1].replace(b"\r\n", b"\n").strip(b"\n") + b"\n"
    return raw


def stage(build, out, cache=None, *, root=ROOT):
    if out.exists():
        raise ValueError(f"Output must not already exist: {out}")
    reviewed = json.loads((root / "tools/release-licenses.json").read_text(encoding="utf-8"))
    if set(reviewed["web"]) != WEB_NAMES or set(reviewed["pack_files"]) != set(PACK_FILES):
        raise ValueError("License inventory is incomplete or contains unreviewed entries")
    assets = {}
    packs = {}
    for kind, (project, package) in PACKS.items():
        if project not in assets:
            p = build / "build/obj" / project / "project.assets.json"
            assets[project] = json.loads(p.read_text(encoding="utf-8-sig"))
        ver, folder = resolve(assets[project], package)
        if ver != reviewed["versions"][kind]:
            raise ValueError(f"Review licenses for {package} {ver}; reviewed {reviewed['versions'][kind]}")
        packs[kind] = (ver, folder)
    payload = {
        "LICENSE": (root / "LICENSE").read_bytes(),
        "LICENSE-SilentBless.txt": (root / "src/LICENSE.txt").read_bytes(),
        "THIRD_PARTY_NOTICES.md": (root / "THIRD_PARTY_NOTICES.md").read_bytes(),
    }
    provenance = {}
    for name, (kind, file) in PACK_FILES.items():
        ver, folder = packs[kind]
        payload[name] = (folder / file).read_bytes()
        if digest(payload[name]) != reviewed["pack_files"][name]:
            raise ValueError(f"Unreviewed legal file from NuGet: {name}")
        pkg = PACKS[kind][1]
        provenance[name] = {"package": pkg, "version": ver, "entry": file, "url": f"https://www.nuget.org/packages/{pkg}/{ver}"}
    for name, source in reviewed["web"].items():
        payload[name] = web_file(name, source, cache)
        if digest(payload[name]) != source["sha256"]:
            raise ValueError(f"Upstream notice or terms changed: {name}; review before distributing")
        provenance[name] = {"url": source["url"], "sha256": source["sha256"]}
    payload["LICENSE-SOURCES.json"] = (json.dumps(provenance, indent=2, sort_keys=True) + "\n").encode()
    # On any failure (missing assets, bad hash, interrupted download, copy error),
    # leave no apparently release-ready directory. Never modify a prior one.
    with tempfile.TemporaryDirectory(dir=out.parent) as tmp:
        stage_dir = Path(tmp) / "stage"
        stage_dir.mkdir()
        app = stage_dir / "TunnelLab.exe"
        shutil.copyfile(build / "app/TunnelLab.exe", app)
        docs = stage_dir / "Documents"
        docs.mkdir()
        for name, data in payload.items():
            (docs / name).write_bytes(data)
        lines = []
        for p in [app, *sorted(docs.iterdir())]:
            h = hashlib.sha256()
            with p.open("rb") as f:
                for block in iter(lambda: f.read(1048576), b""):
                    h.update(block)
            lines.append(f"{h.hexdigest()}  {p.relative_to(stage_dir).as_posix()}\n")
        (docs / "SHA256SUMS.txt").write_bytes("".join(lines).encode("ascii"))
        stage_dir.rename(out)


if __name__ == "__main__":
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("build", type=Path, help="one complete artifacts/<id>")
    cli.add_argument("out", type=Path, help="new directory, e.g. dist")
    cli.add_argument("--notice-cache", type=Path, help="offline cache of the four reviewed web files, named as in release-licenses.json")
    args = cli.parse_args()
    stage(args.build, args.out, args.notice_cache)
