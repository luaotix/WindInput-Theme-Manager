<p align="center">
  <img src="desktop/brand.png" width="88" alt="WTM">
</p>

<h1 align="center">清风输入法主题管理器</h1>

<p align="center">
  <img src="docs/wordmark.svg" width="540" alt="WTM · WindInput Theme Manager">
</p>

<p align="center">
  WTM 是一款独立开发的 Windows 桌面工具，用于预览、试打、管理和制作<a href="https://github.com/huanfeng/WindInput">清风输入法</a>主题，也可按需开启<a href="#词库管理">词库管理</a>。
</p>

<p align="center">
  <a href="https://github.com/luaotix/WindInput-Theme-Manager/releases/latest">下载最新版</a>　·　<a href="docs/guide.md#快速上手">使用手册</a>　·　<a href="https://github.com/luaotix/WindInput-Theme-Manager/releases">版本记录</a>　·　<a href="docs/路线规划.md">路线规划</a>
</p>

<img src="docs/gallery.png" alt="WTM 0.10.0 主题库，左侧已开启词库管理，画廊上方可按协议筛选，右侧预览「丹青·飞天琵琶」">

<p align="center"><sub>主题库　·　Nord 浅色与深色　·　丹青·飞天琵琶</sub></p>

## 挑选与试打

按作者、系列或分组浏览主题。未识别出系列的主题都在「无系列」里。想找浅色的动态主题，在顶部同时勾选「浅色」和「动态」即可。还可以按协议筛选，点击卡片上的协议图标，在右侧查看作者的说明。

双击主题放大预览，用左右键逐款翻看，切换横竖排和明暗配色。清风在线时，还可以在详情里[对照编码位置、放大查看工具栏](docs/guide.md#候选窗编码对照与工具栏)。

在「设置 → 外观」选择「星图观测站」，让主题卡片背后透出雪山和极光。喜欢静态背景时，可以单独关闭极光动画。

<img src="docs/stage.png" alt="大图浏览中的「RoséPine·浮光」，深色横排候选窗显示八个候选">

<p align="center"><sub>大图浏览　·　RoséPine·浮光　·　横排 8 个候选</sub></p>

按 `Ctrl+T` 进入[试打室](docs/guide.md#试打室)，用同一段话对比几款主题。字号、候选数和编码位置都能临时调整，退出时恢复日用设置。

## 收藏、分组与更新

给常用主题加星标，在分组内拖动卡片排序。支持批量安装、备份和卸载，安装时可直接拖入多个 `.wtheme` 文件。

WTM 默认离线。手动[检查更新](docs/guide.md#检查主题更新)后，可查看清风主题市场的版本说明，勾选多款一起更新。覆盖前自动备份原版。

自己安装的主题，即使版号没变，也可以从详情栏[重装](docs/guide.md#安装备份与卸载)。制作模式下，如果主题关联了可编辑的工程，WTM 会用已保存的配置和素材重装，省去手动打包和导入。

## 用短语换主题

**主题短语**　把常用的几款主题存成一条清风短语，输入编码后可按顺序轮换、随机切换，或从候选列表中手动挑选。

**主题方案**　每次执行时按最新的收藏、分组或标签选择主题。分组增减了成员，无需重写关联短语。

主题短语、方案关联短语和启动短语都可以选择存放词库，也能在主词库和短语分库之间移动。

> 例如，给「晨昏」方案关联一条短语。白天选中它，从浅色分组里随机挑一款，一轮内不重复。夜间选中它，从深色分组里每晚选一款。

保存前可[模拟 100 次切换](docs/guide.md#随机试算)，查看概率和出场顺序。试算不改变当前主题和轮换进度。选中关联短语时，清风按需调用 WTM 执行方案，无需常驻。

[本地 AI 助手](docs/guide.md#让本地-ai-配置主题方案)可通过 `--ai` 读取主题库，按文字描述创建方案、试算并关联短语。

## 制作模式

在「设置 → 常规」选择制作模式，[配置工作区](docs/guide.md#配置工作区)后，清风在线时可以直接预览尚未安装的主题工程。还可在详情中对照工程版与已安装版本，在[图片库](docs/guide.md#图片库)翻看原稿、工程素材和历次预览。

**标记作品阶段**　在「设置 → 工作区 → 作品阶段」按版本号自定义规则。例如，把 `0.1.*` 标成「试作」，把 `>=1.0.0` 标成「定稿」。各阶段可单独配色，也可以在主题库里筛选。

**编辑主题**　在「作品介绍」里修改描述、标签和协议，或直接[编辑 `theme.toml`](docs/guide.md#查看和编辑-toml)。文案、字体和原文共用一份草稿，保存前会检查语法并备份原文件。

**同步成品包**　默认只保存本地工程。在「作品介绍」勾选「同步到同版成品包」后，WTM 会先备份原包，再将描述、标签和协议写入对应的 `.wtheme`，保留包内原有的图片、字体和其他配置。

## 词库管理

在「设置 → 常规」开启[词库管理](docs/guide.md#词库管理)并保存，左侧就会出现同名入口。输入词语或编码，可以查到哪些分库收录了这个词、用的是什么编码。还可以给同一个词补充多个编码，或对比两个分库，找出重复收录和编码不同的词条。

在「短语」里可以用模板创建常用回复、日期和配对符号。列表底部的「自动换行」可分别为词条和短语开启。

词库管理默认关闭，需要清风 **0.137.0-beta.2 或更高版本**。WTM 0.12.0 随附 WDM 0.2.9 词库组件，无需另装 [WDM 独立版](https://github.com/luaotix/WindInput-Dictionary-Manager)。

## 开始使用

先安装并启动[清风输入法](https://github.com/huanfeng/WindInput)，从 [GitHub Releases](https://github.com/luaotix/WindInput-Theme-Manager/releases/latest) 下载文件名以 `-windows-x64.zip` 结尾的压缩包。完整解压后，双击「清风输入法主题管理器.exe」。

## 清风输入法辅助工具系列

<table width="100%">
  <tr>
    <td align="center" valign="top" width="33%">
      <img src="desktop/brand.png" width="56" alt="清风输入法主题管理器"><br>
      <sub>WTM</sub><br><strong>主题管理器</strong><br>
      <sub>预览与试打<br>制作与轮换</sub>
    </td>
    <td align="center" valign="top" width="33%">
      <a href="https://github.com/luaotix/WindInput-Dictionary-Manager"><img src="https://raw.githubusercontent.com/luaotix/WindInput-Dictionary-Manager/aaaefd1752f425db44f607441aff80fd1f206d1d/desktop/brand.png" width="56" alt="清风输入法词库管理器"><br><sub>WDM</sub><br><strong>词库管理器</strong></a><br>
      <sub>跨库查词<br>短语管理</sub>
    </td>
    <td align="center" valign="top" width="300">
      <a href="https://github.com/luaotix/WindInput-Wanxiang-Updater"><img src="https://raw.githubusercontent.com/luaotix/WindInput-Dictionary-Manager/aaaefd1752f425db44f607441aff80fd1f206d1d/docs/images/wanxiang.png" width="56" alt="清风万象模型更新器"><br><sub>清风万象</sub><br><strong>模型更新器</strong></a><br>
      <sub>下载与更新<br>验证与调权</sub>
    </td>
  </tr>
</table>

<p align="center">
  <a href="docs/guide.md#快速上手">快速上手</a>　·　<a href="docs/guide.md#个人数据与版本更新">备份与迁移</a>　·　<a href="docs/guide.md#构建和开发">构建与开发</a>　·　<a href="NOTICE.md">LGPL-3.0-only</a>
</p>
