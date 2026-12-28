using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace SessionBoard
{
    /// <summary>
    /// 完整窗口的“用量”一页：上面是各订阅还剩多少，中间一天一格是每天用掉的 token，下面是选中的那一天各工具用了多少。
    /// 图标和文字落在会话列表的那几条竖线上。
    /// </summary>
    sealed class UsagePage : StackPanel
    {
        /// <summary>离窗口左边多远开始；再往里 Indent 是文字。</summary>
        const double Side = BoardRow.IconX;
        const double Indent = BoardRow.TextX - BoardRow.IconX;
        const double RowHeight = 24;
        /// <summary>名字列和它右边的灯条、长条各多宽，额度和每天的明细一样。</summary>
        const double NameWidth = 74;
        const double BarWidth = 118;
        const int LampCount = 20;
        /// <summary>两个订阅之间的空，这一页比 TwoColumns 宽时并排放。</summary>
        const double ColumnGap = 40;
        const double SectionGap = 14;
        const double TwoColumns = 665;

        readonly IBoardHost host;
        readonly Palette p;
        readonly WrapPanel quotas = new WrapPanel();
        readonly DayChart chart;
        readonly Grid day = new Grid();
        string shownQuotas = "";
        string shownDay = "";

        public UsagePage(IBoardHost host, Palette palette)
        {
            this.host = host;
            p = palette;
            Margin = new Thickness(Side, 6, BoardRow.End, 0);
            // 最右边一栏右边也留着空，窗口窄时不多占。
            quotas.Margin = new Thickness(0, 0, -ColumnGap, 0);
            Children.Add(quotas);

            chart = new DayChart(p, at => host.UsageOn(at).Sum());
            chart.DayChanged += ShowDay;
            Children.Add(chart);

            day.Margin = new Thickness(Indent, 16, 0, 0);
            // 宽到看得清名字和数字是一行的为止。
            day.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MaxWidth = 320 });
            Children.Add(day);
        }

        public void Show(long now)
        {
            List<ToolQuota> all = host.Quotas.ToList();
            string next = ToolQuota.Describe(all, now);
            if (next != shownQuotas)
            {
                shownQuotas = next;
                quotas.Children.Clear();
                foreach (ToolQuota quota in all) quotas.Children.Add(Section(quota, now));
                chart.Margin = new Thickness(0, all.Count > 0 ? 12 : 0, 0, 0);
            }
            chart.Refresh();
            ShowDay();
        }

        protected override Size MeasureOverride(Size available)
        {
            quotas.ItemWidth = (available.Width + ColumnGap) / (available.Width > TwoColumns ? 2 : 1);
            return base.MeasureOverride(available);
        }

        /// <summary>一个订阅：标记和名字一行，下面每份额度一行。</summary>
        UIElement Section(ToolQuota quota, long now)
        {
            Grid g = Table(Indent, NameWidth, BarWidth);
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.Margin = new Thickness(0, 0, ColumnGap, SectionGap);
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
            Put(g, Ui.Mark(quota.Tool, p.Text, BoardRow.IconSize), 0).HorizontalAlignment = HorizontalAlignment.Left;
            Grid.SetColumnSpan(Put(g, Ui.Text(Tools.Name(quota.Tool), 14, p.Text, FontWeights.Bold), 1), 2);
            Put(g, Ui.Text("剩余", 12, p.Text3, FontWeights.Normal), 3).Margin = new Thickness(9, 0, 0, 0);
            Put(g, Ui.Text("恢复", 12, p.Text3, FontWeights.Normal), 4).HorizontalAlignment = HorizontalAlignment.Right;
            foreach (QuotaLine line in quota.Shown(now))
            {
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
                Put(g, Ui.Text(line.Name, 13, p.Text2, FontWeights.Normal), 1);
                Put(g, new Lamps(p, LampCount, line, now), 2);
                Put(g, Ui.Figure(line.Percent(now) + "%", 14, line.IsLow(now) ? p.Redline : p.Text), 3).Margin = new Thickness(9, 0, 0, 0);
                Put(g, Ui.Numeric(line.Resets(now, false), 12, p.Text3), 4).HorizontalAlignment = HorizontalAlignment.Right;
            }
            return g;
        }

        /// <summary>选中的那一天：一共多少，各工具各多少。</summary>
        void ShowDay()
        {
            DateTime at = chart.Day;
            long[] each = host.UsageOn(at);
            string next = at.Ticks + ":" + string.Join(",", each);
            if (next == shownDay) return;
            shownDay = next;
            day.Children.Clear();
            Grid g = Table(NameWidth, BarWidth);
            g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
            string name = at == DateTime.Today ? "今天" : TimeText.Date(at) + " " + TimeText.Weekday(at);
            Grid.SetColumnSpan(Put(g, Ui.Text(name, 14, p.Text, FontWeights.Bold), 0), 2);
            PutTokens(g, each.Sum(), 16, p.Text, p.Text2);
            foreach (Tool tool in Tools.All.Where(tool => each[(int)tool] > 0))
            {
                g.RowDefinitions.Add(new RowDefinition { Height = new GridLength(RowHeight) });
                FrameworkElement mark = Put(g, Ui.Mark(tool, p.Text3, 13), 0);
                mark.HorizontalAlignment = HorizontalAlignment.Left;
                mark.Margin = new Thickness(2 - Indent, 0, 0, 0);
                Put(g, Ui.Text(Tools.Name(tool), 13, p.Text2, FontWeights.Normal), 0);
                Border bar = Put(g, new Border { Background = p.Text2, Height = 4, CornerRadius = new CornerRadius(2) }, 1);
                bar.Width = Math.Max(4, BarWidth * each[(int)tool] / each.Max());
                bar.HorizontalAlignment = HorizontalAlignment.Left;
                PutTokens(g, each[(int)tool], 13, p.Text2, p.Text3);
            }
            day.Children.Add(g);
        }

        /// <summary>几列固定宽的，后面一列占满剩下的。</summary>
        static Grid Table(params double[] widths)
        {
            Grid g = new Grid();
            foreach (double width in widths) g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            return g;
        }

        /// <summary>放进最后一行的第 column 列。</summary>
        static T Put<T>(Grid g, T e, int column) where T : FrameworkElement
        {
            Grid.SetRow(e, g.RowDefinitions.Count - 1);
            Grid.SetColumn(e, column);
            g.Children.Add(e);
            return e;
        }

        /// <summary>靠右写一个 token 数。</summary>
        static void PutTokens(Grid g, long tokens, double size, Brush ink, Brush unitInk)
        {
            TextBlock number = Put(g, Ui.Figure("", size, ink), g.ColumnDefinitions.Count - 1);
            Ui.ShowTokens(number, tokens, 12, unitInk);
            number.HorizontalAlignment = HorizontalAlignment.Right;
        }
    }

    /// <summary>
    /// 每天用了多少 token：一天一格，一列是一周，从周一排到周日，最右边一列是这一周，窗口放得下几周画几周。
    /// 用得越多格子越深，用得最多的几天是红的。指针停在一格上，Day 就临时是那一天；点一下，指针移开后也留在那一天。
    /// </summary>
    sealed class DayChart : Canvas
    {
        const double CellSize = 13;
        const double Step = 16;
        const double CellsLeft = BoardRow.TextX - BoardRow.IconX;
        const double CellsTop = 18;
        /// <summary>选中的那一格外面的框，离格子多远、多粗。</summary>
        const double RingGap = 1.5;
        const double RingWidth = 1.5;
        /// <summary>有用量的日子从少到多排，按这几个位置分成五档。</summary>
        static readonly double[] Quantiles = { 0.25, 0.5, 0.75, 0.95 };

        static readonly Typeface Face = new Typeface(Ui.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

        readonly Palette p;
        readonly Func<DateTime, long> tokens;
        readonly Border ring = new Border();
        /// <summary>左上角那一格是哪天；每一格是第几档，从那天起一天一个，到今天为止。</summary>
        DateTime first;
        int[] levels = new int[0];
        DateTime? hovered;
        DateTime? picked;

        public event Action DayChanged;

        /// <param name="tokens">某一天一共用了多少。</param>
        public DayChart(Palette palette, Func<DateTime, long> tokens)
        {
            p = palette;
            this.tokens = tokens;
            Height = CellsTop + 7 * Step - (Step - CellSize);
            Background = Brushes.Transparent;
            AutomationProperties.SetName(this, "每天用了多少 token");
            ring.Width = CellSize + 2 * (RingGap + RingWidth);
            ring.Height = ring.Width;
            ring.CornerRadius = new CornerRadius(3 + RingGap + RingWidth);
            ring.BorderThickness = new Thickness(RingWidth);
            ring.BorderBrush = p.Text;
            ring.IsHitTestVisible = false;
            Children.Add(ring);
            SizeChanged += delegate { Refresh(); };
            MouseMove += (s, e) => Hover(At(e.GetPosition(this)));
            MouseLeave += delegate { Hover(null); };
            MouseLeftButtonDown += (s, e) =>
            {
                DateTime? at = At(e.GetPosition(this));
                if (!at.HasValue) return;
                // 点今天是回到一直看着今天，过了零点跟着换。
                picked = at == DateTime.Today ? null : at;
            };
        }

        /// <summary>现在看着哪一天：指针停着的，或者点过的，都没有就是今天。</summary>
        public DateTime Day
        {
            get { return hovered ?? (picked >= first ? picked.Value : DateTime.Today); }
        }

        protected override AutomationPeer OnCreateAutomationPeer()
        {
            return new FrameworkElementAutomationPeer(this);
        }

        /// <summary>按现在的宽度和用量重新分档，有变化才重画。</summary>
        public void Refresh()
        {
            int weeks = Math.Min(DayCounter.Weeks, (int)((ActualWidth - CellsLeft + Step - CellSize) / Step));
            if (weeks < 1) return;
            int sinceMonday = ((int)DateTime.Today.DayOfWeek + 6) % 7;
            DateTime start = DateTime.Today.AddDays(-7 * (weeks - 1) - sinceMonday);
            long[] totals = Enumerable.Range(0, 7 * (weeks - 1) + sinceMonday + 1).Select(i => tokens(start.AddDays(i))).ToArray();
            long[] used = totals.Where(total => total > 0).OrderBy(total => total).ToArray();
            long[] cuts = used.Length == 0 ? used : Quantiles.Select(q => used[(int)(q * (used.Length - 1))]).ToArray();
            int[] next = totals.Select(total => total == 0 ? 0 : 1 + cuts.Count(cut => total > cut)).ToArray();
            if (start != first || !next.SequenceEqual(levels))
            {
                first = start;
                levels = next;
                InvalidateVisual();
            }
            PlaceRing();
        }

        /// <summary>指针停在哪一天上；离开了是 null。</summary>
        public void Hover(DateTime? at)
        {
            Cursor = at.HasValue ? Cursors.Hand : null;
            if (at == hovered) return;
            hovered = at;
            PlaceRing();
            if (DayChanged != null) DayChanged();
        }

        void PlaceRing()
        {
            int i = (Day - first).Days;
            SetLeft(ring, CellsLeft + i / 7 * Step - RingGap - RingWidth);
            SetTop(ring, CellsTop + i % 7 * Step - RingGap - RingWidth);
        }

        /// <summary>这一点上是哪一天。格子之间的缝算给挨着的格子，指针划过去时不闪。</summary>
        DateTime? At(Point at)
        {
            double gap = Step - CellSize;
            int week = (int)Math.Floor((at.X - CellsLeft + gap / 2) / Step);
            int day = (int)Math.Floor((at.Y - CellsTop + gap / 2) / Step);
            int i = 7 * week + day;
            return week >= 0 && day >= 0 && day < 7 && i < levels.Length ? first.AddDays(i) : (DateTime?)null;
        }

        protected override void OnRender(DrawingContext dc)
        {
            base.OnRender(dc);
            // 格子的边落在整像素上，每一格一样大。
            double device = VisualTreeHelper.GetDpi(this).DpiScaleX;
            double size = Math.Round(CellSize * device) / device;
            for (int i = 0; i < levels.Length; i++)
            {
                double x = Math.Round((CellsLeft + i / 7 * Step) * device) / device;
                double y = Math.Round((CellsTop + i % 7 * Step) * device) / device;
                dc.DrawRoundedRectangle(p.Heat[levels[i]], null, new Rect(x, y, size, size), 3, 3);
            }
            for (int row = 0; row < 7; row += 2)
            {
                Ui.DrawLabel(dc, this, "一二三四五六日".Substring(row, 1), Face, 11, p.Text3, new Point(BoardRow.IconSize / 2, CellsTop + row * Step + CellSize / 2), 0.5);
            }
            // 每个月写在有 1 号的那一周上面；最左边的一周也写，离下一个月太近时不写。
            List<KeyValuePair<int, int>> months = new List<KeyValuePair<int, int>>();
            for (int week = 0; 7 * week < levels.Length; week++)
            {
                DateTime sunday = first.AddDays(7 * week + 6);
                DateTime begins = sunday.AddDays(1 - sunday.Day);
                if (week == 0 || sunday.Day <= 7 && begins <= DateTime.Today) months.Add(new KeyValuePair<int, int>(week, sunday.Month));
            }
            if (months.Count > 1 && months[1].Key < 3) months.RemoveAt(0);
            foreach (KeyValuePair<int, int> month in months)
            {
                Ui.DrawLabel(dc, this, month.Value + " 月", Face, 12, p.Text3, new Point(CellsLeft + month.Key * Step, 8), 0);
            }
        }
    }
}
