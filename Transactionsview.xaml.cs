using Microsoft.Data.Sqlite;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Security.Cryptography;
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
using System.Windows.Threading;

namespace Spendly
{
    /// <summary>
    /// Interaction logic for Transactionsview.xaml
    /// </summary>
    public partial class Transactionsview : UserControl
    {
        public Transactionsview()
        {
            InitializeComponent();
            this.IsVisibleChanged += (s, e) => { if (IsVisible && Application.Current?.MainWindow != null) LoadTransactions(); };
        }

        public class TransactionRow
        {
            public long TransactionID { get; set; }
            public string Type { get; set; } = "";
            public bool IsIncome { get; set; }
            public DateTime DateValue { get; set; }
            public string Description { get; set; } = "";
            public string Category { get; set; } = "";
            public decimal AmountValue { get; set; }
        }

        public void LoadTransactions()
        {
            try
            {
                // ---- 1. WHERE clause from dropdowns ----
                var where = new System.Collections.Generic.List<string>();

                string period = (PeriodFilter.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "This month";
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

                if (startDate != null)
                    where.Add("t.Date >= @startDate AND t.Date < @endDate");

                string typeFilter = (TypeFilter.SelectedItem as ComboBoxItem)?.Content?.ToString() ?? "All types";
                if (typeFilter == "Income" || typeFilter == "Expense")
                    where.Add("t.Type = @type");

                string whereSql = where.Count > 0 ? "WHERE " + string.Join(" AND ", where) : "";

                // ---- 2. Query ----
                var rows = new System.Collections.ObjectModel.ObservableCollection<TransactionRow>();
                decimal incomeTotal = 0, expenseTotal = 0;

                using var conn = DatabaseHelper.CreateConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $@"
            SELECT t.TransactionID, t.Type, t.Amount, t.Date, t.Description, c.Name AS CategoryName
            FROM Transactions t
            JOIN Categories c ON c.CategoryID = t.CategoryID
            {whereSql}
            ORDER BY t.Date DESC, t.TransactionID DESC";

                if (startDate != null)
                {
                    cmd.Parameters.AddWithValue("@startDate", startDate);
                    cmd.Parameters.AddWithValue("@endDate", endDate);
                }
                if (typeFilter == "Income" || typeFilter == "Expense")
                    cmd.Parameters.AddWithValue("@type", typeFilter);

                using (var reader = cmd.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        long id = reader.GetInt64(0);
                        string type = reader.GetString(1);
                        decimal amount = Convert.ToDecimal(reader.GetDouble(2)); // Amount is REAL
                        string dbDate = reader.GetString(3);
                        string desc = reader.IsDBNull(4) ? "" : reader.GetString(4);
                        string category = reader.GetString(5);

                        bool isIncome = type == "Income";
                        if (isIncome) incomeTotal += amount;
                        else expenseTotal += amount;

                        rows.Add(new TransactionRow
                        {
                            TransactionID = id,
                            Type = type,
                            IsIncome = isIncome,
                            DateValue = DateTime.ParseExact(dbDate, "yyyy-MM-dd",
                                               System.Globalization.CultureInfo.InvariantCulture),
                            Description = desc,
                            Category = category,
                            AmountValue = amount
                        });
                    }
                }

                // ---- 3. Bind ----
                TransactionsGrid.ItemsSource = rows;

                // ---- 4. Count ----
                RowCountText.Text = rows.Count == 0 ? "No transactions yet"
                                  : rows.Count == 1 ? "1 transaction"
                                  : $"{rows.Count} transactions";

                // ---- 5. Totals (rounded so REAL drift never shows) ----
                var ci = System.Globalization.CultureInfo.CurrentCulture;
                decimal net = incomeTotal - expenseTotal;
                FilterIncomeTotal.Text = Math.Round(incomeTotal, 2).ToString("C2", ci);
                FilterExpenseTotal.Text = Math.Round(expenseTotal, 2).ToString("C2", ci);
                FilterNetTotal.Text = (net >= 0 ? "+" : "") + Math.Round(net, 2).ToString("C2", ci);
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

        private void RefreshTransactions(object sender, RoutedEventArgs e)
        {
            LoadTransactions();
        }

        private void AddTransaction(object sender, RoutedEventArgs e)
        {
            try
            {
                string type = TypeIncome.IsChecked == true ? "Income" : "Expense";

                if(!decimal.TryParse(AmountInput.Text.Trim(), out decimal amount) || amount <= 0)
                {
                    QuickAddStatus.Text = "Enter a valid amount greater than 0.";
                    AmountInput.Focus();
                    return;
                }

                amount = Math.Round(amount, 2);

                if(CategoryInput.SelectedItem is not ComboBoxItem selectedCategory)
                {
                    QuickAddStatus.Text = "Pick a category.";
                    CategoryInput.Focus();
                    return;
                }

                string categoryName = selectedCategory.Content?.ToString() ?? "";

                DateTime date = DateInput.SelectedDate ?? DateTime.Today;
                if(date.Date > DateTime.Today)
                {
                    QuickAddStatus.Text = "The date can't be in the future.";
                    DateInput.Focus();
                    return;
                }

                string dbDate = date.ToString("yyyy-MM-dd");

                string description = DescriptionInput.Text.Trim();

                using var conn = DatabaseHelper.CreateConnection();

                int categoryId;
                using(var findCmd = conn.CreateCommand())
                {
                    findCmd.CommandText = "SELECT CategoryID FROM Categories WHERE Name=@name";
                    findCmd.Parameters.AddWithValue("@name", categoryName);
                    object result = findCmd.ExecuteScalar();

                    if(result == null || result == DBNull.Value)
                    {
                        MessageBox.Show("The category wasn't found. Please pick another.", "Invalid Category", MessageBoxButton.OK, MessageBoxImage.Warning);
                        return;
                    }

                    categoryId = Convert.ToInt32(result);
                }

                using(var cmd = conn.CreateCommand())
                {
                    cmd.CommandText = @"INSERT INTO Transactions (Type, Amount, CategoryID, Date, Description) VALUES(@type,@amount,@categoryId,@date,@description)";

                    cmd.Parameters.AddWithValue("@type", type);
                    cmd.Parameters.AddWithValue("@amount", amount);
                    cmd.Parameters.AddWithValue("@categoryId", categoryId);
                    cmd.Parameters.AddWithValue("@date", dbDate);
                    cmd.Parameters.AddWithValue("@description", description);
                    cmd.ExecuteNonQuery();

                    AmountInput.Text = "";
                    DescriptionInput.Text = "";
                    QuickAddStatus.Text = $"Added {(type == "Income" ? "income" : "expense")} \u00B7 {categoryName}";

                    AmountInput.Focus();

                    LoadTransactions();
                }

            }catch(SqliteException ex)
            {
                MessageBox.Show($"Database error: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }catch(Exception ex)
            {
                MessageBox.Show($"Unexpected error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }     // validate + insert from quick-add bar

        private void UpdateTransaction(object sender, DataGridCellEditEndingEventArgs e)
        {
            if (e.EditAction != DataGridEditAction.Commit) return;

            if (e.Row.Item is not TransactionRow row) return;
            //e.Row.Item is  the object behind the edited grid row, handed to you by WPF.
            //Names it row (a local variable, just for this method).

            string header = e.Column.Header?.ToString() ?? "";

            // The TwoWay binding writes to the row AFTER this event. So defer the save
            // until the commit has settled, then read the new values straight off the row.
            Dispatcher.BeginInvoke(new Action(() =>
            {
                try
                {
                    using var conn = DatabaseHelper.CreateConnection();
                    using var cmd = conn.CreateCommand();

                    if (header == "DATE")
                    {
                        if (row.DateValue.Date > DateTime.Today)
                        {
                            MessageBox.Show("The date can't be in the future. Reverting.", "Invalid date",
                                            MessageBoxButton.OK, MessageBoxImage.Warning);
                            LoadTransactions();   // reload undoes the bad edit
                            return;
                        }
                        cmd.CommandText = "UPDATE Transactions SET Date = @date WHERE TransactionID = @id";
                        cmd.Parameters.AddWithValue("@date", row.DateValue.ToString("yyyy-MM-dd"));
                        cmd.Parameters.AddWithValue("@id", row.TransactionID);
                        cmd.ExecuteNonQuery();
                    }
                    else if (header == "DESCRIPTION")
                    {
                        cmd.CommandText = "UPDATE Transactions SET Description = @desc WHERE TransactionID = @id";
                        cmd.Parameters.AddWithValue("@desc", (row.Description ?? "").Trim());
                        cmd.Parameters.AddWithValue("@id", row.TransactionID);
                        cmd.ExecuteNonQuery();
                    }
                    else if (header == "AMOUNT")
                    {
                        if (row.AmountValue <= 0)
                        {
                            MessageBox.Show("Amount must be greater than 0. Reverting.", "Invalid amount",
                                            MessageBoxButton.OK, MessageBoxImage.Warning);
                            LoadTransactions();
                            return;
                        }
                        decimal rounded = Math.Round(row.AmountValue, 2);
                        cmd.CommandText = "UPDATE Transactions SET Amount = @amount WHERE TransactionID = @id";
                        cmd.Parameters.AddWithValue("@amount", rounded);
                        cmd.Parameters.AddWithValue("@id", row.TransactionID);
                        cmd.ExecuteNonQuery();
                    }
                    else
                    {
                        return; // category / type dot — not editable
                    }

                    // Reload so totals + formatting refresh with the saved value.
                    LoadTransactions();
                }
                catch (SqliteException ex)
                {
                    MessageBox.Show($"Database error: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Unexpected error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }), System.Windows.Threading.DispatcherPriority.Background);
        } // edit an existing row

        private void DeleteTransaction(object sender, RoutedEventArgs e)
        {
            // ---- 1. Are any rows selected? ----
            if (TransactionsGrid.SelectedItems.Count == 0)
            {
                MessageBox.Show("Select one or more transactions to delete first.",
                    "Nothing selected", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            int count = TransactionsGrid.SelectedItems.Count;

            // ---- 2. Confirm — deletes are permanent ----
            string message = count == 1
                ? "Delete this transaction? This can't be undone."
                : $"Delete these {count} transactions? This can't be undone.";

            MessageBoxResult confirm = MessageBox.Show(message, "Confirm delete",
                MessageBoxButton.YesNo, MessageBoxImage.Warning);

            if (confirm != MessageBoxResult.Yes)
                return;

            // ---- 3. Collect the IDs of the selected rows ----
            var ids = new System.Collections.Generic.List<long>();
            foreach (var item in TransactionsGrid.SelectedItems)
            {
                if (item is TransactionRow row)
                    ids.Add(row.TransactionID);
            }

            // ---- 4. Delete each by ID ----
            try
            {
                using var conn = DatabaseHelper.CreateConnection();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = "DELETE FROM Transactions WHERE TransactionID = @id";

                // Reuse one parameter across the loop.
                var idParam = cmd.CreateParameter();
                idParam.ParameterName = "@id";
                cmd.Parameters.Add(idParam);

                foreach (long id in ids)
                {
                    idParam.Value = id;
                    cmd.ExecuteNonQuery();
                }
            }
            catch (SqliteException ex)
            {
                MessageBox.Show($"Database error: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Unexpected error: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            // ---- 5. Refresh the grid + totals ----
            LoadTransactions();
            // ---- 6. Status message ----
            QuickAddStatus.Text = count == 1
                ? "Transaction deleted."
                : $"{count} transactions deleted.";
        } // delete selected row(s) by ID


    }
}
