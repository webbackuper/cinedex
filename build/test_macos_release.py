#!/usr/bin/env python3
"""Tests hors ligne de build/macos-release.py :  python3 -m unittest build/test_macos_release.py"""

import importlib.util
import json
import tempfile
import unittest
from pathlib import Path

spec = importlib.util.spec_from_file_location("macos_release", Path(__file__).with_name("macos-release.py"))
mr = importlib.util.module_from_spec(spec)
spec.loader.exec_module(mr)

VERSION = "0.20.1"


def arm64(root):
    """Paquet osx-arm64 tel que package-macos le dépose : archive portable et canal de mise à jour."""
    folder = root / "Cinedex-osx-arm64"
    (folder / "releases").mkdir(parents=True)
    (folder / f"Cinedex-{VERSION}-osx-arm64.zip").write_bytes(b"zip")
    (folder / f"Cinedex-{VERSION}-osx-arm64.zip.sha256").write_text("x")
    feed = {"Assets": [
        {"Version": "0.20.0", "Type": "Full", "FileName": "Cinedex-0.20.0-osx-full.nupkg"},
        {"Version": VERSION, "Type": "Full", "FileName": f"Cinedex-{VERSION}-osx-full.nupkg"},
        {"Version": VERSION, "Type": "Delta", "FileName": f"Cinedex-{VERSION}-osx-delta.nupkg"},
    ]}
    (folder / "releases" / "releases.osx.json").write_text(json.dumps(feed))
    return [f"Cinedex-{VERSION}-osx-arm64.zip", f"Cinedex-{VERSION}-osx-arm64.zip.sha256", "releases.osx.json",
            f"Cinedex-{VERSION}-osx-full.nupkg", f"Cinedex-{VERSION}-osx-delta.nupkg"]


def x64(root):
    folder = root / "Cinedex-osx-x64"
    folder.mkdir(parents=True)
    (folder / f"Cinedex-{VERSION}-osx-x64.zip").write_bytes(b"zip")
    (folder / f"Cinedex-{VERSION}-osx-x64.zip.sha256").write_text("x")
    return [f"Cinedex-{VERSION}-osx-x64.zip", f"Cinedex-{VERSION}-osx-x64.zip.sha256"]


def release(*names):
    windows = [f"Cinedex-{VERSION}-win-x64.zip", "releases.win.json"]
    return {"assets": [{"name": n} for n in windows + list(names)]}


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

    def test_no_package_announces_both_missing(self):
        unsent, missing = self.run_check(release())
        self.assertEqual(unsent, {})
        self.assertEqual(missing, ["osx-arm64", "osx-x64"])
        self.assertIn("pas de paquet osx-arm64 osx-x64", mr.note(missing))

    def test_arm64_only_sent_announces_only_x64(self):
        # Le cas de la 0.20.0 : arm64 construit, x64 annulé sans machine.
        files = arm64(self.root)
        unsent, missing = self.run_check(release(*files))
        self.assertEqual(unsent, {})
        self.assertEqual(missing, ["osx-x64"])
        self.assertIn("pas de paquet osx-x64 dans", mr.note(missing))

    def test_x64_only_sent_announces_only_arm64(self):
        files = x64(self.root)
        unsent, missing = self.run_check(release(*files))
        self.assertEqual((unsent, missing), ({}, ["osx-arm64"]))

    def test_both_sent_no_note(self):
        files = arm64(self.root) + x64(self.root)
        unsent, missing = self.run_check(release(*files))
        self.assertEqual((unsent, missing), ({}, []))
        self.assertEqual(mr.note(missing), "")

    def test_built_but_not_sent_fails_instead_of_announcing_absence(self):
        # Le défaut de la 0.20.0 : paquet construit, étapes d'envoi sautées, release sans fichier macOS.
        arm64(self.root)
        unsent, missing = self.run_check(release())
        self.assertIn("osx-arm64", unsent)
        self.assertNotIn("osx-arm64", missing)
        self.assertIn(f"Cinedex-{VERSION}-osx-arm64.zip", unsent["osx-arm64"])

    def test_update_channel_not_sent_fails(self):
        files = arm64(self.root)
        sent = [f for f in files if not f.endswith(".nupkg")]
        unsent, _ = self.run_check(release(*sent))
        self.assertEqual(unsent, {"osx-arm64": [f"Cinedex-{VERSION}-osx-delta.nupkg",
                                                f"Cinedex-{VERSION}-osx-full.nupkg"]})

    def test_older_versions_of_the_feed_are_not_required(self):
        files = arm64(self.root)
        self.assertNotIn("Cinedex-0.20.0-osx-full.nupkg", files)
        self.assertEqual(self.run_check(release(*files))[0], {})

    def test_one_of_two_sent_fails(self):
        files = arm64(self.root)
        x64(self.root)
        unsent, missing = self.run_check(release(*files))
        self.assertEqual((list(unsent), missing), (["osx-x64"], []))

    def test_files_outside_a_package_folder_fail(self):
        # Disposition qu'un téléchargement par motif produit quand un seul artifact correspond.
        self.root.mkdir(parents=True)
        (self.root / f"Cinedex-{VERSION}-osx-arm64.zip").write_bytes(b"zip")
        (self.root / "releases").mkdir()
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
            files = arm64(root)
            assets = Path(tmp) / "assets.json"
            assets.write_text(json.dumps(release(*files)))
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
