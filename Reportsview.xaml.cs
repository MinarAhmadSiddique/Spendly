using Microsoft.Data.Sqlite;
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
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using Microsoft.Win32;   // for SaveFileDialog
using System.IO;         // for File.WriteAllText
using System.Text;       // for StringBuilder


namespace Spendly
{
    /// <summary>
    /// Interaction logic for Reportsview.xaml
    /// </summary>
    public partial class Reportsview : UserControl
    {
        public Reportsview()
        {
            InitializeComponent();
            PopulateYearDropdown();
            this.IsVisibleChanged += (s, e) => { if (IsVisible && Application.Current?.MainWindow != null) ShowYearlyReport(); };
        }

        private void PopulateYearDropdown()
        {
            try
            {
                YearSelector.Items.Clear();

                var years = new List<int>();
                using (var conn = DatabaseHelper.CreateConnection())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                SELECT DISTINCT substr(Date, 1, 4) AS Yr
                FROM Transactions
                ORDER BY Yr DESC";
                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        if (int.TryParse(reader.GetString(0), out int y))
                            years.Add(y);
                    }
                }

                if (years.Count == 0)
                    years.Add(DateTime.Today.Year);

                foreach (int y in years)
                    YearSelector.Items.Add(new ComboBoxItem { Content = y.ToString() });

                YearSelector.SelectedIndex = 0;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't load years: {ex.Message}", "Error",
                                MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private void ShowYearlyReport()
        {
            try
            {
                // ---- 1. Selected year ----
                if (YearSelector.SelectedItem is not ComboBoxItem item) return;
                if (!int.TryParse(item.Content?.ToString(), out int year)) return;

                // ---- 2. Monthly income/expense sums in one query ----
                var monthIncome = new decimal[13];   // index 1..12
                var monthExpense = new decimal[13];

                using (var conn = DatabaseHelper.CreateConnection())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                SELECT CAST(strftime('%m', Date) AS INTEGER) AS Mon,
                       Type,
                       SUM(Amount) AS Total
                FROM Transactions
                WHERE strftime('%Y', Date) = @year
                GROUP BY Mon, Type";
                    cmd.Parameters.AddWithValue("@year", year.ToString());

                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        int mon = reader.GetInt32(0);
                        string type = reader.GetString(1);
                        decimal total = Convert.ToDecimal(reader.GetDouble(2));

                        if (mon >= 1 && mon <= 12)
                        {
                            if (type == "Income") monthIncome[mon] = total;
                            else monthExpense[mon] = total;
                        }
                    }
                }

                // ---- 3. Build 12 display rows + yearly totals ----
                var rows = new ObservableCollection<MonthRow>();
                decimal yearIncome = 0, yearExpense = 0;
                var ci = CultureInfo.CurrentCulture;

                for (int m = 1; m <= 12; m++)
                {
                    decimal inc = monthIncome[m];
                    decimal exp = monthExpense[m];
                    decimal net = inc - exp;

                    yearIncome += inc;
                    yearExpense += exp;

                    string rateText = inc > 0
                        ? Math.Round(net / inc * 100, 0).ToString("0") + "%"
                        : "\u2014";  // em dash

                    rows.Add(new MonthRow
                    {
                        MonthName = new DateTime(year, m, 1).ToString("MMMM", ci),
                        Income = Math.Round(inc, 2).ToString("C2", ci),
                        Expense = Math.Round(exp, 2).ToString("C2", ci),
                        Net = (net >= 0 ? "+" : "") + Math.Round(net, 2).ToString("C2", ci),
                        SavingsRate = rateText
                    });
                }

                MonthlyRows.ItemsSource = rows;

                // ---- 4. Year summary band ----
                decimal yearNet = yearIncome - yearExpense;
                YearIncome.Text = Math.Round(yearIncome, 2).ToString("C2", ci);
                YearExpense.Text = Math.Round(yearExpense, 2).ToString("C2", ci);
                YearNet.Text = (yearNet >= 0 ? "+" : "") + Math.Round(yearNet, 2).ToString("C2", ci);
                YearRate.Text = yearIncome > 0
                    ? Math.Round(yearNet / yearIncome * 100, 0).ToString("0") + "%"
                    : "\u2014";

                // ---- 4b. Total row at the bottom of the table (same values as summary band) ----
                TotalIncome.Text = Math.Round(yearIncome, 2).ToString("C2", ci);
                TotalExpense.Text = Math.Round(yearExpense, 2).ToString("C2", ci);
                TotalNet.Text = (yearNet >= 0 ? "+" : "") + Math.Round(yearNet, 2).ToString("C2", ci);
                TotalRate.Text = yearIncome > 0
                    ? Math.Round(yearNet / yearIncome * 100, 0).ToString("0") + "%"
                    : "\u2014";

                // ---- 5. Feed the chart (mint income / coral spending) ----
                var incomeValues = new double[12];
                var expenseValues = new double[12];
                for (int m = 1; m <= 12; m++)
                {
                    incomeValues[m - 1] = (double)monthIncome[m];
                    expenseValues[m - 1] = (double)monthExpense[m];
                }

