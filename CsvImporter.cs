using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;

namespace csvTOsqlServer
{
    internal sealed class ImportResult
    {
        public string SchemaName { get; init; } = "dbo";
        public string TableName { get; init; } = string.Empty;
        public string QualifiedTableName => $"{SchemaName}.{TableName}";
        public bool TableCreated { get; init; }
        public int RowsRead { get; init; }
        public int DuplicatesRemoved { get; init; }
        public int Inserted { get; init; }
        public int Updated { get; init; }
        public TimeSpan Elapsed { get; init; }
    }

    /// <summary>
    /// نام جدول و اسکیما را از نام فایل CSV استخراج می‌کند:
    ///   state.csv      → dbo.state
    ///   prm.state.csv  → prm.state
    /// </summary>
    internal static class TableNameParser
    {
        public const string DefaultSchema = "dbo";

        public static (string Schema, string Table) FromCsvPath(string csvPath)
        {
            string baseName = Path.GetFileNameWithoutExtension(csvPath).Trim();
            if (baseName.Length == 0)
                throw new CsvImportException("نام فایل CSV معتبر نیست؛ نام فایل به عنوان نام جدول استفاده می‌شود.");

            string schema = DefaultSchema;
            string table = baseName;

            int dot = baseName.IndexOf('.');
            if (dot >= 0)
            {
                schema = baseName[..dot].Trim();
                table = baseName[(dot + 1)..].Trim();
                if (schema.Length == 0 || table.Length == 0)
                {
                    throw new CsvImportException(
                        $"نام فایل «{Path.GetFileName(csvPath)}» معتبر نیست. نام فایل باید به صورت «table.csv» (اسکیمای dbo) یا «schema.table.csv» باشد.");
                }
            }

            if (schema.Length > 128)
                throw new CsvImportException($"نام اسکیمای «{schema}» بیشتر از ۱۲۸ کاراکتر است.");
            if (table.Length > 128)
                throw new CsvImportException($"نام جدول «{table}» بیشتر از ۱۲۸ کاراکتر است.");

            return (schema, table);
        }
    }

    /// <summary>
    /// منطق اصلی انتقال: خواندن CSV، تشخیص/ساخت جدول، انتقال به جدول موقت،
    /// حذف کلیدهای تکراری داخل فایل (آخرین مقدار برنده) و اجرای MERGE (درج یا جایگزینی).
    /// </summary>
    internal sealed class CsvImporter
    {
        private readonly Action<string> _log;

        private sealed class ColumnMapping
        {
            public required int CsvIndex { get; init; }
            public required SqlColumnInfo Column { get; init; }
        }

        public CsvImporter(Action<string>? log = null)
        {
            _log = log ?? (_ => { });
        }

        public ImportResult Import(string connectionString, string csvPath)
        {
            var stopwatch = Stopwatch.StartNew();

            if (string.IsNullOrWhiteSpace(connectionString))
                throw new CsvImportException("رشته اتصال (Connection String) وارد نشده است.");
            if (string.IsNullOrWhiteSpace(csvPath))
                throw new CsvImportException("مسیر فایل CSV مشخص نشده است.");

            csvPath = csvPath.Trim().Trim('"');
            if (!File.Exists(csvPath))
                throw new CsvImportException($"فایل CSV پیدا نشد: {csvPath}");

            // نام فایل: «table.csv» → dbo.table و «schema.table.csv» → schema.table
            (string schemaName, string tableName) = TableNameParser.FromCsvPath(csvPath);

            SqlConnectionStringBuilder csb;
            try
            {
                csb = new SqlConnectionStringBuilder(connectionString);
            }
            catch (Exception ex)
            {
                throw new CsvImportException("رشته اتصال (Connection String) معتبر نیست: " + ex.Message, ex);
            }

            _log($"خواندن فایل CSV: {csvPath}");
            CsvDocument doc = CsvParser.Load(csvPath);
            string delimiterName = doc.Delimiter == ',' ? "کاما (,)" : doc.Delimiter == ';' ? "نقطه‌ویرگول (;)" : "تب";
            _log($"ستون‌ها ({doc.Headers.Length}): {string.Join("، ", doc.Headers)}");
            _log($"تعداد رکوردها: {doc.Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} | انکودینگ: {doc.EncodingName} | جداکننده: {delimiterName}");

            if (doc.Rows.Count == 0)
                throw new CsvImportException("فایل CSV هیچ رکورد داده‌ای ندارد؛ فقط ردیف نام ستون‌ها وجود دارد.");

            using var conn = new SqlConnection(csb.ConnectionString);
            try
            {
                conn.Open();
            }
            catch (Exception ex) when (ex is SqlException or InvalidOperationException or ArgumentException)
            {
                throw new CsvImportException("اتصال به SQL Server برقرار نشد: " + ex.Message, ex);
            }

            try
            {
                return ImportCore(conn, doc, schemaName, tableName, stopwatch);
            }
            catch (SqlException ex)
            {
                throw new CsvImportException("خطای SQL Server: " + ex.Message, ex);
            }
        }

