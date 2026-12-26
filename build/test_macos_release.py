#!/usr/bin/env python3
"""Tests hors ligne de build/macos-release.py :  python3 -m unittest build/test_macos_release.py

La disposition des artifacts n'est pas recopiée à la main : elle est déduite des chemins que déclare le travail
package-macos de .github/workflows/release.yml, selon la règle d'actions/upload-artifact (v5.0.0,
src/shared/search.ts) : avec plusieurs chemins, la racine de l'artifact est leur plus proche ancêtre commun,
calculé sur les chemins de recherche (partie de chaque motif avant le premier caractère générique), que des
fichiers y soient trouvés ou non. Si package-macos change ses chemins, ces tests suivent.
"""

import importlib.util
import json
import re
import tempfile
import unittest
from pathlib import Path, PurePosixPath

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("macos_release", HERE / "macos-release.py")
mr = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mr)

WORKFLOW = HERE.parent / ".github" / "workflows" / "release.yml"
VERSION = "0.20.1"
GLOB = re.compile(r"[*?\[]")


def declared_paths(job="package-macos"):
    """Les motifs « path: | » de l'étape upload-artifact du travail donné, tels qu'écrits dans le workflow."""
    lines = WORKFLOW.read_text(encoding="utf-8").splitlines()
    start = lines.index(f"  {job}:")
    end = next((i for i in range(start + 1, len(lines)) if re.match(r"^  [A-Za-z0-9_-]+:\s*$", lines[i])), len(lines))
    block = lines[start:end]
    upload = next(i for i, l in enumerate(block) if "actions/upload-artifact@" in l)
    path = next(i for i in range(upload, len(block)) if block[i].strip() == "path: |")
    indent = len(block[path + 1]) - len(block[path + 1].lstrip())
    patterns = []
    for line in block[path + 1:]:
        if not line.strip() or len(line) - len(line.lstrip()) < indent:
            break
        patterns.append(line.strip())
    return patterns


def search_path(pattern):
    parts = PurePosixPath(pattern.rstrip("/")).parts
    head = []
    for part in parts:
        if GLOB.search(part):
            break
        head.append(part)
    return PurePosixPath(*head) if head else PurePosixPath(".")


def artifact_root(patterns):
    """Racine de l'artifact par rapport à l'espace de travail (plus proche ancêtre commun des chemins de recherche)."""
    paths = [search_path(p).parts for p in patterns]
    if len(paths) == 1:
        return PurePosixPath(*paths[0]) if paths[0] else PurePosixPath(".")
    common = []
    for level in zip(*paths):
        if len(set(level)) != 1:
            break
        common.append(level[0])
    return PurePosixPath(*common) if common else PurePosixPath(".")


def build_package(root, rid, version=VERSION, installer=None):
    """Dépose dans root/Cinedex-<rid> ce que download-artifact y mettrait, et renvoie les noms à envoyer."""
    installer = rid == "osx-arm64" if installer is None else installer
    patterns = [p.replace("${{ matrix.rid }}", rid) for p in declared_paths()]
    base = artifact_root(patterns)
    folder = root / f"Cinedex-{rid}"
    names = []
    for pattern in patterns:
        if pattern.endswith("/"):
            if not installer:
                continue  # dossier releases/ absent sans programme d'installation
            target = folder / PurePosixPath(pattern.rstrip("/")).relative_to(base)
            target.mkdir(parents=True, exist_ok=True)
            feed = {"Assets": [
                {"Version": "0.20.0", "Type": "Full", "FileName": "Cinedex-0.20.0-osx-full.nupkg"},
                {"Version": version, "Type": "Full", "FileName": f"Cinedex-{version}-osx-full.nupkg"},
                {"Version": version, "Type": "Delta", "FileName": f"Cinedex-{version}-osx-delta.nupkg"},
            ]}
            (target / mr.FEED).write_text(json.dumps(feed))
            velopack = [f"Cinedex-{version}-osx-full.nupkg", f"Cinedex-{version}-osx-delta.nupkg",
                        "Cinedex-osx-Setup.pkg", "Cinedex-osx-Portable.zip"]
            for name in velopack + ["Cinedex-0.20.0-osx-full.nupkg"]:
                (target / name).write_bytes(b"v")
            names += [mr.FEED] + velopack
        else:
            relative = PurePosixPath(pattern).relative_to(base)
            name = relative.name.replace("*", version)
            target = folder / relative.parent / name
            target.parent.mkdir(parents=True, exist_ok=True)
            target.write_bytes(b"zip")
            names.append(name)
    return names


