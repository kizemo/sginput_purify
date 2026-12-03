using System;
using System.Collections.Generic;

namespace SgPurify
{
    // ------------------------------------------------------------------
    // 勾选式清理
    //   交互模式：逐项列出净化计划，用户勾选后只执行勾中的项
    //   命令行模式：--only <编号> / --except <编号>，供非交互终端使用
    //   编号 = plan 输出左侧的序号（1 基）；同一组参数下 plan 与 purify 编号一致
    //
    //   自测钩子：环境变量 SGINPUT_PURIFY_KEYS 可注入一串按键
    //     （up down pgup pgdn home end space a n i y q，以空格分隔），
    //     供自动化验收脚本走完整条交互链路；不设置时行为与普通用户完全一致。
    // ------------------------------------------------------------------

    // 按键脚本：把一串按键喂给勾选界面（仅自测/自动化验收使用）
    public static class KeyScript
    {
        static string[] _tok = null;
        static int _pos = 0;

        public static bool Active { get { return _tok != null; } }

        public static void Load(string s)
        {
            if (s == null) { _tok = null; _pos = 0; return; }
            _tok = s.Split(new char[] { ' ', '\t', ',', ';', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries);
            _pos = 0;
        }

        public static bool Next(out ConsoleKey k, out char ch)
        {
            k = (ConsoleKey)0;
            ch = '\0';
            if (_tok == null || _pos >= _tok.Length) return false;
            string t = _tok[_pos++].ToLowerInvariant();
            ch = ' ';
            if (t == "up") k = ConsoleKey.UpArrow;
            else if (t == "down") k = ConsoleKey.DownArrow;
            else if (t == "pgup") k = ConsoleKey.PageUp;
            else if (t == "pgdn") k = ConsoleKey.PageDown;
            else if (t == "home") k = ConsoleKey.Home;
            else if (t == "end") k = ConsoleKey.End;
            else if (t == "space") { k = ConsoleKey.Spacebar; ch = ' '; }
            else if (t == "a") { k = ConsoleKey.A; ch = 'a'; }
            else if (t == "n") { k = ConsoleKey.N; ch = 'n'; }
            else if (t == "i") { k = ConsoleKey.I; ch = 'i'; }
            else if (t == "y") { k = ConsoleKey.Y; ch = 'y'; }
            else if (t == "q") { k = ConsoleKey.Q; ch = 'q'; }
            else { k = (ConsoleKey)0; ch = '?'; }
            return true;
        }

        // 给"确认执行？"这类 y/n 提问用
        public static bool NextYesNo()
        {
            if (_tok == null || _pos >= _tok.Length) return false;
            string t = _tok[_pos++].ToLowerInvariant();
            return (t == "y" || t == "yes");
        }
    }

    // 勾选界面的状态机（与画布分离，便于自动化验收）
    public class SelState
    {
        public List<PlannedAction> Plan;
        public bool[] Sel;
        public int Cursor;
        public int Top;
        public int Vis;

        public SelState(List<PlannedAction> plan, int vis)
        {
            Plan = plan;
            Vis = (vis < 1) ? 1 : vis;
            Sel = new bool[plan.Count];
            // v1.5.0：网络阻断项（fwBlock / hostsBlock）默认不勾，其余默认勾上。
            // 断网是有功能代价的可选项，不应在用户未明确表态时默认执行。
            for (int i = 0; i < Sel.Length; i++) Sel[i] = !IsNetworkBlock(plan[i].Kind);
            Cursor = 0;
            Top = 0;
        }

        // 网络阻断类动作（v1.5.0 起默认不勾）。stagingClean 属文件清理，不算网络阻断。
        public static bool IsNetworkBlock(string kind)
        {
            return kind == "fwBlock" || kind == "hostsBlock";
        }