        private ImportResult ImportCore(SqlConnection conn, CsvDocument doc, string schemaName, string tableName, Stopwatch stopwatch)
        {
            string qualified = QualifiedName(schemaName, tableName);
            _log($"اتصال برقرار شد | پایگاه داده: {conn.Database} | جدول مقصد: {qualified}");

            if (!SchemaExists(conn, schemaName))
            {
                throw new CsvImportException(
                    $"اسکیمای «{schemaName}» در پایگاه داده «{conn.Database}» وجود ندارد. ابتدا آن را با دستور CREATE SCHEMA {Quote(schemaName)} بسازید، یا اگر جدول باید در اسکیمای پیش‌فرض باشد نام فایل را بدون پیشوند اسکیما (مثلا state.csv) بگذارید.");
            }

            bool exists = TableExists(conn, schemaName, tableName);
            var mappings = new List<ColumnMapping>();
            List<SqlColumnInfo> targetColumns;
            bool identityInsert = false;
            string? stageCollation = null;
            bool tableCreated = false;

            if (exists)
            {
                _log($"جدول {qualified} از قبل وجود دارد؛ رکوردهای موجود جایگزین می‌شوند.");
                targetColumns = LoadTableColumns(conn, qualified);
                if (targetColumns.Count == 0)
                    throw new CsvImportException($"اطلاعات ستون‌های جدول {qualified} قابل خواندن نیست (دسترسی VIEW DEFINITION لازم است).");

                var pkColumns = LoadPrimaryKeyColumns(conn, qualified);
                if (pkColumns.Count == 0)
                {
                    throw new CsvImportException(
                        $"جدول {qualified} کلید اصلی (Primary Key) ندارد؛ برای تشخیص رکوردهای موجود و جایگزینی آن‌ها، ابتدا یک Primary Key روی جدول تعریف کنید.");
                }

                foreach (string pk in pkColumns)
                {
                    SqlColumnInfo? pkCol = targetColumns.FirstOrDefault(c => c.Name.Equals(pk, StringComparison.OrdinalIgnoreCase));
                    if (pkCol != null) pkCol.IsKeyColumn = true;
                }

                // تطبیق نام ستون‌های CSV با ستون‌های جدول
                for (int i = 0; i < doc.Headers.Length; i++)
                {
                    string header = doc.Headers[i];
                    SqlColumnInfo? col = targetColumns.FirstOrDefault(c => c.Name.Equals(header, StringComparison.OrdinalIgnoreCase));
                    if (col == null)
                    {
                        throw new CsvImportException(
                            $"ستون «{header}» در جدول {qualified} وجود ندارد. ستون‌های جدول: {string.Join("، ", targetColumns.Select(c => c.Name))}");
                    }
                    if (col.IsComputed)
                        throw new CsvImportException($"ستون «{col.Name}» در جدول {qualified} محاسباتی (Computed) است و نمی‌توان مقدار وارد کرد.");
                    if (col.IsRowVersion)
                        throw new CsvImportException($"ستون «{col.Name}» در جدول {qualified} از نوع rowversion/timestamp است و قابل درج نیست.");
                    if (mappings.Any(m => ReferenceEquals(m.Column, col)))
                        throw new CsvImportException($"ستون «{col.Name}» بیش از یک بار در فایل CSV آمده است.");
                    EnsureSupportedType(col, qualified);

                    mappings.Add(new ColumnMapping { CsvIndex = i, Column = col });
                    if (col.IsIdentity) identityInsert = true;
                }

                var mappedColumns = new HashSet<SqlColumnInfo>(mappings.Select(m => m.Column));

                // ستون‌های کلید اصلی باید حتماً در CSV باشند
                var missingKeys = targetColumns.Where(c => c.IsKeyColumn && !mappedColumns.Contains(c)).Select(c => c.Name).ToList();
                if (missingKeys.Count > 0)
                {
                    throw new CsvImportException(
                        $"ستون‌های کلید اصلی جدول {qualified} در فایل CSV وجود ندارند: {string.Join("، ", missingKeys)}");
                }

                // ستون‌های اجباری (NOT NULL بدون مقدار پیش‌فرض/Identity) باید در CSV باشند
                var missingRequired = targetColumns
                    .Where(c => !c.IsComputed && !c.IsRowVersion && !c.IsIdentity && !c.HasDefault && !c.IsNullable && !mappedColumns.Contains(c))
                    .Select(c => c.Name)
                    .ToList();
                if (missingRequired.Count > 0)
                {
                    throw new CsvImportException(
                        $"ستون‌های اجباری جدول {qualified} در فایل CSV وجود ندارند: {string.Join("، ", missingRequired)}");
                }
            }
            else
            {
                _log($"جدول {qualified} وجود ندارد؛ جدول جدید ساخته می‌شود (ستون اول «{doc.Headers[0]}» کلید اصلی است).");
                stageCollation = GetDatabaseCollation(conn);
                targetColumns = new List<SqlColumnInfo>(doc.Headers.Length);

                for (int i = 0; i < doc.Headers.Length; i++)
                {
                    bool isKey = i == 0;
                    var values = new List<string>(doc.Rows.Count);
                    foreach (CsvRecord row in doc.Rows)
                    {
                        string raw = row.Fields[i];
                        // NULL بدون نقل‌قول در استنتاج نوع مثل مقدار خالی (NULL) در نظر گرفته می‌شود
                        values.Add(ValueParser.IsNullToken(raw, row.Quoted[i]) ? string.Empty : raw);
                    }

                    SqlTypeInfo type = SqlTypeInference.Infer(values, isKey, doc.Headers[i]);
                    targetColumns.Add(new SqlColumnInfo
                    {
                        Name = doc.Headers[i],
                        Type = type,
                        IsNullable = !isKey,
                        IsKeyColumn = isKey,
                        ColumnId = i + 1,
                    });
                    mappings.Add(new ColumnMapping { CsvIndex = i, Column = targetColumns[i] });
                }

                _log("نوع ستون‌های تشخیص داده‌شده: " + string.Join("، ", targetColumns.Select(c => $"{c.Name} {c.Type.ToSql(c.IsKeyColumn)}")));
            }

            // ساخت DataTable با نوع‌های CLR مقصد و تبدیل/اعتبارسنجی همه مقادیر پیش از هر تغییری در دیتابیس
            DataTable data = BuildDataTable(doc, mappings);
            _log($"اعتبارسنجی و تبدیل {data.Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} رکورد انجام شد.");

            // نام ستون داخلی برای تشخیص ترتیب رکوردها (آخرین رکورد برنده است)
            string rowIdColumn = "__RowId";
            while (mappings.Any(m => m.Column.Name.Equals(rowIdColumn, StringComparison.OrdinalIgnoreCase)))
                rowIdColumn += "_";

            var keyMappings = mappings.Where(m => m.Column.IsKeyColumn).ToList();
            var updateMappings = mappings.Where(m => !m.Column.IsKeyColumn && !m.Column.IsIdentity).ToList();
            var stageCollations = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
            foreach (ColumnMapping m in mappings)
            {
                string? collation = m.Column.Type.CanHaveCollation
                    ? (exists ? m.Column.Type.Collation : stageCollation)
                    : null;
                stageCollations[m.Column.Name] = IsSafeCollationName(collation) ? collation : null;
            }

            using SqlTransaction tran = conn.BeginTransaction();
            try
            {
                if (!exists)
                {
                    ExecuteNonQuery(conn, tran, BuildCreateTableSql(schemaName, tableName, targetColumns));
                    tableCreated = true;
                    _log($"جدول {qualified} ساخته شد.");
                }

                // 1) جدول موقت
                ExecuteNonQuery(conn, tran, BuildStageTableSql(rowIdColumn, mappings, stageCollations));

                // 2) انتقال داده به جدول موقت
                using (var bulk = new SqlBulkCopy(conn, SqlBulkCopyOptions.Default, tran))
                {
                    bulk.DestinationTableName = "#Stage";
                    bulk.BulkCopyTimeout = 0;
                    bulk.BatchSize = 5000;
                    foreach (ColumnMapping m in mappings)
                        bulk.ColumnMappings.Add(m.Column.Name, m.Column.Name);
                    bulk.WriteToServer(data);
                }

                // 3) حذف رکوردهای با کلید تکراری داخل فایل (آخرین رکورد برنده است)
                int duplicatesRemoved = RemoveDuplicateKeys(conn, tran, rowIdColumn, keyMappings);
                if (duplicatesRemoved > 0)
                {
                    _log($"{duplicatesRemoved.ToString("N0", CultureInfo.InvariantCulture)} رکورد با کلید تکراری در فایل CSV پیدا شد؛ آخرین مقدار هر کلید نگه داشته شد.");
                }

                // 4) درج/جایگزینی با MERGE
                string mergeSql = BuildMergeSql(qualified, keyMappings, updateMappings, mappings, identityInsert);
                int inserted, updated;
                using (var cmd = new SqlCommand(mergeSql, conn, tran) { CommandTimeout = 0 })
                using (SqlDataReader reader = cmd.ExecuteReader())
                {
                    inserted = 0;
                    updated = 0;
                    if (reader.Read())
                    {
                        inserted = reader.GetInt32(0);
                        updated = reader.GetInt32(1);
                    }
                }

                tran.Commit();
                stopwatch.Stop();

                return new ImportResult
                {
                    SchemaName = schemaName,
                    TableName = tableName,
                    TableCreated = tableCreated,
                    RowsRead = doc.Rows.Count,
                    DuplicatesRemoved = duplicatesRemoved,
                    Inserted = inserted,
                    Updated = updated,
                    Elapsed = stopwatch.Elapsed,
                };
            }
            catch
            {
                try { tran.Rollback(); } catch { /* اتصال ممکن است بسته شده باشد */ }
                throw;
            }
        }

