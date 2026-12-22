<p align="center">
  <img src="desktop/brand.png" width="88" alt="WTM">
</p>

<h1 align="center">清风输入法主题管理器</h1>

<p align="center">
  <img src="docs/wordmark.svg" width="540" alt="WTM · WindInput Theme Manager">
</p>

<p align="center">
  WTM 是一款独立开发的 Windows 桌面工具，用于预览、试打、管理和制作<a href="https://github.com/huanfeng/WindInput">清风输入法</a>主题。
</p>

<p align="center">
  <a href="docs/guide.md#快速上手">使用手册</a>　·　<a href="https://github.com/luaotix/WindInput-Theme-Manager/releases">版本记录</a>　·　<a href="docs/路线规划.md">路线规划</a>
</p>

<img src="docs/gallery.png" alt="WTM 0.9.0 主题库，左侧为 Nord 浅色界面，右侧为 Nord 深色界面，详情栏展示「飞天琵琶」的横排候选窗">

<p align="center"><sub>主题库　·　Nord 浅色与深色　·　飞天琵琶</sub></p>

## 挑选与试打

按作者、系列或分组浏览，组合「浅色」「动态」等标签筛选主题。双击放大，用左右键逐款翻看，切换横竖排和明暗配色，细看字距与选中效果。

<img src="docs/stage.png" alt="大图浏览中的「RoséPine·浮光」，深色横排候选窗显示八个候选">

<p align="center"><sub>大图浏览　·　RoséPine·浮光　·　横排 8 个候选</sub></p>

按 `Ctrl+T` 进入[试打室](docs/guide.md#试打室)，用同一段话对比几款主题。字号、候选数和编码位置都能临时调整，退出时恢复日用设置。

## 收藏、分组与更新

给常用主题加星标，在分组内拖动卡片排序。支持批量安装、备份和卸载，安装时可直接拖入多个 `.wtheme` 文件。

WTM 默认离线。手动[检查更新](docs/guide.md#检查主题更新)后，可查看清风主题市场的版本说明，勾选多款一起更新。覆盖前自动备份。

## 用短语换主题

**主题短语**　把常用的几款主题存成一条清风短语，输入编码后可按顺序轮换、随机切换，或从候选列表中手动挑选。

**主题方案**　每次执行时按最新的收藏、分组或标签选择主题。分组增减了成员，无需重写关联短语。

> 例如，给「晨昏」方案关联一条短语。白天选中它，从浅色分组里随机挑一款，一轮内不重复。夜间选中它，从深色分组里每晚选一款。

保存前可[模拟 100 次切换](docs/guide.md#随机试算)，查看概率和出场顺序。试算不改变当前主题和轮换进度。选中关联短语时，清风按需调用 WTM 执行方案，无需常驻。

[本地 AI 助手](docs/guide.md#让本地-ai-配置主题方案)可通过 `--ai` 读取主题库，按文字描述创建方案、试算并关联短语。

## 制作模式

在主题详情中对照工程版与已安装版本，在图片库翻看原稿、工程素材和历次预览。

[编辑 `theme.toml`](docs/guide.md#查看和编辑-toml) 时，原文、字体、描述和标签共用一份草稿。保存前检查语法并备份原文件，修改只写入本地工程。

## 开始使用

适用于 Windows x64。先安装并启动[清风输入法](https://github.com/huanfeng/WindInput)，将 WTM 压缩包完整解压，双击「清风输入法主题管理器.exe」。

<p align="center">
  <a href="docs/guide.md#配置工作区">配置工作区</a>　·　<a href="docs/guide.md#个人数据与版本更新">备份与迁移</a>　·　<a href="docs/guide.md#构建和开发">构建与开发</a>　·　<a href="NOTICE.md">LGPL-3.0-only</a>
</p>
