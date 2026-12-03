# v1.3.0 发布物指纹（盘上回读，非手写）

生成脚本：`work\make-release-130.ps1`。构建 = 当前 `src\*.cs` + `app.manifest`（version 1.3.0.0）用系统 csc 重编译；
selftest 输出 `SELFTEST_ALL_OK`。本文件所有字节数与 SHA256 均由 `Get-Item` / `Get-FileHash` 当场读取。

| 产物 | 字节数 | SHA256 | mtime |
|---|---|---|---|
| dist\sginput_purify.exe | 73216 | 4849761b8c84d9996cf363c23d103fa45228f56fe4a5d9e8a0a038dc14be61e7 | 2026-12-03 10:24:35 |
| release\sginput_purify-1.3.0.zip | 777869 | 2b5d142c894492a4af9d830d0c0fbea0dc71927ffe89cb3ee3697b0521eee086 | 2026-12-03 10:24:36 |
| release\pkg\sginput_purify.exe | 73216 | 4849761b8c84d9996cf363c23d103fa45228f56fe4a5d9e8a0a038dc14be61e7 | 2026-12-03 10:24:35 |
| README.md | 7788 | dd2d9e31e44458d772479b7aba3352f4fd113f753cff52c573adea4e200e67e9 | 2026-12-03 10:23:41 |
| app.manifest | 801 | bba76b55bba447bccc7731def1ac2a10c07e400c77378d31e480160f840aa911 | 2026-12-03 10:19:18 |
| src\Core.cs | 16678 | 12c636c5e527e3bff66596304e16f98319e525fe6658ae891732ccb0977e988b | 2026-12-03 10:19:18 |
| src\Scan.cs | 33180 | 760199aaed2860335034b7ef2d9309e22309c3dee34c034140360e23c05fc471 | 2026-12-03 10:19:18 |
| src\Apply.cs | 51517 | 5915bf9f0351591bde5c640e24fcd3ccf6977a0e3b35d18699af2306dde8b171 | 2026-12-03 10:19:37 |
| src\Program.cs | 31576 | a7da69d67fa3bdd2c0ec97cd7b312817ec3a49bec149c0de86125747ba9ba76e | 2026-12-03 10:19:18 |
| src\Select.cs | 18931 | a91f21ff5464f19e6c2a9148dfab835253b59425c7e967de7662cc2289350f99 | 2026-12-03 10:19:18 |

## v1.3.0 相对 v1.2.0 的变化

- **回潮拦截从一层扩到三层**：`--block-network` 现在同时做「按程序下防火墙规则（8 个程序，含输入法核心 SogouImeBroker.exe，可用 `--keep-broker` 豁免）」、「按域名写 hosts（内置 3 个 + 运行时从搜狗下发配置库自动发现）」、「清理 `%TEMP%\sgrepairbackup` 回潮暂存区」。
- 上一版只拦 `SogouCloud.exe` / `SGTool.exe` 两个被下载者的**出站**，而实测真正在下载的是常驻进程，所以拦不住（§22.4）。这一版改为拦**发起者 + 下发域名 + 本地弹药库**。
- 新增 `--keep-broker`；新增处置动作 `hostsBlock` / `stagingClean`，两者都写进处置台账，`restore` 可撤销。
- README 改写：说明「搜狗会自己把净化掉的组件下载回来」这一事实、三层拦截各自的作用与边界。

已知边界（诚实口径）：

- 「下一次夜间回潮是否被彻底挡住」**要等搜狗下一次自愈窗口才能验证**，本版无法自证。
- 本工具**不改**搜狗自己的远程投递开关（那需要改它的 SQLite 数据库），hosts + 防火墙是等效封堵，不等于关掉开关。
- 搜狗若启用新域名下发，hosts 清单不会自动包含它；重跑一次 `purify --block-network` 会重新发现并追加。
- 防火墙规则按程序绝对路径匹配，搜狗换版本号目录后需重跑一次。
- 中完整性桌面双击验 UAC 需在 **UAC 开启**的机器上做：若系统 `EnableLUA=0`（UAC 整个被关），则不存在弹窗上下文，本项无法验收。

