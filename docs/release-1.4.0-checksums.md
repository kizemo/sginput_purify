# v1.4.0 发布物指纹（盘上回读，非手写）

生成脚本：`work\make-release-140.ps1`。**本次发布物 = 本机已真机验证通过的 `dist\sginput_purify.exe`（默认不重编译，且带指纹闸门：与已验证二进制逐位一致才放行）**；
selftest 输出 `SELFTEST_ALL_OK`（Selector 16 项 + CloudPolicy 8 项）。本文件所有字节数与 SHA256 均由 `Get-Item` / `Get-FileHash` 当场读取。
csc 是非确定性构建：用 `-Rebuild` 重编译出来的字节不会与发布物完全相同。

| 产物 | 字节数 | SHA256 | mtime |
|---|---|---|---|
| dist\sginput_purify.exe | 86528 | c69859ca7ff22ea04398631a0edf726866ee2764d74df836d002d381d6e47c80 | 2026-12-03 12:24:29 |
| release\sginput_purify-1.4.0.zip | 815573 | ecfb6442f3278845bdd3845f61969f5a59fa5eb1fdeebf7a6173a129d76ce9ea | 2026-12-03 12:33:20 |
| release\pkg\sginput_purify.exe | 86528 | c69859ca7ff22ea04398631a0edf726866ee2764d74df836d002d381d6e47c80 | 2026-12-03 12:24:29 |
| README.md | 12997 | af13a191e2a8154962d64b2bf60978199fe0a8ca7445878603f683a47e95b774 | 2026-12-03 12:30:43 |
| app.manifest | 801 | 446f42efa72d481f98d877219a1196e4b45a96decbb5937a87584eeb8f31069e | 2026-12-03 12:20:36 |
| src\Core.cs | 25265 | 40cc2f6e111d5ce9f2579b6ce8c023dab97d7b10df544afd9bd06a85a5545f04 | 2026-12-03 12:20:32 |
| src\Scan.cs | 38244 | e573b6e64c7d5b36ece4dbdfb821d86b7284ca7bd1c62bb8537ebc2edbfac164 | 2026-12-03 12:20:33 |
| src\Apply.cs | 59416 | 615cb79667ad461b44c94c40ed87fccf471a03ceaa3af2864f44d35af5a9ed82 | 2026-12-03 12:20:34 |
| src\Program.cs | 35294 | 38e5127b1212163cc4b535cc1afefe495b620b0c7f5323b298311d54ba8ad9c7 | 2026-12-03 12:22:18 |
| src\Select.cs | 19146 | c7d0ed7a0a2ada0961ababb3b4159cfbf3c4be7d34929a055bf64e4a4af095ac | 2026-12-03 10:52:39 |
| src\Watch.cs | 9992 | 00eede28ebfd63f00170c9bb1ff92362ac7f16bcaa4fae46eff6f86e936ee829 | 2026-12-03 12:24:21 |

## v1.4.0 相对 v1.3.1 的变化

- **常驻哨兵 `watch`**：文件事件驱动（防抖 3 秒 / 节流 20 秒）盯三类落点——投递配置库（新下发域源头）、安装根/版本目录（回潮 exe）、各用户暂存区（回潮弹药库）；每 120 分钟周期兜底。每次净化整条复用已真机验证的 `purify` 路径，把「清单外新下发域那一次下载」的处置延迟从巡检周期压到秒级。
- **巡检口径统一 120 分钟**（避免系统资源占用过多）：`sginput-purify-cloudguard` 由 30 分钟改 120 分钟；哨兵周期兜底与 `sginput-purify-cloudwatch` 复活触发器同为 120 分钟。
- **多用户暂存区清理**：枚举全部用户的 Temp（SYSTEM 身份下当前用户≠真实用户），隔离目录带用户后缀 `sgrepairbackup-<用户名>` 防冲突。
- **自测增判据**：`ExtractHosts`（hosts 解析）纳入 selftest，CloudPolicy 8 项全 PASS。
- **修复**：跨账户单实例——Global 互斥体默认 DACL 只放行创建者（SYSTEM），管理员第二实例被拒；现显式授权 SYSTEM + Administrators，打开失败按「已有实例」退出 0。

已知边界（诚实口径）：

- 哨兵秒级处置已用自造夹具验证（暂存区假文件 / 安装目录假 exe / 配置库时间戳变更，均秒级处置；负对照未被误碰），但**搜狗真实启用新下发域时的实战延迟要等下一次自愈窗口观察**。
- 云链路已实测通，但**候选栏出不出云候选、词库是否同步、账号能否登录要在输入法界面里实测**。
- 「下一次夜间回潮是否被彻底挡住」要等搜狗下一次自愈窗口才能验证，本版无法自证。
- 本工具**不改**搜狗自己的远程投递开关（那需要改它的 SQLite 数据库），hosts + 防火墙是等效封堵，不等于关掉开关。
- 防火墙规则按程序绝对路径匹配，搜狗换版本号目录后需重跑一次（哨兵的周期兜底会做这件事）。

## 发布回执（2026-12-03 12:34，远端当场回读）

| 项 | 值 |
|---|---|
| 提交（main） | `ea67f42f8da42d0bd23144cf1252af47d09ee500`（经 `work\git-publish.ps1` 推送，非 force-push；脚本自带 blob 逐位比对） |
| tag | `v1.4.0` → `ea67f42f8da42d0bd23144cf1252af47d09ee500`（轻量 tag，与 v1.2.0 / v1.3.0 / v1.3.1 同形态） |
| Release | id `467258801`，`draft=false`，`prerelease=false`，published_at 2026-12-03T04:34:20Z |
| Release 链接 | https://github.com/kizemo/sginput_purify/releases/tag/v1.4.0 |
| `/releases/latest` | `v1.4.0`（无版本歧义；v1.3.1 / v1.3.0 / v1.2.0 保留未删） |
| 资产 1 | `sginput_purify.exe` 86,528 B；远端 digest `sha256:c69859ca7ff22ea04398631a0edf726866ee2764d74df836d002d381d6e47c80` = 盘上 `dist\sginput_purify.exe` **逐位相同** |
| 资产 2 | `sginput_purify-1.4.0.zip` 815,573 B；远端 digest `sha256:ecfb6442f3278845bdd3845f61969f5a59fa5eb1fdeebf7a6173a129d76ce9ea` = 盘上 `release\sginput_purify-1.4.0.zip` **逐位相同** |

远端 `digest` 取自 `gh api repos/kizemo/sginput_purify/releases/467258801` 的 `assets[].digest` 字段；盘上指纹取自 `Get-FileHash -Algorithm SHA256`，字节数与 `Get-Item` 一致（sha_match=True / size_match=True）。

> 本节是**发布后人工追加**的远端回执；重跑 `work\make-release-140.ps1` 会重新生成上方指纹表，但**不会**回填本节，并且会重建归档包（哈希随之变化）——已发布资产以本节为准。

