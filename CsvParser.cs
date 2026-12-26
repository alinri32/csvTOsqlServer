using System.Globalization;
using System.Text;

namespace csvTOsqlServer
{
    /// <summary>
    /// یک رکورد داده از فایل CSV (به همراه شماره خط فیزیکی شروع رکورد در فایل).
    /// </summary>
    internal sealed class CsvRecord
    {
        public CsvRecord(int lineNumber, string[] fields, bool[] quoted)
        {
            LineNumber = lineNumber;
            Fields = fields;
            Quoted = quoted;
        }

        public int LineNumber { get; }
        public string[] Fields { get; }
        /// <summary>برای هر فیلد مشخص می‌کند که آیا مقدار داخل نقل‌قول ("...") بوده است یا نه</summary>
        public bool[] Quoted { get; }
    }

    /// <summary>
    /// خروجی پارس کامل یک فایل CSV: نام ستون‌ها (ردیف اول) و ردیف‌های داده.
    /// </summary>
    internal sealed class CsvDocument
    {
        public CsvDocument(char delimiter, string encodingName, string[] headers, List<CsvRecord> rows)
        {
            Delimiter = delimiter;
            EncodingName = encodingName;
            Headers = headers;
            Rows = rows;
        }

        public char Delimiter { get; }
        public string EncodingName { get; }
        public string[] Headers { get; }
        public List<CsvRecord> Rows { get; }
    }

    /// <summary>
    /// پارسر CSV سازگار با RFC 4180: پشتیبانی از فیلدهای نقل‌قول‌دار،
    /// کاما/نقطه‌ویرگول/تب داخل نقل‌قول و خط جدید داخل فیلد.
    /// </summary>
    internal static class CsvParser
    {
        private static readonly char[] CandidateDelimiters = { ',', ';', '\t' };

        static CsvParser()
        {
            // برای پشتیبانی از کدپیج‌های ANSI (مثل Windows-1256) در .NET
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        }

        public static CsvDocument Load(string path)
        {
            byte[] bytes = File.ReadAllBytes(path);
            if (bytes.Length == 0)
                throw new CsvImportException("فایل CSV خالی است.");

            var (encoding, encodingName) = DetectEncoding(bytes);
            string text = encoding.GetString(bytes);

            // حذف BOM در صورت وجود (برخی انکودینگ‌ها BOM را در رشته نگه می‌دارند)
            if (text.Length > 0 && text[0] == '\uFEFF')
                text = text[1..];

            char delimiter = DetectDelimiter(text);
            List<RawRecord> raw = ParseRecords(text, delimiter);
            if (raw.Count == 0)
                throw new CsvImportException("فایل CSV خالی است یا فقط شامل خطوط خالی است.");

            string[] headers = raw[0].Fields;
            int headerLine = raw[0].LineNumber;

            if (headers.Length == 0)
                throw new CsvImportException("ردیف اول فایل CSV باید نام ستون‌ها باشد.");

            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < headers.Length; i++)
            {
                if (headers[i].Length == 0)
                    throw new CsvImportException($"نام ستون شماره {i + 1} در ردیف اول (خط {headerLine}) خالی است.");
                if (headers[i].Length > 128)
                    throw new CsvImportException($"نام ستون «{Shorten(headers[i])}» در ردیف اول بیشتر از ۱۲۸ کاراکتر است.");
                if (!seen.Add(headers[i]))
                    throw new CsvImportException($"نام ستون «{headers[i]}» در ردیف اول تکراری است.");
            }

            var rows = new List<CsvRecord>(Math.Max(0, raw.Count - 1));
            for (int r = 1; r < raw.Count; r++)
            {
                RawRecord rec = raw[r];
                if (rec.Fields.Length != headers.Length)
                {
                    throw new CsvImportException(
                        $"خط {rec.LineNumber}: تعداد ستون‌ها ({rec.Fields.Length}) با تعداد ستون‌های ردیف اول ({headers.Length}) برابر نیست.");
                }
                rows.Add(new CsvRecord(rec.LineNumber, rec.Fields, rec.QuotedFields));
            }

            return new CsvDocument(delimiter, encodingName, headers, rows);
        }

        private static string Shorten(string value, int max = 40)
            => value.Length <= max ? value : value[..max] + "…";

        private static (Encoding Encoding, string Name) DetectEncoding(byte[] b)
        {
            // BOM ها (ترتیب بررسی مهم است: UTF-32 LE قبل از UTF-16 LE)
            if (b.Length >= 4 && b[0] == 0xFF && b[1] == 0xFE && b[2] == 0x00 && b[3] == 0x00)
                return (new UTF32Encoding(false, true), "UTF-32 LE");
            if (b.Length >= 4 && b[0] == 0x00 && b[1] == 0x00 && b[2] == 0xFE && b[3] == 0xFF)
                return (new UTF32Encoding(true, true), "UTF-32 BE");
            if (b.Length >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF)
                return (new UTF8Encoding(true), "UTF-8 (BOM)");
            if (b.Length >= 2 && b[0] == 0xFF && b[1] == 0xFE)
                return (new UnicodeEncoding(false, true), "UTF-16 LE");
            if (b.Length >= 2 && b[0] == 0xFE && b[1] == 0xFF)
                return (new UnicodeEncoding(true, true), "UTF-16 BE");

            // بدون BOM: اگر بایت‌ها UTF-8 معتبر باشند UTF-8، در غیر این صورت ANSI سیستم
            try
            {
                var strictUtf8 = new UTF8Encoding(false, throwOnInvalidBytes: true);
                strictUtf8.GetString(b);
                return (new UTF8Encoding(false), "UTF-8");
            }
            catch (DecoderFallbackException)
            {
                int ansiCodePage = CultureInfo.CurrentCulture.TextInfo.ANSICodePage;
                if (ansiCodePage == 0) ansiCodePage = 1252;
                try
                {
                    Encoding ansi = Encoding.GetEncoding(ansiCodePage);
                    return (ansi, $"ANSI (CP{ansiCodePage})");
                }
                catch (Exception)
                {
                    return (Encoding.Latin1, "Latin1");
                }
            }
        }

