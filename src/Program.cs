using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;

namespace SgPurify
{
    public static class Program
    {
        static string _manifestPath = "";
        static string _reportDir = "";
        static bool _assumeYes = false;

        [STAThread]
        public static int Main(string[] args)
        {
            Util.InitConsole();

            // 自测钩子：允许注入一串按键（仅供自动化验收；不设置时行为与普通用户完全一致）
            string keyScript = Environment.GetEnvironmentVariable("SGINPUT_PURIFY_KEYS");
            if (!string.IsNullOrEmpty(keyScript)) KeyScript.Load(keyScript);

            Options o = new Options();
            string mode = "";
            bool elevated = false;
            List<string> pass = new List<string>();
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (a == "--profile") { i++; o.Profile = args[i]; }
                else if (a == "--root") { i++; o.RootOverride = args[i]; }
                else if (a == "--manifest") { i++; _manifestPath = args[i]; }
                else if (a == "--scope") { i++; o.Scope = args[i]; }
                else if (a == "--report") { i++; _reportDir = args[i]; }
                else if (a == "--dry-run") o.DryRun = true;
                else if (a == "--yes" || a == "-y") o.AssumeYes = true;
                else if (a == "--keep-cloud") o.KeepCloud = true;
                else if (a == "--keep-tool") o.KeepTool = true;
                else if (a == "--keep-renderer") o.KeepRenderer = true;
                else if (a == "--keep-handinput") o.KeepHandInput = true;
                else if (a == "--purge-optional") o.PurgeOptional = true;
                else if (a == "--block-network") o.BlockNetwork = true;
                else if (a == "--keep-broker") o.KeepBroker = true;
                else if (a == "--only") { i++; if (i >= args.Length) { Console.WriteLine("--only 需要参数（编号列表，如 1,3-5）"); return 2; } o.Only = args[i]; }
                else if (a == "--except") { i++; if (i >= args.Length) { Console.WriteLine("--except 需要参数（编号列表，如 2,4）"); return 2; } o.Except = args[i]; }
                else if (a == "--elevated") elevated = true;
                else if (a == "--help" || a == "-h" || a == "/?") { PrintHelp(); return 0; }
                else if (a == "--version" || a == "-V") { Console.WriteLine("sginput_purify " + Util.AppVersion()); return 0; }
                else if (!a.StartsWith("-")) { if (mode == "") mode = a; else pass.Add(a); }
            }

            _assumeYes = o.AssumeYes;

            if (_manifestPath == "")
                _manifestPath = ResolveDefaultManifest();
            o.ManifestPath = _manifestPath;
            if (_reportDir == "")
                _reportDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "reports");
            try { if (!Directory.Exists(_reportDir)) Directory.CreateDirectory(_reportDir); } catch { }
            Log.Init(Path.Combine(_reportDir, "sginput_purify.log"));

            // 无命令 = 双击启动 = 打开图形界面；控制台菜单改为显式 menu 子命令（菜单行为本身不变）
            if (mode == "") mode = "gui";
            if (mode != "gui" && mode != "guitest" && mode != "menu" && mode != "scan" && mode != "plan" && mode != "purify" && mode != "restore" && mode != "verify" && mode != "selftest" && mode != "watch")
            {
                Console.WriteLine("未知命令: " + mode);
                PrintHelp();
                return 2;
            }

            bool needAdmin = (mode == "purify" || mode == "restore" || mode == "watch");
            if (needAdmin && !Util.IsAdmin())
            {
                if (!elevated)
                {
                    Log.Info("需要管理员权限，正在请求提权…");
                    string a2 = string.Join(" ", RebuildArgs(mode, o, elevated, true));
                    if (RelaunchElevated(a2)) return 0;
                    Log.Err("提权失败，请以管理员身份重新运行本程序。");
                    return 3;
                }
                else Log.Warn("提权后仍检测到非管理员权限，部分操作会失败。");
            }