        // 返回 0=继续 1=用户确定 2=用户取消
        public int HandleKey(ConsoleKey k, char ch)
        {
            int n = Plan.Count;
            if (k == ConsoleKey.UpArrow) Cursor = (Cursor - 1 + n) % n;
            else if (k == ConsoleKey.DownArrow) Cursor = (Cursor + 1) % n;
            else if (k == ConsoleKey.PageUp) Cursor = Math.Max(0, Cursor - Vis);
            else if (k == ConsoleKey.PageDown) Cursor = Math.Min(n - 1, Cursor + Vis);
            else if (k == ConsoleKey.Home) Cursor = 0;
            else if (k == ConsoleKey.End) Cursor = n - 1;
            else if (k == ConsoleKey.Spacebar) Sel[Cursor] = !Sel[Cursor];
            else if (ch == 'a' || ch == 'A') { for (int i = 0; i < n; i++) Sel[i] = true; }
            else if (ch == 'n' || ch == 'N') { for (int i = 0; i < n; i++) Sel[i] = false; }
            else if (ch == 'i' || ch == 'I') { for (int i = 0; i < n; i++) Sel[i] = !Sel[i]; }
            else if (ch == 'y' || ch == 'Y') return 1;
            else if (ch == 'q' || ch == 'Q' || k == ConsoleKey.Escape) return 2;
            Scroll();
            return 0;
        }

        void Scroll()
        {
            if (Cursor < Top) Top = Cursor;
            if (Cursor >= Top + Vis) Top = Cursor - Vis + 1;
            if (Top < 0) Top = 0;
            if (Top + Vis > Plan.Count) Top = Plan.Count - Vis;
            if (Top < 0) Top = 0;
        }

        public int SelectedCount()
        {
            int n = 0;
            for (int i = 0; i < Sel.Length; i++) if (Sel[i]) n++;
            return n;
        }

        // 返回被勾选项在原计划里的编号（1 基）
        public List<int> SelectedNumbers()
        {
            List<int> r = new List<int>();
            for (int i = 0; i < Sel.Length; i++) if (Sel[i]) r.Add(i + 1);
            return r;
        }
    }

    public static class Selector
    {
        public static bool HasIndexFilter(Options o)
        {
            if (o == null) return false;
            return !string.IsNullOrEmpty(o.Only) || !string.IsNullOrEmpty(o.Except);
        }

        // "1,3-5,8" -> 编号集合
        public static HashSet<int> ParseIndexes(string spec, out string err)
        {
            err = "";
            HashSet<int> set = new HashSet<int>();
            if (string.IsNullOrEmpty(spec)) return set;
            string[] parts = spec.Split(new char[] { ',', '，', ';', '；', ' ', '　' }, StringSplitOptions.RemoveEmptyEntries);
            for (int i = 0; i < parts.Length; i++)
            {
                string t = parts[i].Trim();
                if (t == "") continue;
                int dash = t.IndexOf('-');
                if (dash > 0)
                {
                    int a, b;
                    if (!int.TryParse(t.Substring(0, dash).Trim(), out a) || !int.TryParse(t.Substring(dash + 1).Trim(), out b))
                    {
                        err = "编号区间无法解析: " + t + "（写法示例：1,3-5,8）";
                        return null;
                    }
                    if (a > b) { int tmp = a; a = b; b = tmp; }
                    if (a < 1) a = 1;
                    for (int k = a; k <= b; k++) set.Add(k);
                }
                else
                {
                    int n;
                    if (!int.TryParse(t, out n))
                    {
                        err = "编号无法解析: " + t + "（写法示例：1,3-5,8）";
                        return null;
                    }
                    set.Add(n);
                }
            }
            return set;
        }

        // 按编号过滤计划：--only=只留这些；--except=去掉这些
        // origNos 返回每条保留项在原计划里的编号（1 基），打印时保持原编号不跳号
        public static List<PlannedAction> FilterByIndex(List<PlannedAction> plan, Options o, out string err, out List<int> origNos)
        {
            err = "";
            origNos = new List<int>();
            List<PlannedAction> res = new List<PlannedAction>();
            if (!string.IsNullOrEmpty(o.Only) && !string.IsNullOrEmpty(o.Except))
            {
                err = "--only 与 --except 不能同时使用";
                return null;
            }
            bool onlyMode = !string.IsNullOrEmpty(o.Only);
            string spec = onlyMode ? o.Only : o.Except;
            HashSet<int> set = ParseIndexes(spec, out err);
            if (set == null) return null;
            if (set.Count == 0)
            {
                err = "编号列表为空";
                return null;
            }
            for (int i = 0; i < plan.Count; i++)
            {
                int no = i + 1;
                bool take = onlyMode ? set.Contains(no) : !set.Contains(no);
                if (take) { res.Add(plan[i]); origNos.Add(no); }
            }
            return res;
        }

