# 搜狗输入法净化工具（sginput_purify）

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)

把搜狗输入法带进来的广告和推广组件移进隔离区，留下输入法本身。Windows 单文件控制台工具，66 KB，无需安装，不修改搜狗程序文件的内容。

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
- 单文件 66 KB：一个 exe，靠 Windows 自带的 .NET Framework 4.x 运行，不用另装运行时。内嵌管理员清单，双击自动请求提权（UAC）。
- 开源可审计：C# 源码全部在仓库里，`build.cmd` 用系统自带的 csc 就能编译。
- 可选断网：`--block-network` 给云端下发进程加 Windows 防火墙出站阻断规则，`restore` 一并撤销；重复运行不会叠加同名规则。

## 下载与使用

从 [Releases](https://github.com/kizemo/sginput_purify/releases) 下载 `sginput_purify.exe`。

1. 双击运行，确认 UAC 提权。
2. 进入交互菜单：先扫描（scan）查看可清理项，再净化（purify）逐项勾选执行。默认勾选 balanced 档。
3. 被占用的目录会登记为重启后搬离。重启一次，用验证（verify）复查结果。
4. 想恢复：菜单里的恢复（restore），或命令行 `sginput_purify.exe restore`。

处置清单固定写在 `C:\ProgramData\SogouInputPurify\purify-manifest.json`（机器级唯一台账，换个目录运行 exe 也不会分叉）；要指定别的清单文件用 `--manifest`。

命令行用法：

```
sginput_purify.exe scan --dry-run
sginput_purify.exe purify --profile balanced --yes
sginput_purify.exe verify
sginput_purify.exe restore --yes
```

其它选项：`--scope full|file|reg`、`--only 1,3-5`、`--except 2,4`、`--keep-cloud`、`--block-network`、`--root <安装目录>`、`--manifest <清单路径>`、`--report <报告路径>`。完整说明见 `--help`。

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
## 可选：掐断联网下发（--block-network）

搜狗的广告是云端下发的，负责下发/拉取的进程是 `SogouCloud.exe`（云服务）和 `SGTool.exe`（皮肤与工具）。加上 `--block-network` 后，`purify` 会给这两个程序各下**一条 Windows 防火墙出站阻断规则**（规则名前缀 `sginput_purify_block_`），把组件回潮后的下发通道一起掐掉。

```
sginput_purify.exe purify --profile balanced --yes --block-network
```

- 组件已被搬进隔离区、文件当前不在原位时，规则照样创建：哪天搜狗自更新把它下载回原路径，当天就被拦住。
- `--keep-cloud` / `--keep-tool` 保留哪个组件，就不给它下规则，不会出现「说保留却又断网」。
- 幂等：规则已在位就跳过，重复运行不会在防火墙里堆同名规则。
- 可撤销：规则名写进处置清单，`restore` 按名删除。
- 边界：规则按程序绝对路径匹配。搜狗换到新版本号目录（例如 `16.10.0.xxxx` 变了）后，旧路径上的规则不覆盖新路径，重跑一次即可；要按域名或目录通配加宽，请自行在防火墙里设置。

## 一次真机运行记录

2026/12/02，一台 Win11 机器，balanced 档：

- 第一轮 21 项处置计划：19 项当场移入隔离区，2 项（biz_center、game_center，共 55.48 MB）因文件被占用转重启兜底，0 失败。
- 当天下午搜狗把几个组件重新下载了回来（回潮已实测确认，不是推测）。当晚用修好的新版重跑，又隔离了扩展功能管理器 SogouComMgr.exe，0 失败。隔离区现有 12 个容器、196253033 字节（约 187.16 MB）。
- 自造夹具测试 60 通过 / 0 失败。夹具是自建目录，不是搜狗真实文件。

诚实边界：重启兜底的实际效果仍未验证——这台机器截至发布还没有重启过，biz_center / game_center 还等一次重启才能搬离；搜狗确实会在自更新时把组件装回来，这一点已实测确认，工具只能隔离、无法禁止它重新下载；安全软件的 HIPS 可能拦截搬移操作（推断，未逐项证实）。

## 从源码构建

Windows 10/11 即可（系统自带 .NET Framework 4.x 的 csc 编译器），不需要 .NET SDK：

```
build.cmd
```

产物在 `dist\sginput_purify.exe`。源码在 `src\`（Program / Core / Scan / Apply / Select 五个文件），`app.manifest` 是管理员权限清单。

## 仓库结构

```
src\      C# 源码
docs\     方案评估、净化设计、开发交接记录、运行截图
tools\    夹具测试与诊断脚本
build.cmd 构建脚本
```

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
