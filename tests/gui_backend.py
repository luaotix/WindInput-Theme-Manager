from pathlib import Path
import json
from zipfile import ZipFile
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from manager import Library, Wind, serve


class ReadOnly(Wind):
    room_values = None

    def room_rpc(self, method, params):
        if self.room_values is None:
            self.room_values = {"ui.theme.name": self.listing()[1], "ui.theme.style": "system",
                                "ui.candidate.layout": "horizontal", "ui.candidate.preedit_display": "app_inline",
                                "ui.candidate.per_page": 5, "ui.candidate.per_page_extended": 0,
                                "ui.candidate.font_size": 0}
        if method == "config.getItem":
            return dict(key=params["key"], value=self.room_values[params["key"]])
        assert method == "config.setItems"
        for item in params["items"]:
            self.room_values[item["key"]] = item["value"]
        return dict(applied=len(params["items"]), skipped=[], needsRestart=False)

    def phrase(self, method, params):
        if method != "phrase.listUser":
            raise RuntimeError("界面测试禁止写入用户短语")
        return {"items": [], "total": 0}

    def remove_theme(self, key):
        raise RuntimeError("界面测试禁止卸载")

    def cli(self, *args):
        if args != ("theme", "list"):
            raise RuntimeError("界面测试禁止日用写操作")
        return super().cli(*args)


with tempfile.TemporaryDirectory() as folder:
    library = Library(Path(folder), ReadOnly(), preview=True)
    try:
        # Window tests use synthetic packages and only inspect the confirmation dialog.
        rows, _ = library.wind.listing()
        sample = next((k for k,v in rows.items() if not v["builtin"]), None)
        checks = Path(__file__).resolve().parents[1] / "checks"
        if checks.is_dir():
            for name, key in [("new", "WTM·拖入测试"), ("existing", sample)]:
                if key:
                    with ZipFile(checks / (name+".wtheme"), "w") as z:
                        z.writestr("theme.toml", '[meta]\nname='+json.dumps(key, ensure_ascii=False)+'\nversion="2.3.4"\n')
        serve(library)
    finally:
        library.db.close()
