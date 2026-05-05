using System.Data;
using System.Text;
using System.Windows;
using Microsoft.Data.SqlClient;

namespace CrossScript
{
    public partial class MainWindow : Window
    {
        public MainWindow()
        {
            InitializeComponent();
        }

        private async void BtnTestSourceConn_Click(object sender, RoutedEventArgs e)
        {
            string connStr = TxtSourceConn.Text.Trim();
            await TestConnectionAsync(connStr, "Origem");
        }

        private async void BtnTestDestConn_Click(object sender, RoutedEventArgs e)
        {
            string connStr = TxtDestConn.Text.Trim();
            await TestConnectionAsync(connStr, "Destino");
        }

        private async Task TestConnectionAsync(string connStr, string label)
        {
            if (string.IsNullOrWhiteSpace(connStr))
            {
                MessageBox.Show($"Informe a Connection String de {label}.", "Validação", MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }
            SetStatus($"Testando conexão com {label}...");
            try
            {
                await Task.Run(() =>
                {
                    using var conn = new SqlConnection(connStr);
                    conn.Open();
                });
                Log($"[OK] Conexão com {label} bem-sucedida.");
                SetStatus($"Conexão com {label} OK.");
                MessageBox.Show($"Conexão com {label} estabelecida com sucesso!", "Teste de Conexão", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Log($"[ERRO] Conexão com {label} falhou: {ex.Message}");
                SetStatus($"Falha na conexão com {label}.");
                MessageBox.Show($"Falha ao conectar com {label}:\n{ex.Message}", "Erro de Conexão", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private async void BtnPreview_Click(object sender, RoutedEventArgs e)
        {
            if (!ValidateInputs()) return;

            string sourceConn = TxtSourceConn.Text.Trim();
            string selectQuery = TxtSelectQuery.Text.Trim();
            string destTable = ExtractTableName(selectQuery);

            SetStatus("Executando SELECT...");
            try
            {
                var dt = await Task.Run(() => FetchData(sourceConn, selectQuery));
                DgResults.ItemsSource = dt.DefaultView;

                if (dt.Rows.Count > 0)
                    TxtGeneratedInsert.Text = BuildInsertPreview(destTable, dt);
                else
                    TxtGeneratedInsert.Text = "-- Nenhuma linha retornada.";

                Log($"SELECT retornou {dt.Rows.Count} linha(s).");
                SetStatus($"Concluído – {dt.Rows.Count} linha(s) encontrada(s).");
            }
            catch (Exception ex)
            {
                Log($"[ERRO] {ex.Message}");
                SetStatus("Erro ao executar SELECT.");
            }
        }

        private async void BtnTransfer_Click(object sender, RoutedEventArgs e)
        {
            if (!ValidateInputs()) return;

            string sourceConn = TxtSourceConn.Text.Trim();
            string selectQuery = TxtSelectQuery.Text.Trim();
            string destConn = TxtDestConn.Text.Trim();
            string destTable = ExtractTableName(selectQuery);

            SetStatus("Iniciando transferência...");
            try
            {
                var dt = await Task.Run(() => FetchData(sourceConn, selectQuery));
                Log($"SELECT retornou {dt.Rows.Count} linha(s). Inserindo no destino...");

                int inserted = await Task.Run(() => InsertData(destConn, destTable, dt));

                Log($"[OK] {inserted} linha(s) inserida(s) com sucesso.");
                SetStatus($"Transferência concluída – {inserted} linha(s) inserida(s).");
            }
            catch (Exception ex)
            {
                Log($"[ERRO] {ex.Message}");
                SetStatus("Erro durante a transferência.");
            }
        }

        private void BtnClear_Click(object sender, RoutedEventArgs e)
        {
            TxtLog.Clear();
            TxtGeneratedInsert.Clear();
            DgResults.ItemsSource = null;
            SetStatus("Log limpo.");
        }

        private static DataTable FetchData(string connStr, string query)
        {
            using var conn = new SqlConnection(connStr);
            conn.Open();
            using var cmd = new SqlCommand(query, conn);
            using var adapter = new SqlDataAdapter(cmd);
            var dt = new DataTable();
            adapter.Fill(dt);
            return dt;
        }

        private static int InsertData(string connStr, string tableName, DataTable dt)
        {
            if (dt.Rows.Count == 0) return 0;

            var columns = dt.Columns.Cast<DataColumn>().Select(c => c.ColumnName).ToList();
            var colList = string.Join(", ", columns.Select(c => $"[{c}]"));
            var paramList = string.Join(", ", columns.Select(c => $"@{c}"));
            var insertSql = $"INSERT INTO [{tableName}] ({colList}) VALUES ({paramList})";

            int count = 0;
            using var conn = new SqlConnection(connStr);
            conn.Open();
            using var tx = conn.BeginTransaction();
            try
            {
                foreach (DataRow row in dt.Rows)
                {
                    using var cmd = new SqlCommand(insertSql, conn, tx);
                    foreach (var col in columns)
                        cmd.Parameters.AddWithValue($"@{col}", row[col] ?? DBNull.Value);
                    cmd.ExecuteNonQuery();
                    count++;
                }
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }
            return count;
        }

        private static string FormatSqlValue(DataColumn column, object value)
        {
            if (value == null || value == DBNull.Value)
                return "NULL";

            var t = column.DataType;

            if (t == typeof(string) || t == typeof(char))
                return $"N'{value.ToString()!.Replace("'", "''")}'";

            if (t == typeof(bool))
                return (bool)value ? "1" : "0";

            if (t == typeof(DateTime))
                return $"'{((DateTime)value):yyyy-MM-dd HH:mm:ss.fff}'";

            if (t == typeof(DateTimeOffset))
                return $"'{(DateTimeOffset)value:yyyy-MM-dd HH:mm:ss.fffffff zzz}'";

            if (t == typeof(byte[]))
                return "0x" + BitConverter.ToString((byte[])value).Replace("-", "");

            if (t == typeof(Guid))
                return $"'{value}'";

            if (t == typeof(decimal) || t == typeof(double) || t == typeof(float)
                || t == typeof(int) || t == typeof(long) || t == typeof(short)
                || t == typeof(byte) || t == typeof(sbyte) || t == typeof(uint)
                || t == typeof(ulong) || t == typeof(ushort))
                return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture)!;

            // fallback: tratar como string
            return $"N'{value.ToString()!.Replace("'", "''")}'";
        }

        private static string BuildInsertPreview(string tableName, DataTable dt)
        {
            var columns = dt.Columns.Cast<DataColumn>().ToList();
            var colList = string.Join(", ", columns.Select(c => $"[{c.ColumnName}]"));
            var sb = new StringBuilder();

            int preview = Math.Min(dt.Rows.Count, 3);
            for (int i = 0; i < preview; i++)
            {
                var values = columns.Select(c => FormatSqlValue(c, dt.Rows[i][c]));
                sb.AppendLine($"INSERT INTO [{tableName}] ({colList}) VALUES ({string.Join(", ", values)});");
            }
            if (dt.Rows.Count > preview)
                sb.AppendLine($"-- ... mais {dt.Rows.Count - preview} linha(s)");

            return sb.ToString().TrimEnd();
        }

        private static string ExtractTableName(string selectQuery)
        {
            // Extrai o nome da tabela após o FROM, ignorando subqueries e aliases
            var match = System.Text.RegularExpressions.Regex.Match(
                selectQuery,
                @"\bFROM\b\s+\[?(\w+)\]?",
                System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value : string.Empty;
        }

        private bool ValidateInputs()
        {
            if (string.IsNullOrWhiteSpace(TxtSourceConn.Text))
            {
                MessageBox.Show("Informe a Connection String de origem.", "Validação", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (string.IsNullOrWhiteSpace(TxtSelectQuery.Text))
            {
                MessageBox.Show("Informe a query SELECT.", "Validação", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (string.IsNullOrWhiteSpace(TxtDestConn.Text))
            {
                MessageBox.Show("Informe a Connection String de destino.", "Validação", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            if (string.IsNullOrWhiteSpace(ExtractTableName(TxtSelectQuery.Text.Trim())))
            {
                MessageBox.Show("Não foi possível extrair o nome da tabela da query SELECT. Verifique a sintaxe.", "Validação", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
            return true;
        }

        private void Log(string message)
        {
            Dispatcher.Invoke(() =>
            {
                TxtLog.AppendText($"[{DateTime.Now:HH:mm:ss}] {message}{Environment.NewLine}");
                TxtLog.ScrollToEnd();
            });
        }

        private void SetStatus(string message) =>
            Dispatcher.Invoke(() => TxtStatus.Text = message);
    }
}