        // 交互勾选。返回 true = 用户按下 y 确定；false = 取消（err 里带原因）
        public static bool Choose(List<PlannedAction> plan, out List<PlannedAction> chosen, out List<int> origNos, out string err)
        {
            chosen = new List<PlannedAction>();
            origNos = new List<int>();
            err = "";
            if (plan == null || plan.Count == 0) { err = "没有可选的项目。"; return false; }

            if (!KeyScript.Active)
            {
                try
                {
                    if (Console.IsInputRedirected)
                    {
                        err = "当前不是交互式终端，无法逐项勾选。\r\n    请改用命令行指定：--only <编号列表> 或 --except <编号列表>（编号见 plan 输出的序号）";
                        return false;
                    }
                }
                catch { }
            }

            int vis = 10;
            try { int h = Console.WindowHeight; if (h - 20 >= 6) vis = h - 20; } catch { }
            if (vis > plan.Count) vis = plan.Count;
            if (vis < 1) vis = 1;

            SelState st = new SelState(plan, vis);

            while (true)
            {
                Render(st);

                ConsoleKey k;
                char ch;
                if (KeyScript.Active)
                {
                    if (!KeyScript.Next(out k, out ch)) { err = "按键脚本已用尽，未做任何改动。"; return false; }
                }
                else
                {
                    ConsoleKeyInfo ki;
                    try { ki = Console.ReadKey(true); }
                    catch (Exception ex)
                    {
                        err = "读取按键失败（非交互终端?）：" + ex.Message + "\r\n    请改用 --only <编号列表> 或 --except <编号列表> 指定要清理的项。";
                        return false;
                    }
                    k = ki.Key;
                    ch = ki.KeyChar;
                }

                int r = st.HandleKey(k, ch);
                if (r == 1) break;
                if (r == 2) { err = "已取消，未做任何改动。"; return false; }
            }

            List<int> nos = st.SelectedNumbers();
            for (int i = 0; i < nos.Count; i++)
            {
                int idx = nos[i] - 1;
                chosen.Add(plan[idx]);
                origNos.Add(nos[i]);
            }
            return true;
        }

        // "确认执行？" 这类 y/n 提问：有按键脚本时从脚本取，否则读标准输入
        public static bool ReadConfirm(string prompt)
        {
            Console.Write(prompt);
            if (KeyScript.Active)
            {
                Console.WriteLine(" (按键脚本作答)");
                return KeyScript.NextYesNo();
            }
            string ans = Console.ReadLine();
            return ans != null && ans.Trim().ToLowerInvariant() == "y";
        }

        // ---------------- 渲染 ----------------
        static void Render(SelState st)
        {
            try { Console.Clear(); } catch { }
            List<PlannedAction> plan = st.Plan;
            Console.WriteLine("==========================================================");
            Console.WriteLine("  勾选本次要清理的项目（网络阻断项默认不勾，其余默认勾上）");
            Console.WriteLine("----------------------------------------------------------");
            Console.WriteLine("  ↑↓ 移动    PgUp/PgDn 翻页    空格 勾选/取消");
            Console.WriteLine("  a 全选    n 全不选    i 反选    y 确定选择    q 取消");
            Console.WriteLine("==========================================================");

            long freed = 0;
            for (int i = 0; i < plan.Count; i++)
                if (st.Sel[i] && (plan[i].Kind == "quarantineDir" || plan[i].Kind == "quarantineFile")) freed += plan[i].Size;
            Console.WriteLine("  已选 " + st.SelectedCount() + " / " + plan.Count + " 项，预计释放 " + Util.HumanSize(freed));
            Console.WriteLine();

            int end = Math.Min(plan.Count, st.Top + st.Vis);
            for (int i = st.Top; i < end; i++)
            {
                bool isHead = (i == 0) || (plan[i - 1].Kind != plan[i].Kind);
                if (isHead) Console.WriteLine("  " + GroupLabel(plan[i].Kind));
                string mark = st.Sel[i] ? "[x]" : "[ ]";
                string cur = (i == st.Cursor) ? ">" : " ";
                Console.WriteLine(string.Format("{0} {1} {2,2}. {3}", cur, mark, i + 1, plan[i].Detail));
                Console.WriteLine(string.Format("       {0}", ShortReason(plan[i])));
                if (plan[i].Warning && st.Sel[i]) Console.WriteLine("       注意: 有功能代价 -> " + plan[i].Cost);
            }
            if (plan.Count > st.Vis)
                Console.WriteLine("  ...（共 " + plan.Count + " 项，当前显示第 " + (st.Top + 1) + " - " + end + " 项）");
            Console.WriteLine();
        }

