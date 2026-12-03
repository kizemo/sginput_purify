using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Principal;
using System.Text;
using Microsoft.Win32;
using System.Web.Script.Serialization;

namespace SgPurify
{
    public static class PInvoke
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll")]
        public static extern bool SetConsoleOutputCP(uint cp);
    }

    // ------------------------------------------------------------------
    // 日志：同时写控制台与文件
    // ------------------------------------------------------------------
    public static class Log
    {
        private static StreamWriter _w;
        public static string FilePath = "";

        public static void Init(string path)
        {
            try
            {
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
                _w = new StreamWriter(path, true, new UTF8Encoding(true));
                _w.AutoFlush = true;
                FilePath = path;
            }
            catch { _w = null; }
        }

        public static void Write(string level, string text)
        {
            string line = string.Format("[{0}] {1,-5} {2}", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), level, text);
            try { if (_w != null) _w.WriteLine(line); } catch { }
            ConsoleColor old = Console.ForegroundColor;
            try
            {
                if (level == "ERROR") Console.ForegroundColor = ConsoleColor.Red;
                else if (level == "WARN") Console.ForegroundColor = ConsoleColor.Yellow;
                else if (level == "STEP") Console.ForegroundColor = ConsoleColor.Cyan;
                else if (level == "OK") Console.ForegroundColor = ConsoleColor.Green;
                Console.WriteLine(line);
            }
            catch { }
            finally { try { Console.ForegroundColor = old; } catch { } }
        }

        public static void Info(string text) { Write("INFO", text); }
        public static void Ok(string text) { Write("OK", text); }
        public static void Warn(string text) { Write("WARN", text); }
        public static void Err(string text) { Write("ERROR", text); }
        public static void Step(string text) { Write("STEP", text); }
    }

    // ------------------------------------------------------------------
    // 通用工具
    // ------------------------------------------------------------------
    public static class Util
    {
        // 版本号唯一来源：AssemblyInfo.cs 的 AssemblyVersion（--help/--version/窗口标题共用）。
        public static string AppVersion()
        {
            try
            {
                Version v = typeof(Util).Assembly.GetName().Version;
                return v.Major + "." + v.Minor + "." + v.Build;
            }
            catch { return "unknown"; }
        }

        public static bool IsAdmin()
        {
            try
            {
                WindowsIdentity id = WindowsIdentity.GetCurrent();
                WindowsPrincipal p = new WindowsPrincipal(id);
                return p.IsInRole(WindowsBuiltInRole.Administrator);
            }
            catch { return false; }
        }

        public static string Q(string s)
        {
            if (s == null) return "\"\"";
            return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        }

        /// <summary>执行外部命令并返回 (exitCode, stdout+stderr)。</summary>
        public static int Run(string exe, string args, out string output)
        {
            output = "";
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;
                psi.CreateNoWindow = true;
                psi.StandardOutputEncoding = Encoding.UTF8;
                psi.StandardErrorEncoding = Encoding.UTF8;
                using (Process p = Process.Start(psi))
                {
                    string o = p.StandardOutput.ReadToEnd();
                    string e = p.StandardError.ReadToEnd();
                    p.WaitForExit(120000);
                    output = (o ?? "") + (e ?? "");
                    return p.ExitCode;
                }
            }
            catch (Exception ex) { output = ex.Message; return -1; }
        }

        public static long DirSize(string path)
        {
            long total = 0;
            try
            {
                if (!Directory.Exists(path)) return 0;
                string[] files = Directory.GetFiles(path, "*", SearchOption.AllDirectories);
                for (int i = 0; i < files.Length; i++)
                {
                    try { total += new FileInfo(files[i]).Length; } catch { }
                }
            }
            catch { }
            return total;
        }

        public static long FileSize(string path)
        {
            try { return File.Exists(path) ? new FileInfo(path).Length : 0; } catch { return 0; }
        }

        public static string HumanSize(long bytes)
        {
            if (bytes >= 1073741824) return (bytes / 1073741824.0).ToString("F2", CultureInfo.InvariantCulture) + " GB";
            if (bytes >= 1048576) return (bytes / 1048576.0).ToString("F2", CultureInfo.InvariantCulture) + " MB";
            if (bytes >= 1024) return (bytes / 1024.0).ToString("F1", CultureInfo.InvariantCulture) + " KB";
            return bytes + " B";
        }

        /// <summary>安全移动（同卷改名，最快且可逆）。失败时回退到复制+删除。</summary>
        public static bool MovePath(string src, string dst, out string error)
        {
            error = "";
            try
            {
                string parent = Path.GetDirectoryName(dst);
                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);
                if (Directory.Exists(dst)) return Fail("目标已存在: " + dst, out error);
                if (Directory.Exists(src)) Directory.Move(src, dst);
                else if (File.Exists(src)) File.Move(src, dst);
                else return Fail("源不存在: " + src, out error);
                return true;
            }
            catch (Exception ex) { return Fail(ex.Message, out error); }
        }

        private static bool Fail(string msg, out string error) { error = msg; return false; }

        // ---------- 注册表辅助 ----------
        public static RegistryKey OpenKey(RegistryHive hive, string path, bool writable, bool is32)
        {
            try
            {
                RegistryKey baseKey = RegistryKey.OpenBaseKey(
                    hive, is32 ? RegistryView.Registry32 : RegistryView.Registry64);
                return baseKey.OpenSubKey(path, writable);
            }
            catch { return null; }
        }

        public static RegistryKey CreateKey(RegistryHive hive, string path, bool is32)
        {
            try
            {
                RegistryKey baseKey = RegistryKey.OpenBaseKey(
                    hive, is32 ? RegistryView.Registry32 : RegistryView.Registry64);
                return baseKey.CreateSubKey(path, true);
            }
            catch { return null; }
        }

        public static RegistryHive ParseHive(string name)
        {
            if (name == "HKLM") return RegistryHive.LocalMachine;
            if (name == "HKCU") return RegistryHive.CurrentUser;
            return RegistryHive.CurrentUser;
        }

        public static bool IsWritableHive(RegistryHive hive)
        {
            return hive == RegistryHive.CurrentUser;
        }

        // ---------- 控制台 ----------
        public static void InitConsole()
        {
            try
            {
                int cp = 65001;
                Console.OutputEncoding = Encoding.UTF8;
                PInvoke.SetConsoleOutputCP((uint)cp);
            }
            catch { }
        }

        public static string ShortPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return "";
            return p.Length <= 78 ? p : p.Substring(p.Length - 78);
        }
    }

    // ------------------------------------------------------------------
    // 组件规则表：决定隔离哪些组件、为什么
    // ------------------------------------------------------------------
    public class ComponentRule
    {
        public string Name;        // Components 下的目录名
        public string Title;       // 中文名
        public string Reason;      // 隔离理由
        public string Tier;        // core = 平衡档也隔离；optional = 仅彻底档
        public string Cost;        // 功能代价说明
    }

    public static class Catalog
    {
        public static List<ComponentRule> Components = new List<ComponentRule>
        {
            new ComponentRule { Name = "biz_center", Title = "商业推广中枢",
                Reason = "推广引擎宿主：AdvertManager/推广弹窗、PDF SDK、崩溃转储收集器(kdumprep)、右键扩展、组件管理器客户端",
                Tier = "core", Cost = "搜狗 PDF 预览、右键菜单、崩溃转储全部失效（不影响打字）" },
            new ComponentRule { Name = "biz_pdf", Title = "PDF 插件",
                Reason = "教程所指的被删组件；实际只是 PDF 功能 DLL，被 biz_shellext 依赖，删它治标不治本",
                Tier = "core", Cost = "无（PDF 功能本身即要移除）" },
            new ComponentRule { Name = "game_center", Title = "游戏中心",
                Reason = "SogouPlayLauncher 捆绑推广入口，属于典型捆绑软件",
                Tier = "core", Cost = "无" },
            new ComponentRule { Name = "systembeautify", Title = "系统美化/桌面整理",
                Reason = "捆绑安装的桌面整理推广组件",
                Tier = "core", Cost = "无" },
            new ComponentRule { Name = "isgpet", Title = "桌面宠物",
                Reason = "捆绑安装的宠物推广组件，由 SogouSvc 拉起",
                Tier = "core", Cost = "无" },
            new ComponentRule { Name = "IChat", Title = "智能助手",
                Reason = "SOGOUSmartAssistant + launcher_server + 文件搜索内核，后台常驻并联网上报",
                Tier = "core", Cost = "失去智能助手/AI 写作入口" },
            new ComponentRule { Name = "PicFace", Title = "面部识别（摄像头）",
                Reason = "调用摄像头的隐私敏感组件，与输入无关却常驻后台",
                Tier = "core", Cost = "失去面部表情输入" },
            new ComponentRule { Name = "SogouFlash", Title = "Flash 插件",
                Reason = "已被浏览器淘汰的遗留插件，占 13 MB 且无功能价值",
                Tier = "core", Cost = "无" },
            new ComponentRule { Name = "HandInput", Title = "手写输入",
                Reason = "可选功能模块，与后台进程/捆绑无关",
                Tier = "optional", Cost = "失去手写输入" },
            new ComponentRule { Name = "SGRender", Title = "CEF 界面渲染器",
                Reason = "138 MB 的 Chromium 渲染内核，负责候选框/皮肤界面",
                Tier = "optional", Cost = "候选窗口可能无法显示（高风险）" }
        };

        public static ComponentRule Find(string name)
        {
            for (int i = 0; i < Components.Count; i++)
                if (string.Equals(Components[i].Name, name, StringComparison.OrdinalIgnoreCase)) return Components[i];
            return null;
        }

        // ---- 需要终止的后台进程（与输入核心无关的） ----
        public static string[] NoiseProcesses = new string[]
        {
            "SGTool", "SogouCloud", "SGDownload", "biz_helper", "biz_notify", "biz_render",
            "SOGOUSmartAssistant", "isgpet", "systembeautify", "SogouPlayLauncher",
            "handinput", "SGPicFaceTool", "pdfsdk", "pdfext", "kdumprep", "kdumprepn"
        };

        // ---- 必须保留的核心进程 ----
        public static string[] CoreProcesses = new string[]
        {
            "SogouImeBroker", "SogouExe"
        };

        // ---- 需要禁用的服务（自更新/自动修复通道） ----
        public static string[] NoiseServices = new string[]
        {
            "SogouSvc"
        };

        // ---- 注册表降噪规则（基于本机实测真实值名） ----
        public static string[] RegDwordZero = new string[]
        {
            "HKCU\\Software\\SogouInput\\Update\\AutoUpdate",
            "HKCU\\Software\\SogouInput\\SGBizProm\\yyb_common_statistic_sc",
            "HKCU\\Software\\SogouInput\\SGBizProm\\yyb_common_statistic_ncmc",
            "HKCU\\Software\\SogouInput\\SGBizProm\\yyb_common_statistic_nckc",
            "HKCU\\Software\\SogouInput\\SGBizProm\\yyb_common_statistic_ncdc",
            "HKCU\\Software\\SogouInput\\General\\EnableRightClickMenu",
            "HKCU\\Software\\SogouInput\\SearchEngine\\ShowContextMenu"
        };

        // ---- 组件「下发 / 自愈」代理：搜狗用它们把被隔离的组件重新下载回来 ----
        // 证据：2026-12-03 00:00-00:01 回潮时，系统里没有任何新进程启动（Prefetch 全表），
        //      说明下载者是常驻进程；这些是常驻/调度角色，且二进制里写着 "sgrepairbackup"。
        public static string[] DeliveryAgentExes = new string[]
        {
            "SGDownload.exe",       // 组件下载器本体
            "SGBizLauncher.exe",    // 业务与定时任务执行者（远程投递 hourtask 的落地体）
            "userNetSchedule.exe",  // 网络调度
            "SogouToolkits.exe",    // 工具箱
            "sgfeedbackhelper.exe"  // 反馈回传
        };

        // ---- 下发域名（hosts 阻断）：与「按程序阻断」互补，拦域名=不论谁去下载都下不到 ----
        // download./dl.pinyin.sogou.com 来自 SGDownload.exe / SGTool.exe 二进制字面量；
        // ime.gtimg.com 来自 C:\ProgramData\SogouInput\SGBizConfig\*.db（远程投递配置）。
        // master-proxy.shouji.sogou.com / push-service-pc.sginput.qq.com 来自 SogouCloud.exe 二进制字面量（下发代理 / 推送）。
        public static string[] DeliveryDomains = new string[]
        {
            "download.pinyin.sogou.com",
            "dl.pinyin.sogou.com",
            "ime.gtimg.com",
            "master-proxy.shouji.sogou.com",
            "push-service-pc.sginput.qq.com"
        };

        // ---- 云服务域名「放行清单」：云输入 / 云词库 / 账号同步真正要用的主机，绝不能进 hosts 黑名单 ----
        // 证据（2026-12-03，SogouCloud.exe 二进制字面量 + SGBizConfig 远程投递配置）：
        //   云功能走 *.pinyin.sogou.com / sugg.sogou.com / account.sogou.com 这一族；
        //   组件下发走 download. / dl. / ime.gtimg.com / pro.cdn. / srv.android.shouji. 这一族。
        // 两族天然分离 —— 放行云功能不等于放行偷跑，这就是「恢复云功能且不被偷跑」的基础。
        // 自动发现下发域名时必须先过这道闸，否则哪天配置库里出现 config.pinyin.sogou.com 就把云功能封了。
        public static string[] CloudDomains = new string[]
        {
            "cloud.pinyin.sogou.com",
            "config.pinyin.sogou.com",
            "ping.pinyin.sogou.com",
            "longca.pinyin.sogou.com",
            "sugg.sogou.com",
            "ime.sogou.com",
            "account.sogou.com",
            "qqcenter.pinyin.sogou.com",
            "get.sogou.com",
            "www.sogou.com",
            "sec.sginput.qq.com"
        };

        // ---- 输入法核心（常驻自愈调度者）：文件不能删（删了输入法就没了），只能断它的出站 ----
        public static string[] BrokerDirCandidates = new string[]
        {
            "SysWOW64\\IME\\SogouPY",
            "IME\\SogouPY"
        };
        public static string BrokerExeName = "SogouImeBroker.exe";

        // ---- 回潮暂存区：搜狗把组件下载回来时先落到这里，再装回原位 ----
        public static string StagingDirName = "sgrepairbackup";
    }

    // ------------------------------------------------------------------
    // 云功能放行策略：域名分流 + 找回隔离件的公共逻辑
    // ------------------------------------------------------------------
    public static class CloudPolicy
    {
        // 主机是否属于「云服务放行清单」（精确匹配）。
        // 注意：子域不在清单内 —— pro.cdn.ime.sogou.com 是下发用的 url_mapping，仍要封；
        // 而 ime.sogou.com 本体是云服务主机，放行。
        public static bool IsCloudDomain(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            for (int i = 0; i < Catalog.CloudDomains.Length; i++)
                if (string.Equals(Catalog.CloudDomains[i], host, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // 从任意文本（配置库 db 的原始字节当文本读）里提取搜狗系域名。
        // v1.4.0：抽成纯函数供 Planner 与 selftest 共用；尾随负向前瞻防前缀伪装 ——
        // newdrop.sogou.com.evil.cn 这类「看起来像搜狗域」的第三方域不能被误收。
        public static List<string> ExtractHosts(string raw)
        {
            List<string> hosts = new List<string>();
            if (string.IsNullOrEmpty(raw)) return hosts;
            System.Text.RegularExpressions.MatchCollection ms = System.Text.RegularExpressions.Regex.Matches(
                raw, @"https?://([a-zA-Z0-9][a-zA-Z0-9\-\.]*\.(?:sogou\.com|sogou\.cn|gtimg\.com))(?![a-zA-Z0-9\-\.])");
            for (int i = 0; i < ms.Count; i++)
            {
                string h = ms[i].Groups[1].Value.ToLowerInvariant();
                if (!hosts.Contains(h)) hosts.Add(h);
            }
            return hosts;
        }

        // 域名提取 / 放行闸自测（不碰系统）：好/坏样本对照，判据要有鉴别力。
        public static int SelfTest()
        {
            int fail = 0;
            fail += StCheck("好样本：newdrop.sogou.com 被发现", ExtractHosts("url=https://newdrop.sogou.com/pkg").Contains("newdrop.sogou.com"));
            fail += StCheck("好样本：cdn2.gtimg.com 被发现", ExtractHosts("url=https://cdn2.gtimg.com/x").Contains("cdn2.gtimg.com"));
            fail += StCheck("坏样本：evil.example.com 零命中", ExtractHosts("https://evil.example.com/a").Count == 0);
            fail += StCheck("坏样本：前缀伪装 newdrop.sogou.com.evil.cn 零命中", ExtractHosts("https://newdrop.sogou.com.evil.cn/a").Count == 0);
            List<string> mixed = ExtractHosts("https://ime.sogou.com/a https://newdrop.sogou.com/b");
            int left = 0;
            for (int i = 0; i < mixed.Count; i++) if (!IsCloudDomain(mixed[i])) left++;
            fail += StCheck("混合样本过放行闸后只剩 1 个下发域", mixed.Count == 2 && left == 1);
            fail += StCheck("子域 pro.cdn.ime.sogou.com 不在放行清单", !IsCloudDomain("pro.cdn.ime.sogou.com"));
            fail += StCheck("本体 ime.sogou.com 在放行清单", IsCloudDomain("ime.sogou.com"));
            fail += StCheck("空文本零发现", ExtractHosts("").Count == 0);
            return fail;
        }

        static int StCheck(string name, bool ok)
        {
            if (ok) Log.Ok("[PASS] " + name);
            else Log.Err("[FAIL] " + name);
            return ok ? 0 : 1;
        }

        // 生成一条「解除出站阻断」的计划项（--keep-cloud / --keep-broker 的语义：不是不加规则，而是把以前的规则解掉）
        public static void AddFwUnblock(List<PlannedAction> list, string target, string reason)
        {
            PlannedAction pa = new PlannedAction();
            pa.Kind = "fwUnblock";
            pa.Target = target;
            pa.Detail = "解除出站阻断 " + target + "（删除防火墙规则 sginput_purify_block_" + Path.GetFileNameWithoutExtension(target) + "）";
            pa.Reason = reason;
            list.Add(pa);
        }

        // 在隔离区里找回某个原位文件对应的隔离副本。
        // 优先用清单（权威映射 src=原位 -> dst=隔离区）；清单里没有再按文件名在隔离区里找 .bakN 副本。
        public static string FindQuarantined(string manifestPath, string quarantineRoot, string originalPath)
        {
            Manifest mf = null;
            try
            {
                if (!string.IsNullOrEmpty(manifestPath) && File.Exists(manifestPath)) mf = ManifestStore.Load(manifestPath);
            }
            catch { }
            return FindQuarantined(mf, quarantineRoot, originalPath);
        }

        // 同上，但直接用内存里的清单（执行阶段用：避免「计划阶段读盘上清单、执行阶段换另一份」两边口径不一致）。
        // 台账里三种记录都算映射：quarantineFile / quarantineDirContent（隔离记录）与 unquarantineFile
        // （放回记录：src=原位、dst=隔离副本）——文件放回原位后，原来的 quarantineFile 记录会被作废，
        // 只认前两种就再也找不到副本了（实测 SogouCloud.exe 就是这样没放回来的）。
        public static string FindQuarantined(Manifest mf, string quarantineRoot, string originalPath)
        {
            try
            {
                if (mf != null)
                {
                    for (int i = mf.actions.Count - 1; i >= 0; i--)
                    {
                        ActionRecord ar = mf.actions[i];
                        if (ar.src == null) continue;
                        if (!string.Equals(ar.src, originalPath, StringComparison.OrdinalIgnoreCase)) continue;
                        if (ar.type != "quarantineFile" && ar.type != "quarantineDirContent" && ar.type != "unquarantineFile") continue;
                        if (string.IsNullOrEmpty(ar.dst)) continue;
                        if (File.Exists(ar.dst)) return ar.dst;
                    }
                }
            }
            catch { }
            try
            {
                if (string.IsNullOrEmpty(quarantineRoot) || !Directory.Exists(quarantineRoot)) return "";
                string baseName = Path.GetFileNameWithoutExtension(originalPath);
                string ext = Path.GetExtension(originalPath);
                string[] cands = Directory.GetFiles(quarantineRoot, baseName + "*" + ext, SearchOption.AllDirectories);
                for (int i = 0; i < cands.Length; i++)
                {
                    // 跳过暂存区里的副本：那是「回潮弹药库」的证据，不该被当成隔离件放回原位
                    if (cands[i].IndexOf("staging", StringComparison.OrdinalIgnoreCase) >= 0) continue;
                    string fn = Path.GetFileName(cands[i]);
                    if (fn.Equals(baseName + ext, StringComparison.OrdinalIgnoreCase)
                        || fn.StartsWith(baseName + ".bak", StringComparison.OrdinalIgnoreCase))
                        return cands[i];
                }
            }
            catch { }
            return "";
        }
    }

    // ------------------------------------------------------------------
    // 清单（操作记录），用于 100% 回滚
    // ------------------------------------------------------------------
    public class ActionRecord
    {
        public string type;        // quarantineDir / quarantineFile / regSet / regDelete / serviceDisable / serviceStartMode / taskDisable / runDelete / fwBlock / procKill
        public string src;
        public string dst;
        public long size;
        public string reason;
        public string hive;
        public string path;
        public string name;
        public string oldValue;
        public string newValue;
        public string oldKind;
        public string oldExists;
        public string oldState;
        public string is32;
    }

    public class Manifest
    {
        public int version = 1;
        public string tool = "sginput_purify";
        public string created = "";
        public string machine = "";
        public string sogouRoot = "";
        public string profile = "";
        public string quarantineRoot = "";
        public List<ActionRecord> actions = new List<ActionRecord>();
    }

    public static class ManifestStore
    {
        static JavaScriptSerializer _js = new JavaScriptSerializer();

        public static void Save(Manifest m, string path)
        {
            _js.MaxJsonLength = 8 * 1024 * 1024;
            string json = _js.Serialize(m);
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, json, new UTF8Encoding(true));
        }

        public static Manifest Load(string path)
        {
            _js.MaxJsonLength = 8 * 1024 * 1024;
            string json = File.ReadAllText(path, Encoding.UTF8);
            return _js.Deserialize<Manifest>(json);
        }
    }
}
