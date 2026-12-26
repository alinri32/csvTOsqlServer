using System.Globalization;
using System.Text.RegularExpressions;

namespace csvTOsqlServer
{
    /// <summary>خطای قابل نمایش به کاربر (اعتبارسنجی ورودی، داده نامعتبر و ...).</summary>
    internal sealed class CsvImportException : Exception
    {
        public CsvImportException(string message) : base(message) { }
        public CsvImportException(string message, Exception inner) : base(message, inner) { }
    }

    /// <summary>توصیف یک نوع داده SQL Server (نام سیستمی + طول/دقت/مقیاس).</summary>
    internal sealed class SqlTypeInfo
    {
        public SqlTypeInfo(string name, int maxLength = 0, int precision = 0, int scale = 0, string? collation = null)
        {
            Name = CanonicalName(name);
            MaxLength = maxLength;   // برای انواع متنی: تعداد کاراکتر؛ -1 یعنی MAX
            Precision = precision;
            Scale = scale;
            Collation = collation;
        }

        /// <summary>نام نوع سیستمی (حروف کوچک): int, nvarchar, decimal, ...</summary>
        public string Name { get; }
        /// <summary>طول کاراکتر برای انواع متنی/باینری؛ 1- یعنی MAX</summary>
        public int MaxLength { get; }
        public int Precision { get; }
        public int Scale { get; }
        public string? Collation { get; }

        public static string CanonicalName(string name) => name.Trim().ToLowerInvariant() switch
        {
            "integer" => "int",
            "dec" => "decimal",
            "double precision" => "float",
            "character" => "char",
            "character varying" => "varchar",
            "national character" => "nchar",
            "national character varying" => "nvarchar",
            "sysname" => "nvarchar",
            _ => name.Trim().ToLowerInvariant(),
        };

        public bool IsStringType => Name is "char" or "varchar" or "nchar" or "nvarchar";
        public bool CanHaveCollation => IsStringType;

        /// <summary>نمایش نوع به شکل SQL، مثلا nvarchar(100) یا decimal(18,2)</summary>
        public string ToSql(bool includeCollation = false)
        {
            string result = Name switch
            {
                "char" or "varchar" or "nchar" or "nvarchar" =>
                    $"{Name}({(MaxLength < 0 ? "MAX" : MaxLength.ToString(CultureInfo.InvariantCulture))})",
                "binary" or "varbinary" =>
                    $"{Name}({(MaxLength < 0 ? "MAX" : MaxLength.ToString(CultureInfo.InvariantCulture))})",
                "decimal" or "numeric" => $"{Name}({Precision},{Scale})",
                "datetime2" or "datetimeoffset" or "time" => $"{Name}({Scale})",
                "float" => Precision > 0 && Precision != 53 ? $"float({Precision})" : "float",
                _ => Name,
            };
            if (includeCollation && !string.IsNullOrEmpty(Collation) && CanHaveCollation)
                result += $" COLLATE {Collation}";
            return result;
        }

        /// <summary>نوع CLR متناظر برای DataTable و SqlBulkCopy</summary>
        public Type ClrType => Name switch
        {
            "int" => typeof(int),
            "bigint" => typeof(long),
            "smallint" => typeof(short),
            "tinyint" => typeof(byte),
            "bit" => typeof(bool),
            "decimal" or "numeric" or "money" or "smallmoney" => typeof(decimal),
            "float" => typeof(double),
            "real" => typeof(float),
            "date" or "datetime" or "datetime2" or "smalldatetime" => typeof(DateTime),
            "datetimeoffset" => typeof(DateTimeOffset),
            "time" => typeof(TimeSpan),
            "uniqueidentifier" => typeof(Guid),
            "char" or "varchar" or "nchar" or "nvarchar" or "xml" => typeof(string),
            "binary" or "varbinary" => typeof(byte[]),
            _ => throw new NotSupportedException($"نوع داده {Name} پشتیبانی نمی‌شود."),
        };
    }