        static string ShortReason(PlannedAction pa)
        {
            string r = (pa.Reason == null) ? "" : pa.Reason;
            if (r.Length > 70) r = r.Substring(0, 68) + "...";
            return "理由: " + r;
        }

        static string GroupLabel(string kind)
        {
            if (kind == "killProc") return "-- 结束后台噪声进程 --";
            if (kind == "quarantineDir") return "-- 隔离捆绑组件目录（移到隔离区，可原样还原）--";
            if (kind == "quarantineFile") return "-- 隔离单个可执行文件 --";
            if (kind == "serviceDisable") return "-- 禁用服务（自更新 / 自修复通道）--";
            if (kind == "regSet") return "-- 关闭注册表开关（统计 / 自动更新 / 右键菜单 / 搜索劫持）--";
            if (kind == "runDelete") return "-- 删除自启项 --";
            if (kind == "taskDisable") return "-- 禁用计划任务 --";
            if (kind == "fwBlock") return "-- 防火墙出站阻断（默认不勾，需要断网请手动勾选）--";
            if (kind == "hostsBlock") return "-- 屏蔽下发域名（hosts，默认不勾）--";
            if (kind == "stagingClean") return "-- 清理回潮暂存区 --";
            if (kind == "fwUnblock") return "-- 解除防火墙出站阻断（放行云功能）--";
            if (kind == "unquarantineFile") return "-- 把已隔离的文件放回原位（放行云功能）--";
            return "-- " + kind + " --";
        }

        // ---------------- 自测（不碰系统） ----------------
        public static int SelfTest()
        {
            int fail = 0;
            List<PlannedAction> plan = FakePlan(5);

            fail += Check("默认全选", RunScript(plan, "y"), "1,2,3,4,5");
            fail += Check("空格取消第1项", RunScript(plan, "space y"), "2,3,4,5");
            fail += Check("下移+空格取消第2项", RunScript(plan, "space down space y"), "3,4,5");
            fail += Check("n 全不选", RunScript(plan, "n y"), "");
            fail += Check("n 后 a 全选", RunScript(plan, "n a y"), "1,2,3,4,5");
            fail += Check("i 反选（全选→全空）", RunScript(plan, "i y"), "");
            fail += Check("n 后 i 反选（全空→全选）", RunScript(plan, "n i y"), "1,2,3,4,5");
            fail += Check("end 跳到末项再空格", RunScript(plan, "end space y"), "1,2,3,4");
            fail += Check("down down up 后空格", RunScript(plan, "down down up space y"), "1,3,4,5");
            fail += Check("home 后空格", RunScript(plan, "home space y"), "2,3,4,5");
            fail += Check("q 取消", RunScript(plan, "q"), "CANCEL");

            // v1.5.0：混合计划判别性断言——网络阻断项默认不勾，其余默认勾上
            // 混合计划编号：1=quarantineDir 2=fwBlock 3=hostsBlock 4=stagingClean 5=regSet
            List<PlannedAction> mixed = FakeMixedPlan();
            fail += Check("混合计划默认不勾网络项", RunScript(mixed, "y"), "1,4,5");
            fail += Check("混合计划 a 全选含网络项", RunScript(mixed, "a y"), "1,2,3,4,5");
            fail += Check("混合计划 n 全不选", RunScript(mixed, "n y"), "");
            fail += Check("混合计划手动勾上 fwBlock", RunScript(mixed, "down space y"), "1,2,4,5");
            fail += Check("混合计划 i 反选只剩网络项", RunScript(mixed, "i y"), "2,3");

            // 编号解析
            string err;
            HashSet<int> set = ParseIndexes("1,3-5,8", out err);
            fail += Check("解析编号 1,3-5,8", JoinSet(set), "1,3,4,5,8");
            ParseIndexes("abc", out err);
            fail += Check("非法编号被拒", (err == "") ? "未报错" : "已报错", "已报错");

            // --only / --except 过滤
            Options oo = new Options();
            oo.Only = "2";
            List<int> nos;
            List<PlannedAction> got = FilterByIndex(plan, oo, out err, out nos);
            fail += Check("--only 2 只剩 1 项且原编号为 2", got.Count + "|" + JoinList(nos), "1|2");
            Options o2 = new Options();
            o2.Except = "2";
            got = FilterByIndex(plan, o2, out err, out nos);
            fail += Check("--except 2 剩 4 项且跳过原编号 2", got.Count + "|" + JoinList(nos), "4|1,3,4,5");
            Options o3 = new Options();
            o3.Only = "1";
            o3.Except = "2";
            got = FilterByIndex(plan, o3, out err, out nos);
            fail += Check("--only 与 --except 互斥", (got == null) ? "已报错" : "未报错", "已报错");

            return fail;
        }

