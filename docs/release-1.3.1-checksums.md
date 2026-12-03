# v1.3.1 发布物指纹（盘上回读，非手写）

生成脚本：`work\make-release-131.ps1`。**本次发布物 = 本机已真机验证通过的 `dist\sginput_purify.exe`（默认不重编译）**；
selftest 输出 `SELFTEST_ALL_OK`。本文件所有字节数与 SHA256 均由 `Get-Item` / `Get-FileHash` 当场读取。
csc 是非确定性构建：用 `-Rebuild` 重编译出来的字节不会与发布物完全相同。

| 产物 | 字节数 | SHA256 | mtime |
|---|---|---|---|
| dist\sginput_purify.exe | 79872 | 45c78c4545663691b740f820d07479ed5422e3463156dd7ddd4a6368fd51fab4 | 2026-12-03 11:15:14 |
| release\sginput_purify-1.3.1.zip | 802630 | bf4dbdc879f125cd660284501374dea87ee8b4e107f04c9c8cdb123e399ab5b0 | 2026-12-03 11:40:26 |
| release\pkg\sginput_purify.exe | 79872 | 45c78c4545663691b740f820d07479ed5422e3463156dd7ddd4a6368fd51fab4 | 2026-12-03 11:15:14 |
| README.md | 11145 | aad3e10cea28b9d3879546ead0f4debc3582a0af26b8bfca630d51d1c4beb4c4 | 2026-12-03 11:25:32 |
| app.manifest | 801 | fe238bc27987afb52f9f6357f22bb649ee9f37b0c898dcf20c01ba8c376372e7 | 2026-12-03 10:52:39 |
| src\Core.cs | 22688 | a3c53640a89baf0fa706bd913ab523dd7df7f6a245cd62bb87f11d8d2add4ba4 | 2026-12-03 11:10:42 |
| src\Scan.cs | 36499 | 9235ab1cf4acc166da60b7d804606708a043ff893d8ba10b5e18bb9be1f2e071 | 2026-12-03 11:12:59 |
| src\Apply.cs | 58735 | d64bf82c54a53e021928c3dd78073333d3bf5ede2b99b6d023b273013b1a6823 | 2026-12-03 11:10:51 |
| src\Program.cs | 35020 | d76d57cbcc48d2a262e48132be145253a79c4d2b5a7eb007ad148167b868003f | 2026-12-03 10:54:52 |
| src\Select.cs | 19146 | c7d0ed7a0a2ada0961ababb3b4159cfbf3c4be7d34929a055bf64e4a4af095ac | 2026-12-03 10:52:39 |

## v1.3.1 相对 v1.3.0 的变化

- **域名分层**：云服务域（11 个：`cloud/config/ping.pinyin.sogou.com`、`ime.sogou.com`、`account.sogou.com`、`get.sogou.com`、`longca/qqcenter.pinyin.sogou.com`、`sugg.sogou.com`、`www.sogou.com`、`sec.sginput.qq.com`）与下发/推广域（7 个：`download/dl.pinyin.sogou.com`、`ime.gtimg.com`、`pro.cdn.ime.sogou.com`、`master-proxy.shouji.sogou.com`、`push-service-pc.sginput.qq.com`、`srv.android.shouji.sogou.com`）分开处置 —— 恢复云功能不再连带放开下载通道。
- **`--keep-cloud` / `--keep-tool` 真的放行**：v1.3.0 里它们只做到「这次别隔离」，不解除已有阻断、不放回已隔离文件、不跳过 killProc，看着像恢复了其实没恢复。
- **新增两个可逆动作**：`fwUnblock`（解除出站阻断）、`unquarantineFile`（把已隔离文件放回原位），都写进处置台账，`restore` 能原样退回「全封 + 全隔离」。
- **verify 增判据**：新增「云功能放行状态」检查（hosts 有没有误封云域名、`SogouCloud.exe` 在不在原位），并修掉 `pro.cdn.ime.sogou.com` 被误判成「云域名被封」的子串误报。
- **修复**：回滚时搬正在运行的 exe 必然失败（现在先结束占用进程）；巡检计划任务不会把自己禁掉（任务名含 `sogou` 会命中工具自己的搜狗任务正则）。

已知边界（诚实口径）：

- 云链路已实测通（`SogouCloud.exe` 起进程后与 `config.pinyin.sogou.com` / `ime.sogou.com` 的 TLS 已建立），但**候选栏出不出云候选、词库是否同步、账号能否登录要在输入法界面里实测**。
- 「下一次夜间回潮是否被彻底挡住」**要等搜狗下一次自愈窗口才能验证**，本版无法自证。
- 搜狗若启用**新**域名下发，hosts 清单不会自动包含它；巡检任务（每 30 分钟重跑一次 `purify --block-network --keep-cloud`）会在 30 分钟内把回潮件重新隔离。
- 本工具**不改**搜狗自己的远程投递开关（那需要改它的 SQLite 数据库），hosts + 防火墙是等效封堵，不等于关掉开关。
- 防火墙规则按程序绝对路径匹配，搜狗换版本号目录后需重跑一次。

## 发布回执（2026-12-03 11:41，远端当场回读）

| 项 | 值 |
|---|---|
| 提交（main） | `6d43e1f2aeb3e5b25b566c3105a6c1af4cd1e273`（经 `work\git-publish.ps1` 推送，非 force-push；脚本自带 blob 逐位比对） |
| tag | `v1.3.1` → `6d43e1f2…e273`（轻量 tag，与 v1.2.0 / v1.3.0 同形态） |
| Release | id `467222558`，`draft=false`，`prerelease=false`，published_at 2026-12-03T03:41:11Z |
| Release 链接 | https://github.com/kizemo/sginput_purify/releases/tag/v1.3.1 |
| `/releases/latest` | `v1.3.1`（无版本歧义；v1.3.0 / v1.2.0 保留未删） |
| 资产 1 | `sginput_purify.exe` 79,872 B；远端 digest `sha256:45c78c45…fab4` = 盘上 `dist\sginput_purify.exe` **逐位相同** |
| 资产 2 | `sginput_purify-1.3.1.zip` 802,630 B；远端 digest `sha256:bf4dbdc8…ab5b0` = 盘上 `release\sginput_purify-1.3.1.zip` **逐位相同** |

远端 `digest` 取自 `gh api repos/kizemo/sginput_purify/releases/467222558` 的 `assets[].digest` 字段；盘上指纹取自 `Get-FileHash -Algorithm SHA256`。

> 本节是**发布后人工追加**的远端回执；重跑 `work\make-release-131.ps1` 会重新生成上方指纹表，但**不会**回填本节，并且会重建归档包（哈希随之变化）——已发布资产以本节为准。