def release(*names):
    windows = [f"Cinedex-{VERSION}-win-x64.zip", "releases.win.json"]
    return {"assets": [{"name": n} for n in windows + list(names)]}


class Layout(unittest.TestCase):
    def test_the_archive_is_below_the_root_of_the_artifact(self):
        # Constat de la 0.20.1 : l'artifact garde publish/ et releases/.
        patterns = declared_paths()
        self.assertTrue(any(p.endswith("/") for p in patterns))
        self.assertEqual(artifact_root(patterns), PurePosixPath("."))
        with tempfile.TemporaryDirectory() as tmp:
            build_package(Path(tmp), "osx-arm64")
            self.assertTrue((Path(tmp) / "Cinedex-osx-arm64" / "publish" / f"Cinedex-{VERSION}-osx-arm64.zip").is_file())
            self.assertTrue((Path(tmp) / "Cinedex-osx-arm64" / "releases" / mr.FEED).is_file())

    def test_the_update_step_and_the_archive_condition_match_this_layout(self):
        text = WORKFLOW.read_text(encoding="utf-8")
        self.assertIn("hashFiles('artifacts/Cinedex-osx-arm64/releases/**')", text)
        self.assertIn("--outputDir artifacts/Cinedex-osx-arm64/releases", text)
        self.assertIn("hashFiles('artifacts/Cinedex-osx-*/**/Cinedex-*.zip')", text)


class Present(unittest.TestCase):
    def test_reads_the_artifacts_of_the_run(self):
        listing = {"artifacts": [{"name": "Cinedex-win-x64"}, {"name": "Cinedex-osx-arm64"},
                                 {"name": "Cinedex-osx-x64", "expired": True}]}
        self.assertEqual(mr.present(listing), {"osx-arm64": True, "osx-x64": False})

    def test_none(self):
        self.assertEqual(mr.present({"artifacts": []}), {"osx-arm64": False, "osx-x64": False})


