using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using Microsoft.Data.Sqlite;
using SkiaSharp;
using System;
using System.Collections.Generic;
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
    /// Interaction logic for Categoriesview.xaml
    /// </summary>
    public partial class Categoriesview : UserControl
    {
        public Categoriesview()
        {
            InitializeComponent();
            this.IsVisibleChanged += (s, e) => { if (IsVisible && Application.Current?.MainWindow != null) ShowCategoryPieChart(); };
        }

        // A fixed palette so each category gets a stable color (donut slice = list bar).
        private static readonly string[] SlicePalette = new[]
        {
    "#F2766B", "#42A5F5", "#AB47BC", "#FFA726", "#66BB6A",
    "#26A69A", "#5C6BC0", "#EC407A", "#8D6E63", "#FFCA28",
    "#78909C", "#2DD4A7", "#FF7043", "#7E57C2", "#29B6F6"
};

        private void ShowCategoryPieChart()
        {
            try
            {
                // ---- 1. Read the two dropdowns ----
                string typeChoice = (TypeToggle.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "Spending";
                string type = typeChoice == "Income" ? "Income" : "Expense";

                string period = (PeriodSelector.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "This month";
                DateTime today = DateTime.Today;
                string startDate = null, endDate = null;

                if (period == "This month")
                {
                    var first = new DateTime(today.Year, today.Month, 1);
                    startDate = first.ToString("yyyy-MM-dd");
                    endDate = first.AddMonths(1).ToString("yyyy-MM-dd");
                }
                else if (period == "Last month")
                {
                    var first = new DateTime(today.Year, today.Month, 1).AddMonths(-1);
                    startDate = first.ToString("yyyy-MM-dd");
                    endDate = first.AddMonths(1).ToString("yyyy-MM-dd");
                }
                else if (period == "This year")
                {
                    var first = new DateTime(today.Year, 1, 1);
                    startDate = first.ToString("yyyy-MM-dd");
                    endDate = first.AddYears(1).ToString("yyyy-MM-dd");
                }
                // "All time" -> no date clause.

                // ---- 2. Query: total per category for that type + period ----
                var where = new List<string> { "t.Type = @type" };
                if (startDate != null)
                    where.Add("t.Date >= @startDate AND t.Date < @endDate");
                string whereSql = "WHERE " + string.Join(" AND ", where);

                var names = new List<string>();
                var totals = new List<decimal>();
                decimal grandTotal = 0;

                using (var conn = DatabaseHelper.CreateConnection())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = $@"
                SELECT c.Name, SUM(t.Amount) AS Total
                FROM Transactions t
                JOIN Categories c ON c.CategoryID = t.CategoryID
                {whereSql}
                GROUP BY c.Name
                ORDER BY Total DESC";
                    cmd.Parameters.AddWithValue("@type", type);
                    if (startDate != null)
                    {
                        cmd.Parameters.AddWithValue("@startDate", startDate);
                        cmd.Parameters.AddWithValue("@endDate", endDate);
                    }

                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        string name = reader.GetString(0);
                        decimal total = Convert.ToDecimal(reader.GetDouble(1));
                        names.Add(name);
                        totals.Add(total);
                        grandTotal += total;
                    }
                }

                var ci = CultureInfo.CurrentCulture;

                // ---- 3. Center total ----
                PieCenterTotal.Text = Math.Round(grandTotal, 2).ToString("C2", ci);

                // ---- 4. Donut slices ----
                var slices = new List<ISeries>();
                for (int i = 0; i < names.Count; i++)
                {
                    var color = SKColor.Parse(SlicePalette[i % SlicePalette.Length]);
                    slices.Add(new PieSeries<double>
                    {
                        Name = names[i],
                        Values = new double[] { (double)totals[i] },
                        Fill = new SolidColorPaint(color),
                        InnerRadius = 60   // makes it a donut, not a full pie
                    });
                }
                CategoryPie.Series = slices;

                // ---- 5. Ranked breakdown list ----
                CategoryBreakdownList.Children.Clear();
                for (int i = 0; i < names.Count; i++)
                {
                    decimal pct = grandTotal > 0 ? totals[i] / grandTotal * 100 : 0;
                    string colorHex = SlicePalette[i % SlicePalette.Length];

                    CategoryBreakdownList.Children.Add(
                        BuildBreakdownRow(names[i],
                                          Math.Round(totals[i], 2).ToString("C2", ci),
                                          pct,
                                          colorHex));
                }

                // Empty state
                if (names.Count == 0)
                {
                    var empty = new TextBlock
                    {
                        Text = "No " + (type == "Income" ? "income" : "spending") + " in this period.",
                        FontSize = 13,
                        Foreground = (Brush)new BrushConverter().ConvertFromString("#6B7C7A"),
                        Margin = new Thickness(0, 20, 0, 0)
                    };
                    CategoryBreakdownList.Children.Add(empty);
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

        /// <summary>Builds one breakdown row: colored dot, name, amount, %, and a progress bar.</summary>
        private UIElement BuildBreakdownRow(string name, string amountText, decimal pct, string colorHex)
        {
            var brush = (Brush)new BrushConverter().ConvertFromString(colorHex);
            var slate = (Brush)new BrushConverter().ConvertFromString("#6B7C7A");
            var ink = (Brush)new BrushConverter().ConvertFromString("#15302E");
            var track = (Brush)new BrushConverter().ConvertFromString("#EFF3F0");

            var outer = new Grid { Margin = new Thickness(0, 0, 0, 18) };
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            outer.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            // Top row: dot + name (left), amount + % (right)
            var top = new Grid();

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            left.Children.Add(new Border
            {
                Width = 11,
                Height = 11,
                CornerRadius = new CornerRadius(6),
                Background = brush,
                VerticalAlignment = VerticalAlignment.Center
            });
            left.Children.Add(new TextBlock
            {
                Text = name,
                FontSize = 14,
                FontWeight = FontWeights.Medium,
                Foreground = ink,
                Margin = new Thickness(11, 0, 0, 0)
            });
            top.Children.Add(left);

            var right = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right
            };
            right.Children.Add(new TextBlock
            {
                Text = amountText,
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = ink,
                VerticalAlignment = VerticalAlignment.Center
            });
            right.Children.Add(new TextBlock
            {
                Text = Math.Round(pct, 0).ToString("0") + "%",
                FontSize = 12.5,
                Foreground = slate,
                Width = 42,
                TextAlignment = TextAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(10, 0, 0, 0)
            });
            top.Children.Add(right);
            Grid.SetRow(top, 0);
            outer.Children.Add(top);

            // Bottom row: progress bar track + fill
            var trackBorder = new Border
            {
                Height = 7,
                CornerRadius = new CornerRadius(4),
                Background = track,
                Margin = new Thickness(0, 9, 0, 0)
            };
            var fill = new Border
            {
                Height = 7,
                CornerRadius = new CornerRadius(4),
                Background = brush,
                HorizontalAlignment = HorizontalAlignment.Left
            };
            // Width set as a fraction via a Grid so it scales with the panel.
            var barGrid = new Grid();
            var fillCol = new ColumnDefinition { Width = new GridLength((double)pct, GridUnitType.Star) };
            var restCol = new ColumnDefinition { Width = new GridLength((double)(100 - pct), GridUnitType.Star) };
            barGrid.ColumnDefinitions.Add(fillCol);
            barGrid.ColumnDefinitions.Add(restCol);
            Grid.SetColumn(fill, 0);
            barGrid.Children.Add(fill);
            trackBorder.Child = barGrid;

            Grid.SetRow(trackBorder, 1);
            outer.Children.Add(trackBorder);

            return outer;
        }

        private void SelectPeriod(object sender, SelectionChangedEventArgs e)
        {
            if (CategoryBreakdownList == null) return;   // guard: fires during XAML load
            ShowCategoryPieChart();
        }
    }
}
