using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace SgPurify
{
    // ------------------------------------------------------------------
    // 图形界面层（v1.6.0）
    //   目标：把控制台工具变成「双击就能点」的应用界面，同时不破坏既有 CLI 契约
    //   （计划任务、夹具验收、退出码、stdout 重定向全部原样保留）。
    //
    //   实现要点：
    //   1. 复用同一套引擎（Scanner / Planner / Applier / Program.DoVerify），
    //      不复制净化逻辑——界面只是这些函数的一层壳。
    //   2. 控制台输出接管：Console.Out 换成 UiWriter，引擎里现成的
    //      Console.WriteLine / Log.* 全部自动流进界面日志面板，无需改引擎。
    //   3. 长耗时动作（体检 / 净化 / 回滚 / 自检）一律放后台线程，界面不卡死。
    //   4. 勾选语义与 CLI 保持同一口径：网络阻断项（fwBlock / hostsBlock）默认不勾，
    //      判定直接用 SelState.IsNetworkBlock，不另写一套。
    //   5. exe 仍是 console 子系统（不是 winexe）：双击时自带控制台窗口由
    //      ConsoleHider 独占判定后隐藏；保留 console 子系统才能让 cmd /c 与
    //      PowerShell 调用运算符都等待进程并取回真实退出码（探针实测结论）。
    // ------------------------------------------------------------------

    // 把控制台输出接管到界面（引擎代码一行不用改）
    class UiWriter : TextWriter
    {
        MainForm _f;
        StringBuilder _sb = new StringBuilder();
        object _lock = new object();

        public UiWriter(MainForm f) { _f = f; }

        public override Encoding Encoding { get { return Encoding.UTF8; } }

        public override void Write(char value) { lock (_lock) { _sb.Append(value); } }
        public override void Write(string value) { if (!string.IsNullOrEmpty(value)) lock (_lock) { _sb.Append(value); } }

        public override void WriteLine(string value)
        {
            string s;
            lock (_lock)
            {
                _sb.Append(value ?? "");
                s = _sb.ToString();
                _sb.Length = 0;
            }
            _f.AppendLog(s);
        }

        public override void WriteLine()
        {
            string s;
            lock (_lock)
            {
                s = _sb.ToString();
                _sb.Length = 0;
            }
            _f.AppendLog(s);
        }
    }

    // 计划列表里的一行：分组标题行 or 可勾选的动作行
    class PlanRow
    {
        public bool IsHeader;
        public string Text;
        public PlannedAction Action;
        public bool Checked;        // 是否已勾选（自绘列表用）
        public string Tag;          // 行尾提示（如「有代价」「默认不勾」）
        public string TagTone;      // 提示语气：warn / 空
    }

    public static class Gui
    {
        // GUI 主入口。由 Program.Main 在 mode=gui 时调用（此时已是 STA 线程）。
        public static int Run(Options o, string manifestPath, string reportDir)
        {
            try
            {
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
            }
            catch { }

            ConsoleHider.HideIfOwned();
            Application.Run(new MainForm(o, manifestPath, reportDir, false));
            return 0;
        }

        // ------------------------------------------------------------------
        // GUI 无头自检（mode=guitest）
        //   真实创建窗口、真实点按钮、真实跑引擎；只把模态确认框改成自动确认。
        //   破坏性动作只在 --scope file + 自造夹具（--root）下发生。
        //   判据有好样本也有坏样本：组件表/计划表/自检表必须有数据，
        //   网络阻断项必须默认不勾，且快照画面颜色数 >= 8（防「0 命中=生效」）。
        // ------------------------------------------------------------------
        public static int SelfTest(Options o, string manifestPath, string reportDir)
        {
            List<string> lines = new List<string>();
            int fail = 0;
            MainForm f = null;
            try
            {
                try
                {
                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                }
                catch { }

                f = new MainForm(o, manifestPath, reportDir, true);
                f.Show();
                Application.DoEvents();

                Action<string, bool, string> chk = delegate(string name, bool ok, string detail)
                {
                    string line = (ok ? "[PASS] " : "[FAIL] ") + name + (string.IsNullOrEmpty(detail) ? "" : "  (" + detail + ")");
                    lines.Add(line);
                    if (!ok) fail++;
                };

                // 0) 每次点按钮都要确认「真的点了」：
                //    ButtonBase.PerformClick() 在按钮所在 TabPage 不是当前页时会静默不触发
                //    （Control.CanSelect == false），不校验任务号递增就会出现「点了没反应、判据却全绿」的假通过。
                Func<string, Action, int, bool> runStep = delegate(string name, Action click, int timeoutMs)
                {
                    int before = f.TaskSeq;
                    click();
                    bool started = f.TaskSeq > before;
                    chk(name + "：按钮真的触发了后台任务", started,
                        started ? ("任务号=" + f.TaskSeq) : "任务号没有增加，按钮没点上");
                    if (!started) return false;
                    bool done = f.WaitIdle(timeoutMs, before + 1);
                    chk(name + "：任务在 " + (timeoutMs / 1000) + " 秒内完成", done, "");
                    return done;
                };

                // 1) 体检：点真实按钮，走真实引擎
                runStep("体检", delegate { f.ClickScan(); }, 120000);
                chk("组件清单有数据", f.CompRowCount > 0, "行数=" + f.CompRowCount);
                chk("进程/服务清单有数据", f.ProcRowCount > 0, "行数=" + f.ProcRowCount);

                // 2) 生成计划（scope=file：只隔离文件，破坏性动作限定在这个范围）
                runStep("生成计划", delegate { f.ClickBuildPlan(); }, 120000);
                chk("计划按钮切页后确实可点（CanSelect）", f.PlanButtonCanSelect, f.PlanButtonState);
                chk("计划里有可执行项", f.PlanActionCount > 0, "动作数=" + f.PlanActionCount);
                chk("默认全部勾选（未勾断网时计划里没有网络项）",
                    f.PlanCheckedCount == f.PlanActionCount, "已勾=" + f.PlanCheckedCount + "/" + f.PlanActionCount);
                chk("计划统计文字含「已选」", f.PlanStatText.Contains("已选"), f.PlanStatText);

                // 3) 勾上「断网」并临时切到 scope=full 重建计划 → 网络阻断项必须默认不勾
                //    引擎在 scope=file 下会过滤掉网络项（Scan.cs:800-810），要验网络项必须切 full；
                //    这一步只生成计划、不执行任何动作，破坏性动作仍限定在 file 范围。
                f.SetBlockNetwork(true);
                f.SetScope("full");
                runStep("勾断网后重建计划", delegate { f.ClickBuildPlan(); }, 120000);
                chk("计划里出现网络阻断项", f.NetworkItemCount > 0, "网络项=" + f.NetworkItemCount);
                chk("网络阻断项默认不勾（与 CLI 口径一致）", f.NetworkCheckedCount == 0, "已勾=" + f.NetworkCheckedCount);
                // 缺陷4 地面真值：full 计划含多种 Kind（serviceDisable/regSet/网络项…），
                // 每个 Kind 切换必须有分组头行。抓帧曾见 regSet 头缺失，这里逐项核对。
                string mismFull = f.PlanStructureMismatch();
                chk("full 计划行结构与引擎计划一致（每个 Kind 切换都有分组头）", mismFull == null,
                    mismFull == null ? f.PlanRowsDump() : mismFull + " || " + f.PlanRowsDump());

                // 4) 回到 scope=file：后面的破坏性动作只允许 file 范围
                f.SetScope("file");
                f.SetBlockNetwork(false);
                runStep("回到 scope=file 重建计划", delegate { f.ClickBuildPlan(); }, 120000);
                chk("file 范围计划里没有网络项", f.NetworkItemCount == 0, "网络项=" + f.NetworkItemCount);
                chk("file 范围计划仍有可执行项", f.PlanActionCount > 0, "动作数=" + f.PlanActionCount);

                // 4.5) 计划行「点得动」：点一次该行勾选翻转，再点一次回到原值。
                //      只验数据不验可点 → 会出现「数据全对、但用户点不动」的假绿。
                bool b1, a1, b2, a2;
                int cntBefore = f.PlanCheckedCount;
                bool hit1 = f.ClickFirstPlanAction(out b1, out a1);
                chk("计划行点得动（点击后该行勾选翻转）", hit1 && a1 != b1,
                    "点击前=" + b1 + " 点击后=" + a1 + " 总勾选=" + cntBefore + "→" + f.PlanCheckedCount);
                bool hit2 = f.ClickFirstPlanAction(out b2, out a2);
                chk("再点一次恢复原状态（勾选数回到原值）", hit2 && a2 == b1 && f.PlanCheckedCount == cntBefore,
                    "再点后=" + a2 + " 期望=" + b1 + " 总勾选=" + f.PlanCheckedCount + "（原 " + cntBefore + "）");

                // 5) 自检
                runStep("自检", delegate { f.ClickVerify(); }, 120000);
                chk("自检表有输出行", f.VerifyRowCount > 0, "行数=" + f.VerifyRowCount);

                // 6) 日志面板确实收到了引擎输出
                chk("日志面板收到引擎输出", f.LogTextLength > 0, "字符数=" + f.LogTextLength);

                // 7) 界面快照（画面颜色数 < 8 视为空白，不算数）
                try
                {
                    string snap = Path.Combine(reportDir, "gui-snapshot-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".png");
                    int colors = f.SaveSnapshot(snap);
                    chk("界面快照已保存且画面非空白（颜色数 >= 8）", File.Exists(snap) && colors >= 8, "颜色数=" + colors + "  " + snap);
                    lines.Add("[INFO] 快照: " + snap);
                }
                catch (Exception ex) { chk("界面快照已保存且画面非空白（颜色数 >= 8）", false, ex.Message); }

                // 8) 净化 + 回滚：只在自造夹具上做（--scope file + --root 夹具）
                bool destructive = (f.Scope == "file" && !string.IsNullOrEmpty(f.RootOverride));
                if (destructive)
                {
                    runStep("净化", delegate { f.ClickPurify(); }, 180000);
                    chk("处置清单已生成", File.Exists(manifestPath), manifestPath);
                    chk("隔离区已生成（组件真的被移走了）", f.QuarantineRootExists(), "隔离区=" + f.QuarantineRootText);

                    runStep("回滚", delegate { f.ClickRestore(); }, 180000);
                    chk("回滚后处置清单仍在", File.Exists(manifestPath), manifestPath);
                }
                else
                {
                    lines.Add("[INFO] 未提供 --scope file，跳过破坏性动作（净化/回滚）");
                }
            }
            catch (Exception ex) { lines.Add("[FAIL] 自检异常: " + ex); fail++; }
            finally
            {
                try { if (f != null) f.RestoreConsole(); } catch { }
                try { if (f != null) f.Close(); } catch { }
            }

            string rep = Path.Combine(reportDir, "gui-selftest-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            try
            {
                if (!Directory.Exists(reportDir)) Directory.CreateDirectory(reportDir);
                using (StreamWriter w = new StreamWriter(rep, false, new UTF8Encoding(true)))
                {
                    w.WriteLine("GUI 无头自检  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    w.WriteLine("root   : " + (string.IsNullOrEmpty(o.RootOverride) ? "(真实系统)" : o.RootOverride));
                    w.WriteLine("scope  : " + o.Scope);
                    w.WriteLine("清单   : " + manifestPath);
                    w.WriteLine("");
                    foreach (string l in lines) w.WriteLine(l);
                    w.WriteLine("");
                    w.WriteLine(fail == 0 ? "GUI_SELFTEST_ALL_OK" : ("GUI_SELFTEST_FAIL " + fail));
                }
            }
            catch { }

            foreach (string l in lines) Console.WriteLine(l);
            Console.WriteLine(fail == 0 ? "GUI_SELFTEST_ALL_OK" : ("GUI_SELFTEST_FAIL " + fail));
            Console.WriteLine("报告: " + rep);
            return fail == 0 ? 0 : 1;
        }
    }

    // 双击启动时把自带控制台藏起来，但绝不藏用户自己开的 cmd 窗口
    static class ConsoleHider
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern IntPtr GetConsoleWindow();

        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        static extern uint GetConsoleProcessList(uint[] list, uint count);

        const int SW_HIDE = 0;

        // 判据：控制台里只要挂着交互式 shell（cmd/powershell/pwsh/...），就是用户自己的
        // 终端窗口，绝不能藏、也绝不重拉。conhost/OpenConsole/WindowsTerminal 只是宿主，不算 shell。
        // 双击独占控制台时不再依赖 ShowWindow+FreeConsole：Windows Terminal(ConPTY) 下
        // GetConsoleWindow 可能返回 0（旧版在此提前 return 根本没藏），FreeConsole 也不保证
        // 宿主关掉标签页——真机两版均失败。改为以 CREATE_NO_WINDOW 重拉一个无控制台子进程并
        // 退出原进程：原进程一退出，conhost/WT 宿主都会关掉那个窗口，与 GetConsoleWindow 无关。
        public static void HideIfOwned()
        {
            try
            {
                // 已是重拉出来的无控制台子进程：直接返回，防无限重拉。
                if (Environment.GetEnvironmentVariable("SGINPUT_PURIFY_RELAUNCHED") == "1") return;

                uint[] pids = new uint[16];
                uint n = GetConsoleProcessList(pids, (uint)pids.Length);
                if (n == 0) return;   // 未附着控制台：无窗口可藏
                uint self = (uint)Process.GetCurrentProcess().Id;
                bool shell = false;
                string others = "";
                for (int i = 0; i < n && i < pids.Length; i++)
                {
                    if (pids[i] == self) continue;
                    string name;
                    try { name = Process.GetProcessById((int)pids[i]).ProcessName.ToLowerInvariant(); }
                    catch { continue; }   // 进程已退出：忽略
                    others += (others.Length > 0 ? "," : "") + name;
                    if (name == "cmd" || name == "powershell" || name == "pwsh" || name == "bash"
                        || name == "sh" || name == "zsh" || name == "fish" || name == "nu") shell = true;
                }
                IntPtr h = GetConsoleWindow();
                // 诊断落盘（Log AutoFlush）：真机取证宿主类型与判据走向，失败时凭此质疑架构。
                Log.Info("ConsoleHider: hwnd=" + h.ToInt64() + " n=" + n
                    + " wt=" + (Environment.GetEnvironmentVariable("WT_SESSION") != null ? "1" : "0")
                    + " others=[" + others + "] shell=" + (shell ? "1" : "0"));
                if (shell) return;   // 用户自己开的终端：绝不藏、绝不重拉

                if (h != IntPtr.Zero) ShowWindow(h, SW_HIDE);   // 尽力先藏经典 conhost 窗口，减少闪烁
                ProcessStartInfo psi = new ProcessStartInfo(Application.ExecutablePath);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
                psi.EnvironmentVariables["SGINPUT_PURIFY_RELAUNCHED"] = "1";
                Process.Start(psi);
                Log.Info("ConsoleHider: 已重拉无窗口子进程，退出原进程以关闭宿主控制台");
                Environment.Exit(0);
            }
            catch (Exception ex) { Log.Info("ConsoleHider: 异常 " + ex.GetType().Name + ": " + ex.Message); }
        }
    }

    public class MainForm : Form
    {
        // ---- 状态 ----
        Options _opt = new Options();
        ScanResult _scan;
        List<PlannedAction> _plan = new List<PlannedAction>();
        string _manifestPath;
        string _reportDir;
        bool _suppressCheck;      // 批量改勾选时抑制统计刷新
        bool _busy;               // 是否有后台任务在跑
        bool _headless;           // 无头自检模式：模态框自动确认
        int _taskSeq;             // 已启动的后台任务计数
        int _taskDone;            // 已完成的后台任务计数（由 UI 线程回调写入）
        TextWriter _prevOut;      // 接管 Console.Out 之前的原始输出

        // ---- 控件 ----
        Panel _head = new Panel();
        Badge _badgeAdmin = new Badge();
        Label _lblRoot = new Label();
        StatChip _chipPlanStat = new StatChip();
        Label _lblVerifyStat = new Label();
        Label _lblStatus = new Label();
        Label _lblHint = new Label();

        ComboBox _cmbProfile = new ComboBox();
        FlatCheckBox _cbKeepCloud = new FlatCheckBox();
        FlatCheckBox _cbKeepTool = new FlatCheckBox();
        FlatCheckBox _cbKeepRenderer = new FlatCheckBox();
        FlatCheckBox _cbKeepHand = new FlatCheckBox();
        FlatCheckBox _cbPurgeOptional = new FlatCheckBox();
        FlatCheckBox _cbBlockNet = new FlatCheckBox();

        FlatButton _btnScan = new FlatButton();
        FlatButton _btnPlan = new FlatButton();
        FlatButton _btnAll = new FlatButton();
        FlatButton _btnNone = new FlatButton();
        FlatButton _btnInv = new FlatButton();
        FlatButton _btnPurify = new FlatButton();
        FlatButton _btnVerify = new FlatButton();
        FlatButton _btnRestore = new FlatButton();
        FlatButton _btnOpenReports = new FlatButton();
        FlatButton _btnClearLog = new FlatButton();

        ModernListView _lvComp = new ModernListView();
        ModernListView _lvProc = new ModernListView();
        ModernListView _lvVerify = new ModernListView();
        PlanList _planList = new PlanList();
        RichTextBox _rtbLog = new RichTextBox();
        BusyBar _pb = new BusyBar();
        TabControl _tabs = new TabControl();

        SectionBar _barComp = new SectionBar();
        SectionBar _barProc = new SectionBar();
        SectionBar _barPlan = new SectionBar();
        SectionBar _barVerify = new SectionBar();
        EmptyState _emptyComp = new EmptyState();
        EmptyState _emptyProc = new EmptyState();
        EmptyState _emptyPlan = new EmptyState();
        EmptyState _emptyVerify = new EmptyState();
        Stepper _stepper = new Stepper();

        public MainForm(Options o, string manifestPath, string reportDir, bool headless)
        {
            _manifestPath = manifestPath;
            _reportDir = reportDir;
            _headless = headless;

            // 命令行给过来的扫描范围/根目录/档位，界面沿用（GUI 选项以界面上的勾选为准）
            if (o != null)
            {
                if (!string.IsNullOrEmpty(o.Profile)) _opt.Profile = o.Profile;
                _opt.RootOverride = o.RootOverride;
                _opt.Scope = o.Scope;
            }

            Text = "搜狗输入法净化工具  sginput_purify " + Util.AppVersion();
            StartPosition = FormStartPosition.CenterScreen;
            MinimumSize = new Size(980, 660);
            ClientSize = new Size(1080, 760);
            Font = Ui.FBase;
            BackColor = Ui.Canvas;
            DoubleBuffered = true;

            BuildUi();

            // 接管控制台输出：引擎里的 Console.WriteLine / Log.* 全部进日志面板
            try { _prevOut = Console.Out; Console.SetOut(new UiWriter(this)); }
            catch { }

            RefreshHeader();
        }

        // 启动日志与首屏体检放到 OnShown：此时窗口句柄已建立，日志面板才写得进去。
        // 构造函数阶段写 RichTextBox 会抛异常被吞，导致首屏日志全白（真机实测缺陷）。
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Log.Info("图形界面已启动。");
            Log.Info("原则：只隔离不删除，全部动作可回滚。");
            // 首屏自动跑一次只读体检，让组件/进程清单立即有内容；不做任何处置动作。
            // 无头自检不自动跑，保持自检步骤的确定性。
            if (!_headless) RunScan();
        }

        // ---------------- 界面搭建 ----------------

        // 竖向表格布局：单列多行。heights[i] > 0 表示固定像素，<= 0 表示按剩余空间比例填充。
        // 容器内部一律用它，彻底避开 Dock 的 z-order 逆序规则。
        TableLayoutPanel Table(params int[] heights)
        {
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.ColumnCount = 1;
            t.RowCount = heights.Length;
            t.BackColor = Ui.Canvas;
            t.Margin = new Padding(0);
            t.Padding = new Padding(0);
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            for (int i = 0; i < heights.Length; i++)
            {
                if (heights[i] > 0) t.RowStyles.Add(new RowStyle(SizeType.Absolute, heights[i]));
                else t.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            }
            return t;
        }

        // 列表卡片：上方一条分区条，下方放列表（列表上叠空状态）
        Card ListCard(SectionBar bar, Control content, EmptyState empty)
        {
            Card card = new Card();
            card.Dock = DockStyle.Fill;

            TableLayoutPanel inner = Table(32, 0);
            inner.BackColor = Ui.Surface;
            card.Controls.Add(inner);

            bar.Dock = DockStyle.Fill;
            inner.Controls.Add(bar, 0, 0);

            Panel body = new Panel();
            body.Dock = DockStyle.Fill;
            body.BackColor = Ui.Surface;
            inner.Controls.Add(body, 0, 1);

            content.Dock = DockStyle.Fill;
            body.Controls.Add(content);
            empty.Dock = DockStyle.Fill;
            body.Controls.Add(empty);     // 空状态后加 → z-order 更前 → 有数据时被隐藏，无数据时盖住列表
            return card;
        }

        void BuildUi()
        {
            // 根容器用 TableLayoutPanel 明确行高。老坑（§32.2）：Dock 的布局顺序是
            // z-order 逆序，Fill 控件若先布局、Top 控件后压盖，标签页顶部会被深色
            // 横幅盖住（旧版界面看着像空壳）。改成显式行高后，这类问题不会再出现。
            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 4;
            root.BackColor = Ui.Canvas;
            root.Margin = new Padding(0);
            root.Padding = new Padding(0);
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));    // 浅色头部（comp-b）
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // 标签页
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 216F));  // 运行日志
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));   // 状态栏
            Controls.Add(root);

            // ===== 顶部应用栏（浅色头部：Canvas 底 + 底部 1px 描边）=====
            _head.Dock = DockStyle.Fill;
            _head.BackColor = Ui.AppBar;
            root.Controls.Add(_head, 0, 0);

            Label title = new Label();
            title.Text = "搜狗输入法净化工具";
            title.ForeColor = Ui.AppBarText;
            title.Font = Ui.FTitle;
            title.AutoSize = true;
            title.Location = new Point(20, 10);
            _head.Controls.Add(title);

            Label sub = new Label();
            sub.Text = "把搜狗捆绑的广告与推广组件移进隔离区 —— 只隔离不删除，随时可原样还原";
            sub.ForeColor = Ui.AppBarSub;
            sub.Font = Ui.FSmall;
            sub.AutoSize = true;
            sub.Location = new Point(20, 31);
            _head.Controls.Add(sub);

            _badgeAdmin.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _head.Controls.Add(_badgeAdmin);
            _head.Resize += delegate { LayoutHead(); };

            Panel headSep = new Panel();
            headSep.Dock = DockStyle.Bottom;
            headSep.Height = 1;
            headSep.BackColor = Ui.Line;
            _head.Controls.Add(headSep);

            // ===== 主体标签页 =====
            _tabs.Dock = DockStyle.Fill;
            _tabs.Padding = new Point(18, 6);
            _tabs.SizeMode = TabSizeMode.Fixed;
            _tabs.ItemSize = new Size(104, 30);
            _tabs.Appearance = TabAppearance.FlatButtons;
            _tabs.DrawMode = TabDrawMode.OwnerDrawFixed;
            _tabs.BackColor = Ui.Surface;
            _tabs.DrawItem += DrawTabItem;
            root.Controls.Add(_tabs, 0, 1);

            _tabs.TabPages.Add(BuildScanTab());
            _tabs.TabPages.Add(BuildPurifyTab());
            _tabs.TabPages.Add(BuildVerifyTab());
            _tabs.TabPages.Add(BuildRestoreTab());

            // ===== 底部日志区 =====
            Panel logWrap = new Panel();
            logWrap.Dock = DockStyle.Fill;
            logWrap.BackColor = Ui.Canvas;
            logWrap.Padding = new Padding(16, 0, 16, 10);
            root.Controls.Add(logWrap, 0, 2);

            Card logCard = new Card();
            logCard.Dock = DockStyle.Fill;
            logWrap.Controls.Add(logCard);

            TableLayoutPanel logTable = Table(32, 0);
            logTable.BackColor = Ui.Surface;
            logCard.Controls.Add(logTable);

            SectionBar logBar = new SectionBar();
            logBar.Dock = DockStyle.Fill;
            logBar.TitleText = "运行日志";
            logBar.SetRight("", 0);
            logTable.Controls.Add(logBar, 0, 0);

            Panel logSlot = logBar.RightSlot(184);
            FlowLayoutPanel logBtns = new FlowLayoutPanel();
            logBtns.Dock = DockStyle.Fill;
            logBtns.FlowDirection = FlowDirection.LeftToRight;
            logBtns.WrapContents = false;
            logBtns.BackColor = Ui.Surface;
            logSlot.Controls.Add(logBtns);

            _btnClearLog.Text = "清空";
            _btnClearLog.Size = new Size(56, 26);
            _btnClearLog.Margin = new Padding(0, 2, 8, 0);
            _btnClearLog.ButtonTone = FlatButton.Tone.Ghost;
            _btnClearLog.Click += delegate { _rtbLog.Clear(); };
            logBtns.Controls.Add(_btnClearLog);

            _btnOpenReports.Text = "打开报告目录";
            _btnOpenReports.Size = new Size(108, 26);
            _btnOpenReports.Margin = new Padding(0, 2, 0, 0);
            _btnOpenReports.ButtonTone = FlatButton.Tone.Ghost;
            _btnOpenReports.Click += delegate { OpenReports(); };
            logBtns.Controls.Add(_btnOpenReports);

            Panel logBody = new Panel();
            logBody.Dock = DockStyle.Fill;
            logBody.BackColor = Ui.Surface;
            logBody.Padding = new Padding(12, 8, 12, 10);
            logTable.Controls.Add(logBody, 0, 1);

            _rtbLog.Dock = DockStyle.Fill;
            _rtbLog.ReadOnly = true;
            _rtbLog.DetectUrls = false;
            _rtbLog.WordWrap = false;
            _rtbLog.Font = Ui.FMono;
            _rtbLog.BackColor = Ui.Surface;
            _rtbLog.ForeColor = Ui.InkStrong;
            _rtbLog.BorderStyle = BorderStyle.None;
            logBody.Controls.Add(_rtbLog);

            // ===== 状态栏 =====
            Panel status = new Panel();
            status.Dock = DockStyle.Fill;
            status.BackColor = Ui.Surface;
            root.Controls.Add(status, 0, 3);

            _lblStatus.AutoSize = false;
            _lblStatus.Dock = DockStyle.Fill;
            _lblStatus.TextAlign = ContentAlignment.MiddleLeft;
            _lblStatus.Padding = new Padding(32, 0, 0, 0);
            _lblStatus.ForeColor = Ui.InkMuted;
            _lblStatus.Font = Ui.FBase;
            _lblStatus.BackColor = Ui.Surface;
            status.Controls.Add(_lblStatus);

            // 状态青点（comp-b：8×8 Accent 圆点，自绘；状态文字左移让位）
            Panel statusDot = new Panel();
            statusDot.Size = new Size(8, 8);
            statusDot.Location = new Point(16, 11);
            statusDot.BackColor = Ui.Surface;
            statusDot.Paint += delegate(object s, PaintEventArgs pe)
            {
                pe.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (SolidBrush b = new SolidBrush(Ui.Accent)) pe.Graphics.FillEllipse(b, 0, 0, 7, 7);
            };
            status.Controls.Add(statusDot);
            statusDot.BringToFront();

            Panel busyWrap = new Panel();
            busyWrap.Dock = DockStyle.None;
            busyWrap.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            busyWrap.Size = new Size(168, 30);
            busyWrap.BackColor = Ui.Surface;
            status.Controls.Add(busyWrap);

            _pb.Location = new Point(8, 13);
            _pb.Width = 140;
            busyWrap.Controls.Add(_pb);

            Panel statusSep = new Panel();
            statusSep.Dock = DockStyle.Top;
            statusSep.Height = 1;
            statusSep.BackColor = Ui.Line;
            status.Controls.Add(statusSep);

            status.Resize += delegate
            {
                busyWrap.Left = Math.Max(0, status.ClientSize.Width - busyWrap.Width - 16);
                busyWrap.Top = 0;
            };
        }

        // 顶部应用栏：状态徽标靠右，随窗口宽度自适应
        void LayoutHead()
        {
            _badgeAdmin.Left = _head.ClientSize.Width - _badgeAdmin.Width - 20;
            _badgeAdmin.Top = (_head.Height - _badgeAdmin.Height) / 2;
        }

        // 标签页自绘：分段控件式导航条（comp-b）——Surface 底 + LineStrong 外框，
        // 首末段外侧圆角 8，段间 1px Line 分隔（末段无）；选中段青底白字（状态指示，不是装饰）
        void DrawTabItem(object sender, DrawItemEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = e.Bounds;
            bool sel = (e.Index == _tabs.SelectedIndex);
            bool first = (e.Index == 0);
            bool last = (e.Index == _tabs.TabCount - 1);
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using (SolidBrush b = new SolidBrush(Ui.Surface)) g.FillRectangle(b, r);
            if (first || last)
            {
                // 端头段：圆角矩形向外扩 8px 再裁剪回本格 ⇒ 外侧圆角、内侧直角
                Rectangle ext = r;
                if (first) ext.Width += 8;
                if (last) { ext.X -= 8; ext.Width += 8; }
                Region oldClip = g.Clip;
                g.SetClip(r);
                using (System.Drawing.Drawing2D.GraphicsPath p = Ui.Round(ext, 8))
                {
                    if (sel)
                        using (SolidBrush b = new SolidBrush(Ui.Accent)) g.FillPath(b, p);
                    using (Pen pen = new Pen(Ui.LineStrong)) g.DrawPath(pen, p);
                }
                g.Clip = oldClip;
                oldClip.Dispose();
            }
            else
            {
                if (sel)
                    using (SolidBrush b = new SolidBrush(Ui.Accent)) g.FillRectangle(b, r);
                using (Pen pen = new Pen(Ui.LineStrong))
                {
                    g.DrawLine(pen, r.Left, r.Top, r.Right - 1, r.Top);
                    g.DrawLine(pen, r.Left, r.Bottom - 1, r.Right - 1, r.Bottom - 1);
                }
            }
            if (!last)
                using (Pen pen = new Pen(Ui.Line)) g.DrawLine(pen, r.Right - 1, r.Top + 1, r.Right - 1, r.Bottom - 2);
            Color ink = sel ? Color.White : Ui.InkMuted;
            Font f = sel ? Ui.FSection : Ui.FBase;
            TextRenderer.DrawText(g, _tabs.TabPages[e.Index].Text, f, r, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
        }

        TabPage BuildScanTab()
        {
            TabPage tp = new TabPage("体检");
            tp.BackColor = Ui.Canvas;
            tp.Padding = new Padding(16, 12, 16, 12);

            TableLayoutPanel layout = Table(44, 0);
            tp.Controls.Add(layout);

            // --- 顶部工具条 ---
            BufferedPanel bar = new BufferedPanel();
            bar.Dock = DockStyle.Fill;
            bar.BackColor = Ui.Surface;
            layout.Controls.Add(bar, 0, 0);

            _btnScan.Text = "开始体检";
            _btnScan.Size = new Size(104, 30);
            _btnScan.Location = new Point(0, 7);
            _btnScan.ButtonTone = FlatButton.Tone.Secondary;
            _btnScan.Click += delegate { RunScan(); };
            bar.Controls.Add(_btnScan);

            _lblRoot.AutoSize = false;
            _lblRoot.Size = new Size(560, 30);
            _lblRoot.Location = new Point(116, 7);
            _lblRoot.TextAlign = ContentAlignment.MiddleLeft;
            _lblRoot.ForeColor = Ui.InkMuted;
            _lblRoot.Font = Ui.FBase;
            _lblRoot.BackColor = Ui.Surface;
            bar.Controls.Add(_lblRoot);

            Label safe = new Label();
            safe.Text = "只读体检，不改动系统任何东西";
            safe.AutoSize = false;
            safe.Size = new Size(260, 30);
            safe.TextAlign = ContentAlignment.MiddleRight;
            safe.ForeColor = Ui.InkMuted;
            safe.Font = Ui.FSmall;
            safe.BackColor = Ui.Surface;
            safe.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            safe.Location = new Point(0, 7);
            bar.Controls.Add(safe);
            bar.Resize += delegate { safe.Left = bar.ClientSize.Width - safe.Width - 4; };

            Panel barSep = new Panel();
            barSep.Dock = DockStyle.Bottom;
            barSep.Height = 1;
            barSep.BackColor = Ui.Line;
            bar.Controls.Add(barSep);

            // --- 上：组件清单 / 下：进程与服务 ---
            // 两张清单卡片等分剩余高度，行高按容器实际高度算成绝对值。
            // 不用「两行 Percent」：WinForms 里同一张表里放两行 Percent，行高会偏小
            // 并在底部留一大片空白（§37 抓帧实证：两张清单卡各只剩 ~60px，看不到行）。
            TableLayoutPanel lists = new TableLayoutPanel();
            lists.Dock = DockStyle.Fill;
            lists.ColumnCount = 1;
            lists.RowCount = 3;
            lists.BackColor = Ui.Canvas;
            lists.Margin = new Padding(0);
            lists.Padding = new Padding(0);
            lists.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            lists.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
            lists.RowStyles.Add(new RowStyle(SizeType.Absolute, 12));
            lists.RowStyles.Add(new RowStyle(SizeType.Absolute, 120));
            lists.Resize += delegate
            {
                int h = (lists.ClientSize.Height - 12) / 2;
                if (h < 40) h = 40;
                if (lists.RowStyles[0].Height != h)
                {
                    lists.RowStyles[0].Height = h;
                    lists.RowStyles[2].Height = h;
                }
            };
            layout.Controls.Add(lists, 0, 1);

            _lvComp.Columns.Add("组件", 190);
            _lvComp.Columns.Add("体积", 96);
            _lvComp.Columns.Add("版本", 140);
            _lvComp.Columns.Add("判定", 120);
            _lvComp.Columns.Add("说明", 460);
            _emptyComp.SetText("还没有体检结果",
                "点「开始体检」，这里会列出搜狗的组件、体积与判定。");
            _barComp.TitleText = "组件清单";
            _barComp.SetRight("", 0);
            lists.Controls.Add(ListCard(_barComp, _lvComp, _emptyComp), 0, 0);

            _lvProc.Columns.Add("类别", 90);
            _lvProc.Columns.Add("名称", 230);
            _lvProc.Columns.Add("状态", 180);
            _lvProc.Columns.Add("路径", 560);
            _emptyProc.SetText("没有进程与服务记录",
                "体检后这里会列出搜狗的后台进程、服务与计划任务。");
            _barProc.TitleText = "后台进程与服务";
            _barProc.SetRight("", 0);
            lists.Controls.Add(ListCard(_barProc, _lvProc, _emptyProc), 0, 2);

            return tp;
        }

        // 往流式面板里塞一个勾选框
        void AddCheck(FlowLayoutPanel host, FlatCheckBox cb, string text, int width, bool on)
        {
            cb.Text = text;
            cb.Size = new Size(width, 24);
            cb.Margin = new Padding(0, 2, 12, 2);
            cb.Checked = on;
            host.Controls.Add(cb);
        }

        TabPage BuildPurifyTab()
        {
            TabPage tp = new TabPage("净化");
            tp.BackColor = Ui.Canvas;
            tp.Padding = new Padding(16, 12, 16, 12);

            TableLayoutPanel layout = Table(150, 44, 0);
            tp.Controls.Add(layout);

            // --- 选项区 ---
            Card optCard = new Card();
            optCard.Dock = DockStyle.Fill;
            layout.Controls.Add(optCard, 0, 0);

            TableLayoutPanel optTable = Table(38, 0, 46);
            optTable.BackColor = Ui.Surface;
            optCard.Controls.Add(optTable);

            FlowLayoutPanel profRow = new FlowLayoutPanel();
            profRow.Dock = DockStyle.Fill;
            profRow.FlowDirection = FlowDirection.LeftToRight;
            profRow.WrapContents = false;
            profRow.BackColor = Ui.Surface;
            profRow.Padding = new Padding(12, 8, 12, 4);
            optTable.Controls.Add(profRow, 0, 0);

            Label lp = new Label();
            lp.Text = "力度";
            lp.AutoSize = false;
            lp.Size = new Size(40, 24);
            lp.TextAlign = ContentAlignment.MiddleLeft;
            lp.ForeColor = Ui.InkStrong;
            lp.Font = Ui.FBase;
            lp.BackColor = Ui.Surface;
            profRow.Controls.Add(lp);

            _cmbProfile.DropDownStyle = ComboBoxStyle.DropDownList;
            _cmbProfile.Items.AddRange(new object[] { "light", "balanced", "aggressive" });
            _cmbProfile.SelectedItem = (_opt.Profile == "light" || _opt.Profile == "aggressive") ? _opt.Profile : "balanced";
            _cmbProfile.Size = new Size(128, 24);
            _cmbProfile.FlatStyle = FlatStyle.Flat;
            _cmbProfile.BackColor = Ui.Surface;
            _cmbProfile.ForeColor = Ui.InkStrong;
            _cmbProfile.Font = Ui.FBase;
            _cmbProfile.Margin = new Padding(0, 0, 16, 0);
            _cmbProfile.SelectedIndexChanged += delegate { ApplyProfileToOptions(); };
            profRow.Controls.Add(_cmbProfile);

            FlowLayoutPanel checks = new FlowLayoutPanel();
            checks.Dock = DockStyle.Fill;
            checks.FlowDirection = FlowDirection.LeftToRight;
            checks.WrapContents = true;
            checks.BackColor = Ui.Surface;
            checks.Padding = new Padding(12, 2, 12, 2);
            optTable.Controls.Add(checks, 0, 1);

            AddCheck(checks, _cbKeepCloud, "保留云输入（云词库 / 账号同步）", 252, true);
            AddCheck(checks, _cbKeepTool, "保留 SGTool（属性面板 / 托盘）", 236, false);
            AddCheck(checks, _cbBlockNet, "断网（封下发 / 回潮通道）", 224, false);
            AddCheck(checks, _cbKeepRenderer, "保留渲染器 SGRender", 196, false);
            AddCheck(checks, _cbKeepHand, "保留手写输入", 172, false);
            AddCheck(checks, _cbPurgeOptional, "彻底档（额外清理可选组件）", 244, false);

            _lblHint.AutoSize = false;
            _lblHint.Dock = DockStyle.Fill;
            _lblHint.TextAlign = ContentAlignment.MiddleLeft;
            _lblHint.Padding = new Padding(12, 0, 12, 0);
            _lblHint.ForeColor = Ui.InkMuted;
            _lblHint.Font = Ui.FSmall;
            _lblHint.BackColor = Ui.Surface;
            _lblHint.Text = "「断网」勾上后，计划里会新增防火墙 / hosts 两组；这两组默认仍不勾，需要你手动勾上才生效。";
            optTable.Controls.Add(_lblHint, 0, 2);

            // --- 工具按钮 + 步骤条 ---
            TableLayoutPanel tools = new TableLayoutPanel();
            tools.Dock = DockStyle.Fill;
            tools.ColumnCount = 2;
            tools.RowCount = 1;
            tools.BackColor = Ui.Canvas;
            tools.Margin = new Padding(0);
            tools.Padding = new Padding(0);
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tools.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 440F));
            tools.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            layout.Controls.Add(tools, 0, 1);

            BufferedFlow btnRow = new BufferedFlow();
            btnRow.Dock = DockStyle.Fill;
            btnRow.FlowDirection = FlowDirection.LeftToRight;
            btnRow.WrapContents = false;
            btnRow.BackColor = Ui.Canvas;
            tools.Controls.Add(btnRow, 0, 0);

            _btnPlan.Text = "生成计划";
            _btnPlan.Size = new Size(100, 28);
            _btnPlan.Margin = new Padding(0, 8, 8, 0);
            _btnPlan.ButtonTone = FlatButton.Tone.Secondary;
            _btnPlan.Click += delegate { RunBuildPlan(); };
            btnRow.Controls.Add(_btnPlan);

            _btnAll.Text = "全选";
            _btnAll.Size = new Size(60, 28);
            _btnAll.Margin = new Padding(0, 8, 8, 0);
            _btnAll.ButtonTone = FlatButton.Tone.Ghost;
            _btnAll.Click += delegate { SetAll(true); };
            btnRow.Controls.Add(_btnAll);

            _btnNone.Text = "全不选";
            _btnNone.Size = new Size(72, 28);
            _btnNone.Margin = new Padding(0, 8, 8, 0);
            _btnNone.ButtonTone = FlatButton.Tone.Ghost;
            _btnNone.Click += delegate { SetAll(false); };
            btnRow.Controls.Add(_btnNone);

            _btnInv.Text = "反选";
            _btnInv.Size = new Size(60, 28);
            _btnInv.Margin = new Padding(0, 8, 16, 0);
            _btnInv.ButtonTone = FlatButton.Tone.Ghost;
            _btnInv.Click += delegate { InvertAll(); };
            btnRow.Controls.Add(_btnInv);

            _btnPurify.Text = "执行净化";
            _btnPurify.Size = new Size(108, 28);
            _btnPurify.Margin = new Padding(0, 8, 0, 0);
            _btnPurify.ButtonTone = FlatButton.Tone.Primary;
            _btnPurify.Click += delegate { RunPurify(); };
            btnRow.Controls.Add(_btnPurify);

            _stepper.Dock = DockStyle.Fill;
            _stepper.BackColor = Ui.Canvas;
            tools.Controls.Add(_stepper, 1, 0);
            _stepper.SetSteps(new string[] { "体检", "生成计划", "勾选项目", "执行净化" });

            // --- 计划列表 ---
            _planList.ItemCheckChanged += OnPlanItemCheckChanged;
            _emptyPlan.SetText("还没有净化计划",
                "在上面选好力度与选项，点「生成计划」，这里会逐条列出待处置项。");
            _barPlan.TitleText = "净化计划";
            _barPlan.SetRight("", 0);
            Panel planSlot = _barPlan.RightSlot(320);
            _chipPlanStat.Dock = DockStyle.Right;
            _chipPlanStat.Margin = new Padding(0);
            planSlot.Controls.Add(_chipPlanStat);
            UpdatePlanStat();

            layout.Controls.Add(ListCard(_barPlan, _planList, _emptyPlan), 0, 2);

            return tp;
        }

        TabPage BuildVerifyTab()
        {
            TabPage tp = new TabPage("自检");
            tp.BackColor = Ui.Canvas;
            tp.Padding = new Padding(16, 12, 16, 12);

            TableLayoutPanel layout = Table(48, 0);
            tp.Controls.Add(layout);

            BufferedFlow btnRow = new BufferedFlow();
            btnRow.Dock = DockStyle.Fill;
            btnRow.FlowDirection = FlowDirection.LeftToRight;
            btnRow.WrapContents = false;
            btnRow.BackColor = Ui.Canvas;
            layout.Controls.Add(btnRow, 0, 0);

            _btnVerify.Text = "开始自检";
            _btnVerify.Size = new Size(108, 30);
            _btnVerify.Margin = new Padding(0, 9, 16, 0);
            _btnVerify.ButtonTone = FlatButton.Tone.Secondary;
            _btnVerify.Click += delegate { RunVerify(); };
            btnRow.Controls.Add(_btnVerify);

            _lblVerifyStat.AutoSize = false;
            _lblVerifyStat.Size = new Size(700, 30);
            _lblVerifyStat.TextAlign = ContentAlignment.MiddleLeft;
            _lblVerifyStat.ForeColor = Ui.InkMuted;
            _lblVerifyStat.Font = Ui.FBase;
            _lblVerifyStat.BackColor = Ui.Canvas;
            btnRow.Controls.Add(_lblVerifyStat);

            _lvVerify.Columns.Add("结果", 110);
            _lvVerify.Columns.Add("详情", 780);
            _emptyVerify.SetText("还没有自检结果",
                "点「开始自检」，这里会逐条说明当前净化状态是否完好。");
            _barVerify.TitleText = "自检结果";
            _barVerify.SetRight("", 0);
            layout.Controls.Add(ListCard(_barVerify, _lvVerify, _emptyVerify), 0, 1);

            return tp;
        }

        TabPage BuildRestoreTab()
        {
            TabPage tp = new TabPage("恢复");
            tp.BackColor = Ui.Canvas;
            tp.Padding = new Padding(16, 12, 16, 12);

            TableLayoutPanel layout = Table(140, 52, 0);
            tp.Controls.Add(layout);

            Card tipCard = new Card();
            tipCard.Dock = DockStyle.Fill;
            layout.Controls.Add(tipCard, 0, 0);

            Label tip = new Label();
            tip.Dock = DockStyle.Fill;
            tip.Padding = new Padding(16, 12, 16, 12);
            tip.ForeColor = Ui.InkStrong;
            tip.Font = Ui.FBase;
            tip.BackColor = Ui.Surface;
            tip.Text =
                "恢复（回滚）：按处置清单把上次净化做过的一切原样撤销 —— 隔离的组件搬回原位、" +
                "注册表开关还原原值、服务与自启恢复、hosts 与防火墙规则按清单撤销。\r\n\r\n" +
                "提示：清单记录的是「上次做了什么」，所以回滚只覆盖清单里有的记录。" +
                "搜狗在此之后自己新装回来的组件，不在清单里，需要再跑一次净化。";
            tipCard.Controls.Add(tip);

            BufferedFlow btnRow = new BufferedFlow();
            btnRow.Dock = DockStyle.Fill;
            btnRow.FlowDirection = FlowDirection.LeftToRight;
            btnRow.WrapContents = false;
            btnRow.BackColor = Ui.Canvas;
            layout.Controls.Add(btnRow, 0, 1);

            _btnRestore.Text = "回滚上次净化";
            _btnRestore.Size = new Size(148, 32);
            _btnRestore.Margin = new Padding(0, 10, 12, 0);
            _btnRestore.ButtonTone = FlatButton.Tone.Success;
            _btnRestore.Click += delegate { RunRestore(); };
            btnRow.Controls.Add(_btnRestore);

            Label man = new Label();
            // 缺陷3：整行剩余高度都给 Dock=Fill + MiddleLeft 时文字垂直居中，
            // 与按钮行之间出现一大段空隙。改为 Top 停靠 + 固定高度，贴住按钮行下沿。
            man.Dock = DockStyle.Top;
            man.Height = 24;
            man.TextAlign = ContentAlignment.MiddleLeft;
            man.Padding = new Padding(2, 0, 0, 0);
            man.ForeColor = Ui.InkMuted;
            man.Font = Ui.FSmall;
            man.BackColor = Ui.Canvas;
            man.Text = "处置清单：" + _manifestPath;
            layout.Controls.Add(man, 0, 2);

            return tp;
        }

        // ---------------- 顶栏信息 ----------------
        void RefreshHeader()
        {
            bool admin = Util.IsAdmin();
            if (admin)
                _badgeAdmin.SetBadge("管理员模式", Ui.SuccessSoft, Ui.SuccessBorder, Ui.Success);
            else
                _badgeAdmin.SetBadge("未提权（只读功能可用）", Ui.WarnSoft, Ui.WarnBorder, Ui.Warn);
            LayoutHead();
            UpdateActionButtons();
            if (!admin)
            {
                _lblHint.Text = _lblHint.Text + "\r\n（当前不是管理员，净化与回滚按钮不可用）";
            }
        }

        // 动作按钮的可用性只由这一处决定（避免多处各改各的互相打架）
        void UpdateActionButtons()
        {
            bool can = Util.IsAdmin() || _headless;
            _btnPurify.Enabled = !_busy && can && PlanCheckedCount > 0;
            _btnRestore.Enabled = !_busy && can;
        }

        // ---------------- 选项 <-> Options ----------------
        void ApplyProfileToOptions()
        {
            string p = _cmbProfile.SelectedItem as string;
            if (!string.IsNullOrEmpty(p)) _opt.Profile = p;
        }

        // 只在 UI 线程调用：控件属性不能跨线程读。
        // 返回一份快照，后台线程拿到的不会被界面后续操作改写。
        Options BuildOptions()
        {
            ApplyProfileToOptions();
            Options o = new Options();
            o.Profile = _opt.Profile;
            o.Scope = _opt.Scope;
            o.RootOverride = _opt.RootOverride;
            o.ManifestPath = _manifestPath;
            o.KeepCloud = _cbKeepCloud.Checked;
            o.KeepTool = _cbKeepTool.Checked;
            o.KeepRenderer = _cbKeepRenderer.Checked;
            o.KeepHandInput = _cbKeepHand.Checked;
            o.PurgeOptional = _cbPurgeOptional.Checked;
            o.BlockNetwork = _cbBlockNet.Checked;
            o.AssumeYes = true;      // 界面上已有确认框，这里跳过 CLI 的 y/n 提问
            o.DryRun = false;
            return o;
        }

        // ---------------- 后台任务 ----------------
        void SetBusy(bool busy, string msg)
        {
            _busy = busy;
            _btnScan.Enabled = !busy;
            _btnPlan.Enabled = !busy;
            _pb.Active = busy;
            _lblStatus.Text = msg;
            UpdateActionButtons();
        }

        void RunBg(string label, ThreadStart work)
        {
            if (_busy) return;
            SetBusy(true, label + "…");
            _taskSeq++;
            int seq = _taskSeq;
            Thread th = new Thread(delegate()
            {
                try { work(); }
                catch (Exception ex) { Log.Err("未捕获异常: " + ex.Message); }
                finally
                {
                    // 完成信号在 UI 线程上落账（与前面的界面刷新同队列，顺序保证先刷新后记账）
                    try { BeginInvoke(new Action(delegate { SetBusy(false, "就绪"); _taskDone = seq; })); }
                    catch { _taskDone = seq; }
                }
            });
            th.IsBackground = true;
            th.Start();
        }

        // 等待「序号 >= requiredDoneSeq 的那个后台任务」完成（无头自检用：代替消息循环泵消息）。
        // 必须传明确序号：只看 "_taskDone >= _taskSeq" 会把「点击根本没启动任务」误判成「任务已完成」（假绿）。
        public bool WaitIdle(int timeoutMs, int requiredDoneSeq)
        {
            int start = Environment.TickCount;
            while (true)
            {
                try { Application.DoEvents(); } catch { }
                if (_taskDone >= requiredDoneSeq) return true;
                if (Environment.TickCount - start > timeoutMs) return false;
                Thread.Sleep(15);
            }
        }

        // ---------------- 体检 ----------------
        void RunScan()
        {
            RunBg("体检中", delegate
            {
                Log.Step("开始体检…");
                ScanResult s = Scanner.Scan(_opt.RootOverride);
                if (s == null || !s.SogouInstalled)
                {
                    Log.Warn("未检测到搜狗输入法安装（未找到安装目录）。");
                    BeginInvoke(new Action(delegate
                    {
                        _lvComp.Items.Clear();
                        _lvProc.Items.Clear();
                        _lblRoot.Text = "未检测到搜狗输入法安装";
                        _barComp.SetRight("0 项", 140);
                        _barProc.SetRight("0 条", 140);
                        _emptyComp.Visible = true;
                        _emptyProc.Visible = true;
                    }));
                    return;
                }
                Log.Ok("安装根目录: " + s.Root);
                Log.Ok("组件目录体积合计: " + Util.HumanSize(s.TotalComponentSize));
                Log.Info("隔离区: " + s.QuarantineRoot);
                WriteScanReport(s);

                BeginInvoke(new Action(delegate
                {
                    _scan = s;
                    _lblRoot.Text = "安装根: " + s.Root + "    组件合计: " + Util.HumanSize(s.TotalComponentSize);

                    _lvComp.BeginUpdate();
                    _lvComp.Items.Clear();
                    for (int i = 0; i < s.Components.Count; i++)
                    {
                        ComponentInfo c = s.Components[i];
                        ListViewItem it = new ListViewItem(c.Name);
                        it.SubItems.Add(Util.HumanSize(c.Size));
                        it.SubItems.Add(c.Versions);
                        it.SubItems.Add(c.Known ? ("隔离-" + c.Tier) : "保留");
                        it.SubItems.Add(c.Known ? (c.Title + " —— " + c.Reason) : "（未登记组件，不处理）");
                        if (c.Known && c.Tier == "core")
                            it.ForeColor = Ui.Danger;
                        else if (c.Known)
                            it.ForeColor = Ui.Warn;
                        else
                            it.ForeColor = Ui.Success;
                        _lvComp.Items.Add(it);
                    }
                    _lvComp.EndUpdate();
                    _barComp.SetRight(s.Components.Count + " 项", 140);
                    _emptyComp.Visible = s.Components.Count == 0;
                    UpdateStepper();

                    _lvProc.BeginUpdate();
                    _lvProc.Items.Clear();
                    for (int i = 0; i < s.Processes.Count; i++)
                    {
                        ProcInfo p = s.Processes[i];
                        ListViewItem it = new ListViewItem(p.Core ? "核心" : (p.Noise ? "噪声" : "其他"));
                        it.SubItems.Add(p.Name + " (PID " + p.Pid + ")");
                        it.SubItems.Add(p.Noise ? "后台常驻，与输入无关" : (p.Core ? "输入核心，必须保留" : "其它"));
                        it.SubItems.Add(p.Path);
                        if (p.Noise) it.ForeColor = Ui.Danger;
                        else if (p.Core) it.ForeColor = Ui.Success;
                        _lvProc.Items.Add(it);
                    }
                    for (int i = 0; i < s.Services.Count; i++)
                    {
                        SvcInfo sv = s.Services[i];
                        ListViewItem it = new ListViewItem("服务");
                        it.SubItems.Add(sv.Name);
                        it.SubItems.Add("启动类型=" + sv.StartMode + " 状态=" + sv.State);
                        it.SubItems.Add(sv.PathName);
                        if (sv.StartMode.ToUpperInvariant().Contains("DISABLED")) it.ForeColor = Ui.Success;
                        _lvProc.Items.Add(it);
                    }
                    for (int i = 0; i < s.Tasks.Count; i++)
                    {
                        ListViewItem it = new ListViewItem("计划任务");
                        it.SubItems.Add(s.Tasks[i].Name);
                        it.SubItems.Add("状态=" + s.Tasks[i].State);
                        it.SubItems.Add("");
                        _lvProc.Items.Add(it);
                    }
                    _lvProc.EndUpdate();
                    int procCount = s.Processes.Count + s.Services.Count + s.Tasks.Count;
                    _barProc.SetRight(procCount + " 条", 140);
                    _emptyProc.Visible = procCount == 0;
                }));
            });
        }

        void WriteScanReport(ScanResult s)
        {
            try
            {
                if (!Directory.Exists(_reportDir)) Directory.CreateDirectory(_reportDir);
                string rep = Path.Combine(_reportDir, "scan-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
                using (StreamWriter w = new StreamWriter(rep, false, new UTF8Encoding(true)))
                {
                    w.Write("搜狗输入法体检报告  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
                    w.Write("安装根: " + s.Root + "\n\n");
                    w.Write("--- 组件 ---\n");
                    for (int i = 0; i < s.Components.Count; i++)
                    {
                        ComponentInfo c = s.Components[i];
                        w.Write(string.Format("{0,-16} {1,12}  版本:{2,-14} {3}\n",
                            c.Name, Util.HumanSize(c.Size), c.Versions,
                            c.Known ? ("[" + c.Title + "] " + c.Reason) : "（未登记组件）"));
                    }
                    w.Write("\n--- 进程 ---\n");
                    for (int i = 0; i < s.Processes.Count; i++)
                        w.Write(string.Format("{0,-24} PID={1,-8} {2}  {3}\n", s.Processes[i].Name, s.Processes[i].Pid,
                            s.Processes[i].Noise ? "噪声" : (s.Processes[i].Core ? "核心" : "其他"), s.Processes[i].Path));
                    w.Write("\n--- 服务 ---\n");
                    for (int i = 0; i < s.Services.Count; i++)
                        w.Write(string.Format("{0,-20} {1,-22} 启动类型={2,-10} 状态={3}\n", s.Services[i].Name,
                            s.Services[i].DisplayName, s.Services[i].StartMode, s.Services[i].State));
                    w.Write("\n--- 自启项 ---\n");
                    for (int i = 0; i < s.RunEntries.Count; i++)
                        w.Write(s.RunEntries[i].Hive + "\\" + s.RunEntries[i].Path + "\\" + s.RunEntries[i].Name + " = " + s.RunEntries[i].Value + "\n");
                    w.Write("\n--- 计划任务 ---\n");
                    for (int i = 0; i < s.Tasks.Count; i++)
                        w.Write(s.Tasks[i].Name + "  状态=" + s.Tasks[i].State + "\n");
                }
                Log.Ok("体检报告已生成: " + rep);
            }
            catch (Exception ex) { Log.Err("写报告失败: " + ex.Message); }
        }

        // ---------------- 生成计划 ----------------
        void RunBuildPlan()
        {
            Options o = BuildOptions();          // UI 线程读界面状态，后台线程只拿快照
            RunBg("生成计划中", delegate
            {
                Log.Step("扫描并生成净化计划（档位: " + o.Profile + "）…");
                ScanResult s = Scanner.Scan(o.RootOverride);
                if (s == null || !s.SogouInstalled) { Log.Warn("未检测到搜狗输入法安装。"); return; }
                List<PlannedAction> plan = Planner.Build(s, o);
                if (plan == null || plan.Count == 0) { Log.Warn("当前没有可净化的项目。"); }

                long freed = 0;
                for (int i = 0; i < plan.Count; i++)
                    if (plan[i].Kind == "quarantineDir" || plan[i].Kind == "quarantineFile") freed += plan[i].Size;
                Log.Ok("计划共 " + plan.Count + " 项，全部执行可释放 " + Util.HumanSize(freed));
                for (int i = 0; i < plan.Count; i++)
                    // 注意：格式串索引必须与参数个数对齐。这里原来写成 {3} 但只传了 3 个参数（0/1/2），
                    // string.Format 会抛 ArgumentOutOfRangeException，把整个后台委托打断在
                    // BeginInvoke(FillPlanList) 之前 → 计划列表永远不填 → 界面表现为「0 个动作、
                    // 点了没反应」，而且异常还被后台线程的 catch 吞掉，只在日志里留一行，极难定位。
                    Log.Info(string.Format("{0,2}. [{2}] {1}", i + 1, plan[i].Detail, plan[i].Kind));

                BeginInvoke(new Action(delegate
                {
                    _scan = s;
                    _plan = plan;
                    FillPlanList(plan);
                }));
            });
        }

        void FillPlanList(List<PlannedAction> plan)
        {
            _suppressCheck = true;
            _planList.BeginUpdate();
            _planList.ClearRows();

            string lastKind = "";
            for (int i = 0; i < plan.Count; i++)
            {
                PlannedAction pa = plan[i];
                if (pa.Kind != lastKind)
                {
                    lastKind = pa.Kind;
                    PlanRow hr = new PlanRow();
                    hr.IsHeader = true;
                    hr.Text = GroupLabel(pa.Kind);
                    _planList.AddRow(hr);
                }
                PlanRow r = new PlanRow();
                r.IsHeader = false;
                r.Action = pa;
                r.Text = string.Format("{0,2}. {1}", i + 1, pa.Detail);
                // 网络阻断项默认不勾（与 CLI 口径一致）；有代价的项在行尾给提示
                bool netItem = SelState.IsNetworkBlock(pa.Kind);
                r.Checked = !netItem;
                if (netItem) { r.Tag = "默认不勾"; r.TagTone = "warn"; }
                else if (pa.Warning) { r.Tag = "有代价"; r.TagTone = "warn"; }
                _planList.AddRow(r);
            }
            _planList.EndUpdate();
            _suppressCheck = false;
            UpdatePlanStat();
        }

        // 自检用：计划列表行结构 vs 引擎计划逐项核对（真机抓帧曾见 regSet 分组头缺失，
        // 读代码定不了案，用无头夹具拿地面真值）。每个 Kind 切换必须有分组头行、
        // 动作行与计划项一一对应、总行数吻合。返回 null = 完全一致，否则返回第一处不匹配。
        public string PlanStructureMismatch()
        {
            if (_plan == null) return "计划为 null";
            List<PlanRow> rows = _planList.Rows;
            int ri = 0;
            string lastKind = "";
            for (int i = 0; i < _plan.Count; i++)
            {
                if (_plan[i].Kind != lastKind)
                {
                    lastKind = _plan[i].Kind;
                    if (ri >= rows.Count) return "缺行 " + ri + "（应为分组头「" + GroupLabel(lastKind) + "」）";
                    if (!rows[ri].IsHeader) return "行 " + ri + " 应为分组头，实为动作行: " + rows[ri].Text;
                    if (rows[ri].Text != GroupLabel(lastKind)) return "行 " + ri + " 分组头文本不符: " + rows[ri].Text;
                    ri++;
                }
                if (ri >= rows.Count) return "缺行 " + ri + "（应为动作 " + (i + 1) + "）";
                if (rows[ri].IsHeader) return "行 " + ri + " 应为动作行，实为分组头: " + rows[ri].Text;
                if (!object.ReferenceEquals(rows[ri].Action, _plan[i])) return "行 " + ri + " 动作对象与计划第 " + (i + 1) + " 项不一致";
                ri++;
            }
            if (ri != rows.Count) return "行数不符: 列表 " + rows.Count + " 行, 期望 " + ri + " 行";
            return null;
        }

        // 自检用：把行结构 dump 成一行证据（[H]=分组头 [A]=动作行），失败时能直接看出缺了哪个头。
        public string PlanRowsDump()
        {
            string s = "";
            for (int i = 0; i < _planList.Rows.Count; i++)
            {
                PlanRow r = _planList.Rows[i];
                string t = r.Text == null ? "" : r.Text;
                if (t.Length > 22) t = t.Substring(0, 22) + "...";
                s += i + (r.IsHeader ? "[H]" : "[A]") + t + " | ";
            }
            return s;
        }

        static string GroupLabel(string kind)
        {
            if (kind == "killProc") return "结束后台噪声进程";
            if (kind == "quarantineDir") return "隔离捆绑组件目录（移到隔离区，可原样还原）";
            if (kind == "quarantineFile") return "隔离单个可执行文件";
            if (kind == "serviceDisable") return "禁用服务（自更新 / 自修复通道）";
            if (kind == "regSet") return "关闭注册表开关（统计 / 自动更新 / 右键菜单 / 搜索劫持）";
            if (kind == "runDelete") return "删除自启项";
            if (kind == "taskDisable") return "禁用计划任务";
            if (kind == "fwBlock") return "防火墙出站阻断（默认不勾，需要断网请手动勾选）";
            if (kind == "hostsBlock") return "屏蔽下发域名（hosts，默认不勾）";
            if (kind == "stagingClean") return "清理回潮暂存区";
            if (kind == "fwUnblock") return "解除防火墙出站阻断（放行云功能）";
            if (kind == "unquarantineFile") return "把已隔离的文件放回原位（放行云功能）";
            return kind;
        }

        void OnPlanItemCheckChanged(object sender, PlanCheckEventArgs e)
        {
            if (_suppressCheck) return;
            UpdatePlanStat();
        }

        void SetAll(bool on)
        {
            _suppressCheck = true;
            for (int i = 0; i < _planList.RowCount; i++)
                if (!_planList.Rows[i].IsHeader) _planList.SetItemChecked(i, on);
            _suppressCheck = false;
            UpdatePlanStat();
        }

        void InvertAll()
        {
            _suppressCheck = true;
            for (int i = 0; i < _planList.RowCount; i++)
            {
                if (_planList.Rows[i].IsHeader) continue;
                _planList.SetItemChecked(i, !_planList.GetItemChecked(i));
            }
            _suppressCheck = false;
            UpdatePlanStat();
        }

        void UpdatePlanStat()
        {
            int cnt = 0;
            long freed = 0;
            for (int i = 0; i < _planList.RowCount; i++)
            {
                PlanRow r = _planList.Rows[i];
                if (r.IsHeader) continue;
                if (!r.Checked) continue;
                cnt++;
                PlannedAction pa = r.Action;
                if (pa != null && (pa.Kind == "quarantineDir" || pa.Kind == "quarantineFile")) freed += pa.Size;
            }
            string txt = "已选 " + cnt + " / " + _plan.Count + " 项 · 预计释放 " + Util.HumanSize(freed);
            if (cnt > 0) _chipPlanStat.SetStat(txt, Ui.AccentSoft, Ui.AccentBorder, Ui.Accent);
            else _chipPlanStat.SetStat(txt, Ui.SurfaceAlt, Ui.Line, Ui.InkMuted);
            UpdateActionButtons();
            UpdateStepper();
        }

        // 步骤条只表达真实状态：体检 → 生成计划 → 勾选 → 执行
        void UpdateStepper()
        {
            bool s0 = _scan != null;
            bool s1 = _plan.Count > 0;
            bool s2 = s1 && PlanCheckedCount > 0;
            bool[] done = new bool[] { s0, s1, s2, false };
            int cur = s0 ? (s1 ? (s2 ? 3 : 2) : 1) : 0;
            _stepper.SetState(cur, done);
        }

        List<PlannedAction> GetChosen()
        {
            List<PlannedAction> chosen = new List<PlannedAction>();
            for (int i = 0; i < _planList.RowCount; i++)
            {
                PlanRow r = _planList.Rows[i];
                if (r.IsHeader) continue;
                if (!r.Checked) continue;
                if (r.Action != null) chosen.Add(r.Action);
            }
            return chosen;
        }

        // ---------------- 执行净化 ----------------
        void RunPurify()
        {
            if (_scan == null)
            {
                if (!_headless) MessageBox.Show("请先生成计划。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }
            List<PlannedAction> chosen = GetChosen();
            if (chosen.Count == 0)
            {
                if (!_headless) MessageBox.Show("还没有勾选任何项目。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            long freed = 0;
            for (int i = 0; i < chosen.Count; i++)
                if (chosen[i].Kind == "quarantineDir" || chosen[i].Kind == "quarantineFile") freed += chosen[i].Size;

            string msg = "即将执行 " + chosen.Count + " 项处置，预计释放 " + Util.HumanSize(freed) + "。\r\n\r\n" +
                "组件会被【移到隔离区】，不是删除，随时可以还原。\r\n" +
                "输入法本体、词库、皮肤、TSF 输入核心不受影响。\r\n\r\n确认执行？";
            if (!Confirm("确认执行净化", msg)) return;

            Options o = BuildOptions();          // UI 线程读界面状态，后台线程只拿快照
            ScanResult scan = _scan;              // 取快照，别在后台线程读界面字段
            RunBg("执行净化中", delegate
            {
                Log.Step("开始执行净化（" + chosen.Count + " 项）…");
                ApplyResult r = Applier.Apply(scan, chosen, o, _manifestPath);
                Log.Ok("完成: 成功 " + r.Done + " 项, 跳过 " + r.Skipped + " 项, 失败 " + r.Failed + " 项");
                Log.Ok("释放空间: " + Util.HumanSize(r.FreedBytes));
                Log.Info("清单已保存: " + _manifestPath);
                for (int i = 0; i < r.Errors.Count; i++) Log.Warn("处理失败: " + r.Errors[i]);
                BeginInvoke(new Action(delegate
                {
                    if (_headless) return;
                    MessageBox.Show("净化完成：成功 " + r.Done + " 项，失败 " + r.Failed + " 项，释放 " + Util.HumanSize(r.FreedBytes) + "。",
                        "净化完成", MessageBoxButtons.OK, r.Failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                }));
            });
        }

        // ---------------- 自检 ----------------
        void RunVerify()
        {
            Options o = BuildOptions();          // UI 线程读界面状态
            RunBg("自检中", delegate
            {
                string captured = CaptureConsole(delegate { Program.DoVerify(o); });
                BeginInvoke(new Action(delegate { ShowVerify(captured); }));
            });
        }

        string CaptureConsole(ThreadStart work)
        {
            TextWriter old = Console.Out;
            StringWriter sw = new StringWriter();
            try
            {
                Console.SetOut(sw);
                work();
            }
            finally
            {
                try { Console.SetOut(old); } catch { }
            }
            return sw.ToString();
        }

        void ShowVerify(string text)
        {
            _lvVerify.BeginUpdate();
            _lvVerify.Items.Clear();
            int problems = 0;
            string[] lines = text.Replace("\r\n", "\n").Split('\n');
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i].Trim();
                if (line == "") continue;
                // 自检输出带缩进（"      [已隔离] xxx"），匹配前先去掉首尾空白，否则一条都匹配不上
                Match m = Regex.Match(line, @"^\[(.+?)\]\s*(.*)$");
                ListViewItem it;
                if (m.Success)
                {
                    string status = m.Groups[1].Value;
                    string detail = m.Groups[2].Value;
                    it = new ListViewItem(status);
                    it.SubItems.Add(detail);
                    if (status.Contains("异常") || status.Contains("回潮") || status.Contains("仍在运行") || status.Contains("未禁用"))
                    {
                        it.ForeColor = Ui.Danger;
                        problems++;
                    }
                    else if (status.Contains("待重启") || status.Contains("按需保留") || status.Contains("不在位") || status.Contains("跳过"))
                        it.ForeColor = Ui.Warn;
                    else if (status.Contains("正常") || status.Contains("已隔离") || status.Contains("已清除") || status.Contains("已禁用") || status.Contains("在位"))
                        it.ForeColor = Ui.Success;
                }
                else
                {
                    it = new ListViewItem("");
                    it.SubItems.Add(line);
                    it.ForeColor = Ui.InkMuted;
                    it.Font = new Font(it.Font, FontStyle.Bold);
                }
                _lvVerify.Items.Add(it);
            }
            _lvVerify.EndUpdate();

            _barVerify.SetRight(_lvVerify.Items.Count + " 条", 140);
            _emptyVerify.Visible = _lvVerify.Items.Count == 0;
            _lblVerifyStat.Text = problems == 0
                ? "自检通过：净化状态完好，未被搜狗自动更新推翻。"
                : "自检发现 " + problems + " 处回潮 / 异常，建议重新执行净化。";
            _lblVerifyStat.ForeColor = problems == 0 ? Ui.Success : Ui.Danger;
        }

        // ---------------- 回滚 ----------------
        void RunRestore()
        {
            if (!File.Exists(_manifestPath))
            {
                if (!_headless)
                    MessageBox.Show("找不到处置清单：\r\n" + _manifestPath + "\r\n\r\n说明这台机器还没有执行过净化。",
                        "无法回滚", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            string msg = "将按处置清单还原上次净化：\r\n" + _manifestPath + "\r\n\r\n确认还原？";
            if (!Confirm("确认回滚", msg)) return;

            RunBg("回滚中", delegate
            {
                Log.Step("按清单回滚: " + _manifestPath);
                ApplyResult r = Applier.Restore(_manifestPath);
                Log.Ok("回滚完成: 成功 " + r.Done + " 项, 跳过 " + r.Skipped + " 项, 失败 " + r.Failed + " 项");
                for (int i = 0; i < r.Errors.Count; i++) Log.Warn("回滚失败: " + r.Errors[i]);
                BeginInvoke(new Action(delegate
                {
                    if (_headless) return;
                    MessageBox.Show("回滚完成：成功 " + r.Done + " 项，失败 " + r.Failed + " 项。",
                        "回滚完成", MessageBoxButtons.OK, r.Failed > 0 ? MessageBoxIcon.Warning : MessageBoxIcon.Information);
                }));
            });
        }

        void OpenReports()
        {
            try
            {
                if (!Directory.Exists(_reportDir)) Directory.CreateDirectory(_reportDir);
                Process.Start("explorer.exe", "\"" + _reportDir + "\"");
            }
            catch (Exception ex) { Log.Err("打开目录失败: " + ex.Message); }
        }

        // ---------------- 日志面板 ----------------
        public void AppendLog(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(AppendLog), text); } catch { }
                return;
            }
            try
            {
                string[] lines = text.Replace("\r\n", "\n").Split('\n');
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i];
                    if (i == lines.Length - 1 && line == "") break;      // 末尾换行不补空行
                    _rtbLog.SelectionStart = _rtbLog.TextLength;
                    _rtbLog.SelectionLength = 0;
                    _rtbLog.SelectionColor = LogColor(line);
                    _rtbLog.AppendText(line + "\r\n");
                }
                _rtbLog.SelectionColor = Ui.InkStrong;
                _rtbLog.SelectionStart = _rtbLog.TextLength;
                _rtbLog.ScrollToCaret();
            }
            catch { }
        }

        static Color LogColor(string line)
        {
            if (line.Contains("ERROR")) return Ui.Danger;
            if (line.Contains("WARN")) return Ui.Warn;
            if (line.Contains("OK")) return Ui.Success;
            if (line.Contains("STEP")) return Ui.Accent;
            return Ui.InkStrong;
        }

        // ================= 对外（无头自检 / 验收脚本）可读的状态 =================
        public int CompRowCount { get { return _lvComp.Items.Count; } }
        public int ProcRowCount { get { return _lvProc.Items.Count; } }
        public int VerifyRowCount { get { return _lvVerify.Items.Count; } }
        public string PlanStatText { get { return _chipPlanStat.Text; } }
        public int LogTextLength { get { return _rtbLog.Text.Length; } }
        public string QuarantineRootText { get { return _scan == null ? "" : _scan.QuarantineRoot; } }

        public int PlanActionCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _planList.RowCount; i++) if (!_planList.Rows[i].IsHeader) n++;
                return n;
            }
        }

        public int PlanCheckedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _planList.RowCount; i++)
                {
                    if (_planList.Rows[i].IsHeader) continue;
                    if (_planList.GetItemChecked(i)) n++;
                }
                return n;
            }
        }

        public int NetworkItemCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _planList.RowCount; i++)
                    if (!_planList.Rows[i].IsHeader && _planList.Rows[i].Action != null
                        && SelState.IsNetworkBlock(_planList.Rows[i].Action.Kind)) n++;
                return n;
            }
        }

        public int NetworkCheckedCount
        {
            get
            {
                int n = 0;
                for (int i = 0; i < _planList.RowCount; i++)
                {
                    if (_planList.Rows[i].IsHeader) continue;
                    if (_planList.Rows[i].Action == null || !SelState.IsNetworkBlock(_planList.Rows[i].Action.Kind)) continue;
                    if (_planList.GetItemChecked(i)) n++;
                }
                return n;
            }
        }

        // 隔离区是否真的建起来了（判「界面说执行了」之外，还要判「文件真被移走了」）
        public bool QuarantineRootExists()
        {
            try
            {
                string q = QuarantineRootText;
                if (string.IsNullOrEmpty(q)) return false;
                if (!Directory.Exists(q)) return false;
                return Directory.GetFileSystemEntries(q).Length > 0;
            }
            catch { return false; }
        }

        // ---------------- 无头自检用的动作入口（走真实按钮事件） ----------------
        // 注意：ButtonBase.PerformClick() 在控件不可见/不可选时是静默空转（不抛异常、不触发 Click）。
        // 四个标签页只有当前页可见，别的页里的按钮 Visible=false → 不先切页就点等于没点。
        // 真人操作也是「先切页再点」，所以这里先切页再 PerformClick。
        public void ClickScan() { SelectTab(0); _btnScan.PerformClick(); }
        public void ClickBuildPlan() { SelectTab(1); _btnPlan.PerformClick(); }
        public void ClickVerify() { SelectTab(2); _btnVerify.PerformClick(); }
        public void ClickPurify() { SelectTab(1); _btnPurify.PerformClick(); }
        public void ClickRestore() { SelectTab(3); _btnRestore.PerformClick(); }
        // 自检用：真的点一下计划列表第一个动作行的勾选框（跳过分组标题行）。
        // 走的是列表自身的命中判定，不是直接改状态，因此能抓住「行画出来了但点不动」的假绿。
        public bool ClickFirstPlanAction(out bool before, out bool after)
        {
            before = false; after = false;
            int i = -1;
            for (int k = 0; k < _planList.RowCount; k++)
            {
                if (_planList.Rows[k].IsHeader) continue;
                i = k; break;
            }
            if (i < 0) return false;
            before = _planList.GetItemChecked(i);
            if (!_planList.ClickRowCheckBox(i)) return false;
            after = _planList.GetItemChecked(i);
            return true;
        }
        public void SetBlockNetwork(bool on) { _cbBlockNet.Checked = on; }
        public void SetScope(string scope) { if (!string.IsNullOrEmpty(scope)) _opt.Scope = scope; }

        // 对外可读状态（无头自检 / 验收脚本）
        public int TaskSeq { get { return _taskSeq; } }
        public string Scope { get { return _opt.Scope; } }
        public string RootOverride { get { return _opt.RootOverride; } }
        public bool PlanButtonCanSelect { get { return _btnPlan.CanSelect; } }
        public string PlanButtonState
        {
            get { return "tab=" + _tabs.SelectedIndex + " visible=" + _btnPlan.Visible + " canSelect=" + _btnPlan.CanSelect + " enabled=" + _btnPlan.Enabled; }
        }

        void SelectTab(int index)
        {
            try { if (_tabs.SelectedIndex != index) _tabs.SelectedIndex = index; } catch { }
            try { Application.DoEvents(); } catch { }
        }

        // 模态确认：无头模式一律确认
        bool Confirm(string title, string msg)
        {
            if (_headless) return true;
            return MessageBox.Show(msg, title, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes;
        }

        // 把控制台输出还给真正的 stdout（界面关闭或自检收尾时）
        public void RestoreConsole()
        {
            try { if (_prevOut != null) Console.SetOut(_prevOut); } catch { }
        }

        // 界面快照：返回画面颜色数（< 8 视为空白快照，不算有效证据）
        public int SaveSnapshot(string path)
        {
            int colors = 0;
            try { Application.DoEvents(); } catch { }
            using (Bitmap bmp = new Bitmap(ClientSize.Width, ClientSize.Height))
            {
                DrawToBitmap(bmp, new Rectangle(0, 0, bmp.Width, bmp.Height));
                colors = CountColors(bmp);
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                bmp.Save(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            return colors;
        }

        static int CountColors(Bitmap bmp)
        {
            HashSet<int> set = new HashSet<int>();
            int step = Math.Max(1, Math.Min(bmp.Width, bmp.Height) / 120);
            for (int y = 0; y < bmp.Height; y += step)
                for (int x = 0; x < bmp.Width; x += step)
                    set.Add(bmp.GetPixel(x, y).ToArgb());
            return set.Count;
        }
    }
}
