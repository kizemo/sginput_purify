using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.ServiceProcess;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace SgPurify
{
    public class ComponentInfo
    {
        public string Name = "";
        public string Path = "";
        public string Title = "";
        public string Reason = "";
        public string Tier = "";
        public string Cost = "";
        public string Versions = "";
        public long Size = 0;
        public bool Known = false;
        public bool Quarantined = false;
    }

    public class ProcInfo
    {
        public string Name = "";
        public string Path = "";
        public int Pid = 0;
        public bool Noise = false;
        public bool Core = false;
    }

    public class SvcInfo
    {
        public string Name = "";
        public string DisplayName = "";
        public string State = "";
        public string StartMode = "";
        public string PathName = "";
    }

    public class TaskInfo
    {
        public string Name = "";
        public string State = "";
    }

    public class RunEntry
    {
        public string Hive = "";
        public string Path = "";
        public string Name = "";
        public string Value = "";
    }

    public class RegVal
    {
        public string Hive = "";
        public string Path = "";
        public string Name = "";
        public string Value = "";
        public string Kind = "";
    }

    public class ScanResult
    {
        public string Root = "";
        public string Version = "";
        public string QuarantineRoot = "";
        public List<ComponentInfo> Components = new List<ComponentInfo>();
        public List<ProcInfo> Processes = new List<ProcInfo>();
        public List<SvcInfo> Services = new List<SvcInfo>();
        public List<TaskInfo> Tasks = new List<TaskInfo>();
        public List<RunEntry> RunEntries = new List<RunEntry>();
        public List<RegVal> RegValues = new List<RegVal>();
        public bool SogouInstalled = false;

        public long TotalComponentSize
        {
            get { long t = 0; for (int i = 0; i < Components.Count; i++) t += Components[i].Size; return t; }
        }
    }

    public static class Scanner
    {
        static readonly Regex SogouRx = new Regex(@"(?i)sogou|sgtool|sogoucloud|sgdownload|sogouime|sgim_|biz_");

        // ---------------- 安装根目录定位 ----------------
        public static string FindRoot(string overrideRoot)
        {
            if (!string.IsNullOrEmpty(overrideRoot) && Directory.Exists(overrideRoot)) return overrideRoot;

            // 1) 卸载登记
            string[] uninst = new string[]
            {
                "SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*",
                "SOFTWARE\\WOW6432Node\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\*"
            };
            for (int v = 0; v < 2; v++)
            {
                RegistryKey h = Util.OpenKey(RegistryHive.LocalMachine, uninst[v].Substring(0, uninst[v].IndexOf("\\*")), false, v == 1);
                if (h == null) continue;
                foreach (string sub in h.GetSubKeyNames())
                {
                    RegistryKey k = h.OpenSubKey(sub);
                    if (k == null) continue;
                    string dn = k.GetValue("DisplayName") as string;
                    string loc = k.GetValue("InstallLocation") as string;
                    if (!string.IsNullOrEmpty(dn) && dn.IndexOf("搜狗", StringComparison.OrdinalIgnoreCase) >= 0
                        && !string.IsNullOrEmpty(loc) && Directory.Exists(loc)) return loc;
                }
            }

            // 2) 常见路径
            string[] candidates = new string[]
            {
                @"D:\Program Files (x86)\SogouInput",
                @"C:\Program Files (x86)\SogouInput",
                @"C:\Program Files\SogouInput",
                @"D:\Program Files\SogouInput"
            };
            for (int i = 0; i < candidates.Length; i++)
                if (Directory.Exists(candidates[i])) return candidates[i];
            return "";
        }

        // ---------------- 主扫描 ----------------
        public static ScanResult Scan(string rootOverride)
        {
            ScanResult r = new ScanResult();
            r.Root = FindRoot(rootOverride);
            r.SogouInstalled = !string.IsNullOrEmpty(r.Root) && Directory.Exists(r.Root);
            if (!r.SogouInstalled) return r;

            r.QuarantineRoot = Path.Combine(r.Root, "Components.purified");

            ScanComponents(r);
            ScanProcesses(r);
            ScanServices(r);
            ScanTasks(r);
            ScanRunKeys(r);
            ScanRegistry(r);
            return r;
        }

        static void ScanComponents(ScanResult r)
        {
            string comp = Path.Combine(r.Root, "Components");
            if (!Directory.Exists(comp)) return;
            string[] dirs = Directory.GetDirectories(comp);
            Array.Sort(dirs);
            for (int i = 0; i < dirs.Length; i++)
            {
                ComponentInfo c = new ComponentInfo();
                c.Name = Path.GetFileName(dirs[i]);
                c.Path = dirs[i];
                c.Size = Util.DirSize(dirs[i]);
                string[] vers = Directory.GetDirectories(dirs[i]);
                Array.Sort(vers);
                StringBuilder sb = new StringBuilder();
                for (int v = 0; v < vers.Length; v++)
                {
                    if (sb.Length > 0) sb.Append(", ");
                    sb.Append(Path.GetFileName(vers[v]));
                }
                c.Versions = sb.ToString();
                ComponentRule rule = Catalog.Find(c.Name);
                if (rule != null)
                {
                    c.Known = true; c.Title = rule.Title; c.Reason = rule.Reason;
                    c.Tier = rule.Tier; c.Cost = rule.Cost;
                }
                r.Components.Add(c);
            }
        }

        static void ScanProcesses(ScanResult r)
        {
            foreach (Process p in Process.GetProcesses())
            {
                string pn = "";
                string path = "";
                try { pn = p.ProcessName; } catch { continue; }
                try { path = p.MainModule.FileName; } catch { }
                bool isSogou = SogouRx.IsMatch(pn) || (path != null && path.IndexOf("Sogou", StringComparison.OrdinalIgnoreCase) >= 0);
                if (!isSogou) continue;
                ProcInfo pi = new ProcInfo();
                pi.Name = pn + ".exe";
                pi.Path = path;
                pi.Pid = p.Id;
                pi.Noise = Contains(Catalog.NoiseProcesses, pn);
                pi.Core = Contains(Catalog.CoreProcesses, pn);
                r.Processes.Add(pi);
            }
        }

        static bool Contains(string[] arr, string v)
        {
            for (int i = 0; i < arr.Length; i++)
                if (string.Equals(arr[i], v, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static void ScanServices(ScanResult r)
        {
            ServiceController[] all;
            try { all = ServiceController.GetServices(); } catch { all = new ServiceController[0]; }
            for (int i = 0; i < all.Length; i++)
            {
                ServiceController sc = all[i];
                string name = "", disp = "";
                try { name = sc.ServiceName; } catch { continue; }
                try { disp = sc.DisplayName; } catch { }
                if (!SogouRx.IsMatch(name) && !SogouRx.IsMatch(disp)) continue;

                SvcInfo s = new SvcInfo();
                s.Name = name;
                s.DisplayName = disp;
                try { s.State = sc.Status.ToString(); } catch { }

                // 启动类型：sc qc 的输出标签在中文系统上是本地化的，
                // 但取值（AUTO_START / DEMAND_START / DISABLED ...）始终是英文，按取值判定即可跨语言。
                string outp;
                Util.Run("sc.exe", "qc \"" + name + "\"", out outp);
                string[] lines = outp.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
                for (int j = 0; j < lines.Length; j++)
                {
                    string l = lines[j];
                    if (l.Contains("AUTO_START")) s.StartMode = "AUTO_START";
                    else if (l.Contains("DEMAND_START")) s.StartMode = "DEMAND_START";
                    else if (l.Contains("DISABLED")) s.StartMode = "DISABLED";
                    else if (l.Contains("SYSTEM_START")) s.StartMode = "SYSTEM_START";
                    else if (l.Contains("BOOT_START")) s.StartMode = "BOOT_START";
                }

                // 服务路径：从注册表读 ImagePath，避免依赖本地化输出
                RegistryKey sk = Util.OpenKey(RegistryHive.LocalMachine,
                    "SYSTEM\\CurrentControlSet\\Services\\" + name, false, false);
                if (sk == null) sk = Util.OpenKey(RegistryHive.LocalMachine,
                    "SYSTEM\\CurrentControlSet\\Services\\" + name, false, true);
                if (sk != null)
                {
                    s.PathName = Convert.ToString(sk.GetValue("ImagePath"));
                    sk.Close();
                }
                r.Services.Add(s);
            }
        }

        static void ScanTasks(ScanResult r)
        {
            string outp;
            Util.Run("schtasks.exe", "/query /fo csv", out outp);
            string[] lines = outp.Split(new string[] { "\r\n", "\n" }, StringSplitOptions.None);
            for (int i = 1; i < lines.Length; i++)
            {
                string ln = lines[i];
                if (string.IsNullOrEmpty(ln)) continue;
                string[] cells = SplitCsv(ln);
                if (cells.Length < 1) continue;
                string name = cells[0].Trim();
                if (name.Length == 0) continue;
                if (!SogouRx.IsMatch(name)) continue;
                // 自己的巡检任务不能被自己禁用：任务名里也带 sogou 会被上面的正则捞进来，
                // 结果就是巡检跑一次把自己禁掉一次（2026-12-03 实测巡检任务一直是 Disabled 的真凶）。
                if (name.IndexOf("Purify", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                TaskInfo t = new TaskInfo();
                t.Name = name;
                t.State = cells.Length > 2 ? cells[2].Trim() : "";
                r.Tasks.Add(t);
            }
        }

        static string[] SplitCsv(string line)
        {
            List<string> res = new List<string>();
            StringBuilder cur = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"')
                    {
                        if (i + 1 < line.Length && line[i + 1] == '"') { cur.Append('"'); i++; }
                        else q = false;
                    }
                    else cur.Append(c);
                }
                else
                {
                    if (c == '"') q = true;
                    else if (c == ',') { res.Add(cur.ToString()); cur.Length = 0; }
                    else cur.Append(c);
                }
            }
            res.Add(cur.ToString());
            return res.ToArray();
        }

        static void ScanRunKeys(ScanResult r)
        {
            string[] paths = new string[]
            {
                "Software\\Microsoft\\Windows\\CurrentVersion\\Run",
                "Software\\Microsoft\\Windows\\CurrentVersion\\RunOnce",
                "Software\\Microsoft\\Windows\\CurrentVersion\\RunServices"
            };
            RegistryHive[] hives = new RegistryHive[] { RegistryHive.CurrentUser, RegistryHive.LocalMachine };
            for (int h = 0; h < hives.Length; h++)
            {
                for (int p = 0; p < paths.Length; p++)
                {
                    for (int v = 0; v < 2; v++)
                    {
                        RegistryKey k = Util.OpenKey(hives[h], paths[p], false, v == 1);
                        if (k == null) continue;
                        foreach (string name in k.GetValueNames())
                        {
                            string val = k.GetValue(name) as string;
                            if (val == null) continue;
                            if (!SogouRx.IsMatch(name) && !SogouRx.IsMatch(val)) continue;
                            RunEntry e = new RunEntry();
                            e.Hive = hives[h] == RegistryHive.CurrentUser ? "HKCU" : "HKLM";
                            e.Path = paths[p];
                            e.Name = name;
                            e.Value = val;
                            r.RunEntries.Add(e);
                            break; // 同一 key 只取一次（32/64 视图重复）
                        }
                    }
                }
            }
            // 启动文件夹
            string[] folders = new string[]
            {
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup)
            };
            for (int i = 0; i < folders.Length; i++)
            {
                if (!Directory.Exists(folders[i])) continue;
                string[] files = Directory.GetFiles(folders[i]);
                for (int f = 0; f < files.Length; f++)
                {
                    if (!SogouRx.IsMatch(Path.GetFileName(files[f]))) continue;
                    RunEntry e = new RunEntry();
                    e.Hive = "FOLDER";
                    e.Path = folders[i];
                    e.Name = Path.GetFileName(files[f]);
                    e.Value = files[f];
                    r.RunEntries.Add(e);
                }
            }
        }

        static void ScanRegistry(ScanResult r)
        {
            string[] keys = new string[]
            {
                "Software\\SogouInput",
                "Software\\SogouInput\\Update",
                "Software\\SogouInput\\SGBizProm",
                "Software\\SogouInput\\General",
                "Software\\SogouInput\\SearchEngine",
                "Software\\SogouInput\\KernelReport",
                "Software\\SogouInput\\LongConn"
            };
            for (int i = 0; i < keys.Length; i++)
            {
                RegistryKey k = Util.OpenKey(RegistryHive.CurrentUser, keys[i], false, false);
                if (k == null) continue;
                foreach (string name in k.GetValueNames())
                {
                    RegVal v = new RegVal();
                    v.Hive = "HKCU"; v.Path = keys[i]; v.Name = name;
                    v.Value = Convert.ToString(k.GetValue(name), CultureInfo.InvariantCulture);
                    v.Kind = k.GetValueKind(name).ToString();
                    r.RegValues.Add(v);
                }
            }
        }
    }

    // ------------------------------------------------------------------
    // 净化计划
    // ------------------------------------------------------------------
    public class PlannedAction
    {
        public string Kind = "";
        public string Target = "";
        public string Detail = "";
        public string Reason = "";
        public string Cost = "";
        public long Size = 0;
        public bool Warning = false;
    }

    public class Options
    {
        public string Profile = "balanced";
        public string Scope = "full";   // full = 全部动作；file = 只隔离文件（夹具/演练用）
        public bool DryRun = false;
        public bool AssumeYes = false;
        public bool KeepCloud = false;
        public bool KeepTool = false;
        public bool KeepRenderer = false;
        public bool KeepHandInput = false;
        public bool BlockNetwork = false;
        public bool KeepBroker = false;
        public string ManifestPath = "";
        public string RootOverride = "";
        public bool PurgeOptional = false;
        public string Only = "";      // 只执行这些编号（1 基，见 plan 输出序号）
        public string Except = "";    // 跳过这些编号（1 基，见 plan 输出序号）
    }

    public static class Planner
    {
        // v1.5.0 修复：ProcInfo.Name 带 .exe 后缀（扫描时按 pn + ".exe" 拼接），
        // 旧比对用裸进程名，导致 --keep-cloud / --keep-tool 豁免永远不命中：
        // purify 会误杀云输入进程，verify 会把按需保留的进程误报为回潮。
        // 统一剥掉扩展名再比较，两种名字形态都兼容。
        public static bool IsKeptProc(ProcInfo p, Options o)
        {
            string n = p.Name == null ? "" : p.Name;
            if (n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n = n.Substring(0, n.Length - 4);
            if (o.KeepCloud && string.Equals(n, "SogouCloud", StringComparison.OrdinalIgnoreCase)) return true;
            if (o.KeepTool && string.Equals(n, "SGTool", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // 进程保留语义自测：好/坏样本成对，交叉负对照防误豁免
        public static int SelfTest()
        {
            int fail = 0;
            fail += CheckKeep("keep-cloud 豁免 SogouCloud.exe", "SogouCloud.exe", true, false, true);
            fail += CheckKeep("无 keep-cloud 时 SogouCloud.exe 不豁免", "SogouCloud.exe", false, false, false);
            fail += CheckKeep("裸进程名 SogouCloud 也豁免", "SogouCloud", true, false, true);
            fail += CheckKeep("keep-tool 豁免 SGTool.exe", "SGTool.exe", false, true, true);
            fail += CheckKeep("无 keep-tool 时 SGTool.exe 不豁免", "SGTool.exe", false, false, false);
            fail += CheckKeep("keep-tool 不豁免 SogouCloud.exe", "SogouCloud.exe", false, true, false);
            fail += CheckKeep("keep-cloud 不豁免 SGTool.exe", "SGTool.exe", true, false, false);
            fail += CheckKeep("无关进程 SGDownload.exe 永不豁免", "SGDownload.exe", true, true, false);
            return fail;
        }

        static int CheckKeep(string name, string procName, bool keepCloud, bool keepTool, bool want)
        {
            ProcInfo p = new ProcInfo();
            p.Name = procName;
            Options o = new Options();
            o.KeepCloud = keepCloud;
            o.KeepTool = keepTool;
            bool got = IsKeptProc(p, o);
            if (got == want) { Console.WriteLine("  [PASS] " + name); return 0; }
            Console.WriteLine("  [FAIL] " + name + " got=" + got + " want=" + want);
            return 1;
        }

        public static List<PlannedAction> Build(ScanResult s, Options o)
        {
            List<PlannedAction> list = new List<PlannedAction>();

            // --- 1. 组件隔离 ---
            for (int i = 0; i < s.Components.Count; i++)
            {
                ComponentInfo c = s.Components[i];
                if (!c.Known) continue;
                bool take = (c.Tier == "core");
                if (c.Tier == "optional")
                {
                    if (c.Name == "SGRender" && o.KeepRenderer) take = false;
                    else if (c.Name == "HandInput" && o.KeepHandInput) take = false;
                    else take = o.PurgeOptional;
                }
                if (!take) continue;
                PlannedAction pa = new PlannedAction();
                pa.Kind = "quarantineDir";
                pa.Target = c.Path;
                pa.Detail = c.Title + " (" + c.Name + ") " + Util.HumanSize(c.Size);
                pa.Reason = c.Reason;
                pa.Cost = c.Cost;
                pa.Size = c.Size;
                pa.Warning = (c.Tier == "optional");
                list.Add(pa);
            }

            // --- 2. 主程序目录里的噪声可执行文件 ---
            string appDir = FindAppDir(s.Root);
            if (appDir != "")
            {
                string[] exes = new string[] { "SGTool.exe", "SogouCloud.exe", "SGDownload.exe" };
                for (int i = 0; i < exes.Length; i++)
                {
                    string p = Path.Combine(appDir, exes[i]);
                    if (!File.Exists(p)) continue;
                    if (exes[i] == "SGTool.exe" && o.KeepTool) continue;
                    if (exes[i] == "SogouCloud.exe" && o.KeepCloud) continue;
                    PlannedAction pa = new PlannedAction();
                    pa.Kind = "quarantineFile";
                    pa.Target = p;
                    pa.Detail = exes[i] + " " + Util.HumanSize(Util.FileSize(p));
                    pa.Reason = exes[i] == "SGTool.exe"
                        ? "托盘工具/推广弹窗宿主与属性面板；隔离后状态栏与属性面板消失（--keep-tool 可保留）"
                        : (exes[i] == "SogouCloud.exe"
                            ? "云输入常驻进程与长连接心跳（--keep-cloud 可保留）"
                            : "组件下载器，隔离后组件无法被静默下载");
                    pa.Size = Util.FileSize(p);
                    pa.Warning = (exes[i] == "SGTool.exe");
                    list.Add(pa);
                }

                // --- 2c. 放回已隔离的可执行文件（--keep-cloud / --keep-tool 的真实语义）---
                // 「保留」不只是"这次别隔离"，而是"把以前隔离走的放回来、把它身上的阻断解掉"。
                // 否则用户以为云输入恢复了，其实文件还在隔离区、出站还被防火墙挡着，功能根本没回来。
                if (o.KeepCloud || o.KeepTool)
                {
                    string[] keepExes = new string[] { "SogouCloud.exe", "SGTool.exe" };
                    for (int i = 0; i < keepExes.Length; i++)
                    {
                        if (keepExes[i] == "SogouCloud.exe" && !o.KeepCloud) continue;
                        if (keepExes[i] == "SGTool.exe" && !o.KeepTool) continue;
                        string p = Path.Combine(appDir, keepExes[i]);
                        if (File.Exists(p)) continue;                      // 已在原位，无需放回
                        string qdst = CloudPolicy.FindQuarantined(o.ManifestPath, s.QuarantineRoot, p);
                        if (qdst == "") continue;                         // 没有隔离副本可放回
                        PlannedAction pa = new PlannedAction();
                        pa.Kind = "unquarantineFile";
                        pa.Target = p;
                        pa.Detail = "放回原位 " + keepExes[i] + "（隔离副本 " + qdst + "）";
                        pa.Reason = "--keep-* 的真实语义：不只是这次别隔离，还要把以前隔离走的文件放回原位，让云输入/托盘这类保留的功能真正可用";
                        list.Add(pa);
                    }
                }
            }

            // --- 2b. 扩展功能管理器（推广类扩展的总管，留在原地就还有机会拉起广告） ---
            string compMgr = Path.Combine(s.Root, "Components", "SogouComMgr.exe");
            if (File.Exists(compMgr))
            {
                PlannedAction pa = new PlannedAction();
                pa.Kind = "quarantineFile";
                pa.Target = compMgr;
                pa.Detail = "SogouComMgr.exe " + Util.HumanSize(Util.FileSize(compMgr));
                pa.Reason = "扩展功能管理器：负责拉起和维护推广类扩展（PDF 右键扩展、推广弹窗入口等）；与输入法输入本身无关";
                pa.Cost = "隔离后搜狗的扩展功能面板不可用（输入法本体、词库、皮肤不受影响）";
                pa.Size = Util.FileSize(compMgr);
                pa.Warning = true;
                list.Add(pa);
            }

            // --- 3. 禁用自更新/自修复服务（关键：不隔离也会被下载回来） ---
            for (int i = 0; i < s.Services.Count; i++)
            {
                SvcInfo svc = s.Services[i];
                bool take = false;
                for (int k = 0; k < Catalog.NoiseServices.Length; k++)
                    if (string.Equals(Catalog.NoiseServices[k], svc.Name, StringComparison.OrdinalIgnoreCase)) take = true;
                if (!take) continue;
                PlannedAction pa = new PlannedAction();
                pa.Kind = "serviceDisable";
                pa.Target = svc.Name;
                pa.Detail = "服务 " + svc.Name + " 当前启动类型 " + svc.StartMode + "，状态 " + svc.State;
                pa.Reason = "自更新/自动修复通道：组件管理器(biz_helper)与 SogouSvc 都带 DownloadService+integrity+recovery，保留它等于允许被隔离的组件被自动下载回来";
                list.Add(pa);
            }

            // --- 4. 终止后台噪声进程 ---
            List<string> seenProc = new List<string>();
            for (int i = 0; i < s.Processes.Count; i++)
            {
                ProcInfo p = s.Processes[i];
                if (!p.Noise) continue;
                if (p.Path != null && p.Path.StartsWith(s.QuarantineRoot, StringComparison.OrdinalIgnoreCase)) continue;
                // 用户明确要保留的功能：云输入（SogouCloud）/ 托盘（SGTool）不终止
                if (IsKeptProc(p, o)) continue;
                if (seenProc.Contains(p.Name)) continue;
                seenProc.Add(p.Name);
                PlannedAction pa = new PlannedAction();
                pa.Kind = "killProc";
                pa.Target = p.Name;
                pa.Detail = p.Name + " PID=" + p.Pid + (string.IsNullOrEmpty(p.Path) ? "" : "  " + p.Path);
                pa.Reason = "与输入无关的后台常驻进程";
                list.Add(pa);
            }

            // --- 5. 注册表降噪 ---
            for (int i = 0; i < Catalog.RegDwordZero.Length; i++)
            {
                string full = Catalog.RegDwordZero[i];
                string hive = full.Substring(0, full.IndexOf('\\'));
                string rest = full.Substring(full.IndexOf('\\') + 1);
                int slash = rest.LastIndexOf('\\');
                string keyPath = slash > 0 ? rest.Substring(0, slash) : "";
                string valName = slash > 0 ? rest.Substring(slash + 1) : rest;
                PlannedAction pa = new PlannedAction();
                pa.Kind = "regSet";
                pa.Target = full;
                pa.Detail = full + "  =  0  (DWORD)";
                pa.Reason = "关闭该开关（自动更新 / 推广统计 / 右键菜单 / 搜索劫持）";
                list.Add(pa);
            }

            // --- 6. 自启项 ---
            for (int i = 0; i < s.RunEntries.Count; i++)
            {
                RunEntry e = s.RunEntries[i];
                PlannedAction pa = new PlannedAction();
                pa.Kind = "runDelete";
                pa.Target = e.Hive + "\\" + e.Path + "\\" + e.Name;
                pa.Detail = e.Hive + "\\" + e.Path + "\\" + e.Name + " = " + e.Value;
                pa.Reason = "搜狗自启项，登录即拉起后台进程";
                list.Add(pa);
            }

            // --- 7. 计划任务 ---
            for (int i = 0; i < s.Tasks.Count; i++)
            {
                TaskInfo t = s.Tasks[i];
                PlannedAction pa = new PlannedAction();
                pa.Kind = "taskDisable";
                pa.Target = t.Name;
                pa.Detail = t.Name + " 状态=" + t.State;
                pa.Reason = "搜狗计划任务（自动更新/推广触发）";
                list.Add(pa);
            }

            // --- 8. 网络阻断（可选） ---
            // 只拦「被下载者自己的出站」拦不住回潮：2026-12-03 实测，出站规则在位 1 分钟后
            // SogouCloud.exe / SGTool.exe 照样被下载回原位（§22.4）。真正的通道是「别人把它下载回来」，
            // 所以这里把下发/自愈代理一并纳入阻断。
            if (o.BlockNetwork && appDir != "")
            {
                string[] blocked = new string[]
                {
                    Path.Combine(appDir, "SogouCloud.exe"),                                  // 0 云输入常驻
                    Path.Combine(appDir, "SGTool.exe"),                                      // 1 托盘工具（内含 sgrepairbackup 修复暂存逻辑）
                    Path.Combine(appDir, "SGDownload.exe"),                                  // 2 组件下载器本体
                    Path.Combine(appDir, "SGBizLauncher.exe"),                               // 3 业务/定时任务执行者
                    Path.Combine(appDir, "userNetSchedule.exe"),                             // 4 网络调度
                    Path.Combine(appDir, "SogouToolkits.exe"),                               // 5 工具箱
                    Path.Combine(appDir, "sgfeedbackhelper.exe")                             // 6 反馈回传
                };
                for (int i = 0; i < blocked.Length; i++)
                {
                    // 「保留」意味着该进程要能正常联网：--keep-cloud / --keep-tool 时
                    // 不只是"这次别加规则"，还要把以前加上的阻断规则解掉（fwUnblock）。
                    if (i == 0 && o.KeepCloud) { CloudPolicy.AddFwUnblock(list, blocked[i], "解除 SogouCloud.exe 的出站阻断：放行云输入 / 云词库 / 账号同步的出站"); continue; }
                    if (i == 1 && o.KeepTool) { CloudPolicy.AddFwUnblock(list, blocked[i], "解除 SGTool.exe 的出站阻断（--keep-tool）"); continue; }
                    // 目标此刻往往已被隔离（原位无文件）。规则是按程序路径匹配的，
                    // 文件不在位也要先把规则下下去：搜狗把组件下载回来那天，出站立刻被拦。
                    bool present = File.Exists(blocked[i]);
                    PlannedAction pa = new PlannedAction();
                    pa.Kind = "fwBlock";
                    pa.Target = blocked[i];
                    pa.Detail = present
                        ? "出站阻断 " + blocked[i]
                        : "预防性出站阻断（当前不在位，组件回潮即拦） " + blocked[i];
                    pa.Reason = i <= 1
                        ? "彻底掐断该进程的所有出站连接（上报/推送），不影响本机输入"
                        : "组件下发/自愈代理：搜狗靠它把被隔离的组件重新下载回来；只断它的出站，组件就回不来了";
                    list.Add(pa);
                }

                // 输入法核心 SogouImeBroker：删不得（删了输入法就没了），只能断它的出站。
                // 回潮那晚 00:00 落盘时全系统没有任何新进程启动，唯一 7×24 在跑的就是它。
                string brokerExe = "";
                for (int i = 0; i < s.Processes.Count; i++)
                {
                    if (!string.Equals(s.Processes[i].Name, "SogouImeBroker", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!string.IsNullOrEmpty(s.Processes[i].Path) && s.Processes[i].Path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                    { brokerExe = s.Processes[i].Path; break; }
                }
                if (brokerExe == "")
                {
                    string win = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
                    for (int i = 0; i < Catalog.BrokerDirCandidates.Length; i++)
                    {
                        string c = Path.Combine(win, Catalog.BrokerDirCandidates[i], Catalog.BrokerExeName);
                        if (File.Exists(c)) { brokerExe = c; break; }
                    }
                }
                if (brokerExe != "" && o.KeepBroker)
                {
                    CloudPolicy.AddFwUnblock(list, brokerExe, "解除输入法核心 SogouImeBroker 的出站阻断（--keep-broker）：保留它的联网能力");
                }
                if (brokerExe != "" && !o.KeepBroker)
                {
                    PlannedAction pa = new PlannedAction();
                    pa.Kind = "fwBlock";
                    pa.Target = brokerExe;
                    pa.Detail = "出站阻断 " + brokerExe + "（输入法核心 / 常驻自愈调度者）";
                    pa.Reason = "它是唯一 7×24 常驻的搜狗进程：回潮那晚没有任何新进程启动，唯一在跑的就是它；断它出站才能挡住组件被下载回来（代价：云输入/云词库失效，本机输入不受影响；--keep-broker 可豁免）";
                    pa.Warning = true;
                    pa.Cost = "云输入 / 云词库 / 账号同步失效（本地输入不受影响）";
                    list.Add(pa);
                }
            }

            // --- 9. 回潮暂存区清理（组件被下载回来时的本地落点） ---
            // v1.4.0：枚举所有用户的 Temp + Windows\Temp。SYSTEM 计划任务/哨兵运行时
            // 「当前用户」是 SYSTEM，只查自己的 Temp 会漏掉真实用户的暂存区（盲区）。
            if (o.BlockNetwork)
            {
                List<string> temps = new List<string>();
                temps.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"));
                try
                {
                    string usersRoot = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "Users");
                    if (Directory.Exists(usersRoot))
                    {
                        string[] udirs = Directory.GetDirectories(usersRoot);
                        for (int i = 0; i < udirs.Length; i++)
                            temps.Add(Path.Combine(udirs[i], "AppData", "Local", "Temp"));
                    }
                }
                catch { }
                temps.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));
                List<string> seenTemp = new List<string>();
                for (int i = 0; i < temps.Count; i++)
                {
                    bool dup = false;
                    for (int k = 0; k < seenTemp.Count; k++)
                        if (string.Equals(seenTemp[k], temps[i], StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                    if (dup) continue;
                    seenTemp.Add(temps[i]);
                    if (!Directory.Exists(temps[i])) continue;
                    string[] sdirs;
                    try { sdirs = Directory.GetDirectories(temps[i], Catalog.StagingDirName + "*"); }
                    catch { continue; }
                    for (int j = 0; j < sdirs.Length; j++)
                    {
                        string staging = sdirs[j];
                        string[] sf;
                        try { sf = Directory.GetFiles(staging); } catch { continue; }
                        if (sf.Length == 0) continue;
                        PlannedAction pa = new PlannedAction();
                        pa.Kind = "stagingClean";
                        pa.Target = staging;
                        pa.Detail = "清理回潮暂存区 " + staging + "（" + sf.Length + " 个已下载的组件副本）";
                        pa.Reason = "搜狗把组件下载回来时先落到 %TEMP%\\" + Catalog.StagingDirName + " 再装回原位；这里存着 SogouCloud.exe / SGTool.exe 的完整副本，是回潮的本地弹药库";
                        list.Add(pa);
                    }
                }
            }

            // --- 10. 下发域名阻断（hosts） ---
            if (o.BlockNetwork)
            {
                List<string> domains = new List<string>();
                for (int i = 0; i < Catalog.DeliveryDomains.Length; i++) domains.Add(Catalog.DeliveryDomains[i]);
                // 再从远程投递配置库里发现额外的下发域名（纯文件读取，不需要 SQLite 驱动）
                try
                {
                    string cfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SogouInput", "SGBizConfig");
                    if (Directory.Exists(cfgDir))
                    {
                        string[] dbs = Directory.GetFiles(cfgDir, "*.db");
                        for (int i = 0; i < dbs.Length; i++)
                        {
                            string raw = ""; try { raw = File.ReadAllText(dbs[i]); } catch { }
                            // v1.4.0：提取逻辑抽到 CloudPolicy.ExtractHosts（带尾随负向前瞻，
                            // 防 newdrop.sogou.com.evil.cn 这类前缀伪装），selftest 有坏样本对照。
                            List<string> found = CloudPolicy.ExtractHosts(raw);
                            for (int k = 0; k < found.Count; k++)
                            {
                                string h = found[k];
                                // 云服务域名放行：云输入/云词库/账号同步要用它们，绝不能进黑名单
                                if (CloudPolicy.IsCloudDomain(h)) { Log.Info("跳过云服务域名（放行清单，不阻断）: " + h); continue; }
                                if (!domains.Contains(h) && domains.Count < 12) domains.Add(h);
                            }
                        }
                    }
                }
                catch { }
                for (int i = 0; i < domains.Count; i++)
                {
                    PlannedAction pa = new PlannedAction();
                    pa.Kind = "hostsBlock";
                    pa.Target = domains[i];
                    pa.Detail = "屏蔽下发域名 " + domains[i] + "（hosts → 0.0.0.0）";
                    pa.Reason = "组件下发走这些域名；拦域名等于「不论谁去下载都下不到」，与按程序拦防火墙是两层互补";
                    list.Add(pa);
                }
            }

            // 顺序修正：必须先终止进程，再隔离文件。
            // Windows 会锁定正在运行的 exe（SGTool.exe / SogouCloud.exe 此刻正在跑），
            // 直接改名会报「另一个进程正在使用该文件」，隔离必然失败。
            List<PlannedAction> ordered = new List<PlannedAction>();
            for (int i = 0; i < list.Count; i++) if (list[i].Kind == "killProc") ordered.Add(list[i]);
            for (int i = 0; i < list.Count; i++) if (list[i].Kind != "killProc") ordered.Add(list[i]);
            list = ordered;

            if (o.Scope != "full")
            {
                List<PlannedAction> filtered = new List<PlannedAction>();
                for (int i = 0; i < list.Count; i++)
                {
                    bool take = false;
                    if (o.Scope == "file") take = (list[i].Kind == "quarantineDir" || list[i].Kind == "quarantineFile");
                    else if (o.Scope == "reg") take = (list[i].Kind == "regSet");
                    if (take) filtered.Add(list[i]);
                }
                return filtered;
            }

            return list;
        }

        public static string FindAppDir(string root)
        {
            if (string.IsNullOrEmpty(root)) return "";
            try
            {
                string[] dirs = Directory.GetDirectories(root);
                Regex rx = new Regex(@"^\d+\.\d+\.\d+");
                string best = "";
                for (int i = 0; i < dirs.Length; i++)
                {
                    string n = Path.GetFileName(dirs[i]);
                    if (!rx.IsMatch(n)) continue;
                    if (n == "Components" || n == "SogouExe") continue;
                    if (best == "" || string.Compare(n, Path.GetFileName(best)) > 0) best = dirs[i];
                }
                return best;
            }
            catch { return ""; }
        }
    }
}
