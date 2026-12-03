# 搜狗输入法净化工具（sginput_purify）

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

把搜狗输入法带进来的广告和推广组件移进隔离区，留下输入法本身。Windows 单文件控制台工具，72 KB，无需安装，不修改搜狗程序文件的内容。

> 本项目不破解搜狗输入法。它只在你自己的电脑上，把你已安装的文件挪个位置，随时可以挪回来。详见[法律免责声明](#法律免责声明)。

## 解决什么问题

搜狗输入法安装后会带上一些与输入无关的组件：广告弹窗引擎（biz_center）、游戏中心（game_center）、PDF 工具、系统美化、宠物组件等。它们在后台运行、弹广告、占磁盘。网上流传的教程是直接删文件——删错了输入法会坏，删了也可能被更新装回来。

本工具的做法是隔离而不是删除：把选中的组件目录整体搬到搜狗安装目录旁的 `Components.purified` 隔离区，同时写一份清单，记录每个文件的原位置。想恢复，一条命令原样搬回。

## 特点

- 勾选式清理：列出全部可清理项，逐项勾选，只动被勾选的。交互界面是控制台菜单，不是图形窗口。
- 三档力度：light / balanced（默认）/ aggressive，也可以用 `--only` / `--except` 精确到项。
- 隔离可回滚：文件只搬不删，注册表改动记录在清单里，`restore` 按清单还原。
- 先演后动：`--dry-run` 预览处置计划，确认后再执行。
- 重启兜底：被占用的目录登记 MoveFileEx 重启搬离，重启后用 `verify` 复查。
- 不碰输入核心：输入法主程序、词库、输入引擎在任何档位下都不处置。
- 单文件 72 KB：一个 exe，靠 Windows 自带的 .NET Framework 4.x 运行，不用另装运行时。内嵌管理员清单，双击自动请求提权（UAC）。
- 开源可审计：C# 源码全部在仓库里，`build.cmd` 用系统自带的 csc 就能编译。
- 可选断网：`--block-network` 从三个方向掐断搜狗的下发与回潮通道——按程序下防火墙规则、按域名写 hosts、清理回潮暂存区；三类动作都写进处置清单，`restore` 可撤销。

## 下载与使用

从 [Releases](https://github.com/kizemo/sginput_purify/releases) 下载 `sginput_purify.exe`。

1. 双击运行，确认 UAC 提权。（如果你的系统把 UAC 整个关了——即 `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System` 里的 `EnableLUA=0`——就不会弹窗，但此时进程本来就持有完整管理员权限，净化照常完成。）
2. 进入交互菜单：先扫描（scan）查看可清理项，再净化（purify）逐项勾选执行。默认勾选 balanced 档。
3. 被占用的目录会登记为重启后搬离。重启一次，用验证（verify）复查结果。
4. 想恢复：菜单里的恢复（restore），或命令行 `sginput_purify.exe restore --yes`。

处置清单固定写在 `C:\ProgramData\SogouInputPurify\purify-manifest.json`（机器级唯一台账，换个目录运行 exe 也不会分叉）；要指定别的清单文件用 `--manifest`。

命令行用法：

```
sginput_purify.exe scan --dry-run
sginput_purify.exe purify --profile balanced --yes
sginput_purify.exe verify
sginput_purify.exe restore --yes
```

其它选项：`--scope full|file|reg`、`--only 1,3-5`、`--except 2,4`、`--keep-cloud`、`--block-network`、`--keep-broker`、`--root <安装目录>`、`--manifest <清单路径>`、`--report <报告路径>`。完整说明见 `--help`。

## 运行截图

体检（scan）输出：组件体积、版本与判定逐项列出，附搜狗相关进程与服务状态。

![扫描输出：组件清单与判定](docs/images/scan.jpg)

交互菜单选择「执行净化」后，先列出 balanced 档计划：每项动作标注类型、对象、体积与理由。

![交互菜单与 balanced 档净化计划](docs/images/purify-plan.jpg)

## balanced 档默认处置什么

| 组件 | 说明 |
|---|---|
| biz_center | 广告弹窗引擎 |
| biz_pdf | PDF 工具 |
| game_center | 游戏中心 |
| systembeautify | 系统美化 |
| isgpet | 宠物组件 |
| IChat / PicFace / SogouFlash | 其它附带组件 |
| SogouComMgr.exe | 扩展功能管理器。默认勾选；隔离后部分扩展功能不可用，介意的话取消勾选 |

默认保留 HandInput（手写输入）、SGRender（渲染组件）和全部输入核心。SGRender 一旦被隔离，候选窗将无法显示，所以默认不勾选。

## 可选：掐断联网下发与回潮（--block-network）

搜狗的组件是云端下发的，而且被净化掉的组件会被它**自己下载回来**——先落到 `%TEMP%\sgrepairbackup`，再装回原路径。只靠防火墙拦「被下载程序自己的联网」是拦不住的，因为真正在下载的是另一个常驻进程。

加上 `--block-network` 后，`purify` 会同时做三件事：

1. **按程序拦**：给下发/拉取进程下 Windows 防火墙出站阻断规则（规则名前缀 `sginput_purify_block_`）——`SogouCloud.exe`、`SGTool.exe`、`SGDownload.exe`、`SGBizLauncher.exe`、`userNetSchedule.exe`、`SogouToolkits.exe`、`sgfeedbackhelper.exe`，外加输入法核心 `SogouImeBroker.exe`（它 7×24 常驻，是回潮链上的关键一环）。
2. **按域名拦**：往系统 hosts 写 `0.0.0.0 <域名>`（每行带 `# sginput_purify` 标记）——内置 `download.pinyin.sogou.com`、`dl.pinyin.sogou.com`、`ime.gtimg.com`，并在运行时从搜狗自己的下发配置库里自动发现更多域名。
3. **清暂存区**：把 `%TEMP%\sgrepairbackup` 里已经下载好的组件副本移进隔离区 `Components.purified\staging\sgrepairbackup`，不给它装回原位的机会。

```
sginput_purify.exe purify --profile balanced --yes --block-network
```

- 幂等：防火墙规则、hosts 行、暂存区清理重复运行都不会叠加。
- 可撤销：三类动作都写进处置清单，`restore` 按清单删除防火墙规则、删掉 hosts 行、把暂存副本搬回原位。
- `--keep-cloud` / `--keep-tool` 保留哪个组件，就不给它下规则，不会出现「说保留却又断网」。
- `--keep-broker` 保留输入法核心 `SogouImeBroker.exe` 的联网（代价是云输入、云词库、账号同步失效；本地输入不受影响）。
- 边界：防火墙规则按程序绝对路径匹配，搜狗换到新版本号目录后旧规则不覆盖新路径，重跑一次即可。hosts 只覆盖已知域名，搜狗启用新域名下发时同样要重跑一次 `purify --block-network` 重新发现。本工具不改搜狗自己的下发开关（那要改它的数据库），所以这里是等效封堵，不是关开关。

开发过程与真机取证记录见 `docs\handoff-20261202.md`。

## 法律免责声明

- 本项目不破解搜狗输入法：不修改搜狗任何程序文件的内容，不绕过授权、付费或激活机制，不解除任何功能限制。
- 工具做的唯一事情是：在你自己的电脑上，把你已安装的搜狗组件目录移动到隔离区，并保留完整回滚能力。这属于你对自己设备上文件的正常管理。
- 本仓库不包含搜狗输入法的任何二进制文件、词库或安装程序。
- 输入核心（主程序、词库、输入引擎）在任何档位下都不处置。
- 本项目与搜狗、腾讯无任何关联，未获其背书。搜狗、搜狗输入法等商标归其各自所有者。
- 软件按「现状」提供，不作任何明示或暗示担保。使用风险自负；操作前建议先用 `--dry-run` 预览，出问题用 `restore` 回滚。

## 许可证

[MIT](LICENSE)

问题与想法请提 [Issues](https://github.com/kizemo/sginput_purify/issues)。