    /// <summary>اطلاعات یک ستون از جدول SQL Server (یا جدولی که قرار است ساخته شود).</summary>
    internal sealed class SqlColumnInfo
    {
        public required string Name { get; init; }
        public required SqlTypeInfo Type { get; init; }
        public bool IsNullable { get; init; } = true;
        public bool IsIdentity { get; init; }
        public bool IsComputed { get; init; }
        public bool HasDefault { get; init; }
        public bool IsRowVersion { get; init; }
        /// <summary>ستون کلید تشخیص رکورد تکراری (کلید اصلی جدول مقصد یا ستون اول جدول جدید)</summary>
        public bool IsKeyColumn { get; set; }
        public int ColumnId { get; init; }
    }

    /// <summary>تشخیص نوع داده برای جدول جدید بر اساس مقادیر CSV.</summary>
    internal static class SqlTypeInference
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        private static readonly Regex IntRegex = new(@"^-?(?:0|[1-9][0-9]*)$", RegexOptions.Compiled);
        // صفرهای ابتدایی مجاز نیستند تا کدهایی مثل "007" یا "00123" به صورت متن بمانند
        private static readonly Regex DecimalRegex = new(@"^-?(?:(?:0|[1-9][0-9]*)(?:\.[0-9]+)?|\.[0-9]+)$", RegexOptions.Compiled);
        private static readonly Regex GuidRegex = new(@"^\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?$", RegexOptions.Compiled);
        private static readonly Regex TimeRegex = new(@"^(?:[01]?[0-9]|2[0-3]):[0-5][0-9](?::[0-5][0-9](?:\.([0-9]{1,7}))?)?$", RegexOptions.Compiled);
        private static readonly Regex TimezoneSuffixRegex = new(@"(?:Z|[+-][0-9]{2}:?[0-9]{2})$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        public const int MaxStringKeyLength = 450;

        /// <summary>
        /// نوع ستون را از روی همه مقادیر غیرخالی استنتاج می‌کند.
        /// در صورت تردید، نوع محافظه‌کارانه‌تر (nvarchar) انتخاب می‌شود تا داده از دست نرود.
        /// </summary>
        public static SqlTypeInfo Infer(IReadOnlyList<string> values, bool isKeyColumn, string columnName)
        {
            var nonEmpty = new List<string>(values.Count);
            foreach (string v in values)
                if (v.Length > 0) nonEmpty.Add(v);

            if (nonEmpty.Count == 0)
                return new SqlTypeInfo("nvarchar", 255);

            var trimmed = new List<string>(nonEmpty.Count);
            bool hasNonTrimmable = false;
            foreach (string v in nonEmpty)
            {
                string t = v.Trim();
                if (t.Length == 0) { hasNonTrimmable = true; break; }
                trimmed.Add(t);
            }

            if (!hasNonTrimmable)
            {
                // bit
                bool allBool = true;
                foreach (string v in trimmed)
                {
                    if (!v.Equals("true", StringComparison.OrdinalIgnoreCase) && !v.Equals("false", StringComparison.OrdinalIgnoreCase))
                    { allBool = false; break; }
                }
                if (allBool) return new SqlTypeInfo("bit");

                // int / bigint (اعداد با صفر ابتدایی مثل کد پستی/تلفن به صورت رشته می‌مانند)
                bool allInt = true, fitsInt32 = true;
                foreach (string v in trimmed)
                {
                    if (!IntRegex.IsMatch(v) || !long.TryParse(v, NumberStyles.AllowLeadingSign, Inv, out long l))
                    { allInt = false; break; }
                    if (l < int.MinValue || l > int.MaxValue) fitsInt32 = false;
                }
                if (allInt) return new SqlTypeInfo(fitsInt32 ? "int" : "bigint");

                // decimal
                bool allDecimal = true;
                int maxIntDigits = 0, maxScale = 0;
                foreach (string v in trimmed)
                {
                    if (!DecimalRegex.IsMatch(v)) { allDecimal = false; break; }
                    string s = v[0] == '-' ? v[1..] : v;
                    int dot = s.IndexOf('.');
                    string intPart = dot >= 0 ? s[..dot] : s;
                    string fracPart = dot >= 0 ? s[(dot + 1)..] : string.Empty;
                    maxIntDigits = Math.Max(maxIntDigits, intPart.TrimStart('0').Length);
                    maxScale = Math.Max(maxScale, fracPart.Length);
                }
                if (allDecimal)
                {
                    // سقف ۲۸ رقم (ظرفیت decimal در C#) تا مقادیر در انتقال‌های بعدی هم قابل خواندن باشند؛
                    // اعداد بزرگ‌تر به صورت رشته نگه داشته می‌شوند تا داده از دست نرود.
                    int precision = Math.Max(1, maxIntDigits + maxScale);
                    if (precision <= 28)
                        return new SqlTypeInfo("decimal", precision: precision, scale: maxScale);
                }

                // uniqueidentifier
                bool allGuid = true;
                foreach (string v in trimmed)
                {
                    if (!GuidRegex.IsMatch(v)) { allGuid = false; break; }
                }
                if (allGuid) return new SqlTypeInfo("uniqueidentifier");

                // time
                bool allTime = true;
                int maxTimeScale = 0;
                foreach (string v in trimmed)
                {
                    Match m = TimeRegex.Match(v);
                    if (!m.Success) { allTime = false; break; }
                    if (m.Groups[1].Success) maxTimeScale = Math.Max(maxTimeScale, m.Groups[1].Value.Length);
                }
                if (allTime) return new SqlTypeInfo("time", scale: maxTimeScale);

                // date / datetime2
                bool allDate = true, anyTimePart = false;
                foreach (string v in trimmed)
                {
                    if (!IsDateLike(v) || !DateTime.TryParse(v, Inv, DateTimeStyles.AllowWhiteSpaces, out _))
                    { allDate = false; break; }
                    if (v.Contains(':')) anyTimePart = true;
                }
                if (allDate) return anyTimePart ? new SqlTypeInfo("datetime2", scale: 7) : new SqlTypeInfo("date");
            }

            // رشته
            int maxLength = 0;
            foreach (string v in nonEmpty)
                if (v.Length > maxLength) maxLength = v.Length;

            if (isKeyColumn)
            {
                if (maxLength > MaxStringKeyLength)
                {
                    throw new CsvImportException(
                        $"ستون کلید «{columnName}» مقدار متنی با طول {maxLength} کاراکتر دارد؛ حداکثر طول مجاز برای کلید متنی {MaxStringKeyLength} کاراکتر است.");
                }
                return new SqlTypeInfo("nvarchar", RoundUpStringLength(Math.Max(1, maxLength), isKey: true));
            }

            if (maxLength > 4000)
                return new SqlTypeInfo("nvarchar", -1);

            return new SqlTypeInfo("nvarchar", RoundUpStringLength(maxLength, isKey: false));
        }

        /// <summary>
        /// طول ستون متنی جدول جدید با کمی فاصله (۵۰، ۱۰۰، ۲۵۵، ...) انتخاب می‌شود تا در انتقال‌های بعدی
        /// مقادیر بلندتر به راحتی جا بگیرند.
        /// </summary>
        private static int RoundUpStringLength(int length, bool isKey)
        {
            int[] steps = isKey
                ? new[] { 50, 100, 255, MaxStringKeyLength }
                : new[] { 50, 100, 255, 500, 1000, 2000, 4000 };
            foreach (int step in steps)
                if (length <= step) return step;
            return isKey ? MaxStringKeyLength : 4000;
        }

        private static bool IsDateLike(string v)
        {
            if (v.Length < 6) return false;
            if (v.IndexOf('-') < 0 && v.IndexOf('/') < 0) return false;
            if (TimezoneSuffixRegex.IsMatch(v)) return false; // تاریخ با منطقه زمانی به صورت رشته نگه داشته می‌شود
            return true;
        }
    }

