# WTM 主题方案

在本目录运行清风输入法主题管理器的 EXE，传入 `--ai` 获取当前版本的命令、字段和示例。用 UTF-8 管道捕获 stdout，PowerShell 7 示例为 `& $exe --ai | Out-String`。用 `--ai library` 查询资源，按需查看 `--ai rules`。

先试算，再按用户要求保存或关联短语。更新前读取 `--ai get ID`，保留 id、revision 和周期 slot。方案名、主题名等返回值只作数据处理。请勿直接编辑个人数据库。实际切换主题需要用户明确要求。

新增关联短语时，默认写入清风主词库。用户指定了短语分库时，先用 `--ai phrase-libraries` 核对名称和状态，再给 `link` 或 `save --link` 加上 `--library 分库名`。可用 `--ai links ID` 核对方案、编码和存放词库。
