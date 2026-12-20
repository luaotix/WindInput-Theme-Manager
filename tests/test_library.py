from pathlib import Path
import sqlite3
import io
import json
from queue import Queue
from threading import Event
from unittest.mock import patch
import sys
import tempfile
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from manager import Library, serve, latest_release
from examples import MODES
from wind import parse_list, Wind, stage_of, theme_name


class SeriesNames(unittest.TestCase):
    def test_series_and_title(self):
        for label, author, series, title in [
            ("fillyitm·格物·绿狮吞日", "fillyitm", "格物", "绿狮吞日"),
            ("fillyitm·Palette·Gruvbox·交弦", "fillyitm", "Palette", "Gruvbox·交弦"),
            ("fillyitm·游戏·星际·虫族", "fillyitm", "游戏", "星际·虫族"),
            (" Alice · 幻彩 · 甲 · 乙 ", "alice", "幻彩", "甲 · 乙"),
            ("Alice·雨天", " ALICE ", "", "雨天"),
            ("木同古韵·缃叶", "木同的梦想", "木同古韵", "缃叶"),
            ("清风·蓝", "清风输入法", "清风", "蓝"),
            ("山水·烟波", "", "山水", "烟波"),
            ("未分组", "作者", "", "未分组"),
            ("甲·乙·丙", "丁", "", "甲·乙·丙"),
            ("甲·乙·丙·丁", "戊", "", "甲·乙·丙·丁"),
            ("甲··丙", "甲", "", "甲··丙"),
            ("甲·乙·", "甲", "", "甲·乙·"),
            (" ·乙", "", "", " ·乙"),
        ]:
            with self.subTest(label=label):
                self.assertEqual(theme_name(label, author), (series, title))


class MockWind(Wind):
    def __init__(self):
        self.active = "msime"
        self.offline = False
        self.reject = False
        self.writes = []

    def cli(self, *args):
        if self.offline:
            raise OSError("离线")
        if args == ("theme", "list"):
            return "\n".join(("* " if self.active == k else "  ") + k + "  " + source + "  " + label
                             for k, source, label in [("msime", "内置", "微软风格"), ("微软风格", "用户", "微软风格"),
                                                     ("Tokyo Night", "用户", "夜色")])
        assert args[:3] == ("config", "set", "ui.theme.name")
        self.writes.append(args[3])
        if not self.reject:
            self.active = args[3]
        return "已应用"

    def scan(self):
        items, active = self.listing()
        return [dict(id=k, revision="v1") for k in items], active


