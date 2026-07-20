using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
namespace Spendly
{
    /// <summary>
    /// Interaction logic for Dashboardview.xaml
    /// </summary>
    public partial class Dashboardview : UserControl
    {

        public Dashboardview()
        {
            InitializeComponent();
            this.IsVisibleChanged += (s, e) => { if (IsVisible && Application.Current?.MainWindow != null) RefreshDashboard(); };
        }


        // ============================================================
        //  InsightCard — one insight in the feed.
        //  Place OUTSIDE the Dashboardview class, INSIDE the namespace.
        // ============================================================
        public class InsightCard
        {
            public string Icon { get; set; } = "";
            public string Title { get; set; } = "";
            public string Message { get; set; } = "";
            public string AccentColor { get; set; } = "#6B7C7A";
        }

        private void RefreshDashboard()
        {
            SetGreeting();
            ShowSummaryCards();
            ShowTopCategories();
            ShowNetTrend();
            ShowRecentActivity();
            GenerateInsights();
            ShowEmptyState();
        }

        private void SetGreeting()
        {
            int hour = DateTime.Now.Hour;

            string greeting;
            if (hour < 12) greeting = "Good morning";
            else if (hour < 17) greeting = "Good afternoon";
            else greeting = "Good evening";

            GreetingText.Text = greeting;

            // Subtitle shows the current month, e.g. "Here's your June at a glance"
            string month = DateTime.Now.ToString("MMMM", CultureInfo.CurrentCulture);
            DashboardDateText.Text = $"Here's your {month} at a glance";
        }