        private static DataTable BuildDataTable(CsvDocument doc, List<ColumnMapping> mappings)
        {
            var table = new DataTable();
            table.Locale = CultureInfo.InvariantCulture;

            foreach (ColumnMapping m in mappings)
            {
                var column = new DataColumn(m.Column.Name, m.Column.Type.ClrType) { AllowDBNull = true };
                table.Columns.Add(column);
            }

            int rowNumber = 0;
            foreach (CsvRecord record in doc.Rows)
            {
                rowNumber++;
                DataRow dr = table.NewRow();
                for (int i = 0; i < mappings.Count; i++)
                {
                    ColumnMapping m = mappings[i];
                    string raw = record.Fields[m.CsvIndex];
                    object value = ValueParser.ConvertValue(raw, record.Quoted[m.CsvIndex], m.Column, record.LineNumber);

                    if (value is DBNull)
                    {
                        if (m.Column.IsKeyColumn)
                        {
                            throw new CsvImportException(
                                $"خط {record.LineNumber} (رکورد {rowNumber}): مقدار ستون کلید «{m.Column.Name}» خالی (NULL) است؛ ستون کلید نمی‌تواند خالی باشد.");
                        }
                        if (!m.Column.IsNullable)
                        {
                            throw new CsvImportException(
                                $"خط {record.LineNumber} (رکورد {rowNumber}): مقدار ستون «{m.Column.Name}» خالی (NULL) است در حالی که این ستون NOT NULL است.");
                        }
                    }

                    dr[i] = value;
                }
                table.Rows.Add(dr);
            }

            table.AcceptChanges();
            return table;
        }

