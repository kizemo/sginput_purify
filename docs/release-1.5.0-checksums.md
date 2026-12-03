# v1.5.0 发布物指纹（盘上回读，非手写）

生成脚本：`work\make-release-150.ps1`。**本次发布物 = 本机已真机验证通过的 `dist\sginput_purify.exe`（默认不重编译，且带指纹闸门：与已验证二进制逐位一致才放行）**；
selftest 输出 `SELFTEST_ALL_OK`（Selector 21 项 + CloudPolicy 8 项 + Planner 8 项，共 37 项）。本文件所有字节数与 SHA256 均由 `Get-Item` / `Get-FileHash` 当场读取。
csc 是非确定性构建：用 `-Rebuild` 重编译出来的字节不会与发布物完全相同。

| 产物 | 字节数 | SHA256 | mtime |
|---|---|---|---|
| dist\sginput_purify.exe | 88576 | d4e2e06877c7c36dff709c84806d76e2e69236de9b9f31c1f434a077fa77a0d8 | 2026-12-03 16:01:33 |
| release\sginput_purify-1.5.0.zip | 823436 | 39b28f6bce34becb8653afda5f688cab583dca6889fd087fce739a5562ab359d | 2026-12-03 16:08:04 |
| release\pkg\sginput_purify.exe | 88576 | d4e2e06877c7c36dff709c84806d76e2e69236de9b9f31c1f434a077fa77a0d8 | 2026-12-03 16:01:33 |
| README.md | 13374 | 75da8ecf20d4e5383a6add579b350c278d6c693bdd2055679f7c01568b11fcbd | 2026-12-03 16:07:05 |
| app.manifest | 801 | 5098314a3b94edb2ce9fd58c47aa3319e29b6b2c7373d67011dd469b2d83ea48 | 2026-12-03 15:53:12 |
| src\Core.cs | 25265 | 40cc2f6e111d5ce9f2579b6ce8c023dab97d7b10df544afd9bd06a85a5545f04 | 2026-12-03 12:20:32 |
| src\Scan.cs | 40490 | 161283d50a891f9a8cd84909483a9a261e4f9f7879c769adf102f6a5ffb4d246 | 2026-12-03 16:01:33 |
| src\Apply.cs | 59416 | 615cb79667ad461b44c94c40ed87fccf471a03ceaa3af2864f44d35af5a9ed82 | 2026-12-03 12:20:34 |
| src\Program.cs | 35493 | 96d1615edf4b2189a451086e8f8ab46f32edf6a54de0f06f0c4395039086778f | 2026-12-03 16:01:33 |
| src\Select.cs | 21183 | 49067590244dcd1f575860c81ef354f2803392a8e577fe466bbf2dd5b18eb5f3 | 2026-12-03 15:53:11 |
| src\Watch.cs | 9992 | 00eede28ebfd63f00170c9bb1ff92362ac7f16bcaa4fae46eff6f86e936ee829 | 2026-12-03 12:24:21 |

## v1.5.0 相对 v1.4.0 的变化

- **交互勾选界面默认不勾网络阻断**：`fwBlock`（防火墙阻断）与 `hostsBlock`（hosts 阻断）两组默认不勾选，其余净化项保持默认勾选；`a` 全选 / `i` 反选 / 空格手动勾上仍可用。CLI 语义不变：`--block-network` 仍是显式 opt-in。
- **修复 keep-cloud / keep-tool 进程豁免永不命中**：扫描构造的进程名带 `.exe`，而 verify 与 killProc 的豁免比对用裸名，永不相等 ⇒ verify 误报云输入「回潮」、`purify --keep-cloud` 误杀 SogouCloud.exe（v1.4.0 起潜伏）。现统一剥 `.exe` 后比对（IsKeptProc），新增 8 项判别性自测（好/坏样本 + 交叉负对照）。
- **自测扩到 37 项**：Selector 21 项（含新增 5 项「默认不勾网络项」判别性断言）+ CloudPolicy 8 项 + Planner 8 项（新增）。
- **版本号 1.5.0.0**（app.manifest）。

已知边界（诚实口径）：

- 默认不封网意味着**搜狗的下发通道不再被封堵，回潮风险回来**（用户自愿选择）；watch/guard 仍会重新隔离回潮组件与噪声进程，但不再封网。
- 是否真的回潮要等搜狗下一次自愈窗口观察，本版无法自证。
- 云候选 / 词库同步 / 账号登录的界面级效果仍需用户在输入法界面里实测。
- 本工具**不改**搜狗自己的远程投递开关（那需要改它的数据库），hosts + 防火墙是等效封堵，不等于关掉开关。
- 防火墙规则按程序绝对路径匹配，搜狗换版本号目录后需重跑一次（哨兵的周期兜底会做这件事）。


## 发布回执（2026-12-03 16:13，远端当场回读）

| 项 | 值 |
|---|---|
| 提交（main，发布 commit） | `99afd0b29fc1b9c5891e743f3022c2f5a4712804`（经 `work\git-publish.ps1` 推送，非 force-push；脚本自带 blob 逐位比对） |
| tag | `v1.5.0` → `99afd0b29fc1b9c5891e743f3022c2f5a4712804`（轻量 tag，与 v1.2.0–v1.4.0 同形态） |
| Release | id `467425075`，`draft=false`，`prerelease=false`，published_at 2026-12-03T08:09:35Z |
| Release 链接 | https://github.com/kizemo/sginput_purify/releases/tag/v1.5.0 |
| `/releases/latest` | `v1.5.0`（v1.4.0 / v1.3.1 / v1.3.0 / v1.2.0 保留未删） |
| 资产 1 | `sginput_purify.exe` 88,576 B；远端 digest `sha256:d4e2e06877c7c36dff709c84806d76e2e69236de9b9f31c1f434a077fa77a0d8` = 盘上 `dist\sginput_purify.exe` **逐位相同** |
| 资产 2 | `sginput_purify-1.5.0.zip` 823,436 B；远端 digest `sha256:39b28f6bce34becb8653afda5f688cab583dca6889fd087fce739a5562ab359d` = 盘上 `release\sginput_purify-1.5.0.zip` **逐位相同** |

远端 `digest` 取自 `gh api repos/kizemo/sginput_purify/releases/467425075` 的 `assets[].digest` 字段；盘上指纹取自 `Get-FileHash -Algorithm SHA256`，字节数与 `Get-Item` 一致（DIGEST_MATCH_OK）。上传走 uploads.github.com 完整 URL（api.github.com 相对路径 404 已实证）。

> 本节是**发布后人工追加**的远端回执；重跑 `work\make-release-150.ps1` 会重新生成上方指纹表并重建归档包（哈希随之变化）——已发布资产以本节为准。