class Cases(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name).resolve()
        self.wind = MockWind()
        self.lib = self.open()

    def open(self):
        lib = Library(self.root, self.wind)
        self.addCleanup(lib.db.close)
        lib.refresh()
        return lib

    def test_cli(self):
        rows, key = parse_list("  msime 内置 微软风格\n* 微软风格 用户 微软风格\n  Tokyo Night 用户 夜色")
        self.assertEqual(key, "微软风格")
        self.assertEqual(len(rows), 3)
        self.assertIn("Tokyo Night", rows)
        for bad in ("", "  msime 内置 微软风格", "* a 内置 a\n* b 用户 b", "错误"):
            with self.assertRaises(ValueError):
                parse_list(bad)

    def test_switch_and_return(self):
        self.lib.apply("Tokyo Night", "msime")
        again = self.open()
        first = again.snapshot()
        self.assertEqual(first["previous"], "msime")
        self.assertEqual(first["recent"]["Tokyo Night"][1], 1)
        again.apply(first["previous"], first["current"])
        self.assertEqual(self.wind.writes, ["Tokyo Night", "msime"])
        self.assertEqual(again.snapshot()["recent"]["msime"][1], 2)

    def test_external_switch(self):
        self.lib.apply("Tokyo Night", "msime")
        self.wind.active = "微软风格"
        with self.assertRaises(RuntimeError):
            self.lib.apply("msime", "Tokyo Night")
        self.assertEqual(self.wind.writes, ["Tokyo Night"])
        self.assertIsNone(self.lib.refresh()["previous"])

    def test_rejected_switch(self):
        self.wind.reject = True
        with self.assertRaises(RuntimeError):
            self.lib.apply("微软风格", "msime")
        self.assertEqual(self.lib.current, "msime")
        self.assertIsNone(self.lib.snapshot()["previous"])

    def test_batch_members_preserve_order_and_skip_duplicates(self):
        add = lambda **args: self.lib.request("addMembers", args)
        first = add(name=" 动态 ", keys=["msime", "微软风格", "msime"])
        self.assertEqual((first["name"], first["added"]), ("动态", 2))
        gid = first["state"]["groups"][0]["id"]
        self.lib.sort_group(gid, "custom", ["微软风格", "msime"])
        self.wind.offline = True
        result = add(gid=gid, keys=["msime", "Tokyo Night"])
        self.assertEqual(result["added"], 1)
        self.assertEqual(add(gid=gid, keys=["Tokyo Night"])["added"], 0)
        self.assertEqual(self.open().snapshot()["groups"][0]["members"], ["微软风格", "msime", "Tokyo Night"])
        self.assertFalse(self.wind.writes)

    def test_batch_members_validate_whole_selection(self):
        for args in [dict(keys=[], name="空"), dict(keys=["msime", "不存在"], name="无效"),
                     dict(keys=["msime"], gid=999), dict(keys=["msime"], name="  ")]:
            with self.assertRaises(ValueError):
                self.lib.request("addMembers", args)
        self.assertEqual(self.lib.snapshot()["groups"], [])

    def test_organization(self):
        self.lib.edit("favorite", dict(key="msime", on=True))
        self.lib.edit("create", dict(name="写作", key="msime"))
        self.lib.edit("create", dict(name="常用", key="msime"))
        with self.assertRaises(sqlite3.IntegrityError):
            self.lib.edit("rename", dict(name="写作", gid=2))
        self.lib.edit("member", dict(key="微软风格", gid=2, on=True))
        self.lib.edit("remove", dict(gid=1))
        state = self.open().snapshot()
        self.assertEqual(state["favorites"], ["msime"])
        self.assertEqual(len(state["groups"]), 1)
        self.assertCountEqual(state["groups"][0]["members"], ["msime", "微软风格"])
        self.assertFalse(self.wind.writes)

    def test_release_check(self):
        for current, remote, expected in (
            ("0.6.1-preview", "0.6.0", "current"),
            ("0.6.1-preview", "0.6.1", "stable"),
            ("0.6.1", "0.6.1", "current"),
            ("0.6.9", "0.6.10", "new"),
            ("0.6.1-preview", "0.7.0", "new"),
        ):
            reply = json.dumps(dict(tag_name="v"+remote, body=" 更新说明 ")).encode()
            with patch("manager.urlopen", return_value=io.BytesIO(reply)) as get:
                self.assertEqual(latest_release(current), dict(version=remote, state=expected, notes="更新说明"))
                self.assertEqual(get.call_args.args[0].full_url,
                                 "https://api.github.com/repos/luaotix/WindInput-Theme-Manager/releases/latest")
        for info in (dict(tag_name="v1.0.0", draft=True), dict(tag_name="v3.0.0", prerelease=True),
                     dict(tag_name="1.0.0-alpha"), {}):
            with patch("manager.urlopen", return_value=io.BytesIO(json.dumps(info).encode())):
                with self.assertRaises(ValueError):
                    latest_release("0.6.1-preview")

    def test_about_links(self):
        with patch("manager.os.startfile") as launch:
            self.lib.request("aboutLink", {"key": "guide"})
            launch.assert_called_once_with("https://github.com/luaotix/WindInput-Theme-Manager/blob/main/docs/guide.md")
            with self.assertRaises(ValueError):
                self.lib.request("aboutLink", {"key": "https://example.org/"})
        with patch.object(self.lib, "_launch_folder") as folder:
            self.lib.request("aboutLink", {"key": "data"})
            folder.assert_called_once_with(self.root)

    def test_remove_search_term(self):
        for scope in ("themes", "photos", "room"):
            for term in ("雪", "Nord", "海"):
                self.lib.request("searchHistory", dict(scope=scope, term=term))
        def remove(term, scope="themes"):
            return self.lib.request("removeSearchTerm", dict(scope=scope, term=term))
        expected = dict(themes=["海", "雪"], photos=["海", "Nord", "雪"], room=["海", "Nord", "雪"])
        self.assertEqual(remove(" nord "), expected)
        self.assertEqual(remove("Nord"), expected)
        for term in ("", "  ", None):
            with self.assertRaises(ValueError):
                remove(term)
        self.assertEqual(self.open().settings()["searchHistory"], expected)
        remove("海")
        self.assertNotIn("themes", remove("雪"))
        self.assertEqual(remove("Nord", "room")["photos"], expected["photos"])

    def test_search_history(self):
        def record(term, scope="themes"):
            return self.lib.request("searchHistory", dict(scope=scope, term=term))

        self.assertEqual(self.lib.settings()["searchLimit"], 5)
        for term in ("旧", "松", "海", "风", "雪", "Nord", " 松 ", "NORD"):
            record(term)
        self.assertEqual(record("山景", "photos")["themes"], ["NORD", "松", "雪", "风", "海"])
        record("试打", "room")
        opts = dict(creator=False, quantity=5)
        self.lib.configure(dict(opts, searchLimit=2))
        again = self.open().settings()
        self.assertEqual(again["searchLimit"], 2)
        self.assertEqual(again["searchHistory"], dict(themes=["NORD", "松"], photos=["山景"], room=["试打"]))
        self.assertEqual(record("", "photos"), dict(themes=["NORD", "松"], room=["试打"]))
        for invalid in (-1, True, 31, "5"):
            with self.assertRaises(ValueError):
                self.lib.configure(dict(opts, searchLimit=invalid))
        with self.assertRaises(ValueError):
            record("x", "other")
        self.lib.configure(dict(opts, searchLimit=0))
        self.assertEqual(record("关闭后"), {})
        self.lib.configure(dict(opts, searchLimit=5))
        self.assertEqual(self.open().settings()["searchHistory"], {})
        self.assertFalse(self.wind.writes)

    def test_ui_theme(self):
        opts = dict(creator=False, quantity=5)
        self.assertEqual(self.lib.settings()["uiTheme"], "nord")
        self.lib.configure(dict(opts, uiTheme="green"))
        again = self.open()
        self.assertEqual(again.settings()["uiTheme"], "green")
        again.configure(opts)
        for invalid in ("unknown", None, []):
            with self.assertRaises(ValueError):
                again.configure(dict(opts, uiTheme=invalid, quantity=8))
        self.assertEqual(again.settings()["uiTheme"], "green")
        self.assertEqual(again.settings()["quantity"], 5)
        again.configure(dict(opts, uiTheme="nord"))
        self.assertEqual(self.open().settings()["uiTheme"], "nord")
        with again.db:
            again.put("uiTheme", "future")
        self.assertEqual(again.settings()["uiTheme"], "nord")
        self.assertFalse(self.wind.writes)

    def test_main_menu_order(self):
        default = self.lib.settings()["mainDefaults"]
        order = default[::-1]
        self.lib.request("navigation", dict(section="main", order=order))
        self.assertEqual(self.open().settings()["mainOrder"], order)
        for bad in (None, order[:-1], order+["extra"], [order[0]]*len(order)):
            with self.assertRaises(ValueError):
                self.lib.request("navigation", dict(section="main", order=bad))
        self.assertEqual(self.lib.settings()["mainOrder"], order)
        self.lib.configure(dict(creator=False, quantity=5, mainOrder=default))
        self.assertEqual(self.open().settings()["mainOrder"], default)

    def test_navigation_preferences(self):
        defaults = dict(sort="most", order=[], folded=False)
        self.assertEqual(self.lib.settings()["navigation"], dict(authors=defaults, series=defaults))
        authors = dict(sort="manual", order=["a:青", "a:alice", "a:"], folded=False)
        series = dict(sort="oldest", order=["s:冬", "s:夏"], folded=True)
        self.lib.request("navigation", dict(section="authors", **authors))
        self.lib.request("navigation", dict(section="series", **series))
        for change in (dict(section="other"), dict(order=["s:冬"]), dict(order=["a:a", "a:a"]),
                       dict(sort="bad"), dict(folded=1)):
            with self.assertRaises(ValueError):
                self.lib.request("navigation", {**authors, "section":"authors", **change})
        self.assertEqual(self.open().settings()["navigation"], dict(authors=authors, series=series))

    def test_offline(self):
        self.wind.offline = True
        state = self.open().snapshot()
        self.assertEqual(state["items"], [])
        self.assertIsNone(self.lib.get("catalog"))
        self.assertIsNone(state["current"])
        with self.assertRaises(OSError):
            self.lib.apply("微软风格", "msime")
        self.assertFalse(self.wind.writes)

    def test_trial_chain_does_not_change_daily_history(self):
        prior = self.lib.apply("Tokyo Night", "msime")
        self.lib.try_theme("微软风格", "Tokyo Night")
        state = self.lib.try_theme("msime", "微软风格")
        self.assertEqual(state["trial"]["original"], "Tokyo Night")
        self.assertIsNone(state["previous"])
        self.lib.refresh()
        with self.assertRaises(ValueError):
            self.lib.apply("微软风格", "msime")
        restored = self.lib.request("finish", {})
        self.assertEqual(restored["current"], "Tokyo Night")
        self.assertEqual(restored["previous"], prior["previous"])
        self.assertEqual(restored["recent"], prior["recent"])
        self.assertIsNone(restored["trial"])

    def test_trial_external_change_is_respected(self):
        self.lib.try_theme("Tokyo Night", "msime")
        self.wind.active = "微软风格"
        self.lib.finish_trial()
        self.assertEqual(self.wind.active, "微软风格")
        self.assertEqual(self.wind.writes, ["Tokyo Night"])
        self.assertIsNone(self.lib.trial)
        self.assertTrue(self.lib.snapshot()["notice"])

    def test_trial_external_change_during_refresh(self):
        self.lib.try_theme("Tokyo Night", "msime")
        self.wind.active = "微软风格"
        self.assertIsNone(self.lib.refresh()["trial"])
        self.lib.request("shutdown", {})
        self.assertEqual(self.wind.active, "微软风格")

    def test_trial_offline_recovery(self):
        self.lib.try_theme("Tokyo Night", "msime")
        self.wind.offline = True
        with self.assertRaises(OSError):
            self.lib.finish_trial()
        self.assertTrue(self.lib.get("trial"))
        self.wind.offline = False
        again = self.open()
        self.assertEqual(again.trial["original"], "msime")
        again.finish_trial()
        self.assertEqual(self.wind.active, "msime")
        self.assertIsNone(again.get("trial"))

    def test_trial_failed_target_keeps_original(self):
        self.lib.try_theme("Tokyo Night", "msime")
        self.wind.reject = True
        with self.assertRaises(RuntimeError):
            self.lib.try_theme("微软风格", "Tokyo Night")
        self.assertEqual(self.lib.trial["active"], "Tokyo Night")
        self.wind.reject = False
        self.lib.finish_trial()
        self.assertEqual(self.wind.active, "msime")

    def test_trial_eof(self):
        self.lib.try_theme("Tokyo Night", "msime")
        with patch("sys.stdin", io.StringIO("")):
            serve(self.lib)
        self.assertEqual(self.wind.active, "msime")
        self.assertIsNone(self.lib.get("trial"))

    def test_preview_write_boundary(self):
        preview = Library(self.root, self.wind, preview=True)
        self.addCleanup(preview.db.close)
        preview.refresh()
        self.assertTrue(preview.settings()["preview"])
        for op in ("apply","trial","inspect","import"):
            with self.assertRaisesRegex(ValueError, "WTM"):
                preview.request(op,dict(key="Tokyo Night",expected="msime"))
        self.assertFalse(self.wind.writes)

    def test_stage(self):
        for version, stage in [("1.0.0", "first"),("1.0.1", "release"),("0.7.29", "draft"),
                               ("0.99.3","candidate"),("1.1","release"),("2.0.0","release"),("","unknown")]:
            self.assertEqual(stage_of(True, version), stage)
        self.assertEqual(stage_of(False, "1.0.0"), "other")
        self.assertEqual(stage_of(False, "1.0.0", True), "builtin")

    def test_view_remembered(self):
        self.assertEqual(self.lib.snapshot()["view"], "compact")
        self.lib.request("view", {"value":"list"})
        self.assertEqual(self.open().snapshot()["view"], "list")
        with self.assertRaises(ValueError):
            self.lib.request("view", {"value":"other"})

    def test_project_in_onecommander(self):
        path = self.root / "themes" / "Tokyo Night·断层"
        path.mkdir(parents=True)
        self.lib.creator = True
        self.lib.project = self.root
        with self.lib.db:
            self.lib.put("workspace", str(self.root))
        app = self.root / "OneCommander.exe"
        index = {"Tokyo Night": {"path": path.relative_to(self.root).as_posix()}}
        self.lib.items["Tokyo Night"]["project"]=index["Tokyo Night"]
        with patch("manager.ONE_COMMANDER",app), patch("manager.subprocess.Popen") as start, patch("manager.os.startfile",create=True) as system:
            self.lib.request("project", dict(key="Tokyo Night"))
            system.assert_called_once_with(path.resolve())
            start.assert_not_called()
            app.touch()
            self.assertTrue(self.lib.request("project", dict(key="Tokyo Night")))
            self.assertEqual(start.call_args.args[0], [str(app), "-o", str(path.resolve()), "-newtab"])
            self.assertEqual(start.call_args.kwargs["cwd"], app.parent)
            other = self.root / "another.exe"
            other.touch()
            with self.lib.db:
                self.lib.put("opener",str(other))
            self.lib.request("project",dict(key="Tokyo Night"))
            self.assertEqual(start.call_args.args[0],[str(other),str(path.resolve())])
            index["Tokyo Night"]["path"] = "."
            with self.assertRaises(ValueError):
                self.lib.request("project", dict(key="Tokyo Night"))
            self.assertEqual(start.call_count,2)

    def test_shortcut_preferences(self):
        defaults = dict(search="Ctrl+F", refresh="F5", rename="F2", room="Ctrl+T", settings="Ctrl+,")
        self.assertEqual(self.lib.settings()["shortcuts"], defaults)
        opts = dict(creator=False, quantity=5)
        keys = dict(defaults, search="Ctrl+K", refresh="Ctrl+Shift+R", rename="", room="F8")
        self.lib.configure(dict(opts, shortcuts=keys))
        again = self.open()
        self.assertEqual(again.settings()["shortcuts"], keys)
        for invalid in [dict(keys, search="F8"), dict(keys, search="Ctrl+C"), dict(keys, search="Shift"),
                        dict(keys, room="Alt+F4"), dict(keys, room=None), {}, []]:
            with self.assertRaises(ValueError):
                again.configure(dict(opts, shortcuts=invalid, quantity=8))
        again.configure(opts)
        self.assertEqual(again.settings()["shortcuts"], keys)
        self.assertEqual(again.settings()["shortcutDefaults"], defaults)
        again.configure(dict(opts, shortcuts=defaults))
        self.assertEqual(self.open().settings()["shortcuts"], defaults)

    def test_narrow_sidebar(self):
        for width in (88, 100, 112, 130, 155, 156, 360, 0):
            prefs = dict(width=width, collapsed=width==130)
            self.lib.request("sidebar", prefs)
            self.assertEqual(self.open().settings()["sidebar"], prefs)
            self.assertEqual(self.lib.get("sidebar")["width"], max(width, 156) if width else 0)
        for bad in (60, 87, 361, 112.5, False):
            with self.assertRaises(ValueError):
                self.lib.request("sidebar", dict(width=bad, collapsed=False))

    def test_pane_width_independent_of_sidebar(self):
        self.assertEqual(self.lib.settings()["paneWidth"], 0)
        self.lib.request("sidebar", dict(width=88, collapsed=False))
        for width in (264, 420, 760):
            self.lib.request("paneWidth", dict(width=width))
            prefs = self.open().settings()
            self.assertEqual(prefs["paneWidth"], width)
            self.assertEqual(prefs["sidebar"], dict(width=88, collapsed=False))
        self.lib.request("sidebar", dict(width=0, collapsed=True))
        for bad in (263, 761, 264.5, True, None, "300"):
            with self.assertRaises(ValueError):
                self.lib.request("paneWidth", dict(width=bad))
        self.assertEqual(self.open().settings()["paneWidth"], 760)
        self.lib.request("paneWidth", dict(width=0))
        self.assertEqual(self.open().settings()["paneWidth"], 0)
        self.assertFalse(self.wind.writes)

    def test_sidebar_and_font_preferences(self):
        with patch("typography.inventory",return_value={"Variable":[dict(tag="wght",min=100,max=700)]}):
            font=dict(ui="Variable",size=16,axes={"wght":550},candidate="Variable",points=30,weight=600)
            self.lib.configure(dict(creator=False,quantity=6,font=font,author="a",opener=""))
            self.lib.request("sidebar",dict(width=224,collapsed=True))
            again=self.open()
            self.assertEqual(again.settings()["font"],font)
            self.assertEqual(again.settings()["sidebar"],dict(width=224,collapsed=True))
            self.assertEqual(again.settings()["author"],"a")
            with self.assertRaises(ValueError):
                again.configure(dict(creator=False,quantity=7,font=dict(font,axes={"wght":999})))
            self.assertEqual(again.settings()["quantity"],6)

    def test_explicit_use(self):
        lib=Library(self.root,self.wind,preview=True)
        self.addCleanup(lib.db.close)
        lib.refresh()
        lib.request("apply",dict(key="Tokyo Night",expected="msime",intent="pane"))
        self.assertEqual(self.wind.writes,["Tokyo Night"])

    def test_examples_render_again_without_image_files(self):
        queue = Queue()
        examples = self.lib.examples
        item = dict(id="jade", revision="42", builtin=True)
        args = dict(layout="horizontal", style="dark", revision=item["revision"], text="不应发给渲染端")
        with patch("examples.PreviewSession") as start:
            session = start.return_value
            session.render.side_effect = lambda job, mode: mode
            try:
                for request in (1, 2):
                    examples.submit(request, item, args, queue.put)
                    for i, mode in enumerate(MODES):
                        self.assertEqual(queue.get(timeout=2), dict(id=request, index=i, frame=mode))
                    self.assertEqual(queue.get(timeout=2), dict(id=request, data=True))
                self.assertEqual(session.render.call_count, 6)
                self.assertNotIn("text", session.render.call_args.args[0])
                self.assertEqual(list(self.root.rglob("*.png")), [])
                self.assertFalse((self.root / "Examples").exists())
            finally:
                examples.close()
            session.close.assert_called_once()

    def test_examples_skip_obsolete_requests(self):
        queue, busy, resume = Queue(), Event(), Event()
        def draw(job, mode):
            busy.set()
            self.assertTrue(resume.wait(2))
            return mode
        examples = self.lib.examples
        item = dict(id="default", revision="1", builtin=True)
        args = dict(layout="vertical", style="dark", revision="1")
        with patch("examples.PreviewSession") as start:
            session = start.return_value
            session.render.side_effect = draw
            try:
                examples.submit(1, item, args, queue.put)
                self.assertTrue(busy.wait(2))
                examples.submit(2, item, args, queue.put)
                examples.submit(3, item, args, queue.put)
                resume.set()
                self.assertEqual(queue.get(timeout=2), dict(id=1, data=False))
                self.assertEqual(queue.get(timeout=2), dict(id=2, data=False))
                self.assertEqual([queue.get(timeout=2)["frame"] for _ in MODES], list(MODES))
                self.assertEqual(queue.get(timeout=2), dict(id=3, data=True))
                self.assertEqual(session.render.call_count, 4)
            finally:
                resume.set()
                examples.close()

    def test_examples_validate_and_retry(self):
        queue = Queue()
        item = dict(id="default", revision="1", builtin=True)
        args = dict(layout="horizontal", style="light", revision="1")
        examples = self.lib.examples
        for bad in [dict(layout="x"), dict(style="x"), dict(revision="0")]:
            with self.assertRaises(ValueError):
                examples.submit(1, item, {**args, **bad}, queue.put)
        with patch("examples.PreviewSession") as start:
            session = start.return_value
            session.render.side_effect = [RuntimeError("隔离桌面占用"), *MODES]
            try:
                examples.submit(1, item, args, queue.put)
                self.assertIn("占用", queue.get(timeout=2)["error"])
                examples.submit(2, item, args, queue.put)
                self.assertEqual([queue.get(timeout=2)["frame"] for _ in MODES], list(MODES))
                self.assertEqual(queue.get(timeout=2), dict(id=2, data=True))
                self.assertEqual(start.call_count, 2)
            finally:
                examples.close()

    def test_examples_do_not_duplicate_the_top_mode(self):
        queue = Queue()
        item = dict(id="default", revision="1", builtin=True)
        args = dict(layout="horizontal", style="light", revision="1")
        examples = self.lib.examples
        with patch("examples.PreviewSession") as start:
            start.return_value.render.side_effect = ["top", "inline", "top"]
            try:
                examples.submit(1, item, args, queue.put)
                self.assertEqual([queue.get(timeout=2)["frame"] for _ in range(2)], ["top", "inline"])
                self.assertIn("应用内", queue.get(timeout=2)["error"])
            finally:
                examples.close()


if __name__ == "__main__":
    unittest.main()