        // ---------------------------- متادیتای SQL Server ----------------------------

        private static bool SchemaExists(SqlConnection conn, string schemaName)
        {
            using var cmd = new SqlCommand("SELECT CASE WHEN SCHEMA_ID(@schema) IS NULL THEN 0 ELSE 1 END;", conn);
            cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schemaName;
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
        }

        private static string? GetDatabaseCollation(SqlConnection conn)
        {
            using var cmd = new SqlCommand("SELECT CAST(DATABASEPROPERTYEX(DB_NAME(), 'Collation') AS NVARCHAR(128));", conn);
            return cmd.ExecuteScalar() as string;
        }

        private static bool TableExists(SqlConnection conn, string schemaName, string tableName)
        {
            const string sql = @"
SELECT CASE WHEN EXISTS (
    SELECT 1
    FROM sys.tables t
    JOIN sys.schemas s ON s.schema_id = t.schema_id
    WHERE s.name = @schema AND t.name = @table
) THEN 1 ELSE 0 END;";
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.Add("@schema", SqlDbType.NVarChar, 128).Value = schemaName;
            cmd.Parameters.Add("@table", SqlDbType.NVarChar, 128).Value = tableName;
            return Convert.ToInt32(cmd.ExecuteScalar(), CultureInfo.InvariantCulture) == 1;
        }

