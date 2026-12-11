#!/usr/bin/env python3
# SPDX-License-Identifier: GPL-3.0-or-later
"""Offline release-policy tests; no network or real GitHub commands."""

import argparse
import importlib.util
import json
import pathlib
import subprocess
import tempfile
import unittest
from unittest.mock import patch

spec = importlib.util.spec_from_file_location("publisher", pathlib.Path(__file__).with_name("publish-github-release.py"))
publisher = importlib.util.module_from_spec(spec)
spec.loader.exec_module(publisher)

SHA = "1" * 40
TAG = "unified-" + SHA[:7]
NAMES = ["GMPDT-win-x64.zip", "GMPDT-linux-x64.tar.gz", "GMPDT-source.zip", "GMPDT-setup-win-x64.exe",
         "GMPDT-win-x64-with-runtime.zip", "GMPDT-linux-x64-with-runtime.tar.gz"]


class SingleReleaseTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory()
        self.addCleanup(self.temp.cleanup)
        d = pathlib.Path(self.temp.name)
        folders = [d / n for n in ("win", "linux", "win-offline", "linux-offline")]
        for f in folders:
            f.mkdir()
        w, l, wo, lo = folders
        for folder, name in zip([w, l, w, wo, wo, lo], NAMES):
            (folder / name).write_text(name, encoding="ascii")
        self.args = argparse.Namespace(repo="owner/repo", commit=SHA, version="2.1.2", trigger_tag=None,
                                       win_dir=w, linux_dir=l, win_offline_dir=wo, linux_offline_dir=lo)
        (w / "GMPDT-win-x64-SHA256SUMS.txt").write_text("fixture", encoding="ascii")
        (l / "GMPDT-linux-x64-SHA256SUMS.txt").write_text("fixture", encoding="ascii")
        self.commands = []
        self.tag_sha = None
        self.draft = None
        self.fail_upload = False
        self.uploaded = {}

    def fake(self, cmd, check=True):
        self.commands.append(cmd)
        status, out, err = 0, "", ""
        match cmd[:3]:
            case ["gh", "api", "--method"]:
                self.assertEqual(cmd[3], "POST")
                self.assertIn(f"ref=refs/tags/{TAG}", cmd)
                self.assertIn(f"sha={SHA}", cmd)
                self.tag_sha = SHA
            case ["gh", "api", url]:
                self.assertTrue(url.endswith("/tags/" + TAG))
                if self.tag_sha is None:
                    status, err = 1, "HTTP 404"
                else:
                    out = json.dumps({"object": {"sha": self.tag_sha, "type": "commit"}})
            case ["gh", "release", "view"]:
                if self.draft is None:
                    status, err = 1, "release not found"
                else:
                    out = json.dumps({"isDraft": self.draft})
            case ["gh", "release", "create"]:
                self.assertIn("--draft", cmd)
                self.assertIn("--verify-tag", cmd)
                self.assertEqual(cmd[3], TAG)
                self.draft = True
            case ["gh", "release", "upload"]:
                self.assertTrue(self.draft)
                self.assertEqual(cmd[3], TAG)
                if self.fail_upload:
                    raise SystemExit("fixture upload failed")
                f = pathlib.Path(cmd[6])
                self.uploaded[f.name] = f.read_bytes()
            case ["gh", "release", "edit"]:
                self.assertEqual(cmd[3], TAG)
                self.assertIn("--draft=false", cmd)
                self.assertIn("--latest", cmd)
                self.assertIn("GMPDT 2.1.2", cmd)
                notes = pathlib.Path(cmd[cmd.index("--notes-file") + 1]).read_text(encoding="utf-8")
                self.assertIn("## GMPDT 2.1.2", notes)
                self.assertIn(SHA, notes)
                self.draft = False
            case _:
                self.assertTrue(cmd[1].endswith("validate-updater-package.py"))
                self.assertIn(TAG, cmd)
                self.assertIn("--checksums", cmd)
        if check and status:
            raise SystemExit(err)
        return subprocess.CompletedProcess(cmd, status, out, err)

    def test_one_latest_release_and_all_downloads(self):
        with patch.object(publisher, "run", self.fake):
            publisher.publish(self.args)
        self.assertEqual(1, sum(c[:3] == ["gh", "release", "create"] for c in self.commands))
        self.assertEqual(1, sum(c[:3] == ["gh", "release", "edit"] for c in self.commands))
        self.assertTrue(self.commands[0][1].endswith("validate-updater-package.py"))
        self.assertTrue(self.commands[1][1].endswith("validate-updater-package.py"))
        self.assertEqual(set(NAMES + ["SHA256SUMS.txt"]), set(self.uploaded))
        sums = self.uploaded["SHA256SUMS.txt"].decode("ascii").splitlines()
        self.assertEqual(set(NAMES), {line.split("  ")[1] for line in sums})
        for line in sums:
            digest, name = line.split("  ")
            self.assertEqual(publisher.hashlib.sha256(self.uploaded[name]).hexdigest(), digest)

    def test_upload_failure_never_publishes_the_draft(self):
        self.fail_upload = True
        with patch.object(publisher, "run", self.fake), self.assertRaisesRegex(SystemExit, "fixture upload failed"):
            publisher.publish(self.args)
        self.assertTrue(self.draft)
        self.assertFalse(any(c[:3] == ["gh", "release", "edit"] for c in self.commands))

    def test_retry_resumes_the_one_existing_draft(self):
        self.tag_sha, self.draft = SHA, True
        with patch.object(publisher, "run", self.fake):
            publisher.publish(self.args)
        self.assertFalse(any(c[:3] == ["gh", "release", "create"] for c in self.commands))
        self.assertEqual(1, sum(c[:3] == ["gh", "release", "edit"] for c in self.commands))

    def test_existing_public_release_is_preserved(self):
        self.tag_sha, self.draft = SHA, False
        with patch.object(publisher, "run", self.fake), self.assertRaisesRegex(SystemExit, "already public"):
            publisher.publish(self.args)
        self.assertFalse(self.uploaded)

    def test_wrong_tag_commit_refused_before_release_write(self):
        self.tag_sha = "2" * 40
        with patch.object(publisher, "run", self.fake), self.assertRaisesRegex(SystemExit, "refusing to move"):
            publisher.publish(self.args)
        self.assertFalse(any(c[:2] == ["gh", "release"] for c in self.commands))

    def test_missing_download_never_calls_github(self):
        (self.args.win_offline_dir / "GMPDT-setup-win-x64.exe").unlink()
        with patch.object(publisher, "run", self.fake), self.assertRaisesRegex(SystemExit, "inputs missing"):
            publisher.publish(self.args)
        self.assertEqual([], self.commands)

    def test_semver_trigger_cannot_create_a_second_release(self):
        self.args.trigger_tag = "v2.1.2"
        with patch.object(publisher, "run", self.fake), self.assertRaisesRegex(SystemExit, "must match"):
            publisher.publish(self.args)
        self.assertEqual([], self.commands)


if __name__ == "__main__":
    unittest.main()
