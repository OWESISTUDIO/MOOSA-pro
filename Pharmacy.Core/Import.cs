using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Pharmacy.Core
{
    // CSV reading + column mapping. SeaSoft export headers auto-detected;
    // generic headers (name/generic/company/pack/retail/wholesale/cost/barcode...) also mapped.
    public static class CsvImport
    {
        public static List<string[]> ReadCsv(TextReader reader)
        {
            var rows = new List<string[]>();
            string text = reader.ReadToEnd();
            if (text.Length > 0 && text[0] == '﻿') text = text.Substring(1);
            var row = new List<string>(); var field = new StringBuilder(); bool inQuotes = false;
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (inQuotes)
                {
                    if (c == '"')
                    {
                        if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                        else inQuotes = false;
                    }
                    else field.Append(c);
                }
                else if (c == '"') inQuotes = true;
                else if (c == ',') { row.Add(field.ToString()); field.Length = 0; }
                else if (c == '\n' || c == '\r')
                {
                    if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    row.Add(field.ToString()); field.Length = 0;
                    rows.Add(row.ToArray()); row = new List<string>();
                }
                else field.Append(c);
            }
            if (field.Length > 0 || row.Count > 0) { row.Add(field.ToString()); rows.Add(row.ToArray()); }
            return rows;
        }

        private static string Norm(string h)
        {
            if (h == null) return "";
            var sb = new StringBuilder();
            foreach (char c in h.Trim().ToLowerInvariant()) if (char.IsLetterOrDigit(c)) sb.Append(c);
            return sb.ToString();
        }

        // Returns field->column index. Recognises SeaSoft + common English headers.
        public static Dictionary<string, int> AutoMap(string[] headers)
        {
            var map = new Dictionary<string, int>();
            var aliases = new Dictionary<string, string[]>
            {
                { "code", new[] { "pcode", "code", "productcode", "itemcode", "sku" } },
                { "name", new[] { "name1", "name", "medicinename", "productname", "itemname", "desc1", "printname", "description" } },
                { "generic", new[] { "generic", "genericname", "salt", "saltname", "formula" } },
                { "generic_code", new[] { "genericcode" } },
                { "company", new[] { "company", "companyname", "manufacturer", "brand" } },
                { "company_code", new[] { "companycode" } },
                { "pack", new[] { "pack", "packsize", "packing", "packcode" } },
                { "units", new[] { "unit", "units", "unitsperpack", "qtyperpack", "packqty" } },
                { "retail", new[] { "rp", "retail", "retailrate", "retailprice", "saleprice", "salerate", "mrp", "price" } },
                { "wholesale", new[] { "tp", "wholesale", "wholesalerate", "traderate", "tradeprice" } },
                { "cost", new[] { "purrate", "cost", "costrate", "purchaserate", "purchaseprice", "buyingprice" } },
                { "barcode", new[] { "barcode1", "barcode", "ean", "upc" } },
                { "group", new[] { "group", "itemgroup", "category" } },
                { "salestax", new[] { "salestax", "stax", "taxperunit" } },
                { "discount", new[] { "discount", "discountpct", "disc", "discpct", "discountpercent" } },
                { "discount2", new[] { "discount2", "disc2", "discountpct2" } },
                { "gst", new[] { "gst", "gstpct", "gstpercent" } },
            };
            for (int i = 0; i < headers.Length; i++)
            {
                string n = Norm(headers[i]);
                foreach (var kv in aliases)
                    if (!map.ContainsKey(kv.Key) && Array.IndexOf(kv.Value, n) >= 0) map[kv.Key] = i;
            }
            return map;
        }

        // SeaSoft export pehchanna: us ke khaas headers (pcode/name1/tp/rp…)
        // mil jayen to UI keh sakta hai "columns khud mil gaye hain" aur
        // user ko bas confirm karna hai — mapping ki deewaar nahi dikhti.
        public static bool IsSeaSoft(string[] headers)
        {
            if (headers == null) return false;
            var marks = new HashSet<string>
            {
                "pcode", "pcode1", "pcodenew", "name1", "packcode", "tp", "rp",
                "purrate", "genericcode", "barcode1", "companycode", "nameditem"
            };
            int hits = 0;
            foreach (var h in headers)
                if (marks.Contains(Norm(h))) hits++;
            return hits >= 4;
        }

        private static string Get(string[] row, Dictionary<string, int> map, string key)
        {
            int i; if (!map.TryGetValue(key, out i) || i >= row.Length) return null;
            var v = row[i]; return v == null ? null : v.Trim();
        }
        private static decimal Dec(string[] row, Dictionary<string, int> map, string key)
        { decimal v; return Money.TryParse(Get(row, map, key), out v) ? v : 0m; }

        public static List<Medicine> RowsToMedicines(IList<string[]> rows, Dictionary<string, int> map, bool firstRowIsHeader, ImportResult problems)
        {
            var list = new List<Medicine>();
            var seenCodes = new HashSet<string>();
            int start = firstRowIsHeader ? 1 : 0;
            for (int r = start; r < rows.Count; r++)
            {
                var row = rows[r];
                bool blank = true; foreach (var c in row) if (!string.IsNullOrWhiteSpace(c)) { blank = false; break; }
                if (blank) continue;
                string name = Get(row, map, "name");
                if (string.IsNullOrWhiteSpace(name))
                {
                    if (problems != null) { problems.SkippedCount++; if (problems.Problems.Count < 20) problems.Problems.Add("Row " + (r + 1) + ": naam khaali, skip kar diya"); }
                    continue;
                }
                string code = Get(row, map, "code");
                if (!string.IsNullOrEmpty(code))
                {
                    if (seenCodes.Contains(code))
                    {
                        if (problems != null) { problems.SkippedCount++; if (problems.Problems.Count < 20) problems.Problems.Add("Row " + (r + 1) + ": duplicate code " + code + ", skip"); }
                        continue;
                    }
                    seenCodes.Add(code);
                }
                int units = 1; int u;
                if (int.TryParse(Get(row, map, "units"), out u) && u > 0) units = u;
                string pack = Get(row, map, "pack");
                // Pack/TP/cost ka andaza yahan NAHI lagta: file mein
                // column na ho to value 0/khaali rehti hai taake
                // rates-only import mojooda dawai ki asal TP/cost/
                // pack na udaye. Andaza sirf nayi dawai par
                // ImportMedicines mein lagta hai. Negative rate
                // file ki ghalti hai — 0 (nahi diya) samjhen, poori
                // import na ruke.
                decimal retail = Math.Max(0m, Dec(row, map, "retail")),
                    wholesale = Math.Max(0m, Dec(row, map, "wholesale")),
                    cost = Math.Max(0m, Dec(row, map, "cost"));
                list.Add(new Medicine
                {
                    Code = string.IsNullOrEmpty(code) ? null : code,
                    Name = name.Trim(),
                    Generic = Get(row, map, "generic"),
                    GenericCode = Get(row, map, "generic_code"),
                    Company = Get(row, map, "company"),
                    CompanyCode = Get(row, map, "company_code"),
                    Pack = string.IsNullOrWhiteSpace(pack) ? null : pack.Trim(),
                    UnitsPerPack = units,
                    RetailRate = retail, WholesaleRate = wholesale, CostRate = cost,
                    Barcode = Get(row, map, "barcode"),
                    ItemGroup = Get(row, map, "group"),
                    SalesTaxPerUnit = Math.Max(0m, Dec(row, map, "salestax")),
                    // Default Discount/GST % — file mein hon to
                    // set ho jayen, 0-100 se bahir ho to 0.
                    DiscountPct = Math.Max(0m, Math.Min(100m, Dec(row, map, "discount"))),
                    DiscountPct2 = Math.Max(0m, Math.Min(100m, Dec(row, map, "discount2"))),
                    GstPct = Math.Max(0m, Math.Min(100m, Dec(row, map, "gst")))
                });
            }
            return list;
        }
    }

    public static class SeedData
    {
        private static Medicine M(string code, string name, string generic, string company, string pack, int units, decimal retail)
        {
            return new Medicine
            {
                Code = code, Name = name, Generic = generic, Company = company, Pack = pack, UnitsPerPack = units,
                RetailRate = retail, WholesaleRate = Money.Round(retail * 0.85m), CostRate = Money.Round(retail * 0.85m),
                Barcode = code, LowStockThreshold = 20
            };
        }
        public static List<Medicine> Medicines()
        {
            return new List<Medicine>
            {
                M("S001","Panadol 500mg","Paracetamol","GSK","Strip x10",10,120m),
                M("S002","Panadol Extra","Paracetamol + Caffeine","GSK","Strip x10",10,180m),
                M("S003","Augmentin 625mg","Co-amoxiclav","GSK","Strip x6",6,485m),
                M("S004","Augmentin 375mg","Co-amoxiclav","GSK","Strip x6",6,360m),
                M("S005","Brufen 400mg","Ibuprofen","Abbott","Strip x30",30,320m),
                M("S006","Brufen 200mg","Ibuprofen","Abbott","Strip x30",30,230m),
                M("S007","Flagyl 400mg","Metronidazole","Sanofi","Strip x10",10,210m),
                M("S008","Risek 20mg","Omeprazole","Getz","Strip x14",14,340m),
                M("S009","Calpol Syrup 90ml","Paracetamol","GSK","Bottle",1,185m),
                M("S010","Arinac Forte","Ibuprofen + Pseudoephedrine","Abbott","Strip x10",10,265m),
                M("S011","Softin 10mg","Loratadine","GSK","Strip x10",10,195m),
                M("S012","ORS Orange","Oral Rehydration Salts","","Sachet",1,45m),
                M("S013","Vitamin D3 200000 IU","Cholecalciferol","","Dabba x50",50,1250m),
                M("S014","Disprin","Aspirin","Reckitt","Strip x10",10,60m),
                M("S015","Ponstan 500mg","Mefenamic Acid","Pfizer","Strip x10",10,240m),
                M("S016","Ciprofloxacin 500mg","Ciprofloxacin","Sami","Strip x10",10,390m),
                M("S017","Azomax 250mg","Azithromycin","Searle","Strip x6",6,520m),
                M("S018","Ventolin Inhaler","Salbutamol","GSK","Inhaler",1,450m),
                M("S019","GlucoPhage 500mg","Metformin","Merck","Strip x50",50,280m),
                M("S020","Tenormin 50mg","Atenolol","ICI","Strip x14",14,310m),
                M("S021","Losartan 50mg","Losartan","Getz","Strip x20",20,420m),
                M("S022","Lipitor 10mg","Atorvastatin","Pfizer","Strip x10",10,610m),
                M("S023","Nexum 40mg","Esomeprazole","AstraZeneca","Strip x14",14,980m),
                M("S024","Motilium 10mg","Domperidone","Janssen","Strip x30",30,290m),
                M("S025","Buscopan Plus","Hyoscine + Paracetamol","Sanofi","Strip x20",20,350m),
                M("S026","Enflor Sachet","Saccharomyces","","Sachet",1,95m),
                M("S027","Hydryllin Syrup","Diphenhydramine","Searle","Bottle",1,170m),
                M("S028","Betnovate Cream","Betamethasone","GSK","Tube",1,220m),
                M("S029","Polyfax Ointment","Polymyxin + Bacitracin","GSK","Tube",1,260m),
                M("S030","Surbex-Z","Multivitamin","Abbott","Strip x30",30,540m),
            };
        }
    }
}