        private static List<SqlColumnInfo> LoadTableColumns(SqlConnection conn, string qualifiedTable)
        {
            const string sql = @"
SELECT c.column_id, c.name, ty.name AS type_name, c.max_length, c.precision, c.scale,
       c.is_nullable, c.is_identity, c.is_computed, c.collation_name,
       CASE WHEN dc.object_id IS NULL THEN 0 ELSE 1 END AS has_default
FROM sys.columns c
JOIN sys.types ty ON ty.user_type_id = c.user_type_id
LEFT JOIN sys.default_constraints dc ON dc.parent_object_id = c.object_id AND dc.parent_column_id = c.column_id
WHERE c.object_id = OBJECT_ID(@qualified)
ORDER BY c.column_id;";

            var list = new List<SqlColumnInfo>();
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.Add("@qualified", SqlDbType.NVarChar, 400).Value = qualifiedTable;
            using SqlDataReader rs = cmd.ExecuteReader();
            while (rs.Read())
            {
                string typeName = rs.GetString(2).ToLowerInvariant();
                int rawMaxLength = rs.GetInt16(3);
                byte precision = rs.GetByte(4);
                byte scale = rs.GetByte(5);

                if (typeName == "sysname")
                {
                    typeName = "nvarchar";
                    rawMaxLength = 256; // 128 کاراکتر
                }

                int maxLength = typeName is "nchar" or "nvarchar"
                    ? (rawMaxLength == -1 ? -1 : rawMaxLength / 2)
                    : rawMaxLength;

                bool isRowVersion = typeName is "timestamp" or "rowversion";
                string? collation = rs.IsDBNull(9) ? null : rs.GetString(9);

                list.Add(new SqlColumnInfo
                {
                    ColumnId = rs.GetInt32(0),
                    Name = rs.GetString(1),
                    Type = new SqlTypeInfo(typeName, maxLength, precision, scale, collation),
                    IsNullable = rs.GetBoolean(6),
                    IsIdentity = rs.GetBoolean(7),
                    IsComputed = rs.GetBoolean(8),
                    HasDefault = rs.GetInt32(10) != 0,
                    IsRowVersion = isRowVersion,
                    IsKeyColumn = false,
                });
            }
            return list;
        }

        private static List<string> LoadPrimaryKeyColumns(SqlConnection conn, string qualifiedTable)
        {
            const string sql = @"
SELECT c.name
FROM sys.indexes i
JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id AND ic.is_included_column = 0
JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
WHERE i.object_id = OBJECT_ID(@qualified) AND i.is_primary_key = 1
ORDER BY ic.key_ordinal;";

            var list = new List<string>();
            using var cmd = new SqlCommand(sql, conn);
            cmd.Parameters.Add("@qualified", SqlDbType.NVarChar, 400).Value = qualifiedTable;
            using SqlDataReader rs = cmd.ExecuteReader();
            while (rs.Read()) list.Add(rs.GetString(0));
            return list;
        }

        private static void EnsureSupportedType(SqlColumnInfo col, string qualifiedTable)
        {
            try
            {
                _ = col.Type.ClrType;
            }
            catch (NotSupportedException)
            {
                throw new CsvImportException(
                    $"نوع داده ستون «{col.Name}» ({col.Type.Name}) در جدول {qualifiedTable} پشتیبانی نمی‌شود. انواع پشتیبانی‌شده: عددی، متنی، تاریخ/زمان، bit، uniqueidentifier، xml و binary.");
            }
        }

        // ---------------------------- ساخت دستورات SQL ----------------------------

        private static string Quote(string identifier) => "[" + identifier.Replace("]", "]]") + "]";

        private static string QualifiedName(string schema, string table) => Quote(schema) + "." + Quote(table);

        private static bool IsSafeCollationName(string? collation)
            => !string.IsNullOrEmpty(collation) && Regex.IsMatch(collation, @"^[A-Za-z0-9_]+$");

        private static string BuildCreateTableSql(string schema, string table, List<SqlColumnInfo> columns)
        {
            var sb = new StringBuilder();
            sb.Append("CREATE TABLE ").Append(QualifiedName(schema, table)).Append(" (\n");
            var defs = new List<string>(columns.Count + 1);
            foreach (SqlColumnInfo c in columns)
                defs.Add($"    {Quote(c.Name)} {c.Type.ToSql()} {(c.IsNullable ? "NULL" : "NOT NULL")}");

            List<SqlColumnInfo> keys = columns.Where(c => c.IsKeyColumn).ToList();
            if (keys.Count > 0)
                defs.Add("    PRIMARY KEY CLUSTERED (" + string.Join(", ", keys.Select(k => Quote(k.Name))) + ")");

            sb.Append(string.Join(",\n", defs));
            sb.Append("\n);");
            return sb.ToString();
        }