    /// <summary>تبدیل مقدار متنی CSV به مقدار CLR متناسب با نوع ستون مقصد، همراه با اعتبارسنجی.</summary>
    internal static class ValueParser
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        /// <summary>
        /// مقدار «NULL» بدون نقل‌قول (بدون حساسیت به بزرگی/کوچکی حروف) نشانه SQL NULL است؛
        /// مانند خروجی CSV از SSMS. اگر مقدار داخل نقل‌قول باشد ("NULL") متن واقعی NULL در نظر گرفته می‌شود.
        /// </summary>
        public static bool IsNullToken(string raw, bool isQuoted)
            => !isQuoted && raw.Length > 0 && raw.Trim().Equals("NULL", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// مقدار خالی ("") یا NULL بدون نقل‌قول به DBNull تبدیل می‌شود. در صورت نامعتبر بودن مقدار،
        /// CsvImportException با شماره خط و نام ستون پرتاب می‌شود.
        /// </summary>
        public static object ConvertValue(string raw, bool isQuoted, SqlColumnInfo column, int csvLine)
        {
            if (raw.Length == 0 || IsNullToken(raw, isQuoted))
                return DBNull.Value;

            SqlTypeInfo type = column.Type;
            string t = raw.Trim();

            try
            {
                switch (type.Name)
                {
                    case "char":
                    case "varchar":
                    case "nchar":
                    case "nvarchar":
                    {
                        if (type.MaxLength >= 0 && raw.Length > type.MaxLength)
                            throw new FormatException($"طول مقدار ({raw.Length}) بیشتر از حداکثر طول مجاز ستون ({type.MaxLength}) است");
                        return raw;
                    }
                    case "xml":
                        return raw;

                    case "bit":
                        if (t.Equals("true", StringComparison.OrdinalIgnoreCase) || t == "1") return true;
                        if (t.Equals("false", StringComparison.OrdinalIgnoreCase) || t == "0") return false;
                        throw new FormatException("مقدار مجاز: true/false یا 1/0");

                    case "tinyint":
                    {
                        long v = ParseInteger(t);
                        if (v < byte.MinValue || v > byte.MaxValue) throw new FormatException("مقدار باید بین 0 تا 255 باشد");
                        return (byte)v;
                    }
                    case "smallint":
                    {
                        long v = ParseInteger(t);
                        if (v < short.MinValue || v > short.MaxValue) throw new FormatException($"مقدار باید بین {short.MinValue} تا {short.MaxValue} باشد");
                        return (short)v;
                    }
                    case "int":
                    {
                        long v = ParseInteger(t);
                        if (v < int.MinValue || v > int.MaxValue) throw new FormatException("مقدار از محدوده int خارج است");
                        return (int)v;
                    }
                    case "bigint":
                        return ParseInteger(t);

                    case "decimal":
                    case "numeric":
                    {
                        decimal d = ParseDecimal(t);
                        if (!FitsDecimal(d, type.Precision, type.Scale))
                            throw new FormatException($"مقدار با دقت/مقیاس ستون decimal({type.Precision},{type.Scale}) سازگار نیست");
                        return d;
                    }
                    case "money":
                    case "smallmoney":
                    {
                        decimal d = ParseDecimal(t);
                        decimal limit = type.Name == "money" ? 922337203685477.5807m : 214748.3647m;
                        if (Math.Abs(d) > limit) throw new FormatException($"مقدار از محدوده {type.Name} خارج است");
                        return d;
                    }
                    case "float":
                    {
                        if (!double.TryParse(t, NumberStyles.Float, Inv, out double d) || double.IsNaN(d) || double.IsInfinity(d))
                            throw new FormatException("مقدار عدد اعشاری معتبر نیست");
                        return d;
                    }
                    case "real":
                    {
                        if (!float.TryParse(t, NumberStyles.Float, Inv, out float f) || float.IsNaN(f) || float.IsInfinity(f))
                            throw new FormatException("مقدار عدد اعشاری معتبر نیست");
                        return f;
                    }

                    case "date":
                    {
                        DateTime dt = ParseDateTime(t);
                        return dt.Date;
                    }
                    case "datetime":
                    {
                        DateTime dt = ParseDateTime(t);
                        if (dt < new DateTime(1753, 1, 1) || dt > new DateTime(9999, 12, 31, 23, 59, 59, 997))
                            throw new FormatException("مقدار باید بین 1753-01-01 و 9999-12-31 باشد");
                        return dt;
                    }
                    case "smalldatetime":
                    {
                        DateTime dt = ParseDateTime(t);
                        if (dt < new DateTime(1900, 1, 1) || dt >= new DateTime(2079, 6, 7))
                            throw new FormatException("مقدار باید بین 1900-01-01 و 2079-06-06 باشد");
                        return new DateTime(dt.Year, dt.Month, dt.Day, dt.Hour, dt.Minute, 0);
                    }
                    case "datetime2":
                        return ParseDateTime(t);

                    case "datetimeoffset":
                    {
                        if (!DateTimeOffset.TryParse(t, Inv, DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset dto))
                            throw new FormatException("تاریخ و زمان با منطقه زمانی معتبر نیست");
                        return dto;
                    }
                    case "time":
                    {
                        if (!TimeSpan.TryParse(t, Inv, out TimeSpan ts) || ts < TimeSpan.Zero || ts >= TimeSpan.FromDays(1))
                            throw new FormatException("ساعت معتبر نیست (قالب صحیح: HH:mm:ss)");
                        return ts;
                    }
                    case "uniqueidentifier":
                    {
                        if (!Guid.TryParse(t, out Guid g))
                            throw new FormatException("شناسه GUID معتبر نیست");
                        return g;
                    }
                    case "binary":
                    case "varbinary":
                    {
                        byte[] bytes;
                        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                            bytes = System.Convert.FromHexString(t[2..]);
                        else
                            bytes = System.Convert.FromBase64String(t);
                        if (type.MaxLength >= 0 && bytes.Length > type.MaxLength)
                            throw new FormatException($"طول داده ({bytes.Length} بایت) بیشتر از حداکثر طول مجاز ({type.MaxLength} بایت) است");
                        return bytes;
                    }
                    default:
                        throw new NotSupportedException($"نوع داده {type.Name} پشتیبانی نمی‌شود.");
                }
            }
            catch (Exception ex) when (ex is FormatException or OverflowException or ArgumentException)
            {
                string shown = raw.Length <= 60 ? raw : raw[..60] + "…";
                string valueText = raw.Length == 0 ? "خالی" : $"«{shown}»";
                throw new CsvImportException(
                    $"خط {csvLine}: مقدار {valueText} برای ستون «{column.Name}» با نوع {type.ToSql()} معتبر نیست. {ex.Message}");
            }
        }

        private static long ParseInteger(string t)
        {
            if (!long.TryParse(t, NumberStyles.AllowLeadingSign, Inv, out long v))
                throw new FormatException("عدد صحیح معتبر نیست");
            return v;
        }

        private static decimal ParseDecimal(string t)
        {
            if (!decimal.TryParse(t, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, Inv, out decimal d))
                throw new FormatException("عدد اعشاری معتبر نیست");
            return d;
        }

        private static DateTime ParseDateTime(string t)
        {
            // اگر مقدار منطقه زمانی داشته باشد، ساعت نوشته‌شده بدون تبدیل به وقت محلی نگه داشته می‌شود
            if (HasTimezoneSuffix(t))
            {
                if (!DateTimeOffset.TryParse(t, Inv, DateTimeStyles.AllowWhiteSpaces, out DateTimeOffset dto))
                    throw new FormatException("تاریخ و زمان معتبر نیست");
                return dto.DateTime;
            }
            if (!DateTime.TryParse(t, Inv, DateTimeStyles.AllowWhiteSpaces, out DateTime dt))
                throw new FormatException("تاریخ و زمان معتبر نیست");
            return dt;
        }

        private static bool HasTimezoneSuffix(string t)
            => Regex.IsMatch(t, @"(?:Z|[+-][0-9]{2}:?[0-9]{2})$", RegexOptions.IgnoreCase);

        /// <summary>بررسی سازگاری مقدار decimal با precision و scale ستون مقصد</summary>
        private static bool FitsDecimal(decimal value, int precision, int scale)
        {
            if (precision <= 0) return true;
            if (scale <= 28 && decimal.Round(value, scale) != value) return false;

            int intDigitsAllowed = precision - scale;
            if (intDigitsAllowed <= 0)
            {
                // فقط مقادیر کوچکتر از 1 مجازند (مثلا decimal(2,2): -0.99 تا 0.99)
                return Math.Abs(value) < 1m;
            }
            if (intDigitsAllowed >= 29) return true; // هر decimal در C# جا می‌شود
            decimal limit = 1m;
            for (int i = 0; i < intDigitsAllowed; i++) limit *= 10m;
            return Math.Abs(value) < limit;
        }
    }
}