        static List<PlannedAction> FakePlan(int n)
        {
            List<PlannedAction> plan = new List<PlannedAction>();
            for (int i = 1; i <= n; i++)
            {
                PlannedAction pa = new PlannedAction();
                pa.Kind = "quarantineDir";
                pa.Target = "C:\\fake\\c" + i;
                pa.Detail = "假组件 " + i;
                pa.Reason = "自测用";
                pa.Size = 1024 * i;
                plan.Add(pa);
            }
            return plan;
        }

        // 混合类型假计划：1=quarantineDir 2=fwBlock 3=hostsBlock 4=stagingClean 5=regSet
        static List<PlannedAction> FakeMixedPlan()
        {
            string[] kinds = new string[] { "quarantineDir", "fwBlock", "hostsBlock", "stagingClean", "regSet" };
            List<PlannedAction> plan = new List<PlannedAction>();
            for (int i = 0; i < kinds.Length; i++)
            {
                PlannedAction pa = new PlannedAction();
                pa.Kind = kinds[i];
                pa.Target = "C:\\fake\\m" + (i + 1);
                pa.Detail = "假混合项 " + (i + 1);
                pa.Reason = "自测用";
                pa.Size = 1024;
                plan.Add(pa);
            }
            return plan;
        }

        // 用按键脚本跑一遍勾选状态机，返回被勾选的编号（逗号分隔）或 CANCEL
        public static string RunScript(List<PlannedAction> plan, string keys)
        {
            KeyScript.Load(keys);
            SelState st = new SelState(plan, 5);
            while (true)
            {
                ConsoleKey k;
                char ch;
                if (!KeyScript.Next(out k, out ch)) return "CANCEL";
                int r = st.HandleKey(k, ch);
                if (r == 1) break;
                if (r == 2) return "CANCEL";
            }
            KeyScript.Load(null);
            return JoinList(st.SelectedNumbers());
        }

        static int Check(string name, string got, string want)
        {
            if (got == want)
            {
                Console.WriteLine("  [PASS] " + name);
                return 0;
            }
            Console.WriteLine("  [FAIL] " + name + "  期望=" + (want == "" ? "(空)" : want) + "  实际=" + (got == "" ? "(空)" : got));
            return 1;
        }

        static string JoinList(List<int> v)
        {
            List<string> parts = new List<string>();
            for (int i = 0; i < v.Count; i++) parts.Add(v[i].ToString());
            return string.Join(",", parts.ToArray());
        }

        static string JoinSet(HashSet<int> v)
        {
            List<int> l = new List<int>(v);
            l.Sort();
            return JoinList(l);
        }
    }
}
