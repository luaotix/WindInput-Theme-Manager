# WindInput Theme Manager (WTM)

Copyright (C) 2026 WindInput Theme Manager contributors

SPDX-License-Identifier: LGPL-3.0-only

WindInput Theme Manager is free software. You may redistribute it and/or
modify it under the terms of the GNU Lesser General Public License as
published by the Free Software Foundation, **version 3 only**.

This software is distributed in the hope that it will be useful, but
WITHOUT ANY WARRANTY; without even the implied warranty of MERCHANTABILITY
or FITNESS FOR A PARTICULAR PURPOSE. See [GNU LGPL version 3](LICENSE)
and the incorporated [GNU GPL version 3](LICENSES/GPL-3.0.txt) for details.

## 授权范围

本授权适用于 WTM 自有的桌面程序、界面、后台、构建与打包脚本、测试和随附的自有图标及文档，包含原始 [v0.5.0 标签](https://github.com/luaotix/WindInput-Theme-Manager/tree/v0.5.0) 和此前分发的 0.5.0 中的相应内容。仅适用 LGPL 第 3 版。所附 GPL 第 3 版是 LGPL 第 3 版引用的基础条款。

本版的[完整源码包](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.14.0/WTM-0.14.0-source.zip) 包含 WTM 0.14.0 和 WDM 0.2.11 词库组件的对应源码。解压后保留 `theme-manager/` 与 `dictionary-manager/` 两个同级目录，按 `theme-manager/docs/guide.md` 的「构建和开发」说明编译。重新打包或分发时，请保留许可文本和相关声明，并按许可证要求向接收者提供对应源码。

历史版本源码包包括 [0.13.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.13.0/WTM-0.13.0-source.zip)、[0.12.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.12.0/WTM-0.12.0-source.zip)、[0.11.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.11.0/WTM-0.11.0-source.zip)、[0.10.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.10.0/WTM-0.10.0-source.zip)、[0.9.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.9.0/WTM-0.9.0-source.zip)、[0.8.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.8.0/WTM-0.8.0-source.zip)、[0.7.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.7.0/WTM-0.7.0-source.zip)、[0.6.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.6.0/WTM-0.6.0-source.zip) 和 [0.5.0](https://github.com/luaotix/WindInput-Theme-Manager/releases/download/v0.5.0/WTM-0.5.0-source.zip)。

## 第三方组件

**[清风输入法词库管理器 WDM](https://github.com/luaotix/WindInput-Dictionary-Manager)**（Copyright © 2026 WindInput Dictionary Manager contributors）提供词库管理工作区 `Wdm.Workspace.dll` 和核心库 `Wdm.Core.dll`，二者及其在 WTM 中的使用适用 LGPL-3.0-only。组件和许可原文位于发行包的 `modules/WDM/` 目录，见其中的 `LICENSE` 和 `GPL-3.0.txt`。WDM 沿用的 WTM 界面与窗口代码由 WindInput Theme Manager contributors 享有版权。WDM 与 WTM 共享 WebView2、Tomlyn 和 .NET 支持库。

C# 版 Windows 发行包随附下列第三方组件。各组件沿用各自的许可，原文与声明保存在 [LICENSES](LICENSES/) 目录。

- **[Microsoft.Web.WebView2 1.0.2210.55](https://www.nuget.org/packages/Microsoft.Web.WebView2/1.0.2210.55)**（Microsoft Corporation）提供 Core、WinForms 和 x64 WebView2Loader。见 SDK 的[许可](LICENSES/WebView2-LICENSE.txt)和[第三方声明](LICENSES/WebView2-NOTICE.txt)。
- **[markdown-it 15.2.0](https://www.npmjs.com/package/markdown-it/v/15.2.0)** 用于在本地排版作品说明和版本记录。`desktop/markdown-it.min.js` 来自该版本的 `dist/browser/markdown-it.umd.min.js`。见 [MIT 许可](LICENSES/markdown-it-LICENSE.txt)及[内含组件的许可](LICENSES/markdown-it-NOTICE.txt)。
- **[Tomlyn 2.11.2](https://www.nuget.org/packages/Tomlyn/2.11.2)**（Copyright © 2019–2026 Alexandre Mutel）用于解析 TOML。见 [BSD-2-Clause 原文](LICENSES/Tomlyn-LICENSE.txt)，取自[该版本对应的源码](https://github.com/xoofx/Tomlyn/blob/fcfe30f3887390cefb45a7c29adf8d2d79b137b9/license.txt)。
- **[SQLitePCLRaw.lib.e_sqlite3 3.50.3](https://www.nuget.org/packages/SQLitePCLRaw.lib.e_sqlite3/3.50.3)**（Copyright 2014-2025 SourceGear, LLC）提供 Windows x64 原生库 `e_sqlite3.dll`。SQLite 3.50.3 引擎属于[公有领域](https://sqlite.org/copyright.html)。包内 README 说明 SQLitePCLRaw 项目采用 Apache-2.0，随附[项目许可原文](LICENSES/SQLitePCLRaw-LICENSE.txt)，取自[上游 v3.0.0](https://github.com/ericsink/SQLitePCL.raw/blob/v3.0.0/LICENSE.TXT)。
- **Microsoft .NET 支持库**（© Microsoft Corporation. All rights reserved.）采用 [MIT 许可](LICENSES/Microsoft-MIT.txt)。随附的 MIT 文本取自 System.Collections.Immutable 9.0.0。各包的版本及附加声明如下。

| NuGet 包 | 版本 | 包内第三方声明 |
| --- | --- | --- |
| Microsoft.Bcl.AsyncInterfaces、System.IO.Pipelines、System.Text.Encodings.Web、System.Text.Json | 10.0.2 | [四个包的声明相同](LICENSES/Microsoft-THIRD-PARTY-NOTICES.TXT) |
| System.Collections.Immutable | 9.0.0 | [第三方声明](LICENSES/Microsoft-9-THIRD-PARTY-NOTICES.TXT) |
| System.Buffers、System.Numerics.Vectors | 4.6.1 | 无单独声明文件 |
| System.Memory、System.Threading.Tasks.Extensions | 4.6.3 | 无单独声明文件 |
| System.Runtime.CompilerServices.Unsafe | 6.1.2 | 无单独声明文件 |

.NET Framework 4.8 和 Microsoft Edge WebView2 Runtime 由系统提供或另行安装。发行包不含 Python 运行时。清风输入法、系统运行环境和用户自己的主题、素材及数据不属于 WTM 的授权范围。
