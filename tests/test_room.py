import io
from pathlib import Path
import sys
import tempfile
import unittest
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from manager import Library, serve
from trial_room import JOURNAL, KEYS
from wind import Wind


class FakeWind:
    def __init__(self):
        self.values = {"theme": "day", "style": "light", "preedit": "candidate_top",
                       "layout": "horizontal", "count": 5, "extended": 8, "size": 28.5}
        self.themes = {"day", "night", "new"}
        self.writes = []
        self.offline = self.partial = self.ignore = False

    def scan(self):
        return [dict(id=t) for t in self.themes], self.values["theme"]

    def installed_info(self, key):
        return key in self.themes

    def room_rpc(self, method, params):
        if self.offline:
            raise OSError("离线")
        names = {v: k for k, v in KEYS.items()}
        if method == "config.getItem":
            key = params["key"]
            return dict(key=key, value=self.values[names[key]])
        assert method == "config.setItems"
        self.writes.append(params["items"])
        for item in params["items"]:
            if not self.ignore:
                self.values[names[item["key"]]] = item["value"]
            if self.partial:
                self.partial = False
                raise TimeoutError("部分写入")
        return dict(applied=len(params["items"]), skipped=[], needsRestart=False)


class RoomTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.wind = FakeWind()
        self.original = self.wind.values.copy()
        self.lib = self.connect()
        self.lib.refresh()
        self.lib.request("roomOpen", {})

    def connect(self):
        lib = Library(self.root, self.wind, preview=True)
        self.addCleanup(lib.db.close)
        return lib

    def change(self, **values):
        for k, v in values.items():
            self.lib.request("roomUpdate", dict(field=k, value=v))

    def test_empty_and_legacy(self):
        self.lib.request("roomExit", {})
        self.assertFalse(self.wind.writes)
        with self.lib.db:
            self.lib.put("trial", {"original": "day"})
        with self.assertRaises(ValueError):
            self.lib.request("roomOpen", {})

    def test_pause_resume_reset_and_history(self):
        history = self.lib.snapshot()["recent"]
        self.change(theme="night", style="dark", layout="vertical", preedit="candidate_inline",
                    count=9, size=32)
        desired = self.wind.values.copy()
        self.assertEqual(desired["extended"], 9)
        self.lib.request("roomFocus", dict(active=False))
        self.assertEqual(self.wind.values, self.original)
        self.change(count=3)
        self.assertEqual(self.wind.values, self.original)
        self.lib.request("roomFocus", dict(active=True))
        self.assertEqual(self.wind.values, desired)
        self.lib.request("roomReset", {})
        self.assertEqual(self.wind.values, self.original)
        self.change(theme="new")
        self.lib.request("roomExit", {})
        self.assertEqual(self.wind.values, self.original)
        self.assertEqual(self.lib.refresh()["recent"], history)
        self.assertIsNone(self.lib.get(JOURNAL))

    def test_external_while_active(self):
        self.change(theme="night", count=9, style="dark")
        self.wind.values.update(theme="new", size=31)
        self.assertIn("外部", self.lib.request("roomExit", {}))
        self.assertEqual(self.wind.values, dict(self.original, theme="new", size=31))

    def test_external_while_paused(self):
        self.change(layout="vertical")
        self.lib.request("roomFocus", dict(active=False))
        self.wind.values["count"] = 7
        with self.assertRaisesRegex(RuntimeError, "外部"):
            self.lib.request("roomFocus", dict(active=True))
        self.lib.request("shutdown", {})
        self.assertEqual(self.wind.values, dict(self.original, count=7))

    def test_partial_write(self):
        self.change(theme="night", count=9)
        self.wind.partial = True
        with self.assertRaisesRegex(RuntimeError, "部分写入"):
            self.change(count=4)
        self.assertEqual(self.wind.values, self.original)
        self.assertIsNone(self.lib.get(JOURNAL))

    def test_crash_after_partial_write(self):
        self.change(theme="night")
        self.lib.room.save(self.wind.values, dict(self.wind.values, count=9, extended=9))
        self.wind.values["count"] = 9
        self.lib.db.close()
        again = self.connect()
        self.wind.offline = True
        self.assertIn("尚未恢复", again.refresh()["error"])
        self.assertTrue(again.get(JOURNAL))
        with self.assertRaises(ValueError):
            again.request("roomOpen", {})
        self.wind.offline = False
        self.assertEqual(again.refresh()["current"], "day")
        self.assertEqual(self.wind.values, self.original)
        self.assertIsNone(again.get(JOURNAL))

    def test_unverified_restore(self):
        self.change(preedit="app_inline")
        self.wind.ignore = True
        with self.assertRaises(RuntimeError):
            self.lib.request("shutdown", {})
        self.assertTrue(self.lib.get(JOURNAL))
        self.wind.ignore = False
        self.lib.request("shutdown", {})
        self.assertEqual(self.wind.values, self.original)

    def test_late_write_blocks_early_verification(self):
        class Pending:
            def is_alive(self):
                return True

        wind = Wind.__new__(Wind)
        wind._track_room_write(Pending())
        with self.assertRaisesRegex(RuntimeError, "仍在处理"):
            wind.room_rpc("config.getItem", dict(key=KEYS["theme"]))

    def test_removed_theme_does_not_block_other_settings(self):
        self.change(theme="night", style="dark", count=10)
        self.wind.themes.remove("day")
        with self.assertRaises(RuntimeError):
            self.lib.request("roomExit", {})
        self.assertEqual(self.wind.values, dict(self.original, theme="night"))
        self.wind.themes.add("day")
        self.lib.request("roomExit", {})
        self.assertEqual(self.wind.values, self.original)

    def test_eof(self):
        self.change(theme="night", size=0)
        with patch("sys.stdin", io.StringIO("")):
            serve(self.lib)
        self.assertEqual(self.wind.values, self.original)
        self.assertIsNone(self.lib.get(JOURNAL))

    def test_allowlist_and_exclusive_use(self):
        with self.assertRaises(ValueError):
            self.lib.request("apply", dict(key="night", intent="pane", expected="day"))
        with self.assertRaises(RuntimeError):
            self.change(other="value")
        self.assertFalse(self.wind.writes)
