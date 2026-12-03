# v1.6.0 发布物指纹（盘上回读，非手写）

生成脚本：`work\make-release-160.ps1`。发布物是 `dist\sginput_purify.exe` 的**逐位副本**（`Copy-Item` 复制，发布名带版本号）；
版本闸门：`app.manifest` = 1.6.0.0、`src\AssemblyInfo.cs` 的 AssemblyVersion = 1.6.0.0、exe 文件版本资源 = 1.6.0.0、`--version` 输出 `sginput_purify 1.6.0`，四者一致才放行；
selftest 输出 `SELFTEST_ALL_OK`（Selector 21 项 + CloudPolicy 8 项 + Planner 8 项，共 37 项）。本文件所有字节数与 SHA256 均由 `Get-Item` / `Get-FileHash` 当场读取。
csc 是非确定性构建：重新编译得到的字节不会与发布物完全相同。

| 产物 | 字节数 | SHA256 | mtime |
|---|---|---|---|
| release\sginput_purify-1.6.0.exe | 148480 | 215328b6b649369026771da838c47016efc729d6a94702ca88aa3ef0a849cda2 | 2026-12-04 00:25:18 |
| release\sginput_purify-1.6.0.zip | 411956 | af74c1d48b0c7babb2f6596646045f70e71d5c74b43700db96d80d17985fe156 | 2026-12-04 00:26:40 |
| README.md | 17527 | 821b78f578f55c0251f5d4a6f08768195c82e76f429ee2e82d53a63dde110706 | 2026-12-04 00:25:52 |
| app.manifest | 801 | 82f9df1d5dcda16ae0abdc745ddac86c63914afd4def6e0385852c55615de9c2 | 2026-12-03 17:41:07 |
| src\AssemblyInfo.cs | 796 | 7582cbe98aef6afa1b2cd51ddd71423759fe07110505d9b21e63b2dcfe7bb4e0 | 2026-12-04 00:25:11 |
| src\Core.cs | 25660 | 6e467985c536584a9cadf30669b37868df965bc9039a711ff4a18b8410c3ba95 | 2026-12-04 00:24:56 |
| src\Scan.cs | 40490 | 161283d50a891f9a8cd84909483a9a261e4f9f7879c769adf102f6a5ffb4d246 | 2026-12-03 16:01:33 |
| src\Apply.cs | 59416 | 615cb79667ad461b44c94c40ed87fccf471a03ceaa3af2864f44d35af5a9ed82 | 2026-12-03 12:20:34 |
| src\Program.cs | 36275 | f2daa599efb3720be6e4a15617ea7ef5efb39de4e8b89c0e48daa042502e4d0f | 2026-12-04 00:24:45 |
| src\Select.cs | 21183 | 49067590244dcd1f575860c81ef354f2803392a8e577fe466bbf2dd5b18eb5f3 | 2026-12-03 15:53:11 |
| src\Watch.cs | 9992 | 00eede28ebfd63f00170c9bb1ff92362ac7f16bcaa4fae46eff6f86e936ee829 | 2026-12-03 12:24:21 |
| src\Gui.cs | 85711 | 3b0603bd6125b07259eed297db27867e211fbf571b0edb46c9835b0616ca84bf | 2026-12-04 00:24:46 |
| src\Ui.cs | 41737 | b1fefb1bcf5bac043b17cc9305254e5ca41860b7cfcf8b33ced781caed54eac7 | 2026-12-04 00:08:52 |

## v1.6.0 相对 v1.5.0 的变化

- **图形界面**：双击 exe 直接打开 Windows 窗口，四个标签页（体检 / 净化 / 自检 / 恢复），复用同一套引擎；命令行用法与退出码语义不变。
- **恢复页「回滚上次净化」改绿色系**：复用既有 Success 令牌（浅绿底 / 绿描边 / 绿字），语义 = 可安全还原。
- **版本号写进 exe 本体**：`src\AssemblyInfo.cs` 提供 AssemblyVersion / FileVersion / InformationalVersion = 1.6.0.0，exe「属性 → 详细信息」可见；新增 `--version`，`--help` 首行与窗口标题也带版本号。
- **发布文件名带版本号**：`sginput_purify-1.6.0.exe`、`sginput_purify-1.6.0.zip`。
- **README**：换成 v1.6.0 下载信息，删除两张命令行界面截图（scan.jpg / purify-plan.jpg），保留图形界面截图。

已知边界（诚实口径）：

- 图形界面复用引擎，但引擎在界面路径上的真机验收只覆盖 `guitest` + `tools\gui-test.ps1` + 抓帧脚本，不等于所有用户机器的输入法环境都验过。
- 本工具**不改**搜狗自己的远程投递开关（那需要改它的数据库），hosts + 防火墙是等效封堵，不等于关掉开关。
- 防火墙规则按程序绝对路径匹配，搜狗换版本号目录后需重跑一次（哨兵的周期兜底会做这件事）。

