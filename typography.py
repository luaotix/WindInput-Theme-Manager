"""Read only name and fvar tables of local OpenType fonts. No copied font files."""
from functools import lru_cache
import math
import os
from pathlib import Path
import re
import struct


def faces(path):
    with path.open("rb") as f:
        def read(offset, fmt):
            f.seek(offset)
            return struct.unpack(fmt, f.read(struct.calcsize(fmt)))
        offsets = (0,)
        if f.read(4) == b"ttcf":
            count, = read(8, ">I")
            offsets = read(12, ">" + "I" * min(count, 128))
        for start in offsets:
            n, = read(start+4, ">H")
            tables = {}
            for i in range(min(n, 256)):
                tag, offset, size = read(start+12+i*16, ">4s4xII")
                if tag in (b"name",b"fvar") and size <= 2**20:
                    tables[tag] = offset
            if b"name" not in tables:
                continue
            base = tables[b"name"]
            total, strings = read(base+2, ">HH")
            names = {}
            for i in range(min(total, 4096)):
                platform, _, lang, name_id, length, pos = read(base+6+12*i, ">6H")
                if platform not in (0,3) or length>256 or name_id not in (1,16) and name_id<256:
                    continue
                rank = {0x0804:3,0x409:2,0:1}.get(lang,0)
                if name_id in names and rank <= names[name_id][0]:
                    continue
                f.seek(base+strings+pos)
                value = f.read(length).decode("utf-16-be","ignore").strip()
                if value and value.isprintable():
                    names[name_id] = rank,value
            family = names.get(16,names.get(1,(0,"")))[1]
            if not family or family.startswith("@"):
                continue
            axes = []
            if b"fvar" in tables:
                start_axes, count, stride = read(tables[b"fvar"]+4, ">H2xHH")
                for i in range(min(count,32)):
                    tag, lo, default, hi, flags, label = read(tables[b"fvar"]+start_axes+i*stride, ">4siiiHH")
                    if flags & 1 or not lo<=default<=hi or lo==hi or not re.fullmatch(rb"[a-zA-Z0-9 ]{4}",tag):
                        continue
                    tag = tag.decode()
                    axes.append(dict(tag=tag,name=names.get(label,(0,tag))[1],
                                     min=lo/65536,default=default/65536,max=hi/65536))
            yield family, axes


@lru_cache(maxsize=1)
def inventory():
    fonts = {}
    for parent in ("WINDIR","LOCALAPPDATA"):
        if not os.environ.get(parent):
            continue
        folder = Path(os.environ[parent]) / ("Fonts" if parent=="WINDIR" else "Microsoft/Windows/Fonts")
        for file in folder.glob("*"):
            if file.suffix.lower() not in (".ttf",".otf",".ttc",".otc"):
                continue
            try:
                for name, axes in faces(file):
                    if name not in fonts or len(axes)>len(fonts[name]):
                        fonts[name] = axes
            except (OSError,ValueError,struct.error):
                continue
    return fonts


DEFAULT = dict(ui="", size=14, axes={}, candidate="", points=28, weight=0)


def validate(values):
    v = {k:values.get(k,default) for k,default in DEFAULT.items()}
    for field,low,high in (("size",12,18),("points",10,72),("weight",0,950)):
        if type(v[field]) is not int or not low<=v[field]<=high:
            raise ValueError("字号或字重超出范围。")
    for field in ("ui","candidate"):
        if not isinstance(v[field],str) or (v[field] and v[field] not in inventory()):
            raise ValueError("所选字体未安装，请重新选择。")
    limits = {a["tag"]:a for a in inventory().get(v["ui"],[])} if v["ui"] else {}
    if not isinstance(v["axes"],dict):
        raise ValueError("字体参数错误。")
    for tag,n in v["axes"].items():
        if tag not in limits or type(n) not in (float,int) or not math.isfinite(n) or not limits[tag]["min"]<=n<=limits[tag]["max"]:
            raise ValueError("可变轴超出了字体支持的范围。")
    return v
