using CsvHelper;
using CsvHelper.Configuration;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Data;
using System.Globalization;
using System.IO;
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
    /// Interaction logic for Tipsview.xaml
    /// </summary>
    public partial class Tipsview : UserControl
    {
        public Tipsview()
        {
            InitializeComponent();
        }

        // Holds the parsed CSV in memory between "choose file" and "import".
        private List<string[]> _csvRows;   // all data rows (not including header)
        private string[] _csvHeaders;      // column header names

        /// <summary>
        /// Step 1: user picks a CSV. Parse it, show a preview, and fill the
        /// column-mapping dropdowns with the file's headers.
        /// </summary>
        private void ChooseCsvFile(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "Choose a bank CSV",
                Filter = "CSV files (*.csv)|*.csv|All files (*.*)|*.*"
            };
            if (dialog.ShowDialog() != true) return;

            try
            {
                _csvHeaders = null;
                _csvRows = new List<string[]>();

                using (var reader = new StreamReader(dialog.FileName))
                using (var csv = new CsvReader(reader, new CsvConfiguration(CultureInfo.InvariantCulture)
                {
                    HasHeaderRecord = true,
                    MissingFieldFound = null,   // tolerate ragged rows
                    BadDataFound = null
                }))
                {
                    csv.Read();
                    csv.ReadHeader();
                    _csvHeaders = csv.HeaderRecord;

                    while (csv.Read())
                    {
                        var row = new string[_csvHeaders.Length];
                        for (int i = 0; i < _csvHeaders.Length; i++)
                            row[i] = csv.GetField(i) ?? "";
                        _csvRows.Add(row);
                    }
                }

                if (_csvHeaders == null || _csvHeaders.Length == 0)
                {
                    MessageBox.Show("That file doesn't look like a CSV with column headers.",
                        "Can't read file", MessageBoxButton.OK, MessageBoxImage.Warning);
                    return;
                }

                ChosenFileText.Text = $"{System.IO.Path.GetFileName(dialog.FileName)}  ({_csvRows.Count} rows)";

                // Fill the three mapping dropdowns with the header names.
                foreach (var combo in new[] { DateColumn, DescColumn, AmountColumn })
                {
                    combo.Items.Clear();
                    foreach (var h in _csvHeaders)
                        combo.Items.Add(new ComboBoxItem { Content = h });
                }

                // Best-guess defaults by header name.
                GuessColumn(DateColumn, new[] { "date", "posted", "transaction date" });
                GuessColumn(DescColumn, new[] { "description", "name", "memo", "payee", "details" });
                GuessColumn(AmountColumn, new[] { "amount", "debit", "value" });

                // Build the preview grid (first 5 rows) via a DataTable.
                var dt = new DataTable();
                foreach (var h in _csvHeaders) dt.Columns.Add(h);
                foreach (var row in _csvRows.Take(5))
                    dt.Rows.Add(row);
                PreviewGrid.ItemsSource = dt.DefaultView;

                MappingPanel.Visibility = Visibility.Visible;
                ImportStatus.Text = "";
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Couldn't read the file: {ex.Message}", "Error",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        /// <summary>Selects the first dropdown item whose header contains any keyword.</summary>
        private void GuessColumn(ComboBox combo, string[] keywords)
        {
            for (int i = 0; i < combo.Items.Count; i++)
            {
                string text = ((ComboBoxItem)combo.Items[i]).Content?.ToString()?.ToLowerInvariant() ?? "";
                if (keywords.Any(k => text.Contains(k)))
                {
                    combo.SelectedIndex = i;
                    return;
                }
            }
            if (combo.Items.Count > 0) combo.SelectedIndex = 0;
        }

        /// <summary>
        /// Step 2: read the mapping, parse each row, skip duplicates, and insert.
        /// Imported rows default to category "Other Expense"/"Other Income";
        /// income vs expense is decided from the amount sign convention.
        /// </summary>
        private void ImportTransactions(object sender, RoutedEventArgs e)
        {
            if (_csvRows == null || _csvRows.Count == 0)
            {
                MessageBox.Show("Choose a CSV file first.", "Nothing to import",
                    MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            // Resolve the chosen column indexes.
            int dateIdx = DateColumn.SelectedIndex;
            int descIdx = DescColumn.SelectedIndex;
            int amountIdx = AmountColumn.SelectedIndex;

            if (dateIdx < 0 || amountIdx < 0)
            {
                MessageBox.Show("Pick at least the Date and Amount columns.", "Missing mapping",
                    MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            string convention = (AmountConvention.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "";
            string dateFmt = DateFormatToPattern((DateFormat.SelectedItem as ComboBoxItem)?.Content?.ToString());

            int imported = 0, skipped = 0, failed = 0;

            try
            {
                using var conn = DatabaseHelper.CreateConnection();

                // Look up the two default category IDs once.
                int otherExpenseId = GetCategoryId(conn, "Other Expense");
                int otherIncomeId = GetCategoryId(conn, "Other Income");

                using var txn = conn.BeginTransaction();

                foreach (var row in _csvRows)
                {
                    // --- Parse date ---
                    string rawDate = dateIdx < row.Length ? row[dateIdx].Trim() : "";
                    if (!DateTime.TryParseExact(rawDate, dateFmt, CultureInfo.InvariantCulture,
                                                DateTimeStyles.None, out DateTime date))
                    {
                        // Fallback: let .NET try to figure it out.
                        if (!DateTime.TryParse(rawDate, out date)) { failed++; continue; }
                    }
                    string dbDate = date.ToString("yyyy-MM-dd");

                    // --- Parse amount ---
                    string rawAmount = amountIdx < row.Length ? row[amountIdx].Trim() : "";
                    rawAmount = rawAmount.Replace("$", "").Replace(",", "").Replace("(", "-").Replace(")", "");
                    if (!decimal.TryParse(rawAmount, NumberStyles.Any, CultureInfo.InvariantCulture, out decimal amount))
                    {
                        failed++; continue;
                    }

                    // --- Decide income vs expense from convention ---
                    string type;
                    if (convention.StartsWith("Positive = spending"))
                        type = amount >= 0 ? "Expense" : "Income";
                    else if (convention.StartsWith("All amounts"))
                        type = "Expense";
                    else // default: Negative = spending
                        type = amount < 0 ? "Expense" : "Income";

                    amount = Math.Round(Math.Abs(amount), 2);
                    if (amount <= 0) { failed++; continue; }

                    // --- Description ---
                    string desc = (descIdx >= 0 && descIdx < row.Length) ? row[descIdx].Trim() : "";

                    int categoryId = type == "Income" ? otherIncomeId : otherExpenseId;

                    // --- Duplicate check: same date + amount + description already present? ---
                    using (var dup = conn.CreateCommand())
                    {
                        dup.Transaction = txn;
                        dup.CommandText = @"SELECT COUNT(*) FROM Transactions
                                    WHERE Date = @date AND Amount = @amount
                                      AND Description = @desc AND Type = @type";
                        dup.Parameters.AddWithValue("@date", dbDate);
                        dup.Parameters.AddWithValue("@amount", amount);
                        dup.Parameters.AddWithValue("@desc", desc);
                        dup.Parameters.AddWithValue("@type", type);
                        if (Convert.ToInt32(dup.ExecuteScalar()) > 0) { skipped++; continue; }
                    }

                    // --- Insert ---
                    using (var ins = conn.CreateCommand())
                    {
                        ins.Transaction = txn;
                        ins.CommandText = @"INSERT INTO Transactions (Type, Amount, CategoryID, Date, Description)
                                    VALUES (@type, @amount, @categoryId, @date, @desc)";
                        ins.Parameters.AddWithValue("@type", type);
                        ins.Parameters.AddWithValue("@amount", amount);
                        ins.Parameters.AddWithValue("@categoryId", categoryId);
                        ins.Parameters.AddWithValue("@date", dbDate);
                        ins.Parameters.AddWithValue("@desc", desc);
                        ins.ExecuteNonQuery();
                    }
                    imported++;
                }

                txn.Commit();

                ImportStatus.Text = $"Imported {imported}" +
                    (skipped > 0 ? $" \u00B7 {skipped} duplicate{(skipped == 1 ? "" : "s")} skipped" : "") +
                    (failed > 0 ? $" \u00B7 {failed} couldn't be read" : "");

                MessageBox.Show(
                    $"Imported {imported} transaction{(imported == 1 ? "" : "s")}.\n" +
                    (skipped > 0 ? $"{skipped} duplicate(s) skipped.\n" : "") +
                    (failed > 0 ? $"{failed} row(s) couldn't be parsed.\n" : "") +
                    "\nImported items are categorized as \"Other\" \u2014 you can re-categorize them on the Transactions screen.",
                    "Import complete", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (SqliteException ex)
            {
                MessageBox.Show($"Database error: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Import failed: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private int GetCategoryId(SqliteConnection conn, string name)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT CategoryID FROM Categories WHERE Name = @name";
            cmd.Parameters.AddWithValue("@name", name);
            return Convert.ToInt32(cmd.ExecuteScalar());
        }

        private string DateFormatToPattern(string choice)
        {
            switch (choice)
            {
                case "DD/MM/YYYY": return "dd/MM/yyyy";
                case "YYYY-MM-DD": return "yyyy-MM-dd";
                case "MM-DD-YYYY": return "MM-dd-yyyy";
                case "DD-MM-YYYY": return "dd-MM-yyyy";
                default: return "MM/dd/yyyy";
            }
        }
    }
}