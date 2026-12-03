using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace SgPurify
{
    // ------------------------------------------------------------------
    // 视觉层（v1.6.0 GUI 美化）
    //   目标：在不改动任何引擎逻辑、不破坏既有 CLI 契约、不增加任何外部依赖
    //        （单文件 .NET Framework 4.x + 系统 csc）的前提下，把默认控件裸装的
    //        WinForms 界面重做成一个有设计系统的产品界面。
    //
    //   设计口径（Operate 模式：工具界面，克制、熟悉、以任务为中心）：
    //     · 单一字体族 Microsoft YaHei UI，固定字号阶梯（8.5/9/10/12.75pt），不搞花体
    //     · 中性色做结构（画布 / 表面 / 描边 / 文字四级），强调色只用于
    //       「主操作 + 当前选中 + 状态指示」三处，不做装饰
    //     · 所有控件共享同一套按钮词汇、同一套列表词汇、同一套间距栅格（4/8/12/16/24）
    //     · 每个交互控件都有 default / hover / pressed / disabled / focus 状态
    //     · 空状态要教人怎么用，不写「暂无数据」
    // ------------------------------------------------------------------

    // 设计令牌：颜色 / 字体 / 间距，全部集中在这里，别处不许写魔法数字
    // 色值真值 = docs/design/comp-b.html（方向 B「青灰临床台」，用户选定）
    static class Ui
    {
        // ---- 中性色（结构层）----
        public static readonly Color Canvas = Color.FromArgb(243, 245, 247);   // 画布
        public static readonly Color Surface = Color.FromArgb(255, 255, 255);  // 卡片 / 内容面
        public static readonly Color SurfaceAlt = Color.FromArgb(237, 241, 244); // 次级面（表头 / 分组条）
        public static readonly Color SurfaceRow = Color.FromArgb(247, 249, 251); // 表格斑马行
        public static readonly Color SurfaceHover = Color.FromArgb(244, 246, 249);
        public static readonly Color Line = Color.FromArgb(220, 227, 234);     // 描边
        public static readonly Color LineStrong = Color.FromArgb(195, 205, 216);
        public static readonly Color LineSoft = Color.FromArgb(232, 237, 242);

        // ---- 文字（正文对比度 >= 4.5:1）----
        public static readonly Color Ink = Color.FromArgb(30, 41, 59);         // 30 41 59
        public static readonly Color InkStrong = Color.FromArgb(15, 23, 42);    // 15 23 42
        public static readonly Color InkMuted = Color.FromArgb(100, 116, 139);  // 100 116 139
        public static readonly Color InkFaint = Color.FromArgb(152, 162, 179);  // 仅描边/占位

        // ---- 强调色（只给主操作、当前选中、状态指示）----
        public static readonly Color Accent = Color.FromArgb(15, 118, 110);
        public static readonly Color AccentHover = Color.FromArgb(13, 101, 94);
        public static readonly Color AccentSoft = Color.FromArgb(217, 242, 239);
        public static readonly Color AccentBorder = Color.FromArgb(127, 207, 198);

        // ---- 语义色----
        public static readonly Color Success = Color.FromArgb(21, 128, 61);
        public static readonly Color SuccessSoft = Color.FromArgb(231, 246, 236);
        public static readonly Color SuccessBorder = Color.FromArgb(187, 229, 200);
        public static readonly Color Warn = Color.FromArgb(180, 83, 9);
        public static readonly Color WarnSoft = Color.FromArgb(255, 250, 235);
        public static readonly Color WarnBorder = Color.FromArgb(254, 223, 137);
        public static readonly Color Danger = Color.FromArgb(180, 35, 24);
        public static readonly Color DangerSoft = Color.FromArgb(254, 243, 242);
        public static readonly Color DangerBorder = Color.FromArgb(254, 205, 202);

        // ---- 应用栏（浅色头部）----
        public static readonly Color AppBar = Color.FromArgb(243, 245, 247);
        public static readonly Color AppBarText = Color.FromArgb(15, 23, 42);
        public static readonly Color AppBarSub = Color.FromArgb(100, 116, 139);

        // ---- 字体（全局复用，避免 GDI 句柄泄漏）----
        public static readonly Font FBase = new Font("Microsoft YaHei UI", 9F);
        public static readonly Font FSmall = new Font("Microsoft YaHei UI", 8.5F);
        public static readonly Font FSection = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
        public static readonly Font FTitle = new Font("Microsoft YaHei UI", 12.75F, FontStyle.Bold);
        public static readonly Font FMono = new Font("Consolas", 9F);

        // ---- 间距栅格 ----
        public const int S1 = 4, S2 = 8, S3 = 12, S4 = 16, S5 = 24;

        // 圆角矩形路径
        public static GraphicsPath Round(Rectangle r, int radius)
        {
            GraphicsPath p = new GraphicsPath();
            int d = radius * 2;
            if (d > r.Width) d = r.Width;
            if (d > r.Height) d = r.Height;
            if (d <= 0) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.X + r.Width - d, r.Y, d, d, 270, 90);
            p.AddArc(r.X + r.Width - d, r.Y + r.Height - d, d, d, 0, 90);
            p.AddArc(r.X, r.Y + r.Height - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // 1px 描边（用 0.5 偏移保证像素对齐，不发虚）
        public static void Stroke1(Graphics g, Rectangle r, Color c)
        {
            using (Pen p = new Pen(c))
            {
                g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
            }
        }

        public static void HLine(Graphics g, int x1, int x2, float y, Color c)
        {
            using (Pen p = new Pen(c))
                g.DrawLine(p, x1, y, x2, y);
        }

        // 画一个勾（自绘，不用 Unicode 字形）
        public static void Check(Graphics g, Rectangle box, Color c)
        {
            using (Pen p = new Pen(c, 1.8F))
            {
                p.StartCap = System.Drawing.Drawing2D.LineCap.Round;
                p.EndCap = System.Drawing.Drawing2D.LineCap.Round;
                float x = box.X + box.Width * 0.26f, y = box.Y + box.Height * 0.55f;
                g.DrawLines(p, new PointF[] {
                    new PointF(x, y),
                    new PointF(box.X + box.Width * 0.44f, box.Y + box.Height * 0.74f),
                    new PointF(box.X + box.Width * 0.76f, box.Y + box.Height * 0.28f) });
            }
        }

        // 文本度量
        public static Size Measure(string s, Font f)
        {
            return TextRenderer.MeasureText(s ?? "", f);
        }
    }

    // ==================================================================
    // 按钮：一套词汇，四个语气。default / hover / pressed / disabled / focus 齐全。
    // ==================================================================
    public class FlatButton : Button
    {
        public enum Tone { Secondary, Primary, Ghost, Warning, Success }

        private Tone _tone = Tone.Secondary;
        private bool _hover, _pressed;

        public FlatButton()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw
                | ControlStyles.SupportsTransparentBackColor, true);
            FlatStyle = FlatStyle.Flat;
            Cursor = Cursors.Hand;
            Font = Ui.FBase;
            ForeColor = Ui.InkStrong;
        }

        public Tone ButtonTone
        {
            get { return _tone; }
            set { _tone = value; Invalidate(); }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = new Rectangle(0, 0, Width, Height);
            Color fill, ink, line;

            switch (_tone)
            {
                case Tone.Primary:
                    fill = !Enabled ? Color.FromArgb(205, 222, 220) : (_pressed ? Ui.AccentHover : (_hover ? Ui.AccentHover : Ui.Accent));
                    ink = !Enabled ? Ui.InkMuted : Color.White;
                    line = fill;
                    break;
                case Tone.Warning:
                    // 警告按钮 = 冷白底 + 琥珀描边/文字（outline-warning）。
                    // §40 起恢复页已改用 Tone.Success，本语气暂无使用者，保留备用。
                    // 底色不再用 WarnSoft 暖奶油块——那会和「青灰临床台」冷色主题冲突
                    // （用户实证：恢复页「回滚上次净化」暖底按钮和主题不匹配，§39）。
                    // 保留琥珀描边 + 文字作谨慎语义（回滚 = 放回被隔离项）；
                    // 白底在冷灰画布上可辨 + 实色 Warn 描边 ⇒ 仍看得见是按钮，
                    // 不重蹈 §37「Surface 底 + 极浅 WarnBorder 只剩橙字」缺陷。
                    fill = !Enabled ? Ui.SurfaceAlt : Ui.Surface;
                    ink = !Enabled ? Ui.InkMuted : Ui.Warn;
                    line = !Enabled ? Ui.Line : Ui.Warn;
                    break;
                case Tone.Success:
                    // 绿色系按钮（§40 用户裁决）：恢复页「回滚上次净化」由琥珀 outline
                    // 改为绿色系，与「青灰临床台」冷色主题一致。软绿底 SuccessSoft +
                    // 实色 Success 描边/文字 ⇒ 按钮边界清晰，不重蹈 §37「极浅描边
                    // 只剩字色」缺陷；禁用态沿用 SurfaceAlt / InkMuted / Line。
                    fill = !Enabled ? Ui.SurfaceAlt : Ui.SuccessSoft;
                    ink = !Enabled ? Ui.InkMuted : Ui.Success;
                    line = !Enabled ? Ui.Line : Ui.Success;
                    break;
                case Tone.Ghost:
                    fill = !Enabled ? Ui.Surface : (_pressed ? Ui.SurfaceHover : (_hover ? Ui.SurfaceHover : Ui.Surface));
                    ink = !Enabled ? Ui.InkFaint : Ui.InkStrong;
                    line = fill;
                    break;
                default: // Secondary
                    fill = !Enabled ? Ui.Surface : (_pressed ? Ui.SurfaceHover : (_hover ? Ui.SurfaceHover : Ui.Surface));
                    ink = !Enabled ? Ui.InkFaint : Ui.InkStrong;
                    line = !Enabled ? Ui.Line : (_hover ? Ui.LineStrong : Ui.Line);
                    break;
            }

            if (_tone == Tone.Ghost) g.Clear(Parent != null ? Parent.BackColor : Ui.Surface);

            using (GraphicsPath p = Ui.Round(r, 6))
            {
                using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(line)) g.DrawPath(pen, p);
            }

            Rectangle tr = new Rectangle(0, 0, Width, Height);
            if (Enabled && Focused)
            {
                using (Pen p = new Pen(Ui.Accent, 2F))
                {
                    GraphicsPath fp = Ui.Round(new Rectangle(1, 1, Width - 3, Height - 3), 6);
                    g.DrawPath(p, fp);
                    fp.Dispose();
                }
            }

            TextRenderer.DrawText(g, Text, Font, tr, ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter
                | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    // ==================================================================
    // 双缓冲容器：按钮先画在旧位置、随后被布局挪到新位置时，
    // 非双缓冲的父容器会留下一条「画残影」（抓帧里表现为按钮上方一条被截断的矩形）。
    // 按钮所在的宿主容器一律用这两个类。
    // ==================================================================
    public class BufferedPanel : Panel
    {
        public BufferedPanel() { DoubleBuffered = true; }
    }

    public class BufferedFlow : FlowLayoutPanel
    {
        public BufferedFlow() { DoubleBuffered = true; }
    }

    // ==================================================================
    // 勾选框：自绘，视觉与计划列表里的勾选框完全一致。
    //   用它替换原生 CheckBox，去掉 Win95 观感，也保证四处勾选框长得一样。
    // ==================================================================
    public class FlatCheckBox : Control
    {
        private bool _checked, _hover, _pressed;

        public FlatCheckBox()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Ui.FBase;
            ForeColor = Ui.InkStrong;
            BackColor = Ui.Surface;
            Height = 24;
            Cursor = Cursors.Hand;
        }

        public event EventHandler CheckedChanged;

        public bool Checked
        {
            get { return _checked; }
            set
            {
                if (_checked == value) return;
                _checked = value;
                Invalidate();
                if (CheckedChanged != null) CheckedChanged(this, EventArgs.Empty);
            }
        }

        protected override void OnMouseEnter(EventArgs e) { _hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { _hover = false; _pressed = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { _pressed = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { _pressed = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);
            if (Enabled) Checked = !Checked;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle box = new Rectangle(1, (Height - 15) / 2, 15, 15);
            Color line = !Enabled ? Ui.Line
                : _checked ? Ui.Accent
                : (_pressed ? Ui.Accent : (_hover ? Ui.AccentBorder : Ui.LineStrong));
            using (GraphicsPath p = Ui.Round(box, 3))
            {
                using (SolidBrush b = new SolidBrush(_checked ? Ui.Accent : Ui.Surface)) g.FillPath(b, p);
                using (Pen pen = new Pen(line)) g.DrawPath(pen, p);
            }
            if (_checked) Ui.Check(g, box, Color.White);
            TextRenderer.DrawText(g, Text, Font,
                new Rectangle(box.Right + 8, 0, Width - box.Right - 10, Height),
                Enabled ? Ui.InkStrong : Ui.InkFaint,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    // ==================================================================
    // 徽标：胶囊。用于「管理员模式」这类状态指示。
    // ==================================================================
    public class Badge : Control
    {
        private Color _fill = Ui.SuccessSoft, _line = Ui.SuccessBorder, _ink = Ui.Success;

        public Badge()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Ui.FSmall;
            Height = 24;
        }

        public void SetBadge(string text, Color fill, Color line, Color ink)
        {
            Text = text;
            _fill = fill; _line = line; _ink = ink;
            Size s = Ui.Measure(text, Font);
            Width = s.Width + 26;      // 左侧留一个状态点
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = new Rectangle(0, 0, Width, Height);
            using (GraphicsPath p = Ui.Round(r, r.Height / 2))
            {
                using (SolidBrush b = new SolidBrush(_fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(_line)) g.DrawPath(pen, p);
            }
            // 状态点（自绘）
            using (SolidBrush b = new SolidBrush(_ink))
                g.FillEllipse(b, 9, r.Height / 2 - 3, 6, 6);
            TextRenderer.DrawText(g, Text, Font,
                new Rectangle(20, 0, Width - 26, Height), _ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    // ==================================================================
    // 统计胶囊：「已选 8 / 8 项 · 预计释放 151.87 MB」
    // ==================================================================
    public class StatChip : Control
    {
        private Color _fill = Ui.AccentSoft, _line = Ui.AccentBorder, _ink = Ui.Accent;

        public StatChip()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Font = Ui.FBase;
            Height = 26;
        }

        public void SetStat(string text, Color fill, Color line, Color ink)
        {
            Text = text;
            _fill = fill; _line = line; _ink = ink;
            Width = Ui.Measure(text, Font).Width + 24;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            Rectangle r = new Rectangle(0, 0, Width, Height);
            using (GraphicsPath p = Ui.Round(r, r.Height / 2))
            {
                using (SolidBrush b = new SolidBrush(_fill)) g.FillPath(b, p);
                using (Pen pen = new Pen(_line)) g.DrawPath(pen, p);
            }
            TextRenderer.DrawText(g, Text, Font, r, _ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    // ==================================================================
    // 忙碌条：4px 不确定进度，只表达「在跑」，不假装有百分比。
    // ==================================================================
    public class BusyBar : Control
    {
        private readonly Timer _timer;
        private int _pos;
        private bool _active;

        public BusyBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Height = 4;
            BackColor = Ui.SurfaceAlt;
            _timer = new Timer();
            _timer.Interval = 40;
            _timer.Tick += delegate { _pos = (_pos + 8) % (Width + 120); Invalidate(); };
        }

        public bool Active
        {
            get { return _active; }
            set
            {
                _active = value;
                if (value) { if (!_timer.Enabled) _timer.Start(); }
                else { _timer.Stop(); _pos = 0; }
                Invalidate();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            if (_pos > Width) _pos = 0;
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            if (!_active) return;
            int w = Math.Max(28, Width / 4);
            using (SolidBrush b = new SolidBrush(Ui.Accent))
                g.FillRectangle(b, _pos, 0, w, Height);
        }
    }

    // ==================================================================
    // 分区条：标题 + 右侧说明 + 一条分隔线。
    //   结构刻意不用 Fill：标题只占上面 31px，最下面 1px 留给分隔条，
    //   这样分隔条永远不会被子控件盖住（不需要透明背景那套取巧）。
    // ==================================================================
    public class SectionBar : Panel
    {
        private readonly Label _title = new Label();
        private readonly Label _right = new Label();
        private readonly Panel _sep = new Panel();
        private readonly List<Panel> _slots = new List<Panel>();

        public SectionBar()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Ui.Surface;
            Height = 32;
            Padding = new Padding(0);

            _title.AutoSize = false;
            _title.Dock = DockStyle.Top;
            _title.Height = 31;
            _title.TextAlign = ContentAlignment.MiddleLeft;
            _title.Padding = new Padding(12, 0, 0, 0);
            _title.Font = Ui.FSection;
            _title.ForeColor = Ui.Ink;
            _title.BackColor = Ui.Surface;
            Controls.Add(_title);

            _right.AutoSize = false;
            _right.Dock = DockStyle.None;
            _right.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _right.Size = new Size(280, 31);
            _right.TextAlign = ContentAlignment.MiddleRight;
            _right.Padding = new Padding(0, 0, 12, 0);
            _right.Font = Ui.FSmall;
            _right.ForeColor = Ui.InkMuted;
            _right.BackColor = Ui.Surface;
            Controls.Add(_right);

            _sep.Dock = DockStyle.Bottom;
            _sep.Height = 1;
            _sep.BackColor = Ui.Line;
            Controls.Add(_sep);

            Resize += delegate { LayoutRight(); };
            LayoutRight();
        }

        public string TitleText { get { return _title.Text; } set { _title.Text = value; } }
        public string RightText { get { return _right.Text; } set { _right.Text = value; } }
        public Color RightColor { get { return _right.ForeColor; } set { _right.ForeColor = value; } }

        // 右侧说明条：宽度给 0 就让位给塞进来的按钮
        public void SetRight(string text, int width)
        {
            _right.Text = text;
            _right.Width = width;
            LayoutRight();
        }

        // 右侧按钮槽：返回一个固定宽度的面板，贴在最右
        public Panel RightSlot(int width)
        {
            Panel slot = new Panel();
            slot.Dock = DockStyle.None;
            slot.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            slot.Size = new Size(width, 31);
            slot.BackColor = Ui.Surface;
            Controls.Add(slot);
            _slots.Add(slot);
            LayoutRight();
            return slot;
        }

        void LayoutRight()
        {
            int right = Width - 8;
            for (int i = _slots.Count - 1; i >= 0; i--)
            {
                Panel s = _slots[i];
                s.Left = Math.Max(0, right - s.Width);
                s.Top = 0;
                right = s.Left - 8;
            }
            _right.Left = Math.Max(0, right - _right.Width);
            _right.Top = 0;
        }
    }

    // ==================================================================
    // 卡片：白底 + 1px 描边。内容全部按 Fill 往里缩 1px，描边不被盖。
    // ==================================================================
    public class Card : Panel
    {
        public Card()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Ui.Surface;
            Padding = new Padding(1);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            Ui.Stroke1(e.Graphics, new Rectangle(0, 0, Width, Height), Ui.Line);
        }
    }

    // ==================================================================
    // 步骤条：体检 → 生成计划 → 勾选 → 执行。只表达真实流程状态。
    // ==================================================================
    public class Stepper : Control
    {
        private string[] _steps = new string[0];
        private bool[] _done = new bool[0];
        private int _current = -1;

        public Stepper()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint
                | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            BackColor = Ui.Surface;
            Height = 48;
            Font = Ui.FBase;
        }

        public void SetSteps(string[] steps)
        {
            _steps = steps ?? new string[0];
            _done = new bool[_steps.Length];
            _current = -1;
            Invalidate();
        }

        public void SetState(int current, bool[] done)
        {
            _current = current;
            if (done != null && done.Length == _steps.Length) _done = done;
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.Clear(BackColor);
            if (_steps.Length == 0) return;

            const int d = 18;                 // 圆点直径
            int slot = Width / _steps.Length;
            int cy = (Height - d) / 2;

            for (int i = 0; i < _steps.Length; i++)
            {
                int cx = i * slot + 4;
                Rectangle box = new Rectangle(cx, cy, d, d);

                // 连接线
                if (i > 0)
                {
                    int x1 = (i - 1) * slot + 4 + d + 8;
                    int x2 = cx - 8;
                    Color line = _done[i - 1] ? Ui.AccentBorder : Ui.Line;
                    using (Pen p = new Pen(line))
                        g.DrawLine(p, x1, cy + d / 2, x2, cy + d / 2);
                }

                bool done = i < _done.Length && _done[i];
                bool cur = (i == _current);
                using (GraphicsPath p = Ui.Round(box, d / 2))
                {
                    Color fill = done ? Ui.Accent : (cur ? Ui.Surface : Ui.SurfaceAlt);
                    using (SolidBrush b = new SolidBrush(fill)) g.FillPath(b, p);
                    Color line = done ? Ui.Accent : (cur ? Ui.Accent : Ui.LineStrong);
                    using (Pen pen = new Pen(line, cur && !done ? 2F : 1F)) g.DrawPath(pen, p);
                }

                if (done)
                    Ui.Check(g, box, Color.White);
                else
                    TextRenderer.DrawText(g, (i + 1).ToString(), Ui.FSmall, box,
                        cur ? Ui.Accent : Ui.InkMuted,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);

                // 步骤名
                Color ink = (done || cur) ? Ui.InkStrong : Ui.InkMuted;
                Font f = cur ? Ui.FSection : Ui.FBase;
                Rectangle tr = new Rectangle(cx + d + 8, 0, slot - d - 14, Height);
                TextRenderer.DrawText(g, _steps[i], f, tr, ink,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }
    }

    // ==================================================================
    // 计划列表：自绘的行（勾选框 + 分组标题 + 提示标签）。
    //   之所以不用 CheckedListBox：owner-draw 之后原生的勾选框就没了，
    //   点击命中与键盘空格都要自己实现（这里都实现了）。
    //   注意：ListBox 只画 Items 里的行，所以每加一行 PlanRow 必须同时往
    //   Items 里塞一个占位对象，否则 OnDrawItem 一次都不会被调用（列表全白）。
    // ==================================================================
    class PlanCheckEventArgs : EventArgs
    {
        public int Index;
        public bool NewValue;
        public PlanCheckEventArgs(int index, bool v) { Index = index; NewValue = v; }
    }

    class PlanList : ListBox
    {
        private int _hover = -1;

        public PlanList()
        {
            DrawMode = DrawMode.OwnerDrawFixed;
            ItemHeight = 24;
            IntegralHeight = false;
            BorderStyle = BorderStyle.None;
            BackColor = Ui.Surface;
            ForeColor = Ui.InkStrong;
            Font = Ui.FBase;
            HorizontalScrollbar = false;
            SetStyle(ControlStyles.OptimizedDoubleBuffer, true);
            // 注意：.NET Framework 4.x 没有 ControlStyles.DoubleBuffered（那是 .NET Core 2.0+），
            // ListBox 在这里靠 OptimizedDoubleBuffer 消除闪烁。
        }

        public List<PlanRow> Rows = new List<PlanRow>();
        public event EventHandler<PlanCheckEventArgs> ItemCheckChanged;

        public int RowCount { get { return Rows.Count; } }

        public void AddRow(PlanRow row)
        {
            Rows.Add(row);
            base.Items.Add(row);       // 占位：ListBox 才知道要画多少行
            Invalidate();
        }

        public void ClearRows()
        {
            Rows.Clear();
            base.Items.Clear();
            _hover = -1;
            Invalidate();
        }

        public bool GetItemChecked(int index)
        {
            if (index < 0 || index >= Rows.Count) return false;
            return Rows[index].Checked;
        }

        public void SetItemChecked(int index, bool value)
        {
            if (index < 0 || index >= Rows.Count) return;
            if (Rows[index].IsHeader) return;
            Rows[index].Checked = value;
            Invalidate();
        }

        protected override void OnDrawItem(DrawItemEventArgs e)
        {
            Graphics g = e.Graphics;
            int i = e.Index;
            if (i < 0 || i >= Rows.Count) { base.OnDrawItem(e); return; }
            PlanRow r = Rows[i];
            Rectangle rect = e.Bounds;

            Color bg;
            if (r.IsHeader) bg = Ui.SurfaceAlt;
            else if (SelectedIndex == i) bg = Ui.AccentSoft;
            else if (i == _hover) bg = Ui.SurfaceHover;
            else if (i % 2 == 1) bg = Ui.SurfaceRow;
            else bg = Ui.Surface;

            using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, rect);

            if (r.IsHeader)
            {
                using (Pen p = new Pen(Ui.LineSoft))
                    g.DrawLine(p, rect.Left, rect.Bottom - 1, rect.Right, rect.Bottom - 1);
                TextRenderer.DrawText(g, r.Text, Ui.FSection,
                    new Rectangle(rect.X + 10, rect.Y, rect.Width - 20, rect.Height),
                    Ui.InkStrong,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
                return;
            }

            // 勾选框
            Rectangle box = new Rectangle(rect.X + 10, rect.Y + (rect.Height - 15) / 2, 15, 15);
            bool on = r.Checked;
            using (GraphicsPath p = Ui.Round(box, 3))
            {
                using (SolidBrush b = new SolidBrush(on ? Ui.Accent : Ui.Surface)) g.FillPath(b, p);
                using (Pen pen = new Pen(on ? Ui.Accent : Ui.LineStrong)) g.DrawPath(pen, p);
            }
            if (on) Ui.Check(g, box, Color.White);

            // 主文本（右侧留给提示标签）
            int tx = box.Right + 10;
            Color ink = SelectedIndex == i ? Ui.Accent : Ui.InkStrong;
            int avail = rect.Right - tx - 10;
            int tagW = 0;
            if (!string.IsNullOrEmpty(r.Tag)) tagW = Ui.Measure(r.Tag, Ui.FSmall).Width + 14;
            int mainW = Math.Max(30, avail - tagW);
            TextRenderer.DrawText(g, r.Text, Ui.FBase,
                new Rectangle(tx, rect.Y, mainW, rect.Height), ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);

            // 提示标签（有代价 / 默认不勾 …）右对齐，永远看得见
            if (!string.IsNullOrEmpty(r.Tag))
            {
                Color tagInk = r.TagTone == "warn" ? Ui.Warn : Ui.InkMuted;
                TextRenderer.DrawText(g, r.Tag, Ui.FSmall,
                    new Rectangle(rect.Right - tagW - 6, rect.Y, tagW, rect.Height), tagInk,
                    TextFormatFlags.VerticalCenter | TextFormatFlags.Right | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
            }
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            int idx = IndexFromPoint(new Point(e.X, e.Y));
            if (idx != _hover) { _hover = idx; Invalidate(); }
            base.OnMouseMove(e);
        }

        protected override void OnMouseLeave(EventArgs e)
        {
            _hover = -1;
            Invalidate();
            base.OnMouseLeave(e);
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);           // 保留原生选中行为
            int idx = IndexFromPoint(new Point(e.X, e.Y));
            if (idx >= 0 && idx < Rows.Count && !Rows[idx].IsHeader)
            {
                SetItemChecked(idx, !Rows[idx].Checked);
                if (ItemCheckChanged != null)
                    ItemCheckChanged(this, new PlanCheckEventArgs(idx, Rows[idx].Checked));
            }
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Space && SelectedIndex >= 0 && SelectedIndex < Rows.Count && !Rows[SelectedIndex].IsHeader)
            {
                SetItemChecked(SelectedIndex, !Rows[SelectedIndex].Checked);
                if (ItemCheckChanged != null)
                    ItemCheckChanged(this, new PlanCheckEventArgs(SelectedIndex, Rows[SelectedIndex].Checked));
                e.Handled = true;
                e.SuppressKeyPress = true;
                return;
            }
            base.OnKeyDown(e);
        }

        // 自检用：按真实坐标点一次勾选框，走的是 OnMouseDown 的命中判定
        // （不是直接改 Checked），因此能抓住「行画出来了但点不动」这类假绿。
        // 返回 false = 命中判定没落在目标行上（列表不可见 / 坐标算错）。
        public bool ClickRowCheckBox(int index)
        {
            if (index < 0 || index >= Rows.Count) return false;
            if (Rows[index].IsHeader) return false;
            if (TopIndex != index) TopIndex = index;          // 把目标行滚到可见区，坐标才准
            int cy = (index - TopIndex) * ItemHeight + ItemHeight / 2;
            int cx = 17;                                       // 勾选框中心（OnDrawItem: X+10，宽 15）
            int hit = IndexFromPoint(new Point(cx, cy));
            if (hit != index) return false;
            OnMouseDown(new MouseEventArgs(MouseButtons.Left, 1, cx, cy, 0));
            return true;
        }

        // 自检用：模拟一次真实点击（验证「点得动」，不是只看数据对不对）
        public void SimulateClick(int index)
        {
            if (index < 0 || index >= Rows.Count) return;
            SelectedIndex = index;
            if (Rows[index].IsHeader) return;
            SetItemChecked(index, !Rows[index].Checked);
            if (ItemCheckChanged != null)
                ItemCheckChanged(this, new PlanCheckEventArgs(index, Rows[index].Checked));
        }
    }

    // ==================================================================
    // 表格列表：自绘表头、斑马行、选中态，去掉 Win98 网格线。
    // ==================================================================
    public class ModernListView : ListView
    {
        private readonly ImageList _rowHeights;
        // 占位图必须活着：ImageList 的原生图集是延后创建的，创建时还要读这张图的宽高。
        // 源图提前 Dispose → ListView 建句柄时抛 ArgumentException「参数无效」，
        // 表现为界面刚建起来就弹「Microsoft .NET Framework」未处理异常框。
        private readonly Bitmap _padImage;

        public ModernListView()
        {
            OwnerDraw = true;
            View = View.Details;
            FullRowSelect = true;
            GridLines = false;
            HideSelection = false;
            BorderStyle = BorderStyle.None;
            BackColor = Ui.Surface;
            ForeColor = Ui.InkStrong;
            Font = Ui.FBase;

            // 用一个空图集把行高撑到 26px（ListView 行高只认 ImageList）
            _rowHeights = new ImageList();
            _rowHeights.ImageSize = new Size(20, 26);
            _padImage = new Bitmap(20, 26);
            _padImage.MakeTransparent();
            _rowHeights.Images.Add(_padImage);
            SmallImageList = _rowHeights;
            IntPtr native = _rowHeights.Handle;      // 立刻建原生图集（内部复制一份位图）
            System.Diagnostics.Debug.Assert(native != IntPtr.Zero);

            DrawColumnHeader += OnHeaderDraw;
            DrawItem += OnItemDraw;
            DrawSubItem += OnSubItemDraw;
        }

        private void OnHeaderDraw(object sender, DrawListViewColumnHeaderEventArgs e)
        {
            e.DrawDefault = false;
            Graphics g = e.Graphics;
            using (SolidBrush b = new SolidBrush(Ui.SurfaceAlt)) g.FillRectangle(b, e.Bounds);
            Ui.HLine(g, e.Bounds.Left, e.Bounds.Right, e.Bounds.Bottom - 1f, Ui.Line);
            TextRenderer.DrawText(g, e.Header.Text, Ui.FBase,
                new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height),
                Ui.InkMuted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }

        private void OnItemDraw(object sender, DrawListViewItemEventArgs e)
        {
            e.DrawDefault = false;
            Graphics g = e.Graphics;
            Color bg;
            if (e.Item.Selected) bg = Ui.AccentSoft;
            else if (e.ItemIndex % 2 == 1) bg = Ui.SurfaceRow;
            else bg = Ui.Surface;
            using (SolidBrush b = new SolidBrush(bg)) g.FillRectangle(b, e.Bounds);
            Ui.HLine(g, e.Bounds.Left, e.Bounds.Right, e.Bounds.Bottom - 1f, Ui.LineSoft);
        }

        private void OnSubItemDraw(object sender, DrawListViewSubItemEventArgs e)
        {
            e.DrawDefault = false;
            Color c = e.SubItem.ForeColor;
            if (c == Color.Empty || c == Color.Black || c == SystemColors.WindowText) c = Ui.InkStrong;
            Font f = e.SubItem.Font != null ? e.SubItem.Font : Ui.FBase;
            TextRenderer.DrawText(e.Graphics, e.SubItem.Text, f,
                new Rectangle(e.Bounds.X + 8, e.Bounds.Y, e.Bounds.Width - 12, e.Bounds.Height),
                c,
                TextFormatFlags.VerticalCenter | TextFormatFlags.Left | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis);
        }
    }

    // ==================================================================
    // 空状态：要教人怎么用，不写「暂无数据」。
    // ==================================================================
    public class EmptyState : Panel
    {
        private readonly Label _title = new Label();
        private readonly Label _hint = new Label();

        public EmptyState()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Ui.Surface;
            Visible = false;

            _title.AutoSize = false;
            _title.Dock = DockStyle.Top;
            _title.Height = 26;
            _title.TextAlign = ContentAlignment.MiddleCenter;
            _title.Font = Ui.FSection;
            _title.ForeColor = Ui.InkStrong;
            _title.BackColor = Ui.Surface;
            Controls.Add(_title);

            _hint.AutoSize = false;
            _hint.Dock = DockStyle.Top;
            _hint.Height = 24;
            _hint.TextAlign = ContentAlignment.MiddleCenter;
            _hint.Font = Ui.FBase;
            _hint.ForeColor = Ui.InkMuted;
            _hint.BackColor = Ui.Surface;
            Controls.Add(_hint);
        }

        public void SetText(string title, string hint)
        {
            _title.Text = title;
            _hint.Text = hint;
        }
    }
}