        //  1. ShowSummaryCards  —  REPLACE your existing one.
        //  Adds month-over-month deltas to the Income and Expense cards.
        // ============================================================
        private void ShowSummaryCards()
        {
            try
            {
                DateTime today = DateTime.Today;

                var thisMonthStart = new DateTime(today.Year, today.Month, 1);
                string mStart = thisMonthStart.ToString("yyyy-MM-dd");
                string mEnd = thisMonthStart.AddMonths(1).ToString("yyyy-MM-dd");

                var lastMonthStart = thisMonthStart.AddMonths(-1);
                string lStart = lastMonthStart.ToString("yyyy-MM-dd");
                string lEnd = thisMonthStart.ToString("yyyy-MM-dd");   // up to this month

                string yearStart = new DateTime(today.Year, 1, 1).ToString("yyyy-MM-dd");
                string yearEnd = new DateTime(today.Year + 1, 1, 1).ToString("yyyy-MM-dd");

                decimal mIncome = 0, mExpense = 0;
                decimal lIncome = 0, lExpense = 0;
                decimal yIncome = 0, yExpense = 0;

                // Local helper to pull income/expense for a window.
                void Pull(SqliteConnection conn, string s, string e, out decimal inc, out decimal exp)
                {
                    inc = 0; exp = 0;
                    using var cmd = conn.CreateCommand();
                    cmd.CommandText = @"SELECT Type, SUM(Amount) FROM Transactions
                                WHERE Date >= @s AND Date < @e GROUP BY Type";
                    cmd.Parameters.AddWithValue("@s", s);
                    cmd.Parameters.AddWithValue("@e", e);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        string t = r.GetString(0);
                        decimal v = Convert.ToDecimal(r.GetDouble(1));
                        if (t == "Income") inc = v; else exp = v;
                    }
                }

                using (var conn = DatabaseHelper.CreateConnection())
                {
                    Pull(conn, mStart, mEnd, out mIncome, out mExpense);
                    Pull(conn, lStart, lEnd, out lIncome, out lExpense);
                    Pull(conn, yearStart, yearEnd, out yIncome, out yExpense);
                }

                var ci = CultureInfo.CurrentCulture;

                // ---- Income card + delta ----
                IncomeValue.Text = Math.Round(mIncome, 2).ToString("C2", ci);
                IncomeDelta.Text = BuildDelta(mIncome, lIncome, higherIsGood: true);

                // ---- Expense card + delta (for spending, lower is good) ----
                ExpenseValue.Text = Math.Round(mExpense, 2).ToString("C2", ci);
                ExpenseDelta.Text = BuildDelta(mExpense, lExpense, higherIsGood: false);

                // ---- Net this month ----
                decimal mNet = mIncome - mExpense;
                NetValue.Text = (mNet >= 0 ? "+" : "") + Math.Round(mNet, 2).ToString("C2", ci);
                NetHint.Text = mNet >= 0 ? "You're saving this month" : "Spending exceeds income";

                // ---- Net this year ----
                decimal yNet = yIncome - yExpense;
                YearNetValue.Text = (yNet >= 0 ? "+" : "") + Math.Round(yNet, 2).ToString("C2", ci);
                YearNetHint.Text = $"Jan\u2013{today:MMM} {today.Year}";
            }
            catch (SqliteException ex)
            {
                MessageBox.Show($"Database error: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unexpected error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>
        /// Builds a "↑12% vs last month" delta string. Returns plain text;
        /// the card's TextBlock color stays neutral slate (kept simple).
        /// </summary>
        private string BuildDelta(decimal current, decimal previous, bool higherIsGood)
        {
            if (previous <= 0)
                return current > 0 ? "new this month" : "";

            decimal pct = (current - previous) / previous * 100;
            if (Math.Abs(pct) < 1) return "about the same as last month";

            string arrow = pct > 0 ? "\u2191" : "\u2193";   // up / down arrow
            return $"{arrow}{Math.Abs(Math.Round(pct, 0)):0}% vs last month";
        }


        // ============================================================
        //  2. ShowTopCategories  —  top 3 spending categories this month.
        // ============================================================
        private void ShowTopCategories()
        {
            try
            {
                TopCategoriesList.Children.Clear();

                DateTime today = DateTime.Today;
                var start = new DateTime(today.Year, today.Month, 1);
                string s = start.ToString("yyyy-MM-dd");
                string e = start.AddMonths(1).ToString("yyyy-MM-dd");

                var names = new List<string>();
                var totals = new List<decimal>();
                decimal grand = 0;

                using (var conn = DatabaseHelper.CreateConnection())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                SELECT c.Name, SUM(t.Amount) AS Total
                FROM Transactions t
                JOIN Categories c ON c.CategoryID = t.CategoryID
                WHERE t.Type = 'Expense' AND t.Date >= @s AND t.Date < @e
                GROUP BY c.Name
                ORDER BY Total DESC
                LIMIT 3";
                    cmd.Parameters.AddWithValue("@s", s);
                    cmd.Parameters.AddWithValue("@e", e);
                    using var r = cmd.ExecuteReader();
                    while (r.Read())
                    {
                        names.Add(r.GetString(0));
                        totals.Add(Convert.ToDecimal(r.GetDouble(1)));
                    }
                }

                // grand = sum of all expenses this month (for the % share)
                using (var conn = DatabaseHelper.CreateConnection())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"SELECT COALESCE(SUM(Amount),0) FROM Transactions
                                WHERE Type='Expense' AND Date >= @s AND Date < @e";
                    cmd.Parameters.AddWithValue("@s", s);
                    cmd.Parameters.AddWithValue("@e", e);
                    grand = Convert.ToDecimal(cmd.ExecuteScalar());
                }

                var ci = CultureInfo.CurrentCulture;
                string[] palette = { "#F2766B", "#FFA726", "#42A5F5" };

                if (names.Count == 0)
                {
                    TopCategoriesList.Children.Add(new TextBlock
                    {
                        Text = "No spending yet this month.",
                        FontSize = 13,
                        Foreground = (Brush)new BrushConverter().ConvertFromString("#6B7C7A"),
                        Margin = new Thickness(0, 6, 0, 0)
                    });
                    return;
                }

                for (int i = 0; i < names.Count; i++)
                {
                    decimal pct = grand > 0 ? totals[i] / grand * 100 : 0;
                    TopCategoriesList.Children.Add(
                        BuildTopCategoryRow(names[i],
                                            Math.Round(totals[i], 2).ToString("C2", ci),
                                            pct, palette[i % palette.Length]));
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't load top categories: {ex.Message}", "Error",
                                MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private UIElement BuildTopCategoryRow(string name, string amountText, decimal pct, string colorHex)
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(colorHex);
            var ink = (Brush)new BrushConverter().ConvertFromString("#15302E");
            var slate = (Brush)new BrushConverter().ConvertFromString("#6B7C7A");
            var track = (Brush)new BrushConverter().ConvertFromString("#EFF3F0");

            var outer = new StackPanel { Margin = new Thickness(0, 0, 0, 14) };

            var top = new Grid();
            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(new Border
            {
                Width = 10,
                Height = 10,
                CornerRadius = new CornerRadius(5),
                Background = brush,
                VerticalAlignment = VerticalAlignment.Center
            });
            left.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 13.5,
                FontWeight = FontWeights.Medium,
                Foreground = ink,
                Margin = new Thickness(10, 0, 0, 0)
            });
            top.Children.Add(left);

            top.Children.Add(new TextBlock
            {
                Text = amountText,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = ink,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            outer.Children.Add(top);

            // thin progress bar
            var trackBorder = new Border
            {
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = track,
                Margin = new Thickness(0, 7, 0, 0)
            };
            var bar = new Grid();
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)pct, GridUnitType.Star) });
            bar.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength((double)(100 - pct), GridUnitType.Star) });
            var fill = new Border
            {
                Height = 6,
                CornerRadius = new CornerRadius(3),
                Background = brush,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            Grid.SetColumn(fill, 0);
            bar.Children.Add(fill);
            trackBorder.Child = bar;
            outer.Children.Add(trackBorder);

            return outer;
        }


        // ============================================================
        //  3. ShowNetTrend  —  6-month net sparkline (LiveCharts line).
        // ============================================================
        private void ShowNetTrend()
        {
            try
            {
                DateTime today = DateTime.Today;
                var thisStart = new DateTime(today.Year, today.Month, 1);

                var netValues = new double[6];
                var labels = new string[6];

                using var conn = DatabaseHelper.CreateConnection();

                // Walk back 5 months -> current = 6 points, oldest first.
                for (int i = 0; i < 6; i++)
                {
                    var mStart = thisStart.AddMonths(-(5 - i));
                    string s = mStart.ToString("yyyy-MM-dd");
                    string e = mStart.AddMonths(1).ToString("yyyy-MM-dd");

                    decimal inc = 0, exp = 0;
                    using (var cmd = conn.CreateCommand())
                    {
                        cmd.CommandText = @"SELECT Type, SUM(Amount) FROM Transactions
                                    WHERE Date >= @s AND Date < @e GROUP BY Type";
                        cmd.Parameters.AddWithValue("@s", s);
                        cmd.Parameters.AddWithValue("@e", e);
                        using var r = cmd.ExecuteReader();
                        while (r.Read())
                        {
                            string t = r.GetString(0);
                            decimal v = Convert.ToDecimal(r.GetDouble(1));
                            if (t == "Income") inc = v; else exp = v;
                        }
                    }
                    netValues[i] = (double)Math.Round(inc - exp, 2);
                    labels[i] = mStart.ToString("MMM", CultureInfo.CurrentCulture);
                }

                TrendChart.Series = new ISeries[]
                {
            new LineSeries<double>
            {
                Values = netValues,
                Stroke = new SolidColorPaint(new SKColor(0x0F, 0x4C, 0x4A), 2.5f),  // forest
                Fill = new SolidColorPaint(new SKColor(0x2D, 0xD4, 0xA7, 30)),      // faint mint fill
                GeometryStroke = new SolidColorPaint(new SKColor(0x0F, 0x4C, 0x4A), 2.5f),
                GeometryFill = new SolidColorPaint(new SKColor(0xFF, 0xFF, 0xFF)),
                GeometrySize = 7,
                LineSmoothness = 0.5
            }
                };

                TrendChart.XAxes = new[]
                {
            new Axis
            {
                Labels = labels,
                LabelsPaint = new SolidColorPaint(new SKColor(0x6B, 0x7C, 0x7A)),
                TextSize = 11
            }
        };

                TrendChart.YAxes = new[]
                {
            new Axis
            {
                LabelsPaint = new SolidColorPaint(new SKColor(0x6B, 0x7C, 0x7A)),
                TextSize = 10
            }
        };
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't load trend: {ex.Message}", "Error",
                                MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }


        /// <summary>
        /// Runs each insight rule, collects the cards they produce (rules return
        /// null when they have nothing to say), and binds them to the feed.
        /// </summary>
        private void GenerateInsights()
        {
            try
            {
                var cards = new ObservableCollection<InsightCard>();

                // Each rule returns an InsightCard or null. Add only the non-null ones.
                AddIfNotNull(cards, CheckSubscriptionTotal());
                AddIfNotNull(cards, ProjectMonthEndNet());
                AddIfNotNull(cards, CheckSavingsRateShift());
                AddIfNotNull(cards, CheckCategoryAnomaly());
                AddIfNotNull(cards, CheckUpcomingRecurring());

                // Empty-feed fallback so the panel never looks broken.
                if (cards.Count == 0)
                {
                    cards.Add(new InsightCard
                    {
                        Icon = "\U0001F4A1",  // light bulb
                        Title = "Add more transactions",
                        Message = "Insights appear once there's enough history to spot patterns.",
                        AccentColor = "#6B7C7A"
                    });
                }

                InsightList.ItemsSource = cards;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't build insights: {ex.Message}", "Error",
                                MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void AddIfNotNull(ObservableCollection<InsightCard> list, InsightCard card)
        {
            if (card != null) list.Add(card);
        }

        // ============================================================
        //  RULE 1 — Subscription total (simplest; works with any data)
        //  Sums the "Subscriptions" category this month.
        // ============================================================
        private InsightCard CheckSubscriptionTotal()
        {
            DateTime today = DateTime.Today;
            string start = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
            string end = new DateTime(today.Year, today.Month, 1).AddMonths(1).ToString("yyyy-MM-dd");

            decimal total = 0;
            int count = 0;

            using (var conn = DatabaseHelper.CreateConnection())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
            SELECT COUNT(*), COALESCE(SUM(t.Amount), 0)
            FROM Transactions t
            JOIN Categories c ON c.CategoryID = t.CategoryID
            WHERE c.Name = 'Subscriptions'
              AND t.Type = 'Expense'
              AND t.Date >= @start AND t.Date < @end";
                cmd.Parameters.AddWithValue("@start", start);
                cmd.Parameters.AddWithValue("@end", end);

                using var reader = cmd.ExecuteReader();
                if (reader.Read())
                {
                    count = reader.GetInt32(0);
                    total = Convert.ToDecimal(reader.GetDouble(1));
                }
            }

            if (count == 0) return null;   // nothing to report

            var ci = CultureInfo.CurrentCulture;
            return new InsightCard
            {
                Icon = "\U0001F501",  // repeat arrows
                Title = "Subscriptions this month",
                Message = $"{count} subscription{(count == 1 ? "" : "s")} totaling {Math.Round(total, 2).ToString("C2", ci)}.",
                AccentColor = "#7E57C2"
            };
        }

        // ============================================================
        //  RULE 2 — Project month-end net
        //  Extrapolates this month's net to the end of the month based on
        //  how many days have elapsed.
        // ============================================================
        private InsightCard ProjectMonthEndNet()
        {
            DateTime today = DateTime.Today;
            int daysElapsed = today.Day;
            int daysInMonth = DateTime.DaysInMonth(today.Year, today.Month);

            // Need a few days of data for a meaningful projection.
            if (daysElapsed < 5) return null;

            string start = new DateTime(today.Year, today.Month, 1).ToString("yyyy-MM-dd");
            string end = new DateTime(today.Year, today.Month, 1).AddMonths(1).ToString("yyyy-MM-dd");

            decimal income = 0, expense = 0;
            using (var conn = DatabaseHelper.CreateConnection())
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
            SELECT Type, SUM(Amount)
            FROM Transactions
            WHERE Date >= @start AND Date < @end
            GROUP BY Type";
                cmd.Parameters.AddWithValue("@start", start);
                cmd.Parameters.AddWithValue("@end", end);

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    string type = reader.GetString(0);
                    decimal sum = Convert.ToDecimal(reader.GetDouble(1));
                    if (type == "Income") income = sum;
                    else expense = sum;
                }
            }

            if (income == 0 && expense == 0) return null;

            decimal netSoFar = income - expense;
            // Simple linear projection: scale the running net to the full month.
            decimal projected = netSoFar / daysElapsed * daysInMonth;

            var ci = CultureInfo.CurrentCulture;
            bool positive = projected >= 0;
            return new InsightCard
            {
                Icon = positive ? "\U0001F4C8" : "\U0001F4C9",  // chart up / down
                Title = "Projected month-end",
                Message = $"At this pace you'll end {today:MMMM} around " +
                          $"{(positive ? "+" : "")}{Math.Round(projected, 0).ToString("C0", ci)}.",
                AccentColor = positive ? "#2DD4A7" : "#F2766B"
            };
        }

        // ============================================================
        //  RULE 3 — Savings rate shift
        //  Compares this month's savings rate to the average of the prior 3 months.
        // ============================================================
        private InsightCard CheckSavingsRateShift()
        {
            DateTime today = DateTime.Today;

            decimal ThisMonthRate(SqliteConnection conn, DateTime monthStart)
            {
                string s = monthStart.ToString("yyyy-MM-dd");
                string e = monthStart.AddMonths(1).ToString("yyyy-MM-dd");
                decimal inc = 0, exp = 0;
                using var cmd = conn.CreateCommand();
                cmd.CommandText = @"SELECT Type, SUM(Amount) FROM Transactions
                            WHERE Date >= @s AND Date < @e GROUP BY Type";
                cmd.Parameters.AddWithValue("@s", s);
                cmd.Parameters.AddWithValue("@e", e);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                {
                    string t = r.GetString(0);
                    decimal v = Convert.ToDecimal(r.GetDouble(1));
                    if (t == "Income") inc = v; else exp = v;
                }
                return inc > 0 ? (inc - exp) / inc * 100 : 0;
            }

            using var conn = DatabaseHelper.CreateConnection();

            var thisStart = new DateTime(today.Year, today.Month, 1);
            decimal thisRate = ThisMonthRate(conn, thisStart);

            // Average of the 3 prior months.
            decimal sum = 0; int months = 0;
            for (int i = 1; i <= 3; i++)
            {
                decimal r = ThisMonthRate(conn, thisStart.AddMonths(-i));
                if (r != 0) { sum += r; months++; }
            }

            if (months == 0) return null;            // not enough history
            decimal avg = sum / months;
            decimal diff = thisRate - avg;
            if (Math.Abs(diff) < 5) return null;      // change too small to mention

            bool up = diff > 0;
            return new InsightCard
            {
                Icon = up ? "\U0001F44D" : "\U000026A0",  // thumbs up / warning
                Title = up ? "Saving more than usual" : "Saving less than usual",
                Message = $"Your savings rate this month is {Math.Round(thisRate, 0):0}% " +
                          $"vs a {Math.Round(avg, 0):0}% recent average.",
                AccentColor = up ? "#2DD4A7" : "#F4B740"
            };
        }

        // ============================================================
        //  RULE 4 — Category anomaly
        //  Flags a category whose spend this month is well above its 3-month average.
        // ============================================================
        private InsightCard CheckCategoryAnomaly()
        {
            DateTime today = DateTime.Today;
            var thisStart = new DateTime(today.Year, today.Month, 1);
            string curStart = thisStart.ToString("yyyy-MM-dd");
            string curEnd = thisStart.AddMonths(1).ToString("yyyy-MM-dd");
            string histStart = thisStart.AddMonths(-3).ToString("yyyy-MM-dd");

            using var conn = DatabaseHelper.CreateConnection();

            // This month's spend per category.
            var current = new Dictionary<string, decimal>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
            SELECT c.Name, SUM(t.Amount)
            FROM Transactions t JOIN Categories c ON c.CategoryID = t.CategoryID
            WHERE t.Type = 'Expense' AND t.Date >= @s AND t.Date < @e
            GROUP BY c.Name";
                cmd.Parameters.AddWithValue("@s", curStart);
                cmd.Parameters.AddWithValue("@e", curEnd);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    current[r.GetString(0)] = Convert.ToDecimal(r.GetDouble(1));
            }

            // Prior 3 months' monthly average per category.
            var avg = new Dictionary<string, decimal>();
            using (var cmd = conn.CreateCommand())
            {
                cmd.CommandText = @"
            SELECT c.Name, SUM(t.Amount) / 3.0
            FROM Transactions t JOIN Categories c ON c.CategoryID = t.CategoryID
            WHERE t.Type = 'Expense' AND t.Date >= @hs AND t.Date < @cs
            GROUP BY c.Name";
                cmd.Parameters.AddWithValue("@hs", histStart);
                cmd.Parameters.AddWithValue("@cs", curStart);
                using var r = cmd.ExecuteReader();
                while (r.Read())
                    avg[r.GetString(0)] = Convert.ToDecimal(r.GetDouble(1));
            }

            // Find the biggest over-average category (needs a real baseline).
            string worstCat = null; decimal worstRatio = 0; decimal worstAmount = 0;
            foreach (var kv in current)
            {
                if (avg.TryGetValue(kv.Key, out decimal a) && a > 0)
                {
                    decimal ratio = kv.Value / a;
                    if (ratio > 1.5m && ratio > worstRatio)   // 50%+ over normal
                    {
                        worstRatio = ratio; worstCat = kv.Key; worstAmount = kv.Value;
                    }
                }
            }

            if (worstCat == null) return null;

            var ci = CultureInfo.CurrentCulture;
            int pctOver = (int)Math.Round((worstRatio - 1) * 100);
            return new InsightCard
            {
                Icon = "\U0001F50D",  // magnifier
                Title = $"{worstCat} is up",
                Message = $"You've spent {Math.Round(worstAmount, 2).ToString("C2", ci)} on {worstCat} " +
                          $"this month \u2014 about {pctOver}% above your recent average.",
                AccentColor = "#F2766B"
            };
        }

        // ============================================================
        //  RULE 5 — Upcoming recurring (lightweight heuristic)
        //  If a Subscriptions charge happened last month but not yet this month,
        //  it's likely due soon.
        // ============================================================
        private InsightCard CheckUpcomingRecurring()
        {
            DateTime today = DateTime.Today;
            var thisStart = new DateTime(today.Year, today.Month, 1);
            string curStart = thisStart.ToString("yyyy-MM-dd");
            string curEnd = thisStart.AddMonths(1).ToString("yyyy-MM-dd");
            string lastStart = thisStart.AddMonths(-1).ToString("yyyy-MM-dd");

            int lastMonthCount = 0, thisMonthCount = 0;

            using (var conn = DatabaseHelper.CreateConnection())
            {
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                SELECT COUNT(*) FROM Transactions t
                JOIN Categories c ON c.CategoryID = t.CategoryID
                WHERE c.Name = 'Subscriptions'
                  AND t.Date >= @ls AND t.Date < @cs";
                    cmd.Parameters.AddWithValue("@ls", lastStart);
                    cmd.Parameters.AddWithValue("@cs", curStart);
                    lastMonthCount = Convert.ToInt32(cmd.ExecuteScalar());
                }
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                SELECT COUNT(*) FROM Transactions t
                JOIN Categories c ON c.CategoryID = t.CategoryID
                WHERE c.Name = 'Subscriptions'
                  AND t.Date >= @cs AND t.Date < @ce";
                    cmd.Parameters.AddWithValue("@cs", curStart);
                    cmd.Parameters.AddWithValue("@ce", curEnd);
                    thisMonthCount = Convert.ToInt32(cmd.ExecuteScalar());
                }
            }

            // Had subscriptions last month, fewer so far this month -> likely due soon.
            if (lastMonthCount > 0 && thisMonthCount < lastMonthCount)
            {
                return new InsightCard
                {
                    Icon = "\U0001F4C5",  // calendar
                    Title = "Recurring charges ahead",
                    Message = "Some of last month's subscriptions haven't hit yet this month \u2014 expect them soon.",
                    AccentColor = "#42A5F5"
                };
            }

            return null;
        }






        /// <summary>
        /// Fills the "Recent activity" panel with the last 6 transactions.
        /// </summary>
        private void ShowRecentActivity()
        {
            try
            {
                RecentList.Children.Clear();

                var ci = CultureInfo.CurrentCulture;
                int shown = 0;

                using (var conn = DatabaseHelper.CreateConnection())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                SELECT t.Type, t.Amount, t.Date, t.Description, c.Name
                FROM Transactions t
                JOIN Categories c ON c.CategoryID = t.CategoryID
                ORDER BY t.Date DESC, t.TransactionID DESC
                LIMIT 6";

                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        string type = reader.GetString(0);
                        decimal amount = Convert.ToDecimal(reader.GetDouble(1));
                        string dbDate = reader.GetString(2);
                        string desc = reader.IsDBNull(3) ? "" : reader.GetString(3);
                        string cat = reader.GetString(4);

                        bool isIncome = type == "Income";
                        string dateText = DateTime.ParseExact(dbDate, "yyyy-MM-dd",
                                            CultureInfo.InvariantCulture).ToString("MMM d", ci);
                        string amountText = (isIncome ? "+" : "-") + Math.Round(amount, 2).ToString("C2", ci);

                        // Use description if present, otherwise the category name.
                        string label = string.IsNullOrWhiteSpace(desc) ? cat : desc;

                        RecentList.Children.Add(BuildRecentRow(label, cat, dateText, amountText, isIncome));
                        shown++;
                    }
                }

                if (shown == 0)
                {
                    RecentList.Children.Add(new TextBlock
                    {
                        Text = "No transactions yet.",
                        FontSize = 13,
                        Foreground = (Brush)new BrushConverter().ConvertFromString("#6B7C7A"),
                        Margin = new Thickness(8, 12, 8, 12)
                    });
                }
            }
            catch (SqliteException ex)
            {
                MessageBox.Show($"Database error: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unexpected error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Builds one recent-activity row: dot, label + category, date + amount.</summary>
        private UIElement BuildRecentRow(string label, string category, string dateText,
                                         string amountText, bool isIncome)
        {
            var ink = (Brush)new BrushConverter().ConvertFromString("#15302E");
            var slate = (Brush)new BrushConverter().ConvertFromString("#6B7C7A");
            var mint = (Brush)new BrushConverter().ConvertFromString("#2DD4A7");
            var coral = (Brush)new BrushConverter().ConvertFromString("#F2766B");
            var dotColor = isIncome ? mint : coral;

            var grid = new Grid { Margin = new Thickness(8, 9, 8, 9) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            // Dot
            var dot = new Border
            {
                Width = 9,
                Height = 9,
                CornerRadius = new CornerRadius(5),
                Background = dotColor,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 12, 0)
            };
            Grid.SetColumn(dot, 0);
            grid.Children.Add(dot);

            // Label + category
            var mid = new StackPanel();
            mid.Children.Add(new TextBlock
            {
                Text = label,
                FontSize = 13.5,
                FontWeight = FontWeights.Medium,
                Foreground = ink
            });
            mid.Children.Add(new TextBlock
            {
                Text = category,
                FontSize = 11.5,
                Foreground = slate,
                Margin = new Thickness(0, 1, 0, 0)
            });
            Grid.SetColumn(mid, 1);
            grid.Children.Add(mid);

            // Amount + date
            var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            right.Children.Add(new TextBlock
            {
                Text = amountText,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = isIncome ? mint : coral,
                HorizontalAlignment = HorizontalAlignment.Right
            });
            right.Children.Add(new TextBlock
            {
                Text = dateText,
                FontSize = 11.5,
                Foreground = slate,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 1, 0, 0)
            });
            Grid.SetColumn(right, 2);
            grid.Children.Add(right);

            return grid;
        }

        /// <summary>
        /// Shows the empty-state panel when there are no transactions at all,
        /// otherwise shows the normal dashboard content.
        /// </summary>
        private void ShowEmptyState()
        {
            try
            {
                int count;
                using (var conn = DatabaseHelper.CreateConnection())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = "SELECT COUNT(*) FROM Transactions";
                    count = Convert.ToInt32(cmd.ExecuteScalar());
                }

                bool hasData = count > 0;
                DashboardContent.Visibility = hasData ? Visibility.Visible : Visibility.Collapsed;
                EmptyState.Visibility = hasData ? Visibility.Collapsed : Visibility.Visible;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unexpected error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }



    }
}