        private static string BuildStageTableSql(string rowIdColumn, List<ColumnMapping> mappings, Dictionary<string, string?> collations)
        {
            var sb = new StringBuilder();
            sb.Append("CREATE TABLE #Stage (\n    ").Append(Quote(rowIdColumn)).Append(" INT IDENTITY(1,1) NOT NULL");
            foreach (ColumnMapping m in mappings)
            {
                sb.Append(",\n    ").Append(Quote(m.Column.Name)).Append(' ').Append(m.Column.Type.ToSql());
                if (m.Column.Type.CanHaveCollation && collations.TryGetValue(m.Column.Name, out string? collation) && collation != null)
                    sb.Append(" COLLATE ").Append(collation);
                sb.Append(" NULL");
            }
            sb.Append("\n);");
            return sb.ToString();
        }

        private static int RemoveDuplicateKeys(SqlConnection conn, SqlTransaction tran, string rowIdColumn, List<ColumnMapping> keyMappings)
        {
            string keyList = string.Join(", ", keyMappings.Select(k => Quote(k.Column.Name)));
            string sql = $@"
;WITH [__Duplicates] AS (
    SELECT {Quote(rowIdColumn)} AS [__Id],
           ROW_NUMBER() OVER (PARTITION BY {keyList} ORDER BY {Quote(rowIdColumn)} DESC) AS [__RowNumber]
    FROM #Stage
)
DELETE FROM [__Duplicates] WHERE [__RowNumber] > 1;
SELECT @@ROWCOUNT;";

            using var cmd = new SqlCommand(sql, conn, tran) { CommandTimeout = 0 };
            object? result = cmd.ExecuteScalar();
            return result == null || result == DBNull.Value ? 0 : Convert.ToInt32(result, CultureInfo.InvariantCulture);
        }

        private static string BuildMergeSql(
            string qualifiedTable,
            List<ColumnMapping> keyMappings,
            List<ColumnMapping> updateMappings,
            List<ColumnMapping> allMappings,
            bool identityInsert)
        {
            var sb = new StringBuilder();
            sb.AppendLine("DECLARE @Changes TABLE ([Action] NVARCHAR(10));");
            if (identityInsert)
                sb.AppendLine($"SET IDENTITY_INSERT {qualifiedTable} ON;");

            sb.AppendLine($"MERGE INTO {qualifiedTable} WITH (HOLDLOCK) AS T");
            sb.AppendLine("USING #Stage AS S");
            sb.Append("ON ").AppendLine(string.Join(" AND ", keyMappings.Select(k => $"T.{Quote(k.Column.Name)} = S.{Quote(k.Column.Name)}")));

            if (updateMappings.Count > 0)
            {
                sb.AppendLine("WHEN MATCHED THEN");
                sb.Append("    UPDATE SET ").AppendLine(string.Join(", ", updateMappings.Select(u => $"T.{Quote(u.Column.Name)} = S.{Quote(u.Column.Name)}")));
            }

            sb.AppendLine("WHEN NOT MATCHED BY TARGET THEN");
            sb.Append("    INSERT (").Append(string.Join(", ", allMappings.Select(m => Quote(m.Column.Name)))).AppendLine(")");
            sb.Append("    VALUES (").Append(string.Join(", ", allMappings.Select(m => $"S.{Quote(m.Column.Name)}"))).AppendLine(")");
            sb.AppendLine("OUTPUT $action INTO @Changes ([Action]);");

            if (identityInsert)
                sb.AppendLine($"SET IDENTITY_INSERT {qualifiedTable} OFF;");

            sb.AppendLine("SELECT ISNULL(SUM(CASE WHEN [Action] = 'INSERT' THEN 1 ELSE 0 END), 0) AS [Inserted],");
            sb.AppendLine("       ISNULL(SUM(CASE WHEN [Action] = 'UPDATE' THEN 1 ELSE 0 END), 0) AS [Updated]");
            sb.Append("FROM @Changes;");
            return sb.ToString();
        }

        private static void ExecuteNonQuery(SqlConnection conn, SqlTransaction tran, string sql)
        {
            using var cmd = new SqlCommand(sql, conn, tran) { CommandTimeout = 0 };
            cmd.ExecuteNonQuery();
        }
    }
}