class Check(unittest.TestCase):
    def setUp(self):
        self._dir = tempfile.TemporaryDirectory()
        self.root = Path(self._dir.name) / "artifacts"

    def tearDown(self):
        self._dir.cleanup()

    def run_check(self, assets):
        return mr.check(self.root, assets, VERSION)

    def test_exact_case_of_0_20_1_fails(self):
        # 0.20.1 : arm64 construit, x64 annulé sans machine ; le canal osx est envoyé, mais pas l'archive
        # portable ni son empreinte (étape sautée). Le travail doit échouer.
        names = build_package(self.root, "osx-arm64")
        sent = [n for n in names if not n.startswith(f"Cinedex-{VERSION}-osx-arm64.zip")]
        self.assertEqual(len(names) - len(sent), 2)
        unsent, missing = self.run_check(release(*sent))
        self.assertEqual(unsent, {"osx-arm64": [f"Cinedex-{VERSION}-osx-arm64.zip",
                                                f"Cinedex-{VERSION}-osx-arm64.zip.sha256"]})
        self.assertEqual(missing, ["osx-x64"])

    def test_no_package_announces_both_missing(self):
        unsent, missing = self.run_check(release())
        self.assertEqual(unsent, {})
        self.assertEqual(missing, ["osx-arm64", "osx-x64"])
        self.assertIn("pas de paquet osx-arm64 osx-x64", mr.note(missing))

    def test_arm64_only_sent_announces_only_x64(self):
        names = build_package(self.root, "osx-arm64")
        unsent, missing = self.run_check(release(*names))
        self.assertEqual((unsent, missing), ({}, ["osx-x64"]))
        self.assertIn("pas de paquet osx-x64 dans", mr.note(missing))

    def test_x64_only_sent_announces_only_arm64(self):
        names = build_package(self.root, "osx-x64")
        self.assertEqual(names, [f"Cinedex-{VERSION}-osx-x64.zip", f"Cinedex-{VERSION}-osx-x64.zip.sha256"])
        unsent, missing = self.run_check(release(*names))
        self.assertEqual((unsent, missing), ({}, ["osx-arm64"]))

    def test_both_sent_no_note(self):
        names = build_package(self.root, "osx-arm64") + build_package(self.root, "osx-x64")
        unsent, missing = self.run_check(release(*names))
        self.assertEqual((unsent, missing), ({}, []))
        self.assertEqual(mr.note(missing), "")

    def test_built_but_nothing_sent_fails_instead_of_announcing_absence(self):
        build_package(self.root, "osx-arm64")
        unsent, missing = self.run_check(release())
        self.assertIn("osx-arm64", unsent)
        self.assertNotIn("osx-arm64", missing)

    def test_update_channel_not_sent_fails(self):
        names = build_package(self.root, "osx-arm64")
        sent = [n for n in names if not n.endswith(".nupkg")]
        unsent, _ = self.run_check(release(*sent))
        self.assertEqual(unsent, {"osx-arm64": [f"Cinedex-{VERSION}-osx-delta.nupkg",
                                                f"Cinedex-{VERSION}-osx-full.nupkg"]})

    def test_older_versions_of_the_feed_are_not_required(self):
        names = build_package(self.root, "osx-arm64")
        self.assertNotIn("Cinedex-0.20.0-osx-full.nupkg", names)
        self.assertEqual(self.run_check(release(*names))[0], {})

    def test_x64_archive_not_sent_fails(self):
        names = build_package(self.root, "osx-arm64")
        build_package(self.root, "osx-x64")
        unsent, missing = self.run_check(release(*names))
        self.assertEqual((list(unsent), missing), (["osx-x64"], []))

    def test_a_package_without_its_archive_fails(self):
        # Chemins changés dans package-macos : le paquet arrive sans son archive.
        names = build_package(self.root, "osx-arm64")
        for archive in self.root.rglob("Cinedex-*-osx-arm64.zip*"):
            archive.unlink()
        unsent, _ = self.run_check(release(*names))
        self.assertIn("osx-arm64", unsent)

    def test_files_outside_a_package_folder_fail(self):
        # Disposition qu'un téléchargement par motif produit quand un seul artifact correspond (0.20.0).
        self.root.mkdir(parents=True)
        (self.root / "publish").mkdir()
        (self.root / "releases").mkdir()
        (self.root / f"Cinedex-{VERSION}-osx-arm64.zip").write_bytes(b"zip")
        unsent, _ = self.run_check(release())
        self.assertIn("?", unsent)

    def test_empty_package_folder_counts_as_missing(self):
        (self.root / "Cinedex-osx-x64").mkdir(parents=True)
        self.assertEqual(self.run_check(release())[1], ["osx-arm64", "osx-x64"])


class CommandLine(unittest.TestCase):
    def test_exit_codes_and_output(self):
        import contextlib
        import io
        with tempfile.TemporaryDirectory() as tmp:
            root = Path(tmp) / "artifacts"
            names = build_package(root, "osx-arm64")
            assets = Path(tmp) / "assets.json"
            assets.write_text(json.dumps(release(*names)))
            out = io.StringIO()
            with contextlib.redirect_stdout(out):
                self.assertEqual(mr.main(["x", "check", str(root), str(assets), VERSION]), 0)
            self.assertIn("osx-x64", out.getvalue())
            assets.write_text(json.dumps(release()))
            err = io.StringIO()
            with contextlib.redirect_stdout(io.StringIO()), contextlib.redirect_stderr(err):
                self.assertEqual(mr.main(["x", "check", str(root), str(assets), VERSION]), 1)
            self.assertIn("::error", err.getvalue())


if __name__ == "__main__":
    unittest.main()
