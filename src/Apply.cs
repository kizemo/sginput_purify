using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace SgPurify
{
    public class ApplyResult
    {
        public int Done = 0;
        public int Failed = 0;
        public int Skipped = 0;
        public long FreedBytes = 0;
        public List<string> Errors = new List<string>();
    }

    public static class Applier
    {
        // ---------------- 执行计划 ----------------
        public static ApplyResult Apply(ScanResult scan, List<PlannedAction> plan, Options o, string manifestPath)
        {
            ApplyResult res = new ApplyResult();
            Manifest m = new Manifest();
            m.created = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
            m.machine = Environment.MachineName;
            m.sogouRoot = scan.Root;
            m.profile = o.Profile;
            m.quarantineRoot = scan.QuarantineRoot;

            // 隔离区
            try { if (!Directory.Exists(scan.QuarantineRoot)) Directory.CreateDirectory(scan.QuarantineRoot); }
            catch (Exception ex) { res.Errors.Add("无法创建隔离区: " + ex.Message); return res; }

            // ---- 载入既有清单 ----
            // 重复执行 purify 不能丢历史记录：
            //  1) 上次已隔离的目录这次不再出现在计划里（源目录已经不在），不带回来就等于丢了回滚信息；
            //  2) 服务的"原启动类型"、注册表的"原值"只存在于旧清单里，覆盖掉之后
            //     restore 会把 DISABLED 当成原值还原回去，回滚直接失效。
            List<string> carriedKeys = new List<string>();
            try
            {
                if (File.Exists(manifestPath))
                {
                    Manifest prev = ManifestStore.Load(manifestPath);
                    for (int i = 0; i < prev.actions.Count; i++)
                    {
                        ActionRecord pr = prev.actions[i];
                        if (string.IsNullOrEmpty(pr.type) || string.IsNullOrEmpty(pr.src)) continue;
                        if (pr.type == "quarantineDir" || pr.type == "quarantineFile" || pr.type == "quarantineDirContent")
                        {
                            if (string.IsNullOrEmpty(pr.dst)) continue;
                            if (!Directory.Exists(pr.dst) && !File.Exists(pr.dst)) continue;
                            // 内容级隔离只有在源目录被搬空后才是真的成功。
                            // 源目录还在、里面还有东西 → 这条记录是假的，不能带进新清单，
                            // 否则 restore 会去"还原"一个从未真正隔离成功的结果。
                            if (pr.type == "quarantineDirContent" && Directory.Exists(pr.src)
                                && Directory.GetFileSystemEntries(pr.src).Length > 0)
                                continue;
                        }
                        m.actions.Add(pr);
                        carriedKeys.Add(pr.type + "|" + pr.src);
                    }
                }
            }
            catch { }

            for (int i = 0; i < plan.Count; i++)
            {
                PlannedAction pa = plan[i];
                string key = pa.Kind + "|" + pa.Target;
                bool carried = carriedKeys.Contains(key);

                // 状态类动作复核：已经生效就不重复执行，也不覆盖历史记录里的原值
                if (carried && (pa.Kind == "serviceDisable" || pa.Kind == "regSet"))
                {
                    if (pa.Kind == "serviceDisable")
                    {
                        string mode = "";
                        for (int x = 0; x < scan.Services.Count; x++)
                            if (string.Equals(scan.Services[x].Name, pa.Target, StringComparison.OrdinalIgnoreCase)) mode = scan.Services[x].StartMode;
                        if (mode == "DISABLED") { res.Skipped++; Log.Info("跳过（服务已是禁用状态）: " + pa.Target); continue; }
                    }
                    // regSet 是幂等写入：直接重写 0 即可，且不新增记录
                    //（旧记录里保存的才是回滚要用的原始值，不能被"原值=当前值"覆盖）
                }

                ActionRecord rec = new ActionRecord();
                rec.type = pa.Kind;
                rec.src = pa.Target;
                rec.reason = pa.Reason;
                int doneBefore = res.Done;

                try
                {
                    switch (pa.Kind)
                    {
                        case "quarantineDir": DoQuarantineDir(scan, pa, rec, res); break;
                        case "quarantineFile": DoQuarantineFile(scan, pa, rec, res); break;
                        case "serviceDisable": DoServiceDisable(scan, pa, rec, res); break;
                        case "killProc": DoKillProc(pa, rec, res); break;
                        case "regSet": DoRegSet(pa, rec, res); break;
                        case "runDelete": DoRunDelete(pa, rec, res); break;
                        case "taskDisable": DoTaskDisable(scan, pa, rec, res); break;
                        case "fwBlock": DoFwBlock(pa, rec, res); break;
                        case "hostsBlock": DoHostsBlock(pa, rec, res); break;
                        case "stagingClean": DoStagingClean(scan, pa, rec, res); break;
                        case "fwUnblock": DoFwUnblock(pa, rec, res, m); break;
                        case "unquarantineFile": DoUnquarantineFile(scan, pa, rec, res, m); break;
                        default:
                            res.Skipped++;
                            continue;
                    }
                }
                catch (Exception ex)
                {
                    res.Failed++;
                    res.Errors.Add(pa.Kind + " " + pa.Target + " -> " + ex.Message);
                    Log.Err("失败: " + pa.Kind + " " + pa.Target + " : " + ex.Message);
                }

                // 只有真正做成的动作才进清单：失败/跳过的动作没有可回滚的东西，
                // 记进去会让 restore 和 verify 误判（例如把"从未隔离成功"说成"被下载回来"）。
                // carried 的状态类动作不新增记录（旧记录里保存的才是回滚要用的原始值）。
                bool noNewRecord = carried && (pa.Kind == "serviceDisable" || pa.Kind == "regSet");
                if (res.Done > doneBefore && rec.type != null && !noNewRecord)
                {
                    // 去重要按"实际写进清单的类型"比，不能按计划里的类型：
                    // 目录隔离失败后会改写成 quarantineDirReboot，按计划类型比就漏掉旧记录，
                    // 同一条隔离动作会在清单里留下两条（实测 game_center 就重了两条）。
                    for (int k = m.actions.Count - 1; k >= 0; k--)
                    {
                        bool sameKind = m.actions[k].type == rec.type
                            || (m.actions[k].type.StartsWith("quarantine") && rec.type.StartsWith("quarantine"));
                        if (sameKind && string.Equals(m.actions[k].src, pa.Target, StringComparison.OrdinalIgnoreCase))
                            m.actions.RemoveAt(k);
                    }
                    m.actions.Add(rec);
                }
                // 每步落盘，中途失败也可回滚
                try { ManifestStore.Save(m, manifestPath); } catch { }
            }

            try { ManifestStore.Save(m, manifestPath); } catch { }
            return res;
        }

        // ---------------- 各项动作 ----------------
        // 隔离区里如果已经有同名容器，且内容与源目录完全一致（上次失败时"复制+删除"退路留下的复制品），
        // 就清掉这份重复副本，否则会白占几十 MB；内容不一致则保留原样，另取名字隔离。
        static bool CleanupDuplicateContainer(string srcDir, string dstDir)
        {
            try
            {
                if (!Directory.Exists(dstDir)) return false;
                // 空容器 = 上次失败留下的空壳，没有任何价值，直接清掉
                if (Directory.GetFiles(dstDir, "*", SearchOption.AllDirectories).Length == 0)
                {
                    Directory.Delete(dstDir, true);
                    return true;
                }
                if (SameFileSet(srcDir, dstDir) || IsSubsetCopy(srcDir, dstDir))
                {
                    Directory.Delete(dstDir, true);
                    return true;
                }
                return false;
            }
            catch { return false; }
        }

        // 隔离区里的容器是不是"源目录的子集副本"：
        // 里面每个文件在源目录里都存在且大小一致 → 没有独有内容 → 是残留复制品，可以删掉。
        static bool IsSubsetCopy(string srcDir, string dstDir)
        {
            try
            {
                string[] fb = Directory.GetFiles(dstDir, "*", SearchOption.AllDirectories);
                if (fb.Length == 0) return false;
                for (int i = 0; i < fb.Length; i++)
                {
                    string rel = fb[i].Substring(dstDir.Length).TrimStart('\\');
                    string cand = Path.Combine(srcDir, rel);
                    if (!File.Exists(cand)) return false;
                    if (new FileInfo(cand).Length != new FileInfo(fb[i]).Length) return false;
                }
                return true;
            }
            catch { return false; }
        }

        static bool SameFileSet(string a, string b)
        {
            try
            {
                string[] fa = Directory.GetFiles(a, "*", SearchOption.AllDirectories);
                string[] fb = Directory.GetFiles(b, "*", SearchOption.AllDirectories);
                if (fa.Length == 0 || fa.Length != fb.Length) return false;
                List<string> sa = new List<string>();
                for (int i = 0; i < fa.Length; i++) sa.Add(fa[i].Substring(a.Length).ToLowerInvariant());
                sa.Sort();
                List<string> sb = new List<string>();
                for (int i = 0; i < fb.Length; i++) sb.Add(fb[i].Substring(b.Length).ToLowerInvariant());
                sb.Sort();
                for (int i = 0; i < sa.Count; i++) if (sa[i] != sb[i]) return false;
                return true;
            }
            catch { return false; }
        }

        static void DoQuarantineDir(ScanResult scan, PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            if (!Directory.Exists(pa.Target)) { res.Skipped++; Log.Warn("跳过（已不存在）: " + pa.Target); return; }
            string dst = Path.Combine(scan.QuarantineRoot, Path.GetFileName(pa.Target));
            if (CleanupDuplicateContainer(pa.Target, dst)) Log.Info("已清理隔离区中的重复副本: " + dst);
            dst = UniquePath(dst);
            string err;
            // 先用纯改名（不复制不删除）：Util.MovePath 在改名失败时会退化成"复制+删除"，
            // 那样会在隔离区留下一份几十 MB 的重复副本，源目录却还在，清单也会指向错的东西。
            if (!RawMove(pa.Target, dst, out err))
            {
                // 目录改名被系统拒绝：搜狗组件多由 Windows Installer 安装，msiserver 会持有
                // keypath 文件；也可能有第三方监控进程占着目录。逐级升级处理后再试。
                List<string> notes = new List<string>();
                if (MoveWithEscalation(pa.Target, dst, out err, notes))
                {
                    for (int i = 0; i < notes.Count; i++) Log.Info(notes[i]);
                    rec.dst = dst; rec.size = pa.Size; res.Done++; res.FreedBytes += pa.Size;
                    Log.Ok("已隔离目录: " + pa.Target + "  ->  " + dst + "  (" + Util.HumanSize(pa.Size) + ")");
                    return;
                }
                for (int i = 0; i < notes.Count; i++) Log.Info(notes[i]);

                // 兜底：目录壳改不动，就把里面的内容逐项隔离 —— 组件文件不在了，它就跑不起来，目的同样达成
                string realDst = "", leftover = ""; long moved = 0;
                if (QuarantineContents(pa.Target, dst, out realDst, out leftover, out moved))
                {
                    for (int i = 0; i < notes.Count; i++) Log.Info(notes[i]);
                    rec.dst = realDst; rec.size = moved; rec.type = "quarantineDirContent";
                    res.Done++; res.FreedBytes += moved;
                    Log.Ok("已隔离目录内容: " + pa.Target + "  ->  " + realDst + "  (" + Util.HumanSize(moved) + ")"
                        + (leftover == "" ? "" : "；未能移出的项: " + leftover));
                    if (leftover != "") res.Errors.Add("部分内容未能隔离 " + pa.Target + ": " + leftover);
                    return;
                }

                // 兜底二：系统级保护（安装器 / 安全软件驱动）连逐项搬移都拒绝时，
                // 把改名排到下次开机执行——会话管理器在安全软件启动前完成搬移，成功率最高。
                string dstBoot = dst;
                if (Directory.Exists(dstBoot))
                {
                    // 兜底隔离可能已经建了个空容器：空的清掉，保证重启搬移的目标路径可用
                    try { if (Directory.GetFiles(dstBoot, "*", SearchOption.AllDirectories).Length == 0) Directory.Delete(dstBoot, true); } catch { }
                    if (Directory.Exists(dstBoot)) dstBoot = UniquePath(dstBoot);
                }
                if (ScheduleMoveAtReboot(pa.Target, dstBoot))
                {
                    rec.dst = dstBoot; rec.size = pa.Size; rec.type = "quarantineDirReboot";
                    rec.oldState = "pending-reboot";
                    res.Done++;
                    Log.Ok("已排队隔离（重启后生效）: " + pa.Target + "  ->  " + dstBoot + "  (" + Util.HumanSize(pa.Size) + ")");
                    Log.Warn("该目录被系统级保护，当前无法直接移动；已登记为下次开机自动搬离，届时重启一次即可。");
                    return;
                }

                res.Failed++;
                res.Errors.Add("隔离失败 " + pa.Target + ": " + err);
                Log.Err("隔离失败: " + pa.Target + " : " + err);
                return;
            }
            rec.dst = dst;
            rec.size = pa.Size;
            res.Done++;
            res.FreedBytes += pa.Size;
            Log.Ok("已隔离目录: " + pa.Target + "  ->  " + dst + "  (" + Util.HumanSize(pa.Size) + ")");
        }

        // ---------------- 隔离升级处理 ----------------
        // 纯改名，不复制不删除（Util.MovePath 失败时可能已产生副本，这里要避免再制造副本）
        static bool RawMove(string src, string dst, out string err)
        {
            err = "";
            try
            {
                string parent = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
                if (Directory.Exists(dst)) { err = "目标已存在: " + dst; return false; }
                if (Directory.Exists(src)) Directory.Move(src, dst);
                else if (File.Exists(src)) File.Move(src, dst);
                else { err = "源不存在: " + src; return false; }
                return true;
            }
            catch (Exception ex) { err = ex.Message; return false; }
        }

        static bool MoveWithEscalation(string src, string dst, out string err, List<string> notes)
        {
            err = "";
            if (RawMove(src, dst, out err)) return true;

            string outp;
            // (1) Windows Installer：MSI 组件的 keypath 文件被 msiserver 持有
            Util.Run("sc.exe", "stop msiserver", out outp);
            System.Threading.Thread.Sleep(1200);
            if (RawMove(src, dst, out err)) { notes.Add("停止 Windows Installer 服务后隔离成功: " + src); return true; }

            // (2) 权限不足：给管理员组补齐完全控制
            Util.Run("icacls.exe", "\"" + src + "\" /grant \"*S-1-5-32-544:(OI)(CI)F\" /T /C", out outp);
            if (RawMove(src, dst, out err)) { notes.Add("补齐管理员权限后隔离成功: " + src); return true; }

            // (3) 有进程正占用该路径（杀软监控 / 资源管理器加载的扩展）
            List<string> holders = ModuleHolders(src);
            if (holders.Count > 0)
            {
                notes.Add("占用该路径的进程: " + string.Join(", ", holders.ToArray()));
                ReleaseHolders(holders, notes);
                if (RawMove(src, dst, out err)) { notes.Add("结束占用进程后隔离成功: " + src); return true; }
            }
            return false;
        }

        static List<string> ModuleHolders(string dir)
        {
            List<string> res = new List<string>();
            string prefix = dir.TrimEnd('\\') + "\\";
            Process[] ps = Process.GetProcesses();
            for (int i = 0; i < ps.Length; i++)
            {
                try
                {
                    ProcessModuleCollection mods = ps[i].Modules;
                    for (int k = 0; k < mods.Count; k++)
                    {
                        string fn = mods[k].FileName;
                        if (fn != null && fn.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                        {
                            res.Add(ps[i].ProcessName + "|" + ps[i].Id);
                            break;
                        }
                    }
                }
                catch { }
                try { ps[i].Dispose(); } catch { }
            }
            return res;
        }

        static void ReleaseHolders(List<string> holders, List<string> notes)
        {
            for (int i = 0; i < holders.Count; i++)
            {
                string nm = holders[i];
                int bar = nm.IndexOf('|');
                string pname = bar > 0 ? nm.Substring(0, bar) : nm;
                try
                {
                    Process[] ps = Process.GetProcessesByName(pname);
                    for (int k = 0; k < ps.Length; k++) { try { ps[k].Kill(); } catch { } }
                    notes.Add("已结束占用进程: " + nm);
                }
                catch { }
            }
        }

        // 兜底隔离：把目录里的内容逐项搬进隔离区，源目录最后尝试清空
        static bool QuarantineContents(string srcDir, string dstDir, out string realDst, out string leftovers, out long movedBytes)
        {
            realDst = ""; leftovers = ""; movedBytes = 0;
            try
            {
                if (Directory.Exists(dstDir)) dstDir = UniquePath(dstDir + "_content");
                Directory.CreateDirectory(dstDir);
                realDst = dstDir;
                List<string> failed = new List<string>();
                List<string> movedFrom = new List<string>();
                List<string> movedTo = new List<string>();
                string[] subs = Directory.GetDirectories(srcDir);
                string[] files = Directory.GetFiles(srcDir);
                for (int i = 0; i < subs.Length; i++)
                {
                    string d = Path.Combine(dstDir, Path.GetFileName(subs[i]));
                    string e;
                    if (RawMove(subs[i], d, out e)) { movedBytes += Util.DirSize(d); movedFrom.Add(subs[i]); movedTo.Add(d); }
                    else failed.Add(Path.GetFileName(subs[i]));
                }
                for (int i = 0; i < files.Length; i++)
                {
                    string d = Path.Combine(dstDir, Path.GetFileName(files[i]));
                    string e;
                    if (RawMove(files[i], d, out e)) { movedBytes += Util.FileSize(d); movedFrom.Add(files[i]); movedTo.Add(d); }
                    else failed.Add(Path.GetFileName(files[i]));
                }
                // 只有"整目录内容全部搬走"才算隔离成功。
                // 早期版本用 movedBytes > 0 判成功，结果只搬走 1 字节的探测文件也报"已隔离"，
                // 真实载荷还留在原地——清单和自检因此把"没生效"说成"已隔离"，是假绿。
                if (failed.Count > 0)
                {
                    leftovers = string.Join(", ", failed.ToArray());
                    // 搬不干净就整体回退：把已经搬走的搬回原位，保持"要么全走要么全不走"
                    for (int i = movedTo.Count - 1; i >= 0; i--)
                    {
                        string e2;
                        if (RawMove(movedTo[i], movedFrom[i], out e2))
                            Log.Info("已回退: " + movedTo[i] + "  ->  " + movedFrom[i]);
                        else
                            Log.Warn("回退失败: " + movedTo[i] + " (" + e2 + ")");
                    }
                    movedBytes = 0;
                    try { if (Directory.Exists(dstDir) && Directory.GetFileSystemEntries(dstDir).Length == 0) Directory.Delete(dstDir, true); } catch { }
                    Log.Warn("内容级隔离未完成（" + failed.Count + " 项无法移出: " + leftovers + "），已回退，改用重启后搬移");
                    return false;
                }
                try
                {
                    if (Directory.Exists(srcDir) && Directory.GetFileSystemEntries(srcDir).Length == 0)
                        Directory.Delete(srcDir, false);
                }
                catch { }
                return true;
            }
            catch (Exception ex) { leftovers = ex.Message; return false; }
        }

        static void DoQuarantineFile(ScanResult scan, PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            if (!File.Exists(pa.Target)) { res.Skipped++; Log.Warn("跳过（已不存在）: " + pa.Target); return; }
            string group = Path.GetFileName(Path.GetDirectoryName(pa.Target));
            string dst = UniquePath(Path.Combine(Path.Combine(scan.QuarantineRoot, group), Path.GetFileName(pa.Target)));
            string err;
            if (!Util.MovePath(pa.Target, dst, out err))
            {
                res.Failed++;
                res.Errors.Add("隔离失败 " + pa.Target + ": " + err);
                Log.Err("隔离失败: " + pa.Target + " : " + err);
                return;
            }
            rec.dst = dst;
            rec.size = pa.Size;
            res.Done++;
            res.FreedBytes += pa.Size;
            Log.Ok("已隔离文件: " + pa.Target + "  ->  " + dst + "  (" + Util.HumanSize(pa.Size) + ")");
        }

        static void DoServiceDisable(ScanResult scan, PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            SvcInfo svc = null;
            for (int i = 0; i < scan.Services.Count; i++)
                if (string.Equals(scan.Services[i].Name, pa.Target, StringComparison.OrdinalIgnoreCase)) svc = scan.Services[i];
            rec.oldState = svc != null ? svc.StartMode : "";

            string outp;
            int rc = Util.Run("sc.exe", "stop \"" + pa.Target + "\"", out outp);
            rc = Util.Run("sc.exe", "config \"" + pa.Target + "\" start= disabled", out outp);
            if (rc != 0)
            {
                res.Failed++;
                res.Errors.Add("禁用服务失败 " + pa.Target + ": " + outp.Trim());
                Log.Err("禁用服务失败: " + pa.Target + " : " + outp.Trim());
                return;
            }
            res.Done++;
            Log.Ok("已禁用服务: " + pa.Target + "（原启动类型 " + rec.oldState + "）");
        }

        static void DoKillProc(PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            string procName = pa.Target;
            if (procName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                procName = procName.Substring(0, procName.Length - 4);
            int killed = 0;
            Process[] ps = Process.GetProcessesByName(procName);
            for (int i = 0; i < ps.Length; i++)
            {
                try
                {
                    string ppath = "";
                    try { ppath = ps[i].MainModule.FileName; } catch { }
                    if (ppath != null && ppath.IndexOf("SogouInput", StringComparison.OrdinalIgnoreCase) < 0
                        && procName != "SGTool" && procName != "SogouCloud") continue;
                    ps[i].Kill();
                    killed++;
                }
                catch { }
            }
            rec.oldState = "killed=" + killed;
            res.Done++;
            Log.Ok("已终止进程: " + pa.Target + "（" + killed + " 个）");
        }

        static void DoRegSet(PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            string full = pa.Target;
            string hive = full.Substring(0, full.IndexOf('\\'));
            string rest = full.Substring(full.IndexOf('\\') + 1);
            int slash = rest.LastIndexOf('\\');
            string keyPath = slash > 0 ? rest.Substring(0, slash) : "";
            string valName = slash > 0 ? rest.Substring(slash + 1) : rest;

            RegistryHive rh = Util.ParseHive(hive);
            RegistryKey k = Util.OpenKey(rh, keyPath, true, false);
            bool created = false;
            if (k == null)
            {
                k = Util.CreateKey(rh, keyPath, false);
                created = true;
            }
            if (k == null)
            {
                res.Failed++;
                res.Errors.Add("无法打开注册表键: " + full);
                Log.Err("无法打开注册表键: " + full);
                return;
            }
            object old = null;
            try { old = k.GetValue(valName); } catch { }
            rec.hive = hive; rec.path = keyPath; rec.name = valName;
            rec.oldExists = old == null ? "0" : "1";
            rec.oldValue = old == null ? "" : Convert.ToString(old);
            rec.oldKind = old == null ? "" : k.GetValueKind(valName).ToString();
            rec.newValue = "0";
            k.SetValue(valName, 0, RegistryValueKind.DWord);
            k.Close();
            res.Done++;
            Log.Ok("注册表 " + full + " = 0（原值 " + (old == null ? "<无>" : rec.oldValue) + "）");
        }

        static void DoRunDelete(PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            string target = pa.Target;
            if (target.StartsWith("FOLDER\\", StringComparison.OrdinalIgnoreCase))
            {
                string[] p = target.Split(new char[] { '\\' }, 3);
                if (p.Length < 3) { res.Skipped++; return; }
                string folder = p[1];
                string fname = p[2];
                string full = Path.Combine(folder, fname);
                if (!File.Exists(full)) { res.Skipped++; Log.Warn("跳过（已不存在）: " + full); return; }
                string bak = Path.Combine(scan_Quarantine(), "_startup_" + fname);
                string err;
                if (!Util.MovePath(full, bak, out err))
                {
                    res.Failed++; res.Errors.Add("移除启动项失败 " + full); return;
                }
                rec.dst = bak;
                rec.hive = "FOLDER"; rec.path = folder; rec.name = fname;
                res.Done++;
                Log.Ok("已移除启动项: " + full);
                return;
            }

            string[] seg = target.Split(new char[] { '\\' });
            if (seg.Length < 3) { res.Skipped++; return; }
            string hive = seg[0];
            string keyPath = string.Join("\\", seg, 1, seg.Length - 2);
            string valName = seg[seg.Length - 1];
            RegistryKey k = Util.OpenKey(Util.ParseHive(hive), keyPath, true, false);
            if (k == null) { res.Skipped++; Log.Warn("跳过（注册表键不存在）: " + target); return; }
            object old = k.GetValue(valName);
            if (old == null) { k.Close(); res.Skipped++; return; }
            rec.hive = hive; rec.path = keyPath; rec.name = valName;
            rec.oldValue = Convert.ToString(old);
            rec.oldKind = k.GetValueKind(valName).ToString();
            rec.oldExists = "1";
            k.DeleteValue(valName, false);
            k.Close();
            res.Done++;
            Log.Ok("已删除自启项: " + target);
        }

        static void DoTaskDisable(ScanResult scan, PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            TaskInfo t = null;
            for (int i = 0; i < scan.Tasks.Count; i++)
                if (string.Equals(scan.Tasks[i].Name, pa.Target, StringComparison.OrdinalIgnoreCase)) t = scan.Tasks[i];
            rec.oldState = t != null ? t.State : "";
            string outp;
            int rc = Util.Run("schtasks.exe", "/Change /TN \"" + pa.Target + "\" /Disable", out outp);
            if (rc != 0)
            {
                res.Failed++;
                res.Errors.Add("禁用计划任务失败 " + pa.Target + ": " + outp.Trim());
                Log.Err("禁用计划任务失败: " + pa.Target);
                return;
            }
            res.Done++;
            Log.Ok("已禁用计划任务: " + pa.Target);
        }

        static void DoFwBlock(PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            string ruleName = "sginput_purify_block_" + Path.GetFileNameWithoutExtension(pa.Target);
            string outp;
            // 幂等：本工具可反复运行，不查重就会叠出多条同名规则。
            // 判据取「输出里是否出现规则名」，中英文系统都成立（查不到时只打印"没有匹配的规则"）。
            string probe;
            Util.Run("netsh.exe", "advfirewall firewall show rule name=\"" + ruleName + "\"", out probe);
            if (probe != null && probe.IndexOf(ruleName, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                rec.name = ruleName;
                res.Done++;
                Log.Ok("出站阻断规则已在位（不重复添加）: " + ruleName);
                return;
            }
            int rc = Util.Run("netsh.exe",
                "advfirewall firewall add rule name=\"" + ruleName + "\" dir=out program=\"" + pa.Target + "\" action=block enable=yes",
                out outp);
            if (rc != 0)
            {
                res.Failed++;
                res.Errors.Add("添加防火墙规则失败 " + pa.Target + ": " + outp.Trim());
                return;
            }
            rec.name = ruleName;
            res.Done++;
            Log.Ok("已添加出站阻断规则: " + ruleName);
        }

        // ---------------- hosts 下发域名阻断 ----------------
        static string HostsPath()
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32", "drivers", "etc", "hosts");
        }

        static void DoHostsBlock(PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            string domain = pa.Target;
            rec.name = domain;
            string hosts = HostsPath();
            string content;
            try { content = File.ReadAllText(hosts); }
            catch (Exception ex) { res.Failed++; res.Errors.Add("读取 hosts 失败 " + domain + ": " + ex.Message); return; }
            string marker = "0.0.0.0 " + domain;
            // 幂等：hosts 里已经有就只记账，不再追加第二行
            if (content.IndexOf(marker, StringComparison.OrdinalIgnoreCase) >= 0)
            {
                res.Done++;
                Log.Ok("下发域名已在 hosts 屏蔽（不重复添加）: " + domain);
                return;
            }
            try
            {
                File.AppendAllText(hosts, Environment.NewLine + marker + " # sginput_purify" + Environment.NewLine, System.Text.Encoding.ASCII);
                res.Done++;
                Log.Ok("已在 hosts 屏蔽下发域名: " + domain);
            }
            catch (Exception ex) { res.Failed++; res.Errors.Add("写 hosts 失败 " + domain + ": " + ex.Message); }
        }

        // 暂存区来源标签：v1.4.0 多用户枚举后，不同用户的同名暂存目录要分开隔离，防互相覆盖。
        static string StagingTag(string src)
        {
            string[] parts = src.Split('\\');
            for (int i = 0; i < parts.Length - 1; i++)
                if (string.Equals(parts[i], "Users", StringComparison.OrdinalIgnoreCase)) return parts[i + 1];
            if (src.IndexOf("\\Windows\\Temp\\", StringComparison.OrdinalIgnoreCase) >= 0) return "system";
            if (src.IndexOf("\\systemprofile\\", StringComparison.OrdinalIgnoreCase) >= 0) return "system";
            return "current";
        }

        // ---------------- 回潮暂存区清理 ----------------
        static void DoStagingClean(ScanResult scan, PlannedAction pa, ActionRecord rec, ApplyResult res)
        {
            string src = pa.Target;
            if (!Directory.Exists(src)) { res.Skipped++; Log.Info("回潮暂存区不存在（无需清理）: " + src); return; }
            try
            {
                string dst = Path.Combine(scan.QuarantineRoot, "staging", Path.GetFileName(src) + "-" + StagingTag(src));
                if (!Directory.Exists(dst)) Directory.CreateDirectory(dst);
                string[] files = Directory.GetFiles(src);
                int moved = 0;
                for (int i = 0; i < files.Length; i++)
                {
                    string target = Path.Combine(dst, Path.GetFileName(files[i]));
                    string err;
                    if (Util.MovePath(files[i], target, out err)) moved++;
                    else Log.Warn("暂存副本移动失败 " + files[i] + ": " + err);
                }
                rec.dst = dst;
                rec.size = moved;
                res.Done++;
                Log.Ok("已清理回潮暂存区: " + src + "（" + moved + " 个副本移入隔离区）");
            }
            catch (Exception ex) { res.Failed++; res.Errors.Add("清理回潮暂存区失败 " + src + ": " + ex.Message); }
        }

        // ---------------- 解除出站阻断（放行云功能） ----------------
        static void DoFwUnblock(PlannedAction pa, ActionRecord rec, ApplyResult res, Manifest m)
        {
            string ruleName = "sginput_purify_block_" + Path.GetFileNameWithoutExtension(pa.Target);
            string outp;
            // 先确认规则在不在：不在就跳过（幂等，反复跑不报错）
            string probe;
            Util.Run("netsh.exe", "advfirewall firewall show rule name=\"" + ruleName + "\"", out probe);
            if (probe == null || probe.IndexOf(ruleName, StringComparison.OrdinalIgnoreCase) < 0)
            {
                res.Skipped++;
                Log.Info("出站阻断规则不在位（无需解除）: " + ruleName);
                return;
            }
            Util.Run("netsh.exe", "advfirewall firewall delete rule name=\"" + ruleName + "\"", out outp);
            rec.name = ruleName;
            // 台账：把原来的 fwBlock 记录换成 fwUnblock —— 否则回滚时两条互相抵消（先加后删，净效果=没封）
            SupersedeFwBlock(m, Path.GetFileNameWithoutExtension(pa.Target));
            res.Done++;
            Log.Ok("已解除出站阻断规则: " + ruleName + "（放行 " + pa.Target + " 的出站）");
        }

        // 作废台账里同名的 fwBlock 记录（已换成 fwUnblock）
        static void SupersedeFwBlock(Manifest m, string exeNameNoExt)
        {
            for (int i = m.actions.Count - 1; i >= 0; i--)
            {
                ActionRecord ar = m.actions[i];
                if (ar.type != "fwBlock") continue;
                string n = "";
                try { n = Path.GetFileNameWithoutExtension(ar.src == null ? "" : ar.src); } catch { }
                if (string.Equals(n, exeNameNoExt, StringComparison.OrdinalIgnoreCase)) m.actions.RemoveAt(i);
            }
        }

        // ---------------- 把已隔离的文件放回原位（放行云功能） ----------------
        static void DoUnquarantineFile(ScanResult scan, PlannedAction pa, ActionRecord rec, ApplyResult res, Manifest m)
        {
            string src = pa.Target;
            if (File.Exists(src)) { res.Skipped++; Log.Info("文件已在原位（无需放回）: " + src); return; }
            // 用和扫描阶段完全相同的解析器找隔离副本：两边口径不一致会出现
            // 「计划里写着放回、执行时却找不到副本」的假放回（实测 SogouCloud.exe 就是这样没放回来的）。
            string dst = CloudPolicy.FindQuarantined(m, scan.QuarantineRoot, src);
            if (dst == "")
            {
                res.Skipped++;
                Log.Warn("找不到对应的隔离副本（保持隔离）: " + src);
                return;
            }
            string err;
            if (!Util.MovePath(dst, src, out err))
            {
                res.Failed++;
                res.Errors.Add("放回原位失败 " + src + ": " + err);
                Log.Err("放回原位失败: " + src + " : " + err);
                return;
            }
            rec.dst = dst;
            rec.size = Util.FileSize(src);
            // 台账：作废原来的 quarantineFile 记录（文件已经不在隔离区了），
            // 换成 unquarantineFile —— 回滚时把它搬回隔离区即可复原成"全封 + 全隔离"。
            SupersedeQuarantine(m, src);
            res.Done++;
            Log.Ok("已放回原位: " + src + "  <-  " + dst);
        }

        // 作废台账里对应的隔离记录
        static void SupersedeQuarantine(Manifest m, string originalPath)
        {
            for (int i = m.actions.Count - 1; i >= 0; i--)
            {
                ActionRecord ar = m.actions[i];
                if (ar.type != "quarantineFile" && ar.type != "quarantineDirContent") continue;
                if (!string.Equals(ar.src == null ? "" : ar.src, originalPath, StringComparison.OrdinalIgnoreCase)) continue;
                m.actions.RemoveAt(i);
            }
        }

        // 回滚搬文件前，先结束占用该文件的进程（Windows 锁住正在运行的 exe，改名必然失败）
        static bool KillHoldersOfFile(string path)
        {
            int killed = 0;
            try
            {
                Process[] ps = Process.GetProcesses();
                for (int i = 0; i < ps.Length; i++)
                {
                    try
                    {
                        string fn = "";
                        try { fn = ps[i].MainModule.FileName; } catch { }
                        if (!string.Equals(fn, path, StringComparison.OrdinalIgnoreCase)) continue;
                        ps[i].Kill();
                        killed++;
                    }
                    catch { }
                    try { ps[i].Dispose(); } catch { }
                }
            }
            catch { }
            return killed > 0;
        }

        static string scan_Quarantine()
        {
            return Path.Combine(Path.GetTempPath(), "sginput_purify");
        }

        static string UniquePath(string p)
        {
            if (!File.Exists(p) && !Directory.Exists(p)) return p;
            string dir = Path.GetDirectoryName(p);
            string name = Path.GetFileNameWithoutExtension(p);
            string ext = Path.GetExtension(p);
            for (int i = 1; i < 100; i++)
            {
                string cand = Path.Combine(dir, name + ".bak" + i + ext);
                if (!File.Exists(cand) && !Directory.Exists(cand)) return cand;
            }
            return p + ".bak" + DateTime.Now.Ticks;
        }

        // ---------------- 回滚 ----------------
        public static ApplyResult Restore(string manifestPath)
        {
            ApplyResult res = new ApplyResult();
            Manifest m = ManifestStore.Load(manifestPath);
            Log.Info("载入清单: " + manifestPath + "（" + m.actions.Count + " 条记录，创建于 " + m.created + "）");

            for (int i = m.actions.Count - 1; i >= 0; i--)
            {
                ActionRecord rec = m.actions[i];
                try
                {
                    switch (rec.type)
                    {
                        case "quarantineDir":
                        case "quarantineFile":
                            {
                                if (string.IsNullOrEmpty(rec.dst) || !File.Exists(rec.dst) && !Directory.Exists(rec.dst))
                                {
                                    res.Skipped++;
                                    Log.Warn("跳过（隔离文件已不在）: " + rec.src);
                                    break;
                                }
                                // 回滚搬文件前必须先结束占用它的进程：exe 正在运行时改名必然失败
                                // （例：放回原位的 SogouCloud.exe 还在跑，restore 就搬不回去）
                                if (KillHoldersOfFile(rec.src)) Log.Info("已结束占用该文件的进程: " + rec.src);
                                string err;
                                if (Util.MovePath(rec.dst, rec.src, out err))
                                {
                                    res.Done++;
                                    Log.Ok("已还原: " + rec.src);
                                }
                                else { res.Failed++; res.Errors.Add("还原失败 " + rec.src + ": " + err); }
                                break;
                            }
                        case "quarantineDirReboot":
                            {
                                // 取消排队；若重启时已经搬走了，就搬回来
                                CancelMoveAtReboot(rec.src);
                                if (!string.IsNullOrEmpty(rec.dst) && (Directory.Exists(rec.dst) || File.Exists(rec.dst)))
                                {
                                    string e3;
                                    if (Util.MovePath(rec.dst, rec.src, out e3)) { res.Done++; Log.Ok("已还原: " + rec.src); }
                                    else { res.Failed++; res.Errors.Add("还原失败 " + rec.src + ": " + e3); }
                                }
                                else { res.Skipped++; Log.Warn("跳过（尚未搬离）: " + rec.src); }
                                break;
                            }
                        case "quarantineDirContent":
                            {
                                // 内容级隔离的还原：把隔离区容器里的东西逐项搬回原目录
                                if (string.IsNullOrEmpty(rec.dst) || !Directory.Exists(rec.dst))
                                { res.Skipped++; Log.Warn("跳过（隔离内容已不在）: " + rec.src); break; }
                                string e2;
                                try { if (!Directory.Exists(rec.src)) Directory.CreateDirectory(rec.src); } catch { }
                                string[] csub = Directory.GetDirectories(rec.dst);
                                string[] cfil = Directory.GetFiles(rec.dst);
                                int okc = 0, badc = 0;
                                for (int k = 0; k < csub.Length; k++)
                                    if (Util.MovePath(csub[k], Path.Combine(rec.src, Path.GetFileName(csub[k])), out e2)) okc++; else badc++;
                                for (int k = 0; k < cfil.Length; k++)
                                    if (Util.MovePath(cfil[k], Path.Combine(rec.src, Path.GetFileName(cfil[k])), out e2)) okc++; else badc++;
                                try { if (Directory.Exists(rec.dst) && Directory.GetFileSystemEntries(rec.dst).Length == 0) Directory.Delete(rec.dst, false); } catch { }
                                if (okc > 0)
                                {
                                    res.Done++;
                                    Log.Ok("已还原目录内容: " + rec.src + "（" + okc + " 项" + (badc > 0 ? "，" + badc + " 项失败" : "") + "）");
                                }
                                else { res.Failed++; res.Errors.Add("还原目录内容失败 " + rec.src); }
                                break;
                            }
                        case "regSet":
                            {
                                RegistryKey k = Util.OpenKey(Util.ParseHive(rec.hive), rec.path, true, false);
                                if (k == null) k = Util.CreateKey(Util.ParseHive(rec.hive), rec.path, false);
                                if (k == null) { res.Failed++; res.Errors.Add("还原注册表失败 " + rec.hive + "\\" + rec.path); break; }
                                if (rec.oldExists == "0") k.DeleteValue(rec.name, false);
                                else
                                {
                                    RegistryValueKind kd = RegistryValueKind.DWord;
                                    try { kd = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), rec.oldKind); } catch { }
                                    object val = rec.oldValue;
                                    if (kd == RegistryValueKind.DWord) { int iv; if (int.TryParse(rec.oldValue, out iv)) val = iv; }
                                    else if (kd == RegistryValueKind.QWord) { long lv; if (long.TryParse(rec.oldValue, out lv)) val = lv; }
                                    k.SetValue(rec.name, val, kd);
                                }
                                k.Close();
                                res.Done++;
                                Log.Ok("已还原注册表: " + rec.hive + "\\" + rec.path + "\\" + rec.name);
                                break;
                            }
                        case "serviceDisable":
                            {
                                string mode = MapStartMode(rec.oldState);
                                string outp;
                                Util.Run("sc.exe", "config \"" + rec.src + "\" start= " + mode, out outp);
                                res.Done++;
                                Log.Ok("已恢复服务启动类型: " + rec.src + " -> " + mode);
                                break;
                            }
                        case "taskDisable":
                            {
                                string outp;
                                Util.Run("schtasks.exe", "/Change /TN \"" + rec.src + "\" /Enable", out outp);
                                res.Done++;
                                Log.Ok("已重新启用计划任务: " + rec.src);
                                break;
                            }
                        case "runDelete":
                            {
                                if (rec.hive == "FOLDER")
                                {
                                    if (!string.IsNullOrEmpty(rec.dst) && File.Exists(rec.dst))
                                    {
                                        string err;
                                        if (Util.MovePath(rec.dst, Path.Combine(rec.path, rec.name), out err)) res.Done++;
                                    }
                                    break;
                                }
                                RegistryKey k = Util.OpenKey(Util.ParseHive(rec.hive), rec.path, true, false);
                                if (k == null) k = Util.CreateKey(Util.ParseHive(rec.hive), rec.path, false);
                                if (k == null) break;
                                RegistryValueKind kd = RegistryValueKind.String;
                                try { kd = (RegistryValueKind)Enum.Parse(typeof(RegistryValueKind), rec.oldKind); } catch { }
                                k.SetValue(rec.name, rec.oldValue ?? "", kd);
                                k.Close();
                                res.Done++;
                                Log.Ok("已还原自启项: " + rec.hive + "\\" + rec.path + "\\" + rec.name);
                                break;
                            }
                        case "fwBlock":
                            {
                                string outp;
                                Util.Run("netsh.exe", "advfirewall firewall delete rule name=\"" + rec.name + "\"", out outp);
                                res.Done++;
                                Log.Ok("已移除防火墙规则: " + rec.name);
                                break;
                            }
                        case "hostsBlock":
                            {
                                try
                                {
                                    string hosts = HostsPath();
                                    string[] lines = File.ReadAllLines(hosts);
                                    List<string> keep = new List<string>();
                                    for (int li = 0; li < lines.Length; li++)
                                    {
                                        if (lines[li].IndexOf(rec.name, StringComparison.OrdinalIgnoreCase) >= 0
                                            && lines[li].IndexOf("sginput_purify", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                                        keep.Add(lines[li]);
                                    }
                                    File.WriteAllLines(hosts, keep.ToArray(), System.Text.Encoding.ASCII);
                                    res.Done++;
                                    Log.Ok("已移除 hosts 屏蔽: " + rec.name);
                                }
                                catch (Exception ex) { res.Failed++; res.Errors.Add("还原 hosts 失败 " + rec.name + ": " + ex.Message); }
                                break;
                            }
                        case "stagingClean":
                            {
                                if (!string.IsNullOrEmpty(rec.dst) && Directory.Exists(rec.dst))
                                {
                                    try
                                    {
                                        if (!Directory.Exists(rec.src)) Directory.CreateDirectory(rec.src);
                                        string[] files = Directory.GetFiles(rec.dst);
                                        for (int li = 0; li < files.Length; li++)
                                        {
                                            string err;
                                            Util.MovePath(files[li], Path.Combine(rec.src, Path.GetFileName(files[li])), out err);
                                        }
                                        res.Done++;
                                        Log.Ok("已还原回潮暂存副本: " + rec.src);
                                    }
                                    catch (Exception ex) { res.Failed++; res.Errors.Add("还原暂存副本失败 " + rec.src + ": " + ex.Message); }
                                }
                                break;
                            }
                        case "fwUnblock":
                            {
                                string outp;
                                int rc = Util.Run("netsh.exe",
                                    "advfirewall firewall add rule name=\"" + rec.name + "\" dir=out program=\"" + rec.src + "\" action=block enable=yes",
                                    out outp);
                                if (rc != 0) { res.Failed++; res.Errors.Add("恢复出站阻断失败 " + rec.src + ": " + outp.Trim()); }
                                else { res.Done++; Log.Ok("已恢复出站阻断规则: " + rec.name); }
                                break;
                            }
                        case "unquarantineFile":
                            {
                                if (string.IsNullOrEmpty(rec.dst)) { res.Skipped++; break; }
                                if (File.Exists(rec.dst)) { res.Skipped++; Log.Warn("跳过（隔离区已有同名文件）: " + rec.dst); break; }
                                // 原位那个 exe 可能正在跑（云输入进程），先结束它再搬回隔离区
                                if (KillHoldersOfFile(rec.src)) Log.Info("已结束占用该文件的进程: " + rec.src);
                                string err;
                                if (Util.MovePath(rec.src, rec.dst, out err))
                                { res.Done++; Log.Ok("已重新隔离: " + rec.src + "  ->  " + rec.dst); }
                                else { res.Failed++; res.Errors.Add("重新隔离失败 " + rec.src + ": " + err); }
                                break;
                            }
                        case "killProc":
                            res.Skipped++;
                            break;
                        default:
                            res.Skipped++;
                            break;
                    }
                }
                catch (Exception ex)
                {
                    res.Failed++;
                    res.Errors.Add("回滚失败 " + rec.type + " " + rec.src + ": " + ex.Message);
                }
            }
            return res;
        }

        // ---------------- 重启后搬移（系统级保护时的最后手段） ----------------
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true)]
        static extern bool MoveFileEx(string existing, string newname, int flags);

        const int MOVEFILE_DELAY_UNTIL_REBOOT = 0x4;

        static bool ScheduleMoveAtReboot(string src, string dst)
        {
            try
            {
                // 已经排过一模一样的队就别再排一次：PendingFileRenameOperations 是累积的，
                // 同源重复条目会让开机时出现两条同目的地的改名，其中一条必然失败。
                if (RebootEntryExists(src, dst)) { Log.Info("重启搬移此前已登记（不重复登记）: " + src); return true; }
                // 目标变了才清掉同源的旧排队项
                CancelMoveAtReboot(src);
                string parent = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
                if (!MoveFileEx(src, dst, MOVEFILE_DELAY_UNTIL_REBOOT))
                {
                    Log.Warn("登记重启搬移失败: " + src + " (win32=" + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + ")");
                    return false;
                }
                return true;
            }
            catch (Exception ex) { Log.Warn("登记重启搬移异常: " + ex.Message); return false; }
        }

        // 待重启队列里是否已经有"同样源 + 同样目标"的条目
        static bool RebootEntryExists(string src, string dst)
        {
            try
            {
                RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager", false);
                if (k == null) return false;
                string[] cur = k.GetValue("PendingFileRenameOperations") as string[];
                k.Close();
                if (cur == null) return false;
                for (int i = 0; i + 1 < cur.Length; i += 2)
                    if (SameRebootPath(cur[i], src) && SameRebootPath(cur[i + 1], dst)) return true;
                return false;
            }
            catch { return false; }
        }

        // 取消已登记的重启搬移（回滚时用）
        static bool CancelMoveAtReboot(string src)
        {
            try
            {
                RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager", true);
                if (k == null) return false;
                string[] cur = k.GetValue("PendingFileRenameOperations") as string[];
                List<string> keep = new List<string>();
                bool found = false;
                if (cur != null)
                {
                    for (int i = 0; i < cur.Length; i++)
                    {
                        if (i + 1 < cur.Length && SameRebootPath(cur[i], src))
                        {
                            found = true;
                            i++; // 连同目标路径一起跳过
                            continue;
                        }
                        keep.Add(cur[i]);
                    }
                }
                if (found) k.SetValue("PendingFileRenameOperations", keep.ToArray(), RegistryValueKind.MultiString);
                k.Close();
                return found;
            }
            catch { return false; }
        }

        // 归一化 PendingFileRenameOperations 里的路径：
        // 条目可能带 "*1"/"*2" 前缀和 \??\ 前缀，不归一化就永远匹配不上同源条目，
        // 旧的排队项删不掉，重复条目会越堆越多（实测本机条目就是 "*1\??\D:\..."）。
        static string NormalizeRebootPath(string p)
        {
            if (p == null) return "";
            string s = p.Trim();
            if (s.StartsWith("*"))
            {
                int i = 1;
                while (i < s.Length && char.IsDigit(s[i])) i++;
                s = s.Substring(i);
            }
            if (s.StartsWith(@"\??\")) s = s.Substring(4);
            else if (s.StartsWith(@"\\?\")) s = s.Substring(4);
            return s.TrimEnd('\\');
        }

        static bool SameRebootPath(string a, string b)
        {
            if (a == null || b == null) return false;
            string x = NormalizeRebootPath(a);
            string y = NormalizeRebootPath(b);
            if (x.Length == 0 || y.Length == 0) return false;
            return string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }

        static string MapStartMode(string scState)
        {
            if (string.IsNullOrEmpty(scState)) return "demand";
            string s = scState.ToUpperInvariant();
            if (s.Contains("DISABLED")) return "disabled";
            if (s.Contains("AUTO")) return "auto";
            if (s.Contains("SYSTEM")) return "system";
            if (s.Contains("DEMAND")) return "demand";
            return "demand";
        }
    }
}