            try
            {
                switch (mode)
                {
                    case "gui": return Gui.Run(o, _manifestPath, _reportDir);
                    case "guitest": return Gui.SelfTest(o, _manifestPath, _reportDir);
                    case "menu": return Menu(o);
                    case "scan": return DoScan(o, false);
                    case "plan": return DoPlan(o);
                    case "purify": return DoPurify(o);
                    case "restore": return DoRestore();
                    case "verify": return DoVerify(o);
                    case "selftest": return DoSelfTest();
                    case "watch": return Watch.Run(o);
                }
            }
            catch (Exception ex)
            {
                Log.Err("未捕获异常: " + ex);
                return 1;
            }
            return 0;
        }

        // Default ledger path: machine-level fixed location, so that the ledger does not
        // fork apart when the exe is copied to another folder. Falls back to the exe
        // directory only when the machine-level path is unusable.
        static string ResolveDefaultManifest()
        {
            string localManifest = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "purify-manifest.json");
            try
            {
                string machineDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SogouInputPurify");
                string machineManifest = Path.Combine(machineDir, "purify-manifest.json");
                if (!Directory.Exists(machineDir)) Directory.CreateDirectory(machineDir);
                if (!File.Exists(machineManifest) && File.Exists(localManifest))
                {
                    try { File.Copy(localManifest, machineManifest, true); }
                    catch { }
                }
                return machineManifest;
            }
            catch
            {
                return localManifest;
            }
        }

        static string[] RebuildArgs(string mode, Options o, bool elevated, bool addElevated)
        {
            List<string> a = new List<string>();
            a.Add(mode);
            a.Add("--profile"); a.Add(o.Profile);
            a.Add("--scope"); a.Add(o.Scope);
            if (!string.IsNullOrEmpty(o.RootOverride)) { a.Add("--root"); a.Add(o.RootOverride); }
            a.Add("--manifest"); a.Add(_manifestPath);
            a.Add("--report"); a.Add(_reportDir);
            if (o.DryRun) a.Add("--dry-run");
            if (o.AssumeYes) a.Add("--yes");
            if (o.KeepCloud) a.Add("--keep-cloud");
            if (o.KeepTool) a.Add("--keep-tool");
            if (o.KeepRenderer) a.Add("--keep-renderer");
            if (o.KeepHandInput) a.Add("--keep-handinput");
            if (o.PurgeOptional) a.Add("--purge-optional");
            if (o.BlockNetwork) a.Add("--block-network");
            if (o.KeepBroker) a.Add("--keep-broker");
            if (!string.IsNullOrEmpty(o.Only)) { a.Add("--only"); a.Add(o.Only); }
            if (!string.IsNullOrEmpty(o.Except)) { a.Add("--except"); a.Add(o.Except); }
            if (addElevated) a.Add("--elevated");
            return a.ToArray();
        }

        static bool RelaunchElevated(string args)
        {
            try
            {
                string exe = Assembly.GetExecutingAssembly().Location;
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.Verb = "runas";
                psi.UseShellExecute = true;
                psi.WorkingDirectory = AppDomain.CurrentDomain.BaseDirectory;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex) { Log.Err("提权失败: " + ex.Message); return false; }
        }

        // ---------------- 菜单 ----------------
        static int Menu(Options o)
        {
            Banner();
            ScanResult s = Scanner.Scan(o.RootOverride);
            if (!s.SogouInstalled)
            {
                Log.Warn("未检测到搜狗输入法安装（未找到安装目录）。可尝试 --root <路径> 指定。");
                return 0;
            }
            PrintScan(s);
            Console.WriteLine();
            Log.Step("请选择操作：");
            Console.WriteLine("  [1] 仅体检（只读扫描，生成报告）");
            Console.WriteLine("  [2] 生成净化计划（不改动任何东西）");
            Console.WriteLine("  [3] 执行净化（隔离组件 + 断自启 + 断更新通道，可回滚）");
            Console.WriteLine("  [4] 回滚（按清单还原上一步净化）");
            Console.WriteLine("  [5] 自检（检查净化是否被系统更新推翻）");
            Console.WriteLine("  [0] 退出");
            Console.Write("选择 > ");
            string sel = Console.ReadLine();
            if (sel == null) return 0;
            sel = sel.Trim();
            if (sel == "1") return DoScan(o, true);
            if (sel == "2") return DoPlan(o);
            if (sel == "3") return DoPurify(o);
            if (sel == "4") return DoRestore();
            if (sel == "5") return DoVerify(o);
            Log.Info("已退出。");
            return 0;
        }

        static void Banner()
        {
            Console.WriteLine("==========================================================");
            Console.WriteLine("  搜狗输入法净化工具  sginput_purify");
            Console.WriteLine("  目标：去掉捆绑组件、后台常驻进程、自动更新与推广回填");
            Console.WriteLine("  原则：只隔离不删除，全部动作可回滚");
            Console.WriteLine("==========================================================");
        }

        static void PrintHelp()
        {
            Console.WriteLine("sginput_purify " + Util.AppVersion() + " —— 搜狗输入法净化工具");
            Console.WriteLine();
            Console.WriteLine("用法:");
            Console.WriteLine("  sginput_purify.exe [命令] [选项]");
            Console.WriteLine();
            Console.WriteLine("命令:");
            Console.WriteLine("  gui       打开图形界面（双击 exe 即走这条）");
            Console.WriteLine("  guitest   图形界面无头自检（自动化验收用）");
            Console.WriteLine("  menu      控制台交互菜单");
            Console.WriteLine("  scan      只读体检，输出组件/进程/服务/自启清单");
            Console.WriteLine("  plan      生成净化计划但不执行");
            Console.WriteLine("  purify    执行净化（需要管理员）");
            Console.WriteLine("  restore   按清单回滚上一次净化（需要管理员）");
            Console.WriteLine("  verify    自检：检查净化是否被搜狗更新推翻");
            Console.WriteLine("  selftest  勾选逻辑自测（不碰系统）");
            Console.WriteLine("  watch     常驻哨兵：文件事件即时净化 + 每 120 分钟兜底（需要管理员）");
            Console.WriteLine("  (无命令)  打开图形界面");
            Console.WriteLine();
            Console.WriteLine("选项:");
            Console.WriteLine("  --profile <light|balanced|aggressive>  净化档位，默认 balanced");
            Console.WriteLine("  --scope <full|file|reg>  full=全部动作；file=只隔离文件；reg=只改注册表（演练/夹具用）");
            Console.WriteLine("  --purge-optional   额外隔离可选组件（手写输入/CEF 渲染器）");
            Console.WriteLine("  --keep-cloud       保留并【恢复】云输入 SogouCloud.exe：解除它的出站阻断 + 把已隔离的放回原位");
            Console.WriteLine("  --keep-tool        保留 SGTool.exe（属性面板/状态栏）");
            Console.WriteLine("  --keep-renderer    保留 SGRender CEF 渲染器");
            Console.WriteLine("  --keep-handinput   保留手写输入组件");
            Console.WriteLine("  --keep-broker      解除输入法核心 SogouImeBroker 的出站阻断（默认随 --block-network 一起阻断）");
            Console.WriteLine("  --block-network    额外添加出站阻断防火墙规则（交互勾选时网络项默认不勾，--yes 时照常执行）");
            Console.WriteLine("  --only <编号列表>   只清理指定编号的项目（如 1,3-5），编号见 plan 输出的序号");
            Console.WriteLine("  --except <编号列表> 跳过指定编号的项目（如 2,4），与 --only 互斥");
            Console.WriteLine("  --dry-run          只显示不执行");
            Console.WriteLine("  --yes              跳过交互确认");
            Console.WriteLine("  --root <path>      指定搜狗安装目录");
            Console.WriteLine("  --manifest <path>  指定清单文件路径");
            Console.WriteLine("  --report <path>    指定报告输出目录");
        }

        // ---------------- 自测（勾选逻辑，不碰系统） ----------------
        static int DoSelfTest()
        {
            Banner();
            Log.Step("勾选逻辑自测：");
            int fail = Selector.SelfTest();
            fail += CloudPolicy.SelfTest();
            Log.Step("进程保留语义自测（--keep-cloud / --keep-tool）：");
            fail += Planner.SelfTest();
            if (fail == 0) { Log.Ok("SELFTEST_ALL_OK"); return 0; }
            Log.Err("SELFTEST_FAIL " + fail);
            return 1;
        }

        // ---------------- 体检 ----------------
        static int DoScan(Options o, bool fromMenu)
        {
            Banner();
            ScanResult s = Scanner.Scan(o.RootOverride);
            if (!s.SogouInstalled) { Log.Warn("未检测到搜狗输入法安装。"); return 0; }
            PrintScan(s);
            string rep = Path.Combine(_reportDir, "scan-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".txt");
            try
            {
                using (StreamWriter w = new StreamWriter(rep, false, new UTF8Encoding(true)))
                {
                    w.Write("搜狗输入法体检报告  " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "\n");
                    w.Write("安装根: " + s.Root + "\n\n");
                    w.Write("--- 组件 ---\n");
                    for (int i = 0; i < s.Components.Count; i++)
                    {
                        ComponentInfo c = s.Components[i];
                        w.Write(string.Format("{0,-16} {1,12}  版本:{2,-14} {3}\n",
                            c.Name, Util.HumanSize(c.Size), c.Versions, c.Known ? ("[" + c.Title + "] " + c.Reason) : "（未登记组件）"));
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
                    w.Write("\n--- 搜狗注册表关键值 ---\n");
                    for (int i = 0; i < s.RegValues.Count; i++)
                        w.Write(string.Format("{0,-58} {1,-34} = {2}  <{3}>\n", s.RegValues[i].Path, s.RegValues[i].Name,
                            s.RegValues[i].Value, s.RegValues[i].Kind));
                }
                Log.Ok("体检报告已生成: " + rep);
            }
            catch (Exception ex) { Log.Err("写报告失败: " + ex.Message); }
            return 0;
        }

        static void PrintScan(ScanResult s)
        {
            Log.Ok("安装根目录: " + s.Root);
            string appDir = Planner.FindAppDir(s.Root);
            if (appDir != "") Log.Ok("主程序目录: " + appDir);
            Log.Ok("组件目录体积合计: " + Util.HumanSize(s.TotalComponentSize));

            Console.WriteLine();
            Log.Step("组件清单：");
            Console.WriteLine(string.Format("  {0,-16} {1,10}  {2,-12} {3}", "组件", "体积", "版本", "判定"));
            for (int i = 0; i < s.Components.Count; i++)
            {
                ComponentInfo c = s.Components[i];
                string verdict = c.Known ? ("隔离-" + c.Tier) : "保留";
                Console.WriteLine(string.Format("  {0,-16} {1,10}  {2,-12} {3}", c.Name, Util.HumanSize(c.Size),
                    c.Versions, verdict));
                if (c.Known)
                    Console.WriteLine(string.Format("      └ {0}", c.Reason));
            }

            Console.WriteLine();
            Log.Step("运行中的搜狗相关进程：");
            if (s.Processes.Count == 0) Console.WriteLine("  (无)");
            for (int i = 0; i < s.Processes.Count; i++)
            {
                ProcInfo p = s.Processes[i];
                string tag = p.Core ? "【核心·保留】" : (p.Noise ? "【噪声·待处理】" : "【其他】");
                Console.WriteLine(string.Format("  {0,-24} PID={1,-8} {2}", p.Name, p.Pid, tag));
                if (!string.IsNullOrEmpty(p.Path)) Console.WriteLine("      " + p.Path);
            }

            Console.WriteLine();
            Log.Step("服务：");
            if (s.Services.Count == 0) Console.WriteLine("  (无)");
            for (int i = 0; i < s.Services.Count; i++)
                Console.WriteLine(string.Format("  {0,-22} 启动类型={1,-12} 状态={2,-10} {3}",
                    s.Services[i].Name, s.Services[i].StartMode, s.Services[i].State, s.Services[i].PathName));

            Console.WriteLine();
            Log.Step("自启项：");
            if (s.RunEntries.Count == 0) Console.WriteLine("  (无)");
            for (int i = 0; i < s.RunEntries.Count; i++)
                Console.WriteLine("  " + s.RunEntries[i].Hive + "\\" + s.RunEntries[i].Path + "\\" + s.RunEntries[i].Name + " = " + s.RunEntries[i].Value);

            Console.WriteLine();
            Log.Step("计划任务：");
            if (s.Tasks.Count == 0) Console.WriteLine("  (无)");
            for (int i = 0; i < s.Tasks.Count; i++)
                Console.WriteLine("  " + s.Tasks[i].Name + "  状态=" + s.Tasks[i].State);
        }

        // ---------------- 计划 ----------------
        static int DoPlan(Options o)
        {
            ScanResult s = Scanner.Scan(o.RootOverride);
            if (!s.SogouInstalled) { Log.Warn("未检测到搜狗输入法安装。"); return 0; }
            List<PlannedAction> plan = Planner.Build(s, o);
            if (Selector.HasIndexFilter(o))
            {
                string err;
                List<int> nos;
                List<PlannedAction> sel = Selector.FilterByIndex(plan, o, out err, out nos);
                if (sel == null) { Log.Err("编号筛选失败: " + err); return 2; }
                PrintPlan(sel, s, o, nos);
                return 0;
            }
            PrintPlan(plan, s, o);
            return 0;
        }

        static void PrintPlan(List<PlannedAction> plan, ScanResult s, Options o)
        {
            PrintPlan(plan, s, o, null);
        }

        // numbers 为 null 时按 1..N 顺序编号；否则用给定编号（筛选后保持原编号不跳号）
        static void PrintPlan(List<PlannedAction> plan, ScanResult s, Options o, List<int> numbers)
        {
            Console.WriteLine();
            Log.Step("净化计划（档位: " + o.Profile + "）：");
            long freed = 0;
            int idx = 0;
            for (int i = 0; i < plan.Count; i++)
            {
                PlannedAction pa = plan[i];
                idx++;
                int no = idx;
                if (numbers != null && i < numbers.Count) no = numbers[i];
                if (pa.Kind == "quarantineDir" || pa.Kind == "quarantineFile") freed += pa.Size;
                Console.WriteLine(string.Format("  {0,2}. [{1,-15}] {2}", no, pa.Kind, pa.Detail));
                Console.WriteLine(string.Format("        理由: {0}", pa.Reason));
                if (pa.Warning) Console.WriteLine("        注意: 有功能代价 -> " + pa.Cost);
            }
            Console.WriteLine();
            Log.Ok("预计释放空间: " + Util.HumanSize(freed));
            Log.Info("隔离区: " + s.QuarantineRoot + "（同盘改名，不复制、不删除，可原样还原）");
        }

        // ---------------- 执行净化 ----------------
        public static int DoPurify(Options o)
        {
            Banner();
            ScanResult s = Scanner.Scan(o.RootOverride);
            if (!s.SogouInstalled) { Log.Warn("未检测到搜狗输入法安装。"); return 1; }
            List<PlannedAction> plan = Planner.Build(s, o);

            Console.WriteLine();
            Log.Warn("执行须知：");
            Console.WriteLine("  · 组件将被【移到隔离区】，不是删除，随时可用 restore 还原");
            Console.WriteLine("  · 搜狗输入法本体、词库、皮肤、TSF 输入核心不受影响");
            Console.WriteLine("  · 清单文件: " + _manifestPath);

            // ---- 勾选环节：决定这一次到底做哪几项 ----
            bool interactive = (!Selector.HasIndexFilter(o)) && (!o.AssumeYes) && (!o.DryRun);
            List<PlannedAction> chosen = null;
            List<int> origNos = null;
            string selErr = "";
            if (interactive)
            {
                Console.WriteLine();
                Log.Step("请勾选本次要清理的项目：");
                bool ok = Selector.Choose(plan, out chosen, out origNos, out selErr);
                if (!ok)
                {
                    Log.Info(string.IsNullOrEmpty(selErr) ? "已取消，未做任何改动。" : selErr);
                    return 0;
                }
                if (chosen.Count == 0) { Log.Info("没有勾选任何项目，未做任何改动。"); return 0; }
            }
            else if (Selector.HasIndexFilter(o))
            {
                chosen = Selector.FilterByIndex(plan, o, out selErr, out origNos);
                if (chosen == null) { Log.Err("编号筛选失败: " + selErr); return 2; }
                if (chosen.Count == 0) { Log.Info("按指定编号筛选后没有任何项目，未做任何改动。"); return 0; }
                Console.WriteLine();
                Log.Step("完整净化计划（编号即 --only / --except 使用的编号）：");
                PrintPlan(plan, s, o);
            }
            else
            {
                chosen = plan;   // --yes / --dry-run：保持原来的全量行为
            }

            Console.WriteLine();
            Log.Step("本次实际执行的项目（" + chosen.Count + " / " + plan.Count + "）：");
            PrintPlan(chosen, s, o, origNos);

            if (!o.AssumeYes && !o.DryRun)
            {
                if (!Selector.ReadConfirm("确认执行以上 " + chosen.Count + " 项？输入 y 继续，其它键取消 > "))
                {
                    Log.Info("已取消，未做任何改动。");
                    return 0;
                }
            }
            if (o.DryRun)
            {
                Log.Info("--dry-run：仅展示计划，未做任何改动。");
                return 0;
            }

            Log.Step("开始执行…");
            ApplyResult r = Applier.Apply(s, chosen, o, _manifestPath);
            Console.WriteLine();
            Log.Ok("完成: 成功 " + r.Done + " 项, 跳过 " + r.Skipped + " 项, 失败 " + r.Failed + " 项");
            Log.Ok("释放空间: " + Util.HumanSize(r.FreedBytes));
            Log.Info("清单已保存: " + _manifestPath);
            if (r.Errors.Count > 0)
            {
                Log.Warn("以下项目处理失败：");
                for (int i = 0; i < r.Errors.Count; i++) Console.WriteLine("    - " + r.Errors[i]);
            }
            Console.WriteLine();
            Log.Step("净化后自检：");
            DoVerify(o);
            Log.Info("如需完全还原： " + Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "sginput_purify.exe") + " restore");
            return r.Failed > 0 ? 1 : 0;
        }

        // ---------------- 回滚 ----------------
        static int DoRestore()
        {
            Banner();
            if (!File.Exists(_manifestPath))
            {
                Log.Err("找不到清单文件: " + _manifestPath);
                return 1;
            }
            Log.Info("将按清单还原: " + _manifestPath);
            if (!_assumeYes)
            {
                Console.Write("确认还原？输入 y 继续，其它键取消 > ");
                string ans = Console.ReadLine();
                if (ans == null || ans.Trim().ToLowerInvariant() != "y")
                {
                    Log.Info("已取消。");
                    return 0;
                }
            }
            ApplyResult r = Applier.Restore(_manifestPath);
            Log.Ok("回滚完成: 成功 " + r.Done + " 项, 跳过 " + r.Skipped + " 项, 失败 " + r.Failed + " 项");
            for (int i = 0; i < r.Errors.Count; i++) Console.WriteLine("    - " + r.Errors[i]);
            return r.Failed > 0 ? 1 : 0;
        }

        static bool o_AssumeYes()
        {
            // restore 模式强制交互确认（安全优先），除非命令行带 --yes
            return false;
        }

        // ---------------- 自检 ----------------
        public static int DoVerify(Options o)
        {
            ScanResult s = Scanner.Scan(o.RootOverride);
            if (!s.SogouInstalled) { Log.Warn("未检测到搜狗输入法安装。"); return 0; }
            int problems = 0;
            int pendingCount = 0;

            Console.WriteLine();
            Log.Step("自检报告");
            bool everPurged = File.Exists(_manifestPath);
            // 读历史清单：区分"被系统下载回来"和"上次本来就没隔离成功"，这两者不是一回事
            List<string> purged = new List<string>();
            List<string> pendingReboot = new List<string>();
            if (everPurged)
            {
                try
                {
                    Manifest hist = ManifestStore.Load(_manifestPath);
                    for (int i = 0; i < hist.actions.Count; i++)
                    {
                        ActionRecord hr = hist.actions[i];
                        if (hr.type != "quarantineDir" && hr.type != "quarantineFile" && hr.type != "quarantineDirContent" && hr.type != "quarantineDirReboot") continue;
                        if (string.IsNullOrEmpty(hr.src) || string.IsNullOrEmpty(hr.dst)) continue;
                        purged.Add(hr.src);
                        if (hr.type == "quarantineDirReboot") pendingReboot.Add(hr.src);
                    }
                }
                catch { }
            }
            if (!everPurged) Console.WriteLine("  提示: 未找到历史净化清单，以下为【待处理项】，不是回潮");
            Console.WriteLine("  [1] 组件是否已被重新下载回来");
            for (int i = 0; i < s.Components.Count; i++)
            {
                ComponentInfo c = s.Components[i];
                if (!c.Known || c.Tier != "core") continue;
                bool wasPurged = false;
                for (int k = 0; k < purged.Count; k++)
                    if (string.Equals(purged[k], c.Path, StringComparison.OrdinalIgnoreCase)) { wasPurged = true; break; }
                bool pendingBoot = false;
                for (int k = 0; k < pendingReboot.Count; k++)
                    if (string.Equals(pendingReboot[k], c.Path, StringComparison.OrdinalIgnoreCase)) { pendingBoot = true; break; }
                if (Directory.Exists(c.Path))
                {
                    long sz = Util.DirSize(c.Path);
                    if (sz == 0) Console.WriteLine("      [已隔离·残留空壳] " + c.Name + " 目录还在但内容已清空");
                    else
                    {
                        if (pendingBoot) pendingCount++;
                        else problems++;
                        if (pendingBoot) Console.WriteLine("      [待重启] " + c.Name + " 已排队，开机后自动搬离（重启一次即完成）");
                        else if (wasPurged) Console.WriteLine("      [回潮] " + c.Name + " 已被重新安装/下载，需要再次净化");
                        else Console.WriteLine("      [未隔离] " + c.Name + " 仍在原位（上次隔离未成功，请重跑 purify）");
                    }
                }
                else if (wasPurged) Console.WriteLine("      [已隔离] " + c.Name + " 未回潮");
                else Console.WriteLine("      [不在位] " + c.Name + "（历史清单无记录）");
            }

            Console.WriteLine("  [2] 噪声后台进程");
            int alive = 0;
            for (int i = 0; i < s.Processes.Count; i++)
            {
                ProcInfo p = s.Processes[i];
                if (!p.Noise) continue;
                // 用户明确要保留的功能（云输入等）不算回潮
                if (o.KeepCloud && string.Equals(p.Name, "SogouCloud.exe", StringComparison.OrdinalIgnoreCase))
                { Console.WriteLine("      [按需保留] " + p.Name + " PID=" + p.Pid + "（--keep-cloud：云输入/云词库/账号同步）"); continue; }
                if (o.KeepTool && string.Equals(p.Name, "SGTool.exe", StringComparison.OrdinalIgnoreCase))
                { Console.WriteLine("      [按需保留] " + p.Name + " PID=" + p.Pid + "（--keep-tool）"); continue; }
                alive++;
                problems++;
                Console.WriteLine("      [仍在运行] " + p.Name + " PID=" + p.Pid + "  " + p.Path);
            }
            if (alive == 0) Console.WriteLine("      [已清除] 没有噪声进程在运行");

            Console.WriteLine("  [3] 自更新服务");
            for (int i = 0; i < s.Services.Count; i++)
            {
                SvcInfo svc = s.Services[i];
                bool isNoise = false;
                for (int k = 0; k < Catalog.NoiseServices.Length; k++)
                    if (string.Equals(Catalog.NoiseServices[k], svc.Name, StringComparison.OrdinalIgnoreCase)) isNoise = true;
                if (!isNoise) continue;
                if (svc.StartMode.ToUpperInvariant().Contains("DISABLED")) Console.WriteLine("      [已禁用] " + svc.Name);
                else { problems++; Console.WriteLine("      [未禁用] " + svc.Name + " 启动类型=" + svc.StartMode); }
            }

            Console.WriteLine("  [4] 关键注册表开关");
            string[] checks = new string[]
            {
                "HKCU\\Software\\SogouInput\\Update\\AutoUpdate",
                "HKCU\\Software\\SogouInput\\General\\EnableRightClickMenu"
            };
            for (int i = 0; i < checks.Length; i++)
            {
                string full = checks[i];
                string rest = full.Substring(full.IndexOf('\\') + 1);
                int slash = rest.LastIndexOf('\\');
                string keyPath = rest.Substring(0, slash);
                string valName = rest.Substring(slash + 1);
                Microsoft.Win32.RegistryKey k = Util.OpenKey(Microsoft.Win32.RegistryHive.CurrentUser, keyPath, false, false);
                string val = "";
                if (k != null) { val = Convert.ToString(k.GetValue(valName)); k.Close(); }
                if (val == "0") Console.WriteLine("      [正常] " + valName + " = 0");
                else { problems++; Console.WriteLine("      [异常] " + valName + " = " + (val == "" ? "<无>" : val)); }
            }

            Console.WriteLine("  [5] 云功能放行状态（域名分流是否正确）");
            string hostsFile = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers", "etc", "hosts");
            bool hostsReadable = false;
            try
            {
                if (File.Exists(hostsFile))
                {
                    hostsReadable = true;
                    string[] hl = File.ReadAllLines(hostsFile);
                    int blockedCloud = 0;
                    for (int i = 0; i < hl.Length; i++)
                    {
                        if (hl[i].IndexOf("sginput_purify", StringComparison.OrdinalIgnoreCase) < 0) continue;
                        // 必须精确取主机名（第二个字段），不能用子串匹配：
                        // pro.cdn.ime.sogou.com 是「下发用的 url_mapping 表」，名字里含 "ime.sogou.com"，
                        // 子串匹配会把它误判成「云服务域名被屏蔽」（v1.3.1 首跑时确实误报了一次）。
                        string[] parts = hl[i].Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
                        if (parts.Length < 2) continue;
                        string host = parts[1].ToLowerInvariant();
                        for (int k = 0; k < Catalog.CloudDomains.Length; k++)
                        {
                            if (!string.Equals(host, Catalog.CloudDomains[k].ToLowerInvariant(), StringComparison.Ordinal)) continue;
                            blockedCloud++;
                            problems++;
                            Console.WriteLine("      [异常] 云服务域名被本工具屏蔽: " + Catalog.CloudDomains[k] + "（云输入/云词库会失效，删掉 hosts 里那一行即可）");
                        }
                    }
                    if (blockedCloud == 0) Console.WriteLine("      [正常] hosts 未屏蔽任何云服务域名");
                }
            }
            catch { }
            if (!hostsReadable) Console.WriteLine("      [跳过] 读不到 hosts 文件");
            string appDirV = Planner.FindAppDir(s.Root);
            string cloudExe = appDirV == "" ? "" : Path.Combine(appDirV, "SogouCloud.exe");
            if (cloudExe != "" && File.Exists(cloudExe)) Console.WriteLine("      [在位] 云输入进程 SogouCloud.exe 已在原位");
            else if (o.KeepCloud) { problems++; Console.WriteLine("      [缺失] --keep-cloud 要求 SogouCloud.exe 在原位，但它不在（跑一次 purify --keep-cloud 放回）"); }
            else Console.WriteLine("      [已隔离] 云输入进程 SogouCloud.exe 已隔离（--keep-cloud 可放回并放行）");

            Console.WriteLine();
            if (pendingCount > 0) Console.WriteLine("      [待重启] " + pendingCount + " 项已排队，开机后自动搬离，重启一次即完成");
            if (problems == 0) Log.Ok("自检通过：净化状态完好，未被搜狗自动更新推翻。");
            else Log.Warn("自检发现 " + problems + " 处回潮/异常，建议重新执行 purify。");
            return problems == 0 ? 0 : 1;
        }
    }
}
