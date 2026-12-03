using System;
using System.Collections.Generic;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

namespace SgPurify
{
    // ------------------------------------------------------------------
    // v1.4.0 常驻哨兵（watch）
    // 残余风险：搜狗启用「清单外新下发域」时，那一次下载可能成功，要等巡检才处置。
    // 哨兵把处置延迟压缩到秒级：主通道 = 文件事件（防抖 3s + 节流 20s），
    // 兜底 = 每 120 分钟全量净化一次（与 cloudguard 巡检同口径，避免系统资源占用过多）。
    // 实现原则：不另写发现/封堵逻辑，整条复用已真机验证的 Program.DoPurify 路径。
    // ------------------------------------------------------------------
    public static class Watch
    {
        const int DebounceMs = 3000;     // 事件静默 3 秒才动手（等搜狗把一批文件写完）
        const int MinRunGapMs = 20000;   // 两次净化至少间隔 20 秒（节流，防事件风暴）
        const int PeriodicMin = 120;     // 兜底周期：120 分钟（用户指令口径）

        public static int Run(Options o)
        {
            bool createdNew;
            Mutex mutex;
            try
            {
                // 默认 DACL 只放行创建者（SYSTEM）；其他管理员打开会被拒。
                // 显式授权 SYSTEM + Administrators，让单实例判定跨账户成立。
                MutexSecurity sec = new MutexSecurity();
                sec.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                    MutexRights.FullControl, AccessControlType.Allow));
                sec.AddAccessRule(new MutexAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                    MutexRights.Modify | MutexRights.Synchronize | MutexRights.ReadPermissions, AccessControlType.Allow));
                mutex = new Mutex(true, @"Global\sginput-purify-watch", out createdNew, sec);
            }
            catch (UnauthorizedAccessException)
            {
                // 互斥体已被其他账户（如 SYSTEM）持有且打不开：按已有实例处理。
                Log.Info("[watch] 已有哨兵实例在运行，本次退出（单实例）");
                return 0;
            }
            if (!createdNew)
            {
                Log.Info("[watch] 已有哨兵实例在运行，本次退出（单实例）");
                return 0;
            }
            try
            {
                o.AssumeYes = true;   // 常驻模式无法交互勾选，走 --yes 全量路径
                ScanResult s = Scanner.Scan(o.RootOverride);
                if (!s.SogouInstalled) { Log.Warn("[watch] 未检测到搜狗输入法安装，哨兵不启动"); return 0; }
                string cfgDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "SogouInput", "SGBizConfig");

                List<FileSystemWatcher> watchers = new List<FileSystemWatcher>();
                HashSet<string> attached = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                long[] lastEvent = new long[1];   // 最近一次文件事件（UtcTicks）
                long[] lastRun = new long[1];     // 最近一次净化（UtcTicks）
                Action bump = delegate { Interlocked.Exchange(ref lastEvent[0], DateTime.UtcNow.Ticks); };

                Log.Ok("[watch] 哨兵启动：事件驱动（防抖 " + DebounceMs + "ms / 节流 " + MinRunGapMs + "ms）+ 每 " + PeriodicMin + " 分钟兜底");
                EnsureWatchers(watchers, attached, s.Root, cfgDir, bump);
                RunOnce(o, "startup", lastRun);

                long periodicTicks = (long)PeriodicMin * 60 * TimeSpan.TicksPerSecond;
                long debounceTicks = (long)DebounceMs * TimeSpan.TicksPerMillisecond;
                long gapTicks = (long)MinRunGapMs * TimeSpan.TicksPerMillisecond;
                while (true)
                {
                    Thread.Sleep(500);
                    long now = DateTime.UtcNow.Ticks;
                    long ev = Interlocked.Read(ref lastEvent[0]);
                    long run = Interlocked.Read(ref lastRun[0]);
                    bool periodicDue = run == 0 || (now - run) >= periodicTicks;
                    bool eventDue = ev != 0 && (now - ev) >= debounceTicks && (run == 0 || (now - run) >= gapTicks);
                    if (periodicDue || eventDue)
                    {
                        // 跑之前刷新监听：新出现的暂存目录 / 新版本安装目录补挂 watcher
                        EnsureWatchers(watchers, attached, s.Root, cfgDir, bump);
                        Interlocked.Exchange(ref lastEvent[0], 0);
                        RunOnce(o, periodicDue ? "periodic" : "event", lastRun);
                    }
                }
            }
            finally
            {
                try { mutex.ReleaseMutex(); } catch { }
            }
        }

        // 一次净化 = 整条已验证的 DoPurify（扫描→计划→执行→自检），异常只记日志不杀哨兵。
        static void RunOnce(Options o, string reason, long[] lastRun)
        {
            Log.Step("[watch] 触发净化（" + reason + "）");
            try
            {
                int rc = Program.DoPurify(o);
                if (rc == 0) Log.Ok("[watch] 净化完成（" + reason + "），退出码 0");
                else Log.Warn("[watch] 净化退出码 " + rc + "（" + reason + "），详见上方日志");
            }
            catch (Exception ex)
            {
                Log.Err("[watch] 净化异常（" + reason + "）: " + ex.Message);
            }
            Interlocked.Exchange(ref lastRun[0], DateTime.UtcNow.Ticks);
        }

        // 监听三类落点：① 投递配置库（新下发域）② 安装根/版本目录（回潮 exe）③ 各用户暂存区（回潮弹药库）。
        // 幂等：attached 记 key，重复调用只补挂新增目录。
        static void EnsureWatchers(List<FileSystemWatcher> watchers, HashSet<string> attached, string root, string cfgDir, Action bump)
        {
            Attach(watchers, attached, cfgDir, "*", true, bump);
            Attach(watchers, attached, root, "*", false, bump);          // 捕获新版本目录出现在安装根
            string appDir = Planner.FindAppDir(root);
            Attach(watchers, attached, appDir, "*.exe", true, bump);     // *.exe 过滤器降噪
            List<string> temps = TempRoots();
            for (int i = 0; i < temps.Count; i++)
            {
                // 父目录非递归挂 sgrepairbackup*：捕获「暂存目录被新建」这件事本身
                Attach(watchers, attached, temps[i], Catalog.StagingDirName + "*", false, bump);
                try
                {
                    string[] sdirs = Directory.GetDirectories(temps[i], Catalog.StagingDirName + "*");
                    for (int k = 0; k < sdirs.Length; k++) Attach(watchers, attached, sdirs[k], "*", true, bump);
                }
                catch { }
            }
        }

        // 与 Planner §9 同口径的多用户 Temp 枚举（SYSTEM 下当前用户≠真实用户）。
        static List<string> TempRoots()
        {
            List<string> temps = new List<string>();
            temps.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp"));
            try
            {
                string usersRoot = Path.Combine(Path.GetPathRoot(Environment.SystemDirectory), "Users");
                if (Directory.Exists(usersRoot))
                {
                    string[] udirs = Directory.GetDirectories(usersRoot);
                    for (int i = 0; i < udirs.Length; i++) temps.Add(Path.Combine(udirs[i], "AppData", "Local", "Temp"));
                }
            }
            catch { }
            temps.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Temp"));
            List<string> uniq = new List<string>();
            for (int i = 0; i < temps.Count; i++)
            {
                bool dup = false;
                for (int k = 0; k < uniq.Count; k++)
                    if (string.Equals(uniq[k], temps[i], StringComparison.OrdinalIgnoreCase)) { dup = true; break; }
                if (!dup) uniq.Add(temps[i]);
            }
            return uniq;
        }

        static void Attach(List<FileSystemWatcher> watchers, HashSet<string> attached, string dir, string filter, bool recursive, Action bump)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            string key = dir + "|" + filter + "|" + (recursive ? "R" : "F");
            if (!attached.Add(key)) return;
            try
            {
                FileSystemWatcher w = new FileSystemWatcher(dir, filter);
                w.IncludeSubdirectories = recursive;
                w.InternalBufferSize = 32768;
                w.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size;
                FileSystemEventHandler h = delegate { bump(); };
                w.Created += h;
                w.Changed += h;
                w.Deleted += h;
                w.Renamed += delegate { bump(); };
                w.Error += delegate { bump(); };   // 缓冲溢出等错误也当「有动静」，宁可多跑一次
                w.EnableRaisingEvents = true;
                watchers.Add(w);
                Log.Info("[watch] 监听 " + dir + "（" + filter + (recursive ? "，递归" : "，仅本层") + "）");
            }
            catch (Exception ex)
            {
                attached.Remove(key);
                Log.Warn("[watch] 监听失败 " + dir + ": " + ex.Message);
            }
        }
    }
}