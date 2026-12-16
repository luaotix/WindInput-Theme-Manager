"""使用独立的临时目录检查跨版本数据访问和兼容保护。"""
from contextlib import closing
import json
from pathlib import Path
import sqlite3
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import wtm_data as data
from manager import Library


class DataTests(unittest.TestCase):
    def setUp(self):
        temp = tempfile.TemporaryDirectory()
        self.addCleanup(temp.cleanup)
        self.root = Path(temp.name).resolve()
        self.app = self.root / "app"
        self.app.mkdir()
        self.local = self.root / "WTM"
        self.local.mkdir()
        self.locator = self.local / "data-location.json"
        self.profile = self.root / "个人资料"
        self.file = self.profile / data.DATABASE

    def point(self):
        self.locator.write_text(json.dumps({"directory": str(self.profile)}), "utf8")

    def test_locator_shared_and_isolated(self):
        self.assertEqual(data.locate(self.app, self.local), (self.local / "Data", False))
        data.open_library(self.profile).close()
        self.point()
        for app in (self.app, self.root / "other-version"):
            self.assertEqual(data.locate(app, self.local), (self.profile, True))
        (self.app / "portable.flag").touch()
        self.assertEqual(data.locate(self.app, self.local), (self.app / "Data", False))
        test = self.root / "test"
        self.assertEqual(data.locate(self.app, self.local, str(test)), (test, False))

    def test_missing_invalid_or_removed_target(self):
        for text in ("bad", "{}", '{"directory":"relative"}'):
            self.locator.write_text(text, "utf8")
            with self.assertRaises(RuntimeError):
                data.locate(self.app, self.local)
        self.point()
        with self.assertRaises(RuntimeError):
            data.locate(self.app, self.local)
        self.profile.mkdir()
        with patch.object(data, "PROFILE", self.profile), patch.object(data, "EXISTING", True):
            with self.assertRaises(sqlite3.OperationalError):
                data.open_library(self.profile)
        self.assertFalse(self.file.exists())
        self.assertFalse((self.local / "Data").exists())

    def test_legacy_backup_once_and_forward_guard(self):
        with closing(data.open_library(self.profile)) as db, db:
            db.execute("INSERT INTO favorites VALUES ('example')")
            db.execute("PRAGMA user_version=0")
        for _ in range(2):
            with closing(data.open_library(self.profile)) as db:
                self.assertEqual(db.execute("PRAGMA user_version").fetchone(), (1,))
        copy, = (self.profile / "Backups").glob("*.sqlite3")
        with closing(sqlite3.connect(copy)) as db:
            self.assertEqual(db.execute("PRAGMA user_version").fetchone(), (0,))
            self.assertEqual(db.execute("SELECT * FROM favorites").fetchall(), [("example",)])
        with closing(sqlite3.connect(self.file)) as db:
            db.execute("PRAGMA user_version=99")
        before = self.file.read_bytes()
        with self.assertRaisesRegex(RuntimeError, "99"):
            data.open_library(self.profile)
        self.assertEqual(self.file.read_bytes(), before)

    def test_trial_not_counted_by_preview(self):
        class Client:
            def scan(self):
                return [dict(id="temp")], "temp"
        with closing(data.open_library(self.profile)) as db, db:
            db.execute("INSERT INTO prefs VALUES ('trial', ?)", (json.dumps({"active":"temp"}),))
        preview = Library(self.profile, Client(), preview=True)
        with closing(preview.db):
            self.assertEqual(preview.refresh()["recent"], {})
            self.assertEqual(preview.get("trial"), {"active":"temp"})
            self.assertEqual(preview.settings()["dataDir"], str(self.profile))


if __name__ == "__main__":
    unittest.main()