                MonthlyChart.Series = new ISeries[]
                {
            new ColumnSeries<double>
            {
                Name = "Income",
                Values = incomeValues,
                Fill = new SolidColorPaint(new SKColor(0x2D, 0xD4, 0xA7))   // mint
            },
            new ColumnSeries<double>
            {
                Name = "Spending",
                Values = expenseValues,
                Fill = new SolidColorPaint(new SKColor(0xF2, 0x76, 0x6B))   // coral
            }
                };

                MonthlyChart.XAxes = new[]
                {
            new Axis
            {
                Labels = new[] { "Jan","Feb","Mar","Apr","May","Jun",
                                 "Jul","Aug","Sep","Oct","Nov","Dec" },
                LabelsPaint = new SolidColorPaint(new SKColor(0x6B, 0x7C, 0x7A)),
                TextSize = 11
            }
        };

                MonthlyChart.YAxes = new[]
                {
            new Axis
            {
                LabelsPaint = new SolidColorPaint(new SKColor(0x6B, 0x7C, 0x7A)),
                TextSize = 11
            }
        };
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

        private void YearSelector_Changed(object sender, SelectionChangedEventArgs e)
        {
            if (MonthlyRows == null) return;
            ShowYearlyReport();
        }


        // ============================================================
        //  MonthRow — OUTSIDE the Reportsview class, INSIDE the namespace.
        // ============================================================
        public class MonthRow
        {
            public string MonthName { get; set; } = "";
            public string Income { get; set; } = "";
            public string Expense { get; set; } = "";
            public string Net { get; set; } = "";
            public string SavingsRate { get; set; } = "";
        }


        private void ExportReport(object sender, RoutedEventArgs e)
        {
            try
            {
                // ---- 1. Which year? ----
                if (YearSelector.SelectedItem is not ComboBoxItem item) return;
                if (!int.TryParse(item.Content?.ToString(), out int year)) return;

                // ---- 2. Ask the user where to save ----
                var dialog = new SaveFileDialog
                {
                    Title = "Export report",
                    FileName = $"Spendly-Report-{year}.csv",
                    Filter = "CSV file (*.csv)|*.csv",
                    DefaultExt = ".csv"
                };

                if (dialog.ShowDialog() != true)
                    return;   // user cancelled

                // ---- 3. Pull the monthly sums (same query as the report) ----
                var monthIncome = new decimal[13];
                var monthExpense = new decimal[13];

                using (var conn = DatabaseHelper.CreateConnection())
                using (var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"
                SELECT CAST(strftime('%m', Date) AS INTEGER) AS Mon,
                       Type,
                       SUM(Amount) AS Total
                FROM Transactions
                WHERE strftime('%Y', Date) = @year
                GROUP BY Mon, Type";
                    cmd.Parameters.AddWithValue("@year", year.ToString());

                    using var reader = cmd.ExecuteReader();
                    while (reader.Read())
                    {
                        int mon = reader.GetInt32(0);
                        string type = reader.GetString(1);
                        decimal total = Convert.ToDecimal(reader.GetDouble(2));

                        if (mon >= 1 && mon <= 12)
                        {
                            if (type == "Income") monthIncome[mon] = total;
                            else monthExpense[mon] = total;
                        }
                    }
                }

                // ---- 4. Build the CSV text ----
                var ci = CultureInfo.InvariantCulture;   // invariant so numbers are clean (12345.67)
                var sb = new StringBuilder();
                sb.AppendLine($"Spendly Report,{year}");
                sb.AppendLine("Month,Income,Spent,Net,Savings Rate");

                decimal yearIncome = 0, yearExpense = 0;

                for (int m = 1; m <= 12; m++)
                {
                    decimal inc = monthIncome[m];
                    decimal exp = monthExpense[m];
                    decimal net = inc - exp;
                    yearIncome += inc;
                    yearExpense += exp;

                    string rate = inc > 0
                        ? Math.Round(net / inc * 100, 0).ToString("0", ci) + "%"
                        : "";

                    string monthName = new DateTime(year, m, 1).ToString("MMMM", ci);

                    sb.AppendLine($"{monthName}," +
                                  $"{Math.Round(inc, 2).ToString(ci)}," +
                                  $"{Math.Round(exp, 2).ToString(ci)}," +
                                  $"{Math.Round(net, 2).ToString(ci)}," +
                                  $"{rate}");
                }

                // Total row
                decimal yearNet = yearIncome - yearExpense;
                string yearRate = yearIncome > 0
                    ? Math.Round(yearNet / yearIncome * 100, 0).ToString("0", ci) + "%"
                    : "";
                sb.AppendLine($"Total," +
                              $"{Math.Round(yearIncome, 2).ToString(ci)}," +
                              $"{Math.Round(yearExpense, 2).ToString(ci)}," +
                              $"{Math.Round(yearNet, 2).ToString(ci)}," +
                              $"{yearRate}");

                // ---- 5. Write the file ----
                File.WriteAllText(dialog.FileName, sb.ToString(), Encoding.UTF8);

                MessageBox.Show($"Report saved to:\n{dialog.FileName}",
                    "Export complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (SqliteException ex)
            {
                MessageBox.Show($"Database error: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't export: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }


    }
}
