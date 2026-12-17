using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace Pharmacy.Core
{
    // Report download generators — no external libraries (net48 / Win7 safe):
    // hand-rolled PDF (built-in Helvetica), hand-rolled .xlsx (zip of XML), CSV.
    public static class ReportExport
    {
        private static string N(decimal v) { return Money.Round(v).ToString("#,##0.00", CultureInfo.InvariantCulture); }
        private static string Plain(decimal v) { return Money.Round(v).ToString("0.00", CultureInfo.InvariantCulture); }
        private static string Rs(decimal v) { return "Rs " + N(v); }

        // ---------------- CSV ----------------
        private static string CsvCell(string s, bool isNumber)
        {
            s = s ?? "";
            // Formula injection: naam "=2+5" / "@SUM(...)" / "+cmd"
            // se shuru ho to Excel use formula samajh kar chalata
            // hai. Aage apostrophe lagane se text hi rehta hai.
            // Asal number (negative balance waghera) par nahi —
            // wo number hi rehna chahiye.
            if (!isNumber)
            {
                string t = s.TrimStart();
                if (t.Length > 0 && "=+-@|%\t\r".IndexOf(t[0]) >= 0)
                    s = "'" + s;
            }
            if (s.IndexOfAny(new[] { ',', '"', '\n', '\r' }) < 0) return s;
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        }
        private static void CsvRow(StringBuilder sb, params object[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) sb.Append(',');
                var c = cells[i];
                bool isNumber = c is decimal || c is int || c is long;
                sb.Append(CsvCell(c is decimal ? Plain((decimal)c)
                    : Convert.ToString(c, CultureInfo.InvariantCulture), isNumber));
            }
            sb.Append("\r\n");
        }

        public static string ToCsv(ReportData r)
        {
            var sb = new StringBuilder();
            if (!string.IsNullOrWhiteSpace(r.PharmacyName)) CsvRow(sb, r.PharmacyName.Trim());
            if (!string.IsNullOrEmpty(r.PharmacyAddress)) CsvRow(sb, r.PharmacyAddress);
            if (!string.IsNullOrEmpty(r.PharmacyPhone)) CsvRow(sb, "Phone", r.PharmacyPhone);
            CsvRow(sb, r.Title, r.PeriodLabel);
            CsvRow(sb, "Generated", r.Generated.ToString("dd MMM yyyy hh:mm tt", CultureInfo.InvariantCulture));
            sb.Append("\r\n");
            CsvRow(sb, "SUMMARY");
            CsvRow(sb, "Total Sales", r.Sales);
            CsvRow(sb, "Bills", r.Bills);
            CsvRow(sb, "Gross", r.Gross);
            CsvRow(sb, "Discount", r.Discount);
            CsvRow(sb, "Sales Tax", r.SalesTax);
            CsvRow(sb, "GST (sale)", r.Gst);
            CsvRow(sb, "GST (purchase)", r.PurchaseGst);
            if (r.IncludeProfit) CsvRow(sb, "Profit (Munafa)", r.Profit);
            CsvRow(sb, "Cash In", r.CashIn);
            CsvRow(sb, "Cash Out", r.CashOut);
            CsvRow(sb, "Expense", r.Expense);
            if (r.IncludeProfit) CsvRow(sb, "Net Profit", r.NetProfit);
            CsvRow(sb, "Retail Sales", r.WalkInSales, "Bills", r.WalkInBills);
            CsvRow(sb, "Wholesale Sales", r.WholesaleSales, "Bills", r.WholesaleBills);
            CsvRow(sb, "Returns", r.ReturnsAmount, "Count", r.ReturnsCount);
            CsvRow(sb, "Party Udhaar (total balance)", r.TotalUdhaar);
            sb.Append("\r\n");

            CsvRow(sb, "DAY BY DAY");
            if (r.IncludeProfit) CsvRow(sb, "Date", "Bills", "Sales", "Discount", "Sales Tax", "GST", "Returns", "Profit");
            else CsvRow(sb, "Date", "Bills", "Sales", "Discount", "Sales Tax", "GST", "Returns");
            foreach (var d in r.Days)
            {
                if (r.IncludeProfit)
                    CsvRow(sb, d.Date.ToString("yyyy-MM-dd"), d.Bills, d.Sales, d.Discount, d.SalesTax, d.Gst, d.ReturnsAmount, d.Profit);
                else
                    CsvRow(sb, d.Date.ToString("yyyy-MM-dd"), d.Bills, d.Sales, d.Discount, d.SalesTax, d.Gst, d.ReturnsAmount);
            }
            if (r.IncludeProfit) CsvRow(sb, "TOTAL", r.Bills, r.Sales, r.Discount, r.SalesTax, r.Gst, r.ReturnsAmount, r.Profit);
            else CsvRow(sb, "TOTAL", r.Bills, r.Sales, r.Discount, r.SalesTax, r.Gst, r.ReturnsAmount);
            sb.Append("\r\n");

            if (r.BillList.Count > 0)
            {
                CsvRow(sb, "BILLS");
                CsvRow(sb, "Bill No", "Time", "Type", "Customer / Party", "Total", "Discount", "Sales Tax", "GST", "Status");
                foreach (var b in r.BillList)
                    CsvRow(sb, b.BillNo, b.Date.ToString("hh:mm tt", CultureInfo.InvariantCulture),
                        b.Type == BillType.Wholesale ? "Wholesale" : "Retail", b.Customer,
                        b.Total, b.Discount, b.SalesTax, b.Gst, b.Status);
                sb.Append("\r\n");
            }

            if (r.TopMedicines.Count > 0)
            {
                CsvRow(sb, "TOP MEDICINES");
                CsvRow(sb, "Medicine", "Units Sold", "Amount");
                foreach (var m in r.TopMedicines) CsvRow(sb, m.Name, m.Units, m.Amount);
                sb.Append("\r\n");
            }

            if (r.PartyBalances.Count > 0)
            {
                CsvRow(sb, "PARTY UDHAAR");
                CsvRow(sb, "Party", "Phone", "Balance");
                foreach (var p in r.PartyBalances) CsvRow(sb, p.Name, p.Phone, p.Balance);
                CsvRow(sb, "TOTAL UDHAAR", "", r.TotalUdhaar);
            }
            CsvRow(sb, "Powered by MOOSApro");
            return sb.ToString();
        }

        // ---------------- Excel (.xlsx) ----------------
        // Minimal OOXML writer: inline strings + numeric cells + a few styles.
        private class XCell
        {
            public string Text; public decimal? Num; public int Style; // 0 normal 1 header 2 title 3 bold 4 money 5 money-bold
            public XCell(string t, int s = 0) { Text = t; Style = s; }
            public XCell(decimal n, bool bold = false) { Num = n; Style = bold ? 5 : 4; }
            public XCell(int n, bool bold = false) { Num = n; Style = bold ? 3 : 0; }
        }
        private class XSheet
        {
            public string Name; public double[] Widths;
            public List<List<XCell>> Rows = new List<List<XCell>>();
            public void Add(params XCell[] cells) { Rows.Add(new List<XCell>(cells)); }
            public void Blank() { Rows.Add(new List<XCell>()); }
        }
        private static string Xml(string s)
        {
            // XML 1.0 mein control characters (tab/newline ke
            // ilawa) jaiz nahi — naam mein aa jayen to Excel file
            // khulti hi nahi thi. Wo hata kar baqi escape karen.
            s = s ?? "";
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c < 0x20 && c != '\t' && c != '\n' && c != '\r') continue;
                if (c == '\uFFFE' || c == '\uFFFF') continue;
                if (char.IsHighSurrogate(c))
                {
                    if (i + 1 >= s.Length || !char.IsLowSurrogate(s[i + 1])) continue;
                    sb.Append(c); sb.Append(s[++i]); continue;
                }
                if (char.IsLowSurrogate(c)) continue;
                sb.Append(c);
            }
            return sb.ToString().Replace("&", "&amp;").Replace("<", "&lt;")
                     .Replace(">", "&gt;").Replace("\"", "&quot;");
        }
        private static string ColName(int i)
        {
            string s = ""; i++;
            while (i > 0) { int m = (i - 1) % 26; s = (char)('A' + m) + s; i = (i - 1) / 26; }
            return s;
        }

        public static byte[] ToXlsx(ReportData r)
        {
            var sheets = new List<XSheet>();

            var sum = new XSheet { Name = "Summary", Widths = new[] { 34.0, 20, 16, 16 } };
            if (!string.IsNullOrWhiteSpace(r.PharmacyName)) sum.Add(new XCell(r.PharmacyName.Trim(), 2));
            if (!string.IsNullOrEmpty(r.PharmacyAddress)) sum.Add(new XCell(r.PharmacyAddress));
            if (!string.IsNullOrEmpty(r.PharmacyPhone)) sum.Add(new XCell("Phone: " + r.PharmacyPhone));
            sum.Add(new XCell(r.Title + " — " + r.PeriodLabel, 3));
            sum.Add(new XCell("Generated: " + r.Generated.ToString("dd MMM yyyy hh:mm tt", CultureInfo.InvariantCulture)));
            sum.Blank();
            sum.Add(new XCell("Total Sales", 3), new XCell(r.Sales, true));
            sum.Add(new XCell("Bills"), new XCell(r.Bills));
            sum.Add(new XCell("Gross"), new XCell(r.Gross));
            sum.Add(new XCell("Discount"), new XCell(r.Discount));
            sum.Add(new XCell("Sales Tax"), new XCell(r.SalesTax));
            sum.Add(new XCell("GST (sale)"), new XCell(r.Gst));
            sum.Add(new XCell("GST (purchase)"), new XCell(r.PurchaseGst));
            if (r.IncludeProfit) sum.Add(new XCell("Profit (Munafa)", 3), new XCell(r.Profit, true));
            sum.Add(new XCell("Cash In"), new XCell(r.CashIn));
            sum.Add(new XCell("Cash Out"), new XCell(r.CashOut));
            sum.Add(new XCell("Expense"), new XCell(r.Expense));
            if (r.IncludeProfit) sum.Add(new XCell("Net Profit", 3), new XCell(r.NetProfit, true));
            sum.Add(new XCell("Retail Sales"), new XCell(r.WalkInSales), new XCell("Bills"), new XCell(r.WalkInBills));
            sum.Add(new XCell("Wholesale Sales"), new XCell(r.WholesaleSales), new XCell("Bills"), new XCell(r.WholesaleBills));
            sum.Add(new XCell("Returns"), new XCell(r.ReturnsAmount), new XCell("Count"), new XCell(r.ReturnsCount));
            sum.Add(new XCell("Party Udhaar (total)", 3), new XCell(r.TotalUdhaar, true));
            sum.Blank();
            sum.Add(new XCell("Powered by MOOSApro"));
            sheets.Add(sum);

            var day = new XSheet { Name = "Day by Day", Widths = new[] { 16.0, 10, 16, 14, 14, 14, 14, 16 } };
            day.Add(new XCell("Date", 1), new XCell("Bills", 1), new XCell("Sales", 1),
                    new XCell("Discount", 1), new XCell("Sales Tax", 1), new XCell("GST", 1),
                    new XCell("Returns", 1),
                    new XCell(r.IncludeProfit ? "Profit" : "", 1));
            foreach (var d in r.Days)
                day.Add(new XCell(d.Date.ToString("yyyy-MM-dd")), new XCell(d.Bills), new XCell(d.Sales),
                        new XCell(d.Discount), new XCell(d.SalesTax), new XCell(d.Gst),
                        new XCell(d.ReturnsAmount),
                        r.IncludeProfit ? new XCell(d.Profit) : new XCell(""));
            day.Add(new XCell("TOTAL", 3), new XCell(r.Bills, true), new XCell(r.Sales, true),
                    new XCell(r.Discount, true), new XCell(r.SalesTax, true), new XCell(r.Gst, true),
                    new XCell(r.ReturnsAmount, true),
                    r.IncludeProfit ? new XCell(r.Profit, true) : new XCell(""));
            sheets.Add(day);

            if (r.BillList.Count > 0)
            {
                var bills = new XSheet { Name = "Bills", Widths = new[] { 12.0, 12, 14, 34, 16, 14, 14, 14, 14 } };
                bills.Add(new XCell("Bill No", 1), new XCell("Time", 1), new XCell("Type", 1),
                          new XCell("Customer / Party", 1), new XCell("Total", 1), new XCell("Discount", 1),
                          new XCell("Sales Tax", 1), new XCell("GST", 1), new XCell("Status", 1));
                foreach (var b in r.BillList)
                    bills.Add(new XCell((int)b.BillNo),
                              new XCell(b.Date.ToString("hh:mm tt", CultureInfo.InvariantCulture)),
                              new XCell(b.Type == BillType.Wholesale ? "Wholesale" : "Retail"),
                              new XCell(b.Customer), new XCell(b.Total), new XCell(b.Discount),
                              new XCell(b.SalesTax), new XCell(b.Gst), new XCell(b.Status));
                sheets.Add(bills);
            }

            if (r.TopMedicines.Count > 0)
            {
                var top = new XSheet { Name = "Top Medicines", Widths = new[] { 44.0, 14, 16 } };
                top.Add(new XCell("Medicine", 1), new XCell("Units Sold", 1), new XCell("Amount", 1));
                foreach (var m in r.TopMedicines)
                    top.Add(new XCell(m.Name), new XCell(m.Units), new XCell(m.Amount));
                sheets.Add(top);
            }

            if (r.PartyBalances.Count > 0)
            {
                var party = new XSheet { Name = "Party Udhaar", Widths = new[] { 38.0, 18, 16 } };
                party.Add(new XCell("Party", 1), new XCell("Phone", 1), new XCell("Balance", 1));
                foreach (var p in r.PartyBalances)
                    party.Add(new XCell(p.Name), new XCell(p.Phone ?? ""), new XCell(p.Balance));
                party.Add(new XCell("TOTAL UDHAAR", 3), new XCell(""), new XCell(r.TotalUdhaar, true));
                sheets.Add(party);
            }

            using (var ms = new MemoryStream())
            {
                using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, true))
                {
                    WriteZip(zip, "[Content_Types].xml", ContentTypes(sheets.Count));
                    WriteZip(zip, "_rels/.rels",
                        "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                        "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                        "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
                    WriteZip(zip, "xl/workbook.xml", WorkbookXml(sheets));
                    WriteZip(zip, "xl/_rels/workbook.xml.rels", WorkbookRels(sheets.Count));
                    WriteZip(zip, "xl/styles.xml", StylesXml);
                    for (int i = 0; i < sheets.Count; i++)
                        WriteZip(zip, "xl/worksheets/sheet" + (i + 1) + ".xml", SheetXml(sheets[i]));
                }
                return ms.ToArray();
            }
        }

        private static void WriteZip(ZipArchive zip, string name, string content)
        {
            var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
            using (var w = new StreamWriter(entry.Open(), new UTF8Encoding(false)))
                w.Write(content);
        }
        private static string ContentTypes(int sheetCount)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                "<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>" +
                "<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>");
            for (int i = 1; i <= sheetCount; i++)
                sb.Append("<Override PartName=\"/xl/worksheets/sheet").Append(i)
                  .Append(".xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
            return sb.Append("</Types>").ToString();
        }
        private static string WorkbookXml(List<XSheet> sheets)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\" " +
                "xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\"><sheets>");
            for (int i = 0; i < sheets.Count; i++)
                sb.Append("<sheet name=\"").Append(Xml(sheets[i].Name)).Append("\" sheetId=\"").Append(i + 1)
                  .Append("\" r:id=\"rId").Append(i + 1).Append("\"/>");
            return sb.Append("</sheets></workbook>").ToString();
        }
        private static string WorkbookRels(int sheetCount)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">");
            for (int i = 1; i <= sheetCount; i++)
                sb.Append("<Relationship Id=\"rId").Append(i)
                  .Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet\" Target=\"worksheets/sheet")
                  .Append(i).Append(".xml\"/>");
            sb.Append("<Relationship Id=\"rId").Append(sheetCount + 1)
              .Append("\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles\" Target=\"styles.xml\"/>");
            return sb.Append("</Relationships>").ToString();
        }
        private const string StylesXml =
            "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
            "<styleSheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">" +
            "<numFmts count=\"1\"><numFmt numFmtId=\"164\" formatCode=\"#,##0.00\"/></numFmts>" +
            "<fonts count=\"4\">" +
            "<font><sz val=\"11\"/><name val=\"Calibri\"/></font>" +
            "<font><b/><sz val=\"11\"/><color rgb=\"FFFFFFFF\"/><name val=\"Calibri\"/></font>" +
            "<font><b/><sz val=\"15\"/><color rgb=\"FF084A40\"/><name val=\"Calibri\"/></font>" +
            "<font><b/><sz val=\"11\"/><name val=\"Calibri\"/></font></fonts>" +
            "<fills count=\"3\"><fill><patternFill patternType=\"none\"/></fill>" +
            "<fill><patternFill patternType=\"gray125\"/></fill>" +
            "<fill><patternFill patternType=\"solid\"><fgColor rgb=\"FF0A5C4F\"/></patternFill></fill></fills>" +
            "<borders count=\"1\"><border/></borders>" +
            "<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>" +
            "<cellXfs count=\"6\">" +
            "<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>" +              // 0 normal
            "<xf numFmtId=\"0\" fontId=\"1\" fillId=\"2\" borderId=\"0\" xfId=\"0\" applyFont=\"1\" applyFill=\"1\"/>" + // 1 header
            "<xf numFmtId=\"0\" fontId=\"2\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" + // 2 title
            "<xf numFmtId=\"0\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyFont=\"1\"/>" + // 3 bold
            "<xf numFmtId=\"164\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"/>" + // 4 money
            "<xf numFmtId=\"164\" fontId=\"3\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\"/>" + // 5 money bold
            "</cellXfs><cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>";
        private static string SheetXml(XSheet sheet)
        {
            var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>" +
                "<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");
            if (sheet.Widths != null)
            {
                sb.Append("<cols>");
                for (int i = 0; i < sheet.Widths.Length; i++)
                    sb.Append("<col min=\"").Append(i + 1).Append("\" max=\"").Append(i + 1)
                      .Append("\" width=\"").Append(sheet.Widths[i].ToString(CultureInfo.InvariantCulture))
                      .Append("\" customWidth=\"1\"/>");
                sb.Append("</cols>");
            }
            sb.Append("<sheetData>");
            for (int r = 0; r < sheet.Rows.Count; r++)
            {
                sb.Append("<row r=\"").Append(r + 1).Append("\">");
                var row = sheet.Rows[r];
                for (int c = 0; c < row.Count; c++)
                {
                    var cell = row[c];
                    string refName = ColName(c) + (r + 1);
                    if (cell.Num.HasValue)
                        sb.Append("<c r=\"").Append(refName).Append("\" s=\"").Append(cell.Style)
                          .Append("\"><v>").Append(cell.Num.Value.ToString(CultureInfo.InvariantCulture)).Append("</v></c>");
                    else if (!string.IsNullOrEmpty(cell.Text))
                        sb.Append("<c r=\"").Append(refName).Append("\" s=\"").Append(cell.Style)
                          .Append("\" t=\"inlineStr\"><is><t xml:space=\"preserve\">").Append(Xml(cell.Text))
                          .Append("</t></is></c>");
                }
                sb.Append("</row>");
            }
            return sb.Append("</sheetData></worksheet>").ToString();
        }

        // ---------------- PDF ----------------
        // Hand-rolled PDF 1.4, A4, built-in Helvetica (no font embedding, no libs).
        private const double PageW = 595.28, PageH = 841.89, Margin = 42;
        private static readonly string Teal800 = "0.031 0.290 0.251";   // #084A40
        private static readonly string Teal600 = "0.051 0.447 0.388";   // #0D7263
        private static readonly string Mint = "0.890 0.949 0.925";      // #E3F2EC
        private static readonly string Mint50 = "0.941 0.969 0.953";    // #F0F7F3
        private static readonly string Ink = "0.071 0.192 0.169";       // #12312B
        private static readonly string Muted = "0.357 0.447 0.424";     // #5B726C
        private static readonly string LineC = "0.863 0.910 0.886";     // #DCE8E2

        private class PdfDoc
        {
            public List<StringBuilder> Pages = new List<StringBuilder>();
            public StringBuilder Cur;
            public double Y; // cursor, measured from top
            public ReportData R;
            public double ContentW { get { return PageW - Margin * 2; } }

            public void NewPage(bool first)
            {
                Cur = new StringBuilder();
                Pages.Add(Cur);
                if (first)
                {
                    Rect(0, 0, PageW, 92, Teal800);
                    Rect(0, 92, PageW, 5, Teal600);
                    // Naam optional: khaali ho to naam wali line nahi, address/
                    // phone upar se shuru — header mein khaali gap nahi banta.
                    double y = 40;
                    if (!string.IsNullOrWhiteSpace(R.PharmacyName))
                    {
                        Text(Margin, 34, Fit(R.PharmacyName.Trim(), 21, true, ContentW - 170), 21, true, "1 1 1");
                        y = 52;
                    }
                    if (!string.IsNullOrEmpty(R.PharmacyAddress))
                    { Text(Margin, y, Fit(R.PharmacyAddress, 10.5, false, ContentW - 170), 10.5, false, "0.80 0.90 0.86"); y += 14; }
                    if (!string.IsNullOrEmpty(R.PharmacyPhone))
                        Text(Margin, y, "Phone: " + R.PharmacyPhone, 10.5, false, "0.80 0.90 0.86");
                    TextRight(PageW - Margin, 34, R.Title, 16, true, "1 1 1");
                    TextRight(PageW - Margin, 52, R.PeriodLabel, 11, false, "0.80 0.90 0.86");
                    TextRight(PageW - Margin, 68,
                        "Generated: " + R.Generated.ToString("dd MMM yyyy hh:mm tt", CultureInfo.InvariantCulture),
                        9.5, false, "0.65 0.80 0.75");
                    Y = 118;
                }
                else
                {
                    Text(Margin, 36, Fit(string.IsNullOrWhiteSpace(R.PharmacyName)
                        ? R.Title : R.PharmacyName.Trim() + " — " + R.Title,
                        12, true, ContentW - 160), 12, true, Teal800);
                    TextRight(PageW - Margin, 36, R.PeriodLabel, 10, false, Muted);
                    Line(Margin, 46, PageW - Margin, 46, LineC, 1);
                    Y = 64;
                }
            }

            public void Ensure(double h)
            {
                if (Y + h > PageH - 52) NewPage(false);
            }
            public void Rect(double x, double yTop, double w, double h, string color)
            {
                Cur.Append(color).Append(" rg ")
                   .Append(F(x)).Append(' ').Append(F(PageH - yTop - h)).Append(' ')
                   .Append(F(w)).Append(' ').Append(F(h)).Append(" re f\n");
            }
            public void Line(double x1, double yTop, double x2, double yTop2, string color, double width)
            {
                Cur.Append(color).Append(" RG ").Append(F(width)).Append(" w ")
                   .Append(F(x1)).Append(' ').Append(F(PageH - yTop)).Append(" m ")
                   .Append(F(x2)).Append(' ').Append(F(PageH - yTop2)).Append(" l S\n");
            }
            public void Text(double x, double yTop, string s, double size, bool bold, string color)
            {
                Cur.Append("BT /").Append(bold ? "F2" : "F1").Append(' ').Append(F(size))
                   .Append(" Tf ").Append(color).Append(" rg ")
                   .Append(F(x)).Append(' ').Append(F(PageH - yTop)).Append(" Td (")
                   .Append(Escape(Sanitize(s))).Append(") Tj ET\n");
            }
            public void TextRight(double xRight, double yTop, string s, double size, bool bold, string color)
            {
                Text(xRight - TextWidth(s, size, bold), yTop, s, size, bold, color);
            }
            public void SectionTitle(string title)
            {
                Ensure(34);
                Y += 10;
                Rect(Margin, Y - 11, 4, 15, Teal600);
                Text(Margin + 10, Y, title, 13.5, true, Teal800);
                Y += 12;
            }
        }

        private static string F(double v) { return v.ToString("0.##", CultureInfo.InvariantCulture); }

        private static string Sanitize(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                switch (c)
                {
                    case '—': case '–': sb.Append('-'); break;
                    case '‘': case '’': sb.Append('\''); break;
                    case '“': case '”': sb.Append('"'); break;
                    case '·': case '•': sb.Append('-'); break;
                    case '×': sb.Append('x'); break;
                    case '→': sb.Append("->"); break;
                    case '\t': sb.Append(' '); break;
                    default:
                        if (c >= 32 && c < 256) sb.Append(c);
                        break; // drop glyphs Helvetica/WinAnsi cannot show
                }
            }
            return sb.ToString();
        }
        private static string Escape(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '(' || c == ')' || c == '\\') sb.Append('\\').Append(c);
                else if (c < 32 || c > 126)
                    sb.Append('\\').Append(Convert.ToString((int)c, 8).PadLeft(3, '0'));
                else sb.Append(c);
            }
            return sb.ToString();
        }
        // Helvetica character widths (per 1000em), ASCII 32..126.
        private static readonly int[] Widths = {
            278,278,355,556,556,889,667,222,333,333,389,584,278,333,278,278,
            556,556,556,556,556,556,556,556,556,556,278,278,584,584,584,556,
            1015,667,667,722,722,667,611,778,722,278,500,667,556,833,722,778,
            667,778,722,667,611,722,667,944,667,667,611,278,278,278,469,556,
            222,556,556,500,556,556,278,556,556,222,222,500,222,833,556,556,
            556,556,333,500,278,556,500,722,500,500,500,334,260,334,584 };
        private static double TextWidth(string s, double size, bool bold)
        {
            double w = 0;
            foreach (char c in Sanitize(s))
                w += (c >= 32 && c <= 126) ? Widths[c - 32] : 556;
            return w / 1000.0 * size * (bold ? 1.03 : 1.0);
        }
        private static string Fit(string s, double size, bool bold, double maxW)
        {
            s = Sanitize(s ?? "");
            if (TextWidth(s, size, bold) <= maxW) return s;
            while (s.Length > 1 && TextWidth(s + "...", size, bold) > maxW)
                s = s.Substring(0, s.Length - 1);
            return s + "...";
        }

        private class PdfCol
        {
            public string Header; public double W; public bool Right;
            public PdfCol(string h, double w, bool right = false) { Header = h; W = w; Right = right; }
        }
        // Draws a table; header repeats on page breaks. Last row bold if totalRow.
        private static void PdfTable(PdfDoc doc, PdfCol[] cols, List<string[]> rows, bool totalRow)
        {
            double totalW = 0; foreach (var c in cols) totalW += c.W;
            double scale = doc.ContentW / totalW;
            const double rowH = 19;
            Action header = delegate
            {
                doc.Ensure(rowH + 4);
                doc.Rect(Margin, doc.Y, doc.ContentW, rowH, Teal600);
                double x = Margin;
                foreach (var c in cols)
                {
                    double w = c.W * scale;
                    string h = Fit(c.Header, 10, true, w - 10);
                    if (c.Right) doc.TextRight(x + w - 6, doc.Y + 13.5, h, 10, true, "1 1 1");
                    else doc.Text(x + 6, doc.Y + 13.5, h, 10, true, "1 1 1");
                    x += w;
                }
                doc.Y += rowH;
            };
            header();
            for (int i = 0; i < rows.Count; i++)
            {
                bool isTotal = totalRow && i == rows.Count - 1;
                if (doc.Y + rowH > PageH - 52) { doc.NewPage(false); header(); }
                if (isTotal) doc.Rect(Margin, doc.Y, doc.ContentW, rowH, Mint);
                else if (i % 2 == 1) doc.Rect(Margin, doc.Y, doc.ContentW, rowH, Mint50);
                double x = Margin;
                for (int c = 0; c < cols.Length; c++)
                {
                    double w = cols[c].W * scale;
                    string cell = Fit(rows[i][c] ?? "", 10.5, isTotal, w - 10);
                    if (cols[c].Right) doc.TextRight(x + w - 6, doc.Y + 13.5, cell, 10.5, isTotal, Ink);
                    else doc.Text(x + 6, doc.Y + 13.5, cell, 10.5, isTotal, Ink);
                    x += w;
                }
                doc.Line(Margin, doc.Y + rowH, PageW - Margin, doc.Y + rowH, LineC, 0.6);
                doc.Y += rowH;
            }
            doc.Y += 6;
        }

        public static byte[] ToPdf(ReportData r)
        {
            var doc = new PdfDoc { R = r };
            doc.NewPage(true);

            // Summary cards
            var cards = new List<string[]>
            {
                new[] { "TOTAL SALES", Rs(r.Sales) },
                new[] { "BILLS", r.Bills.ToString(CultureInfo.InvariantCulture) },
            };
            if (r.IncludeProfit) cards.Add(new[] { "PROFIT (MUNAFA)", Rs(r.Profit) });
            cards.Add(new[] { "RETURNS", Rs(r.ReturnsAmount) });
            double cardW = (doc.ContentW - (cards.Count - 1) * 10) / cards.Count;
            doc.Ensure(64);
            for (int i = 0; i < cards.Count; i++)
            {
                double x = Margin + i * (cardW + 10);
                doc.Rect(x, doc.Y, cardW, 56, Mint50);
                doc.Rect(x, doc.Y, cardW, 4, Teal600);
                doc.Text(x + 10, doc.Y + 22, cards[i][0], 8.5, true, Muted);
                doc.Text(x + 10, doc.Y + 44, Fit(cards[i][1], 16, true, cardW - 16), 16, true, Teal800);
            }
            doc.Y += 68;

            // Summary lines
            var sumRows = new List<string[]>
            {
                new[] { "Gross", Rs(r.Gross) },
                new[] { "Discount", Rs(r.Discount) },
                new[] { "Sales Tax", Rs(r.SalesTax) },
                new[] { "GST (sale)", Rs(r.Gst) },
                new[] { "GST (purchase)", Rs(r.PurchaseGst) },
                new[] { "Retail sales (" + r.WalkInBills + " bills)", Rs(r.WalkInSales) },
                new[] { "Wholesale sales (" + r.WholesaleBills + " bills)", Rs(r.WholesaleSales) },
                new[] { "Returns (" + r.ReturnsCount + ")", Rs(r.ReturnsAmount) },
                new[] { "Party udhaar (total balance)", Rs(r.TotalUdhaar) },
                new[] { "Cash In", Rs(r.CashIn) },
                new[] { "Cash Out", Rs(r.CashOut) },
                new[] { "Expense", Rs(r.Expense) },
            };
            if (r.IncludeProfit)
                sumRows.Add(new[] { "Net Profit (Profit + Cash In - Cash Out - Expense)", Rs(r.NetProfit) });
            PdfTable(doc, new[] { new PdfCol("Summary", 3), new PdfCol("Amount", 1, true) }, sumRows, false);

            // Day by day
            doc.SectionTitle("Day by Day");
            var dayCols = new List<PdfCol>
            {
                new PdfCol("Date", 2.2), new PdfCol("Bills", 0.8, true), new PdfCol("Sales", 1.4, true),
                new PdfCol("Discount", 1.1, true), new PdfCol("Sales Tax", 1.1, true),
                new PdfCol("GST", 1.0, true), new PdfCol("Returns", 1.1, true)
            };
            if (r.IncludeProfit) dayCols.Add(new PdfCol("Profit", 1.4, true));
            var dayRows = new List<string[]>();
            foreach (var d in r.Days)
            {
                var row = new List<string>
                {
                    d.Label, d.Bills.ToString(CultureInfo.InvariantCulture), N(d.Sales),
                    N(d.Discount), N(d.SalesTax), N(d.Gst), N(d.ReturnsAmount)
                };
                if (r.IncludeProfit) row.Add(N(d.Profit));
                dayRows.Add(row.ToArray());
            }
            var tot = new List<string>
            {
                "TOTAL", r.Bills.ToString(CultureInfo.InvariantCulture), N(r.Sales),
                N(r.Discount), N(r.SalesTax), N(r.Gst), N(r.ReturnsAmount)
            };
            if (r.IncludeProfit) tot.Add(N(r.Profit));
            dayRows.Add(tot.ToArray());
            PdfTable(doc, dayCols.ToArray(), dayRows, true);

            // Bills (daily)
            if (r.BillList.Count > 0)
            {
                doc.SectionTitle("Bills");
                var rows = new List<string[]>();
                foreach (var b in r.BillList)
                    rows.Add(new[]
                    {
                        "#" + b.BillNo,
                        b.Date.ToString("hh:mm tt", CultureInfo.InvariantCulture),
                        b.Type == BillType.Wholesale ? "Wholesale" : "Retail",
                        b.Customer, N(b.Total), N(b.Discount), N(b.Gst),
                        b.Status == "Returned" ? "RETURNED" : ""
                    });
                PdfTable(doc, new[]
                {
                    new PdfCol("Bill", 0.8), new PdfCol("Time", 1), new PdfCol("Type", 1.1),
                    new PdfCol("Customer / Party", 2.1), new PdfCol("Total", 1.2, true),
                    new PdfCol("Discount", 1.0, true), new PdfCol("GST", 0.9, true),
                    new PdfCol("", 1.2)
                }, rows, false);
            }

            // Top medicines
            if (r.TopMedicines.Count > 0)
            {
                doc.SectionTitle("Top Medicines");
                var rows = new List<string[]>();
                int rank = 1;
                foreach (var m in r.TopMedicines)
                    rows.Add(new[] { rank++.ToString(CultureInfo.InvariantCulture), m.Name,
                                     m.Units.ToString(CultureInfo.InvariantCulture), N(m.Amount) });
                PdfTable(doc, new[]
                {
                    new PdfCol("#", 0.5), new PdfCol("Medicine", 4),
                    new PdfCol("Units Sold", 1.3, true), new PdfCol("Amount", 1.4, true)
                }, rows, false);
            }

            // Party udhaar
            if (r.PartyBalances.Count > 0)
            {
                doc.SectionTitle("Party Udhaar");
                var rows = new List<string[]>();
                foreach (var p in r.PartyBalances)
                    rows.Add(new[] { p.Name, p.Phone ?? "", N(p.Balance) });
                rows.Add(new[] { "TOTAL UDHAAR", "", N(r.TotalUdhaar) });
                PdfTable(doc, new[]
                {
                    new PdfCol("Party", 3), new PdfCol("Phone", 1.6), new PdfCol("Balance", 1.4, true)
                }, rows, true);
            }

            // Footers (now total pages known)
            for (int i = 0; i < doc.Pages.Count; i++)
            {
                var keep = doc.Cur; doc.Cur = doc.Pages[i];
                doc.Line(Margin, PageH - 40, PageW - Margin, PageH - 40, LineC, 0.8);
                doc.Text(Margin, PageH - 26, "Powered by MOOSApro", 9, false, Muted);
                doc.TextRight(PageW - Margin, PageH - 26,
                    "Page " + (i + 1) + " of " + doc.Pages.Count, 9, false, Muted);
                doc.Cur = keep;
            }
            return AssemblePdf(doc.Pages);
        }

        private static byte[] AssemblePdf(List<StringBuilder> pages)
        {
            // Objects: 1 Catalog, 2 Pages, 3 Font F1, 4 Font F2, then Page/Content pairs.
            var objs = new List<string>();
            objs.Add("<< /Type /Catalog /Pages 2 0 R >>");
            var kids = new StringBuilder();
            for (int i = 0; i < pages.Count; i++)
                kids.Append(5 + i * 2).Append(" 0 R ");
            objs.Add("<< /Type /Pages /Kids [" + kids + "] /Count " + pages.Count + " >>");
            objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>");
            objs.Add("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica-Bold /Encoding /WinAnsiEncoding >>");
            for (int i = 0; i < pages.Count; i++)
            {
                objs.Add("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 " + F(PageW) + " " + F(PageH) +
                         "] /Resources << /Font << /F1 3 0 R /F2 4 0 R >> >> /Contents " +
                         (6 + i * 2) + " 0 R >>");
                string content = pages[i].ToString();
                objs.Add("<< /Length " + content.Length + " >>\nstream\n" + content + "endstream");
            }

            var sb = new StringBuilder();
            sb.Append("%PDF-1.4\n");
            var offsets = new List<int>();
            for (int i = 0; i < objs.Count; i++)
            {
                offsets.Add(sb.Length);
                sb.Append(i + 1).Append(" 0 obj\n").Append(objs[i]).Append("\nendobj\n");
            }
            int xref = sb.Length;
            sb.Append("xref\n0 ").Append(objs.Count + 1).Append('\n');
            sb.Append("0000000000 65535 f \n");
            foreach (int off in offsets)
                sb.Append(off.ToString("D10", CultureInfo.InvariantCulture)).Append(" 00000 n \n");
            sb.Append("trailer\n<< /Size ").Append(objs.Count + 1)
              .Append(" /Root 1 0 R >>\nstartxref\n").Append(xref).Append("\n%%EOF");
            return Encoding.ASCII.GetBytes(sb.ToString());
        }
    }
}