        private static char DetectDelimiter(string text)
        {
            string firstLine = FirstNonEmptyLine(text);
            if (firstLine.Length == 0) return ',';

            char best = ',';
            int bestCount = 1;
            foreach (char candidate in CandidateDelimiters)
            {
                int count = CountFieldsInLine(firstLine, candidate);
                if (count > bestCount)
                {
                    bestCount = count;
                    best = candidate;
                }
            }
            return best;
        }

        private static string FirstNonEmptyLine(string text)
        {
            int start = 0;
            while (start < text.Length)
            {
                int end = start;
                while (end < text.Length && text[end] != '\r' && text[end] != '\n') end++;
                if (end > start) return text[start..end];
                // رد کردن خط خالی
                if (end < text.Length && text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n') end++;
                start = end + 1;
            }
            return string.Empty;
        }

        private static int CountFieldsInLine(string line, char delimiter)
        {
            int fields = 1;
            bool inQuotes = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"')
                {
                    if (inQuotes && i + 1 < line.Length && line[i + 1] == '"') { i++; continue; }
                    inQuotes = !inQuotes;
                }
                else if (c == delimiter && !inQuotes)
                {
                    fields++;
                }
            }
            return fields;
        }

        private sealed class RawRecord
        {
            public RawRecord(int lineNumber, string[] fields, bool[] quotedFields)
            {
                LineNumber = lineNumber;
                Fields = fields;
                QuotedFields = quotedFields;
            }

            public int LineNumber { get; }
            public string[] Fields { get; }
            public bool[] QuotedFields { get; }
        }

        private static List<RawRecord> ParseRecords(string text, char delimiter)
        {
            var records = new List<RawRecord>();
            var fields = new List<string>();
            var quotedFlags = new List<bool>();
            var sb = new StringBuilder();

            bool inQuotes = false;
            bool fieldWasQuoted = false;
            bool recordHasContent = false;
            int line = 1;
            int recordStartLine = 1;
            int quoteStartLine = 0;

            void EndField()
            {
                // فیلدهای بدون نقل‌قول: فاصله‌های ابتدا و انتها حذف می‌شوند؛ داخل نقل‌قول دست‌نخورده می‌ماند
                fields.Add(fieldWasQuoted ? sb.ToString() : sb.ToString().Trim(' ', '\t'));
                quotedFlags.Add(fieldWasQuoted);
                sb.Clear();
                fieldWasQuoted = false;
            }

            void EndRecord()
            {
                // خطوط کاملاً خالی (یا فقط فاصله) نادیده گرفته می‌شوند
                bool hasContent = recordHasContent || fields.Count > 0 || fieldWasQuoted;
                EndField();
                if (hasContent)
                {
                    records.Add(new RawRecord(recordStartLine, fields.ToArray(), quotedFlags.ToArray()));
                }
                fields.Clear();
                quotedFlags.Clear();
                recordHasContent = false;
            }

            int i = 0;
            while (i < text.Length)
            {
                char c = text[i];

                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"')
                        {
                            sb.Append('"');
                            i += 2;
                            continue;
                        }
                        inQuotes = false;
                        i++;
                        continue;
                    }

                    if (c == '\r' || c == '\n')
                    {
                        // خط جدید داخل فیلد نقل‌قول‌دار: نرمال‌سازی به \n
                        if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                        sb.Append('\n');
                        line++;
                        i++;
                        continue;
                    }

                    sb.Append(c);
                    i++;
                    continue;
                }

                if (c == '"' && sb.Length == 0 && !fieldWasQuoted)
                {
                    inQuotes = true;
                    fieldWasQuoted = true;
                    recordHasContent = true;
                    quoteStartLine = line;
                    i++;
                    continue;
                }

                if (c == delimiter)
                {
                    EndField();
                    recordHasContent = true;
                    i++;
                    continue;
                }

                if (c == '\r' || c == '\n')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    EndRecord();
                    line++;
                    recordStartLine = line;
                    i++;
                    continue;
                }

                sb.Append(c);
                if (!char.IsWhiteSpace(c)) recordHasContent = true;
                i++;
            }

            if (inQuotes)
            {
                throw new CsvImportException($"خط {quoteStartLine}: علامت نقل‌قول («\"») باز شده اما بسته نشده است.");
            }

            // رکورد پایانی بدون خط جدید
            if (recordHasContent || fields.Count > 0 || fieldWasQuoted)
            {
                EndRecord();
            }

            return records;
        }
    }
}
