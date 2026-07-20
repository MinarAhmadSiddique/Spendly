using System;
using System.IO;
using Microsoft.Data.Sqlite;

namespace Spendly
{
    /// <summary>
    /// Handles database setup and connection creation only.
    /// Database lives at: %LOCALAPPDATA%\Spendly\Spendly.db
    /// </summary>
    public static class DatabaseHelper
    {
        // Folder: C:\Users\<user>\AppData\Local\Spendly
        public static readonly string AppFolder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Spendly");

        // File: C:\Users\<user>\AppData\Local\Spendly\Spendly.db
        public static readonly string DbPath = Path.Combine(AppFolder, "Spendly.db");

        // "Foreign Keys=True" enables FK enforcement on every connection opened with this string.
        public static readonly string ConnectionString = $"Data Source={DbPath};Foreign Keys=True";

        /// <summary>
        /// Creates the app folder, database, tables, and seed categories if missing.
        /// Safe to call on every startup — uses CREATE TABLE IF NOT EXISTS and INSERT OR IGNORE.
        /// </summary>
        public static void InitializeDatabase()
        {
            if (!Directory.Exists(AppFolder))
            {
                Directory.CreateDirectory(AppFolder);
            }

            using var connection = new SqliteConnection(ConnectionString);
            connection.Open();

            using var command = connection.CreateCommand();
            command.CommandText = @"
                CREATE TABLE IF NOT EXISTS Categories (
                    CategoryID  INTEGER PRIMARY KEY AUTOINCREMENT,
                    Name        TEXT    NOT NULL UNIQUE COLLATE NOCASE,
                    Type        TEXT    NOT NULL DEFAULT 'Expense'
                );
 
                CREATE TABLE IF NOT EXISTS Transactions (
                    TransactionID INTEGER PRIMARY KEY AUTOINCREMENT,
                    Type          TEXT    NOT NULL,
                    Amount        REAL NOT NULL,
                    CategoryID    INTEGER NOT NULL,
                    Date          TEXT    NOT NULL,
                    Description   TEXT,
                    FOREIGN KEY (CategoryID) REFERENCES Categories(CategoryID)
                );
 
                INSERT OR IGNORE INTO Categories (Name, Type) VALUES
                    ('Housing',            'Expense'),
                    ('Utilities',          'Expense'),
                    ('Groceries',          'Expense'),
                    ('Dining',             'Expense'),
                    ('Transportation',     'Expense'),
                    ('Healthcare',         'Expense'),
                    ('Insurance',          'Expense'),
                    ('Shopping',           'Expense'),
                    ('Entertainment',      'Expense'),
                    ('Education',          'Expense'),
                    ('Travel',             'Expense'),
                    ('Subscriptions',      'Expense'),
                    ('Personal Care',      'Expense'),
                    ('Childcare',          'Expense'),
                    ('Gifts & Donations',  'Expense'),
                    ('Fees & Charges',     'Expense'),
                    ('Taxes',              'Expense'),
                    ('Other Expense',      'Expense'),
                    ('Salary',             'Income'),
                    ('Freelance',          'Income'),
                    ('Business',           'Income'),
                    ('Investment',         'Income'),
                    ('Interest',           'Income'),
                    ('Refund',             'Income'),
                    ('Gift',               'Income'),
                    ('Other Income',       'Income');
            ";
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// Creates and opens a new SqliteConnection. Caller disposes (use in a 'using' block).
        /// </summary>
        public static SqliteConnection CreateConnection()
        {
            var connection = new SqliteConnection(ConnectionString);
            connection.Open();
            return connection;
        }
    }
}