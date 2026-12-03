# 搜狗输入法净化工具（sginput_purify）

[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](LICENSE)
**最新已发布版本 v1.5.0（2026-12-03）** — 交互勾选界面里「禁止网络连接」默认不勾选（防火墙出站阻断、hosts 屏蔽两组），并修复 `--keep-cloud` / `--keep-tool` 进程豁免永不命中的 bug（此前会导致 verify 误报回潮、净化时误杀云输入组件）。

**仓库开发版 v1.6.0（未发布）** — 双击 exe 直接打开**图形界面**：Windows 窗口，四个标签页（体检 / 净化 / 自检 / 恢复），用鼠标点选就能完成体检、勾选净化、自检与回滚。底层仍是同一套引擎，**命令行用法与退出码语义一字未改**，计划任务与既有脚本照旧可用。

下载（已发布 v1.5.0）：[Releases 页面](https://github.com/kizemo/sginput_purify/releases/tag/v1.5.0) → `sginput_purify.exe`（88,576 B，SHA256 `D4E2E06877C7C36DFF709C84806D76E2E69236DE9B9F31C1F434A077FA77A0D8`）；需要源码与文档取同页 `sginput_purify-1.5.0.zip`（823,436 B，SHA256 `39b28f6bce34becb8653afda5f688cab583dca6889fd087fce739a5562ab359d`）。

把搜狗输入法带进来的广告和推广组件移进隔离区，留下输入法本身。Windows 单文件图形界面工具，约 120 KB，无需安装，不修改搜狗程序文件的内容。

> 本项目不破解搜狗输入法。它只在你自己的电脑上，把你已安装的文件挪个位置，随时可以挪回来。详见[法律免责声明](#法律免责声明)。

## 解决什么问题

搜狗输入法安装后会带上一些与输入无关的组件：广告弹窗引擎（biz_center）、游戏中心（game_center）、PDF 工具、系统美化、宠物组件等。它们在后台运行、弹广告、占磁盘。网上流传的教程是直接删文件——删错了输入法会坏，删了也可能被更新装回来。

本工具的做法是隔离而不是删除：把选中的组件目录整体搬到搜狗安装目录旁的 `Components.purified` 隔离区，同时写一份清单，记录每个文件的原位置。想恢复，一条命令原样搬回。

## 特点

- **图形界面（v1.6.0 开发版）**：双击 exe 就是一个 Windows 窗口，四个标签页依次是「体检」（组件体积、进程与服务状态）、「净化」（生成处置计划、逐项勾选、执行）、「自检」（复核回潮/异常）、「恢复」（按清单回滚）。底部实时日志面板、顶部状态栏与进度条。命令行动作与图形界面**共用同一套引擎**，不是两套实现。
- 勾选式清理：列出全部可清理项，逐项勾选，只动被勾选的；网络阻断项默认不勾、其余默认勾上（v1.5.0 起）。命令行菜单仍保留（`sginput_purify.exe menu`）。
- 三档力度：light / balanced（默认）/ aggressive，也可以用 `--only` / `--except` 精确到项。
- 隔离可回滚：文件只搬不删，注册表改动记录在清单里，`restore` 按清单还原。
- 先演后动：`--dry-run` 预览处置计划，确认后再执行。
- 重启兜底：被占用的目录登记 MoveFileEx 重启搬离，重启后用 `verify` 复查。
- 不碰输入核心：输入法主程序、词库、输入引擎在任何档位下都不处置。
- 单文件约 120 KB：一个 exe，靠 Windows 自带的 .NET Framework 4.x 运行，不用另装运行时。内嵌管理员清单，双击自动请求提权（UAC）。
- 开源可审计：C# 源码全部在仓库里，`build.cmd` 用系统自带的 csc 就能编译。
- 可选断网：`--block-network` 从三个方向掐断搜狗的下发与回潮通道——按程序下防火墙规则、按域名写 hosts、清理回潮暂存区；三类动作都写进处置清单，`restore` 可撤销。
- 云功能与防偷跑可以兼得：云服务域名和下发域名是两套通道，工具按域名分层——云功能照常放行，下发通道照样封死（见[云输入 / 云词库 / 账号同步](#云输入--云词库--账号同步保住功能又不让搜狗偷跑)）。
- 常驻哨兵（v1.4.0）：`watch` 用文件事件盯着搜狗的投递配置库、安装目录和各用户的回潮暂存区，新下发域/回潮件落盘后秒级重跑净化；每 120 分钟周期兜底，平时几乎零开销。

## 下载与使用

从 [Releases](https://github.com/kizemo/sginput_purify/releases) 下载 `sginput_purify.exe`（最新已发布为 [v1.5.0](https://github.com/kizemo/sginput_purify/releases/tag/v1.5.0)；同页另有含源码与文档的 `sginput_purify-1.5.0.zip`）。v1.6.0 图形界面版尚在仓库开发中，尚未发布。

1. 双击运行，确认 UAC 提权。（如果你的系统把 UAC 整个关了——即 `HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System` 里的 `EnableLUA=0`——就不会弹窗，但此时进程本来就持有完整管理员权限，净化照常完成。）
2. **图形界面**：双击后直接进窗口——「体检」页点「开始体检」看现状，「净化」页点「生成净化计划」，在清单里逐项勾选（网络阻断两组默认不勾，要断网就手动勾上），再点「执行净化」。
3. 被占用的目录会登记为重启后搬离。重启一次，用「自检」页或命令行 `verify` 复查结果。
4. 想恢复：「恢复」页点「回滚上次净化」，或命令行 `sginput_purify.exe restore --yes`。

命令行菜单仍然可用：`sginput_purify.exe menu`（原交互菜单，行为不变）。

处置清单固定写在 `C:\ProgramData\SogouInputPurify\purify-manifest.json`（机器级唯一台账，换个目录运行 exe 也不会分叉）；要指定别的清单文件用 `--manifest`。

命令行用法：

```
sginput_purify.exe scan --dry-run
sginput_purify.exe purify --profile balanced --yes
sginput_purify.exe verify
sginput_purify.exe restore --yes
sginput_purify.exe watch --profile balanced --yes --block-network --keep-cloud
sginput_purify.exe gui                 # 显式打开图形界面（双击 exe 等价于此）
sginput_purify.exe menu                # 显式打开控制台菜单
```

其它选项：`--scope full|file|reg`、`--only 1,3-5`、`--except 2,4`、`--keep-cloud`、`--block-network`、`--keep-broker`、`--root <安装目录>`、`--manifest <清单路径>`、`--report <报告路径>`。`watch` 复用 `purify` 的全部选项（常驻模式无法交互勾选，等效自动 `--yes`）。完整说明见 `--help`。

## 图形界面（v1.6.0 开发版）

界面复用已有引擎（`Scanner.Scan` / `Planner.Build` / `Applier.Apply` / `Applier.Restore` / `verify`），引擎代码一行未改；图形界面把引擎的控制台输出接管到日志面板，所以你看到的每一行都和命令行输出同源。

界面采用「青灰临床台」主题：浅色应用栏，深青强调色只用于主操作与当前选中；「回滚上次净化」用绿色系，表示这是一步可以安全还原的操作。

| 标签页 | 能做什么 |
|---|---|
| 体检 | 扫出组件清单（名称、体积、版本、判定理由）与搜狗相关进程、服务、自启项、计划任务；写体检报告 |
| 净化 | 选档位（light / balanced / aggressive）与选项 → 生成处置计划（分组列出每个动作的对象、体积、理由）→ 逐项勾选（全选 / 全不选 / 反选）→ 统计「已选 N / M 项，预计释放 X」→ 二次确认后执行 |
| 自检 | 复核净化结果，标出回潮 / 异常 / 待重启 / 已保留的项 |
| 恢复 | 按处置清单把上次净化做过的一切原样撤销：组件搬回原位、注册表还原、hosts 与防火墙规则撤销 |

几条口径：

- **默认勾选与命令行完全一致**：网络阻断两类（防火墙出站阻断、hosts 屏蔽）默认不勾，其余默认勾上；网络项在清单里带「（默认不勾，需手动勾选）」提示。
- **「保留云输入」默认勾上**（云词库 / 账号同步），「保留 SGTool」「保留渲染器 SGRender」「保留手写输入」「彻底档」默认不勾。
- **只隔离不删除**：执行前有确认框，明示「组件会被移到隔离区、不是删除，随时可还原」「输入法本体、词库、皮肤、TSF 输入核心不受影响」。
- **耗时操作全在后台线程**，界面不假死；执行期间状态栏显示进度。
- 净化 / 回滚需要管理员权限；不是管理员时按钮置灰，其余只读功能照常可用。

图形界面自带一套无头自检（`sginput_purify.exe guitest`）：真实建窗口、真实点按钮、真实跑引擎，并对「点了有没有真的触发任务」逐项断言；验收脚本 `tools\gui-test.ps1` 还会用坏样本（空目录）反证「判据不是恒真」。

## 运行截图

体检（scan）输出：组件体积、版本与判定逐项列出，附搜狗相关进程与服务状态。

![扫描输出：组件清单与判定](docs/images/scan.jpg)

交互菜单选择「执行净化」后，先列出 balanced 档计划：每项动作标注类型、对象、体积与理由。

![交互菜单与 balanced 档净化计划](docs/images/purify-plan.jpg)

图形界面「体检」页（v1.6.0 开发版，青灰主题）：

![图形界面：体检页](docs/images/gui-main.png)

图形界面「恢复」页：「回滚上次净化」是绿色系按钮，和青灰主题一致。

![图形界面：恢复页与回滚按钮](docs/images/gui-restore.png)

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

1. **按程序拦**：给下发/拉取进程下 Windows 防火墙出站阻断规则（规则名前缀 `sginput_purify_block_`）——`SGTool.exe`、`SGDownload.exe`、`SGBizLauncher.exe`、`userNetSchedule.exe`、`SogouToolkits.exe`、`sgfeedbackhelper.exe`，外加输入法核心 `SogouImeBroker.exe`（它 7×24 常驻，是回潮链上的关键一环）。`SogouCloud.exe`（云功能客户端）不在此列，除非你刻意不给它放行。
2. **按域名拦**：往系统 hosts 写 `0.0.0.0 <域名>`（每行带 `# sginput_purify` 标记）——`download.pinyin.sogou.com`、`dl.pinyin.sogou.com`、`ime.gtimg.com`、`pro.cdn.ime.sogou.com`、`master-proxy.shouji.sogou.com`、`push-service-pc.sginput.qq.com`、`srv.android.shouji.sogou.com`，并在运行时从搜狗自己的下发配置库里自动发现更多域名（自动发现的域名会先过一遍云服务白名单，不会误伤云功能）。
3. **清暂存区**：把**每个用户**的 `%TEMP%\sgrepairbackup*` 里已经下载好的组件副本移进隔离区 `Components.purified\staging\sgrepairbackup-<用户名>`（枚举全部用户的 Temp，目录带用户后缀防冲突），不给它装回原位的机会。

```
sginput_purify.exe purify --profile balanced --yes --block-network
```

- 默认不勾（v1.5.0 起）：交互勾选界面里，防火墙出站阻断与 hosts 屏蔽两组默认不勾，其余项默认勾上；要断网就手动勾上这两组（或按 `a` 全选）。`--yes`、`watch`、巡检等非交互路径不受影响——带 `--block-network` 就按计划全部执行。
- 幂等：防火墙规则、hosts 行、暂存区清理重复运行都不会叠加。
- 可撤销：三类动作都写进处置清单，`restore` 按清单删除防火墙规则、删掉 hosts 行、把暂存副本搬回原位。
- `--keep-cloud` / `--keep-tool`：保留哪个组件，就是「这次不隔离它 + 把以前隔离走的放回原位 + 把它身上的防火墙阻断解掉」。v1.3.0 之前的 `--keep-*` 只做到第一件事，等于没真正恢复。
- `--keep-broker` 保留输入法核心 `SogouImeBroker.exe` 的联网（代价是防回潮的那一环被削弱；本地输入不受影响）。
- 边界：防火墙规则按程序绝对路径匹配，搜狗换到新版本号目录后旧规则不覆盖新路径，重跑一次即可。新启用的下发域名：常驻哨兵 `watch`（见下）靠文件事件秒级发现并处置；没开哨兵时，120 分钟巡检任务也会重新发现并封堵。本工具不改搜狗自己的下发开关（那要改它的数据库），所以这里是等效封堵，不是关开关。

开发过程与真机取证记录见 `docs\handoff-20261202.md`。

## 云输入 / 云词库 / 账号同步：保住功能，又不让搜狗偷跑

搜狗的「云功能」和「偷偷下载组件」走的是**两套互不相干的通道**——这就是两者能同时保住的原因。工具按域名把两者分开处置：

| 通道 | 对象 | 处置 |
|---|---|---|
| 云功能（要保住） | `SogouCloud.exe` 出站 + 11 个云服务域：`cloud.pinyin.sogou.com`、`config.pinyin.sogou.com`、`ping.pinyin.sogou.com`、`ime.sogou.com`、`account.sogou.com`、`get.sogou.com`、`longca.pinyin.sogou.com`、`qqcenter.pinyin.sogou.com`、`sugg.pinyin.sogou.com`、`www.sogou.com`、`sec.sginput.qq.com` | 全部放行；`SogouCloud.exe` 放回原位、不拦出站 |
| 下发 / 推广（要挡住） | 7 个下发域：`download.pinyin.sogou.com`、`dl.pinyin.sogou.com`、`ime.gtimg.com`、`pro.cdn.ime.sogou.com`、`master-proxy.shouji.sogou.com`、`push-service-pc.sginput.qq.com`、`srv.android.shouji.sogou.com` + 7 个下发/自愈程序（含 `SogouImeBroker.exe`） | hosts 屏蔽 + 防火墙出站阻断 + 文件隔离 |

恢复云功能：

```
sginput_purify.exe purify --profile balanced --yes --block-network --keep-cloud
```

- 云链路已实测：`SogouCloud.exe` 起进程后与 `config.pinyin.sogou.com` / `ime.sogou.com` 的 TLS 连接已建立；7 个下发域的 DNS 全部解析为 `0.0.0.0`，11 个云服务域正常解析。
- 候选栏里到底出不出现云候选、词库有没有同步、账号能不能登录，要你在输入法界面里实测——这一点工具自己证明不了。
- 若某个云功能仍不通，先看 hosts 里是不是多屏蔽了它的域名；hosts 是**按行**屏蔽的，删掉那一行即可恢复该域名（例如用记事本打开 `C:\Windows\System32\drivers\etc\hosts`）。

### 兜底：常驻哨兵 + 每 120 分钟巡检（v1.4.0）

回潮是搜狗在半夜自愈窗口干的，它还可能换**清单外的新域名**下发。v1.4.0 提供两层兜底，都幂等（跑多少次都一样）：

**① 常驻哨兵 `watch`（推荐）——秒级处置：**

```
sginput_purify.exe watch --profile balanced --yes --block-network --keep-cloud
```

- 用文件事件盯三类落点：搜狗投递配置库（`C:\ProgramData\SogouInput\SGBizConfig`，新下发域的源头）、安装根与版本目录（回潮 exe）、各用户的 `%TEMP%\sgrepairbackup*` 暂存区（回潮弹药库）。
- 防抖 3 秒 + 节流 20 秒：事件静默 3 秒才跑一次净化，两次净化至少间隔 20 秒；没有动静时几乎零开销。
- 每 120 分钟周期兜底一次（与巡检同口径，避免系统资源占用过多）。
- 每次净化整条复用已真机验证的 `purify` 路径（扫描→计划→执行→自检），不另写发现/封堵逻辑。
- 单实例：跨账户互斥（SYSTEM / 管理员），重复启动直接退出。
- 建议注册为计划任务 `sginput-purify-cloudwatch`（SYSTEM，开机自启 + 每 120 分钟复活一次，无运行时长限制）。日志：`C:\ProgramData\SogouInputPurify\reports\sginput_purify.log`。

**② 巡检任务 `sginput-purify-cloudguard`（后备）——每 120 分钟一次：**

- 任务名：`sginput-purify-cloudguard`，身份 SYSTEM，每 120 分钟一次
- 动作：`purify --profile balanced --yes --block-network --keep-cloud`
- 日志：`C:\ProgramData\SogouInputPurify\reports\guard.log`

它做的事：重申 hosts 与防火墙规则、把回潮下载回来的组件重新隔离、清掉各用户的 `%TEMP%\sgrepairbackup*`。哨兵万一被搜狗杀掉，巡检也会在 120 分钟内把防线补回来；哨兵任务自身同样每 120 分钟自动复活。

不想要兜底就删掉对应任务：

```
Unregister-ScheduledTask -TaskName 'sginput-purify-cloudwatch' -Confirm:$false
Unregister-ScheduledTask -TaskName 'sginput-purify-cloudguard' -Confirm:$false
```

（任务名里不要带 `sogou`——本工具会禁用搜狗自己的计划任务，名字撞上会让巡检把自己关掉。）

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
