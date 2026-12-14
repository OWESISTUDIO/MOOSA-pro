using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Data.Sqlite;
using Pharmacy.Core;

class Program
{
    static int passed = 0, failed = 0;
    static void Check(string name, bool cond, string detail = "")
    {
        if (cond) { passed++; Console.WriteLine("PASS " + name); }
        else { failed++; Console.WriteLine("FAIL " + name + " " + detail); }
    }
    static void Eq(string name, decimal expected, decimal actual)
    { Check(name, expected == actual, "expected " + expected + " got " + actual); }

    static PharmacyDb OpenDb(string path)
    {
        return new PharmacyDb(path, () => new SqliteConnection("Data Source=" + path));
    }

    static int Main(string[] args)
    {
        // --- Calculator ---
        var lines = new List<BillLine> {
            new BillLine { Name="A", PackQty=2, Rate=180m, CostPerUnit=15m, UnitsPerPack=10 },
            new BillLine { Name="B", PackQty=1, Rate=485m, DiscountPct=5m, CostPerUnit=70m, UnitsPerPack=6 },
            new BillLine { Name="C", LooseQty=6, Rate=45m, CostPerUnit=38m },
        };
        var t = Calculator.Compute(lines, 5m, 0m, false, 2000m);
        Eq("gross", 360m + 485m + 270m, t.Gross);
        Eq("item discount", 24.25m, t.ItemDiscount);
        Eq("subtotal", 1115m - 24.25m, t.Subtotal);
        Eq("bill discount 5%", Money.Round((1115m - 24.25m) * 0.05m), t.BillDiscount);
        Eq("change", 2000m - t.Total, t.Change);

        var t2 = Calculator.Compute(lines, 0m, 100m, true, 0m);
        Eq("discount on amount", 100m, t2.BillDiscount);
        Eq("total after amount discount", t2.Subtotal - 100m, t2.Total);

        // Wholesale box math: 3 dabbe x 50 units, rate per dabba
        var box = new BillLine { Name = "VitD", PackQty = 3, UnitsPerPack = 50, Rate = 1250m, CostPerUnit = 21.25m };
        Check("box units", box.UnitsSold == 150);
        Eq("box amount", 3750m, box.Amount);
        // Sales tax per unit
        var tax = new BillLine { Name = "T", LooseQty = 10, Rate = 100m, SalesTaxPerUnit = 2.50m };
        Eq("sales tax", 25m, tax.SalesTax);
        Eq("amount incl tax", 1025m, tax.Amount);
        // Rounding half-up to paisa
        Eq("round half up", 10.01m, Money.Round(10.005m));
        Eq("per unit rate", 18m, Calculator.PerUnitRate(180m, 10));
        // Do discount (FAISAL: 15% aur 2% sath) — pehle 15%, phir
        // bachi raqam par 2%: 1000 -> 850 -> 833.
        var twoDisc = new BillLine { Name="TD", PackQty=1, Rate=1000m, DiscountPct=15m, DiscountPct2=2m };
        Eq("two discount amount 15+2", 833m, twoDisc.Amount);
        Eq("two discount total disc", 167m, twoDisc.DiscountAmount);
        Check("two discount text", twoDisc.DiscountText == "15+2%", twoDisc.DiscountText);

        // TP (FAISAL): Retail 330, TP 280/loose, TP% discount.
        var tpMed = new Medicine { RetailRate = 330m, WholesaleRate = 280m, UnitsPerPack = 1 };
        Eq("tp retail/loose", 330m, Tp.RetailPerLoose(tpMed));
        Eq("tp rate/loose", 280m, Tp.TpPerLoose(tpMed));
        Eq("tp pct 330->280", 15.2m, Tp.TpPct(tpMed));
        var tpPack = new Medicine { RetailRate = 3300m, WholesaleRate = 2821.5m, UnitsPerPack = 10 };
        Eq("tp pct 14.5 pack", 14.5m, Tp.TpPct(tpPack));
        Eq("tp loose pack se", 282.15m, Tp.TpPerLoose(tpPack));
        // Per item price (FAISAL): 100 price 12,370 -> 1 item 123.7.
        Eq("per item 12370/100", 123.7m, Tp.RetailPerLoose(
            new Medicine { RetailRate = 12370m, UnitsPerPack = 100 }));
        var twoDiscPur = new PurchaseLine { Name="TP", Qty=10, CostRate=100m, DiscountPct=15m, DiscountPct2=2m };
        Eq("purchase two discount amount", 833m, twoDiscPur.Amount);
        Check("single discount text", new BillLine { DiscountPct=15m }.DiscountText == "15%");

        // QTY-P + QTY-L (SeaSoft parity, FAISAL): mixed pack+loose ek row mein
        var mixed = new BillLine { Name="M", PackQty=2, LooseQty=5, UnitsPerPack=10, Rate=1000m, DiscountPct=10m, CostPerUnit=80m };
        Check("mixed units", mixed.UnitsSold == 25);
        Eq("mixed gross (2x1000 + 5x100)", 2500m, mixed.Gross);
        Eq("mixed amount after 10% disc", 2250m, mixed.Amount);
        Check("mixed qty text", mixed.QtyText == "2 pack + 5 loose", mixed.QtyText);
        // SeaSoft misal: Basoquin QTY-P 0, QTY-L 70, pack 600, rate 2727, disc 12%
        var basoquin = new BillLine { Name="Basoquin", PackQty=0, LooseQty=70, UnitsPerPack=600, Rate=2727m, DiscountPct=12m };
        Eq("seasoft loose gross 70/600x2727", 318.15m, basoquin.Gross);
        Eq("seasoft loose amount -12%", 279.97m, basoquin.Amount);
        Check("seasoft loose units", basoquin.UnitsSold == 70);
        var looseOnly = new BillLine { Name="L", LooseQty=3, UnitsPerPack=10, Rate=180m };
        Eq("loose only amount", 54m, looseOnly.Amount);
        Check("loose qty text", looseOnly.QtyText == "3 loose");
        var packOnly = new BillLine { Name="P", PackQty=4, UnitsPerPack=10, Rate=180m };
        Eq("pack only amount", 720m, packOnly.Amount);
        Check("pack qty text", packOnly.QtyText == "4 pack" && packOnly.UnitsSold == 40);

        // FREE bonus pack (SeaSoft Free column, FAISAL): amount 0, stock
        // kat-ta hai, cost profit mein jati hai; parchi Qty mein free nahi.
        var freeLine = new BillLine { Name="F", PackQty=10, FreeQty=1, UnitsPerPack=10, Rate=1000m, DiscountPct=10m, CostPerUnit=80m, SalesTaxPerUnit=2m };
        Eq("free amount sirf paid ka", 9000m, freeLine.Gross - freeLine.DiscountAmount);
        Check("free units sold paid only", freeLine.UnitsSold == 100);
        Check("free units out paid+free", freeLine.UnitsOut == 110);
        Eq("free sales tax paid par hi", 200m, freeLine.SalesTax);
        Check("free qty text", freeLine.QtyText == "10 pack +1 free", freeLine.QtyText);
        var freeMixed = new BillLine { Name="FM", PackQty=2, LooseQty=5, FreeQty=1, UnitsPerPack=10, Rate=1000m };
        Check("free mixed qty text", freeMixed.QtyText == "2 pack + 5 loose +1 free", freeMixed.QtyText);
        var freeOnlyBill = new BillLine { Name="FO", FreeQty=2, UnitsPerPack=10, Rate=1000m };
        Eq("free only amount zero", 0m, freeOnlyBill.Amount);
        Check("free only qty text", freeOnlyBill.QtyText == "+2 free", freeOnlyBill.QtyText);
        // Parchi Qty khaana (reference design): sirf plain paid units,
        // pack/loose/free ke nishan nahi; Rate per-unit.
        Check("print qty mixed paid units", freeMixed.PrintQty == 25, freeMixed.PrintQty.ToString());
        Eq("print rate mixed per unit", 100m, freeMixed.PrintRate);
        Check("print qty pack units", packOnly.PrintQty == 40, packOnly.PrintQty.ToString());
        Eq("print rate pack per unit", 18m, packOnly.PrintRate);
        Check("print qty loose units", basoquin.PrintQty == 70, basoquin.PrintQty.ToString());
        Eq("print rate loose per unit", 4.545m, basoquin.PrintRate);
        Check("print qty free only zero", freeOnlyBill.PrintQty == 0, freeOnlyBill.PrintQty.ToString());
        Eq("print qty x rate = gross", freeMixed.Gross, freeMixed.PrintQty * freeMixed.PrintRate);
        var freeTotals = Calculator.Compute(
            new List<BillLine> { freeLine }, 0m, 0m, false, 0m);
        Eq("free profit cost paid+free", 9000m - 110m * 80m, freeTotals.Profit);

        string dir = Path.Combine(Path.GetTempPath(), "pharmacy-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string dbPath = Path.Combine(dir, "test.db");
        using (var db = OpenDb(dbPath))
        {
            // Auth
            Check("admin default password", db.CheckAdminPassword("admin123"));
            Check("admin wrong password rejected", !db.CheckAdminPassword("nope"));
            long uid = db.SaveUser(0, "Ahmed Raza", "1234");
            Check("user password", db.CheckUserPassword(uid, "1234") && !db.CheckUserPassword(uid, "9999"));

            // Seed + search
            db.SeedIfEmpty();
            Check("seed medicines", db.CountMedicines() == 30, db.CountMedicines().ToString());
            Check("search by name", db.SearchMedicines("panadol", 10).Count >= 2);
            Check("search by generic", db.SearchMedicines("paracetamol", 10).Count >= 3);
            Check("barcode lookup", db.GetByBarcode("S003") != null);

            var panadol = db.SearchMedicines("Panadol 500mg", 1)[0];
            int stockBefore = db.StockOf(panadol.Id);
            Check("seed stock", stockBefore == 200, stockBefore.ToString());

            // Bill saves + stock decrement + bill number sequence
            var bill = db.SaveBill(BillType.WalkIn, "Walk-in", null, "Ahmed",
                new List<BillLine> { new BillLine { MedicineId = panadol.Id, Name = panadol.Name, Pack = panadol.Pack, PackQty = 2, Rate = panadol.RetailRate, UnitsPerPack = 10, CostPerUnit = 10.20m } },
                0m, 0m, false, 500m, 240m);
            Check("bill no 1", bill.BillNo == 1);
            Check("stock decremented by units (2 pack x 10)", db.StockOf(panadol.Id) == stockBefore - 20);
            Eq("today sales", 240m, db.TodaySales());

            // FEFO: earliest expiry deducted first
            long mid = db.SaveMedicine(new Medicine { Name = "FEFO Test Med", UnitsPerPack = 1, RetailRate = 100m, WholesaleRate = 85m, CostRate = 85m });
            db.AddStock(mid, 10, "LATE", DateTime.Today.AddMonths(12), 80m);
            db.AddStock(mid, 10, "EARLY", DateTime.Today.AddDays(20), 80m);
            db.DeductFefo(mid, 6, null);
            var batches = db.BatchesOf(mid);
            int earlyQty = -1, lateQty = -1;
            foreach (var b in batches) { if (b.BatchNo == "EARLY") earlyQty = b.QtyUnits; if (b.BatchNo == "LATE") lateQty = b.QtyUnits; }
            Check("FEFO earliest first", earlyQty == 4 && lateQty == 10, earlyQty + "/" + lateQty);
            Check("expiry soon list", db.ExpiryList(30, false).Exists(b => b.BatchNo == "EARLY"));
            db.AddStock(mid, 5, "OLD", DateTime.Today.AddDays(-5), 80m);
            Check("expired list", db.ExpiryList(0, true).Exists(b => b.BatchNo == "OLD"));

            // Low stock: never-stocked seed medicines must not flood the alert;
            // a stocked medicine at/below threshold must appear.
            long lowMid = db.SaveMedicine(new Medicine { Name = "Low Stock Test Med", UnitsPerPack = 1, RetailRate = 50m, LowStockThreshold = 10 });
            Check("low stock excludes never-stocked", !db.LowStock().Exists(m => m.Id == lowMid));
            db.AddStock(lowMid, 4, "LOW1", DateTime.Today.AddMonths(6), 40m);
            Check("low stock includes stocked-low", db.LowStock().Exists(m => m.Id == lowMid));

            // Opening stock + merged Medicines & Stock filters (FAISAL:
            // stock aur medicine ek screen, Set option khatam).
            long openMid = db.SaveMedicine(new Medicine { Name = "Opening Stock Test Med", UnitsPerPack = 10, RetailRate = 500m, WholesaleRate = 450m, CostRate = 400m, LowStockThreshold = 5 });
            Check("no-stock filter includes never-stocked",
                db.NoStockMedicines("opening stock test", 50).Exists(m => m.Id == openMid));
            Check("has-batch false before opening", !db.GetMedicine(openMid).HasBatch);
            int openUnits = db.AddOpeningStock(openMid, 3, 7, DateTime.Today.AddDays(40), 380m);
            Check("opening pack+loose units (3x10+7)", openUnits == 37 && db.StockOf(openMid) == 37,
                openUnits + "/" + db.StockOf(openMid));
            var openBatches = db.BatchesOf(openMid);
            Check("opening batch created", openBatches.Count == 1 && openBatches[0].BatchNo == "OPENING");
            Eq("opening cost per unit from pack cost", 38m, openBatches[0].CostRate);
            Check("has-batch true after opening", db.GetMedicine(openMid).HasBatch);
            Check("no-stock filter excludes stocked",
                !db.NoStockMedicines("opening stock test", 50).Exists(m => m.Id == openMid));
            Check("expiry-soon medicines filter (60 din)",
                db.ExpirySoonMedicines(60).Exists(m => m.Id == openMid));
            Check("expiry-soon excludes far expiry (30 din)",
                !db.ExpirySoonMedicines(30).Exists(m => m.Id == openMid));
            // Cost na dein to dawai ka cost rate lagta hai.
            long openMid2 = db.SaveMedicine(new Medicine { Name = "Opening No Cost Med", UnitsPerPack = 5, RetailRate = 250m, CostRate = 200m });
            db.AddOpeningStock(openMid2, 2, 0, null, null);
            Eq("opening default cost from medicine", 40m, db.BatchesOf(openMid2)[0].CostRate);
            Check("opening loose-only", db.AddOpeningStock(openMid2, 0, 3, null, null) == 3
                && db.StockOf(openMid2) == 13);
            bool openingThrew = false;
            try { db.AddOpeningStock(openMid2, 0, 0, null, null); }
            catch (ArgumentException) { openingThrew = true; }
            Check("opening zero qty rejected", openingThrew);
            // Expired medicine filter (batch-level list se alag).
            long expMid = db.SaveMedicine(new Medicine { Name = "Expired Filter Med", UnitsPerPack = 1, RetailRate = 100m });
            db.AddStock(expMid, 5, "EXP1", DateTime.Today.AddDays(-2), 50m);
            Check("expired medicines filter", db.ExpiredMedicines().Exists(m => m.Id == expMid));
            Check("expired not in expiry-soon", !db.ExpirySoonMedicines(60).Exists(m => m.Id == expMid));

            // Draft lifecycle
            long draftId = db.SaveDraft(0, BillType.Wholesale, "Party A", null, 5m,
                new List<BillLine> { new BillLine { MedicineId = mid, Name = "FEFO Test Med", PackQty = 2, LooseQty = 5, UnitsPerPack = 10, Rate = 850m } });
            var drafts = db.ListDrafts();
            Check("draft saved+listed", drafts.Count == 1 && drafts[0].Lines.Count == 1);
            Eq("draft total mixed pack+loose 5% off", Money.Round(2125m * 0.95m), drafts[0].Total);
            Check("draft pack/loose roundtrip", drafts[0].Lines[0].PackQty == 2 && drafts[0].Lines[0].LooseQty == 5);
            db.DeleteDraft(draftId);
            Check("draft deleted", db.ListDrafts().Count == 0);

            // FREE pack bill: amount paid ka, stock paid+free ka kat-ta
            // hai, reload/return/draft/rate-history mein free mehfooz.
            long freeMid = db.SaveMedicine(new Medicine { Name = "Free Test Med", UnitsPerPack = 10, RetailRate = 1000m, WholesaleRate = 900m, CostRate = 800m });
            db.AddStock(freeMid, 200, "FREE1", DateTime.Today.AddMonths(6), 80m);
            long freeParty = db.SaveParty(0, "Free Party", "", 0m);
            var freeBill = db.SaveBill(BillType.Wholesale, "Free Party", freeParty, "Admin",
                new List<BillLine> { new BillLine { MedicineId = freeMid, Name = "Free Test Med", PackQty = 10, FreeQty = 1, UnitsPerPack = 10, Rate = 900m, CostPerUnit = 80m } },
                0m, 0m, false, 0m, 9000m);
            Eq("free bill total paid only", 9000m, freeBill.Total);
            Check("free bill stock paid+free deducted", db.StockOf(freeMid) == 200 - 110,
                db.StockOf(freeMid).ToString());
            var freeReload = db.GetBill(freeBill.Id);
            Check("free reload roundtrip", freeReload.Lines[0].PackQty == 10 &&
                freeReload.Lines[0].FreeQty == 1 && freeReload.Lines[0].QtyText == "10 pack +1 free");
            var freeHist = db.RateHistory(freeParty, freeMid, 5);
            Check("free rate history", freeHist.Count == 1 && freeHist[0].FreeQty == 1 &&
                freeHist[0].QtyText == "10 pack +1 free");
            long freeDraft = db.SaveDraft(0, BillType.Wholesale, "Free Party", freeParty, 0m,
                new List<BillLine> { new BillLine { MedicineId = freeMid, Name = "Free Test Med", PackQty = 5, FreeQty = 1, UnitsPerPack = 10, Rate = 900m } });
            var freeDrafts = db.ListDrafts();
            Check("free draft roundtrip", freeDrafts.Count == 1 &&
                freeDrafts[0].Lines[0].FreeQty == 1);
            Eq("free draft total paid only", 4500m, freeDrafts[0].Total);
            db.DeleteDraft(freeDraft);
            db.SalesReturn(freeBill.Id, "free test return");
            Check("free return restores paid+free stock", db.StockOf(freeMid) == 200,
                db.StockOf(freeMid).ToString());

            // Party ledger + rate history + credit note + return
            long partyId = db.SaveParty(0, "Al-Noor Medical Store", "0300-1234567", 1000m);
            var pbill = db.SaveBill(BillType.Wholesale, "Al-Noor", partyId, "Admin",
                new List<BillLine> { new BillLine { MedicineId = mid, Name = "FEFO Test Med", PackQty = 1, UnitsPerPack = 10, Rate = 800m, CostPerUnit = 80m } },
                0m, 0m, false, 0m, 300m);
            Eq("party balance after bill (1000+500 due)", 1500m, db.PartyBalance(partyId));
            var hist = db.RateHistory(partyId, mid, 10);
            Check("rate history pack/loose", hist.Count == 1 && hist[0].Rate == 800m && hist[0].PackQty == 1 && hist[0].LooseQty == 0);
            db.CreditNote(partyId, 200m, "damaged");
            Eq("party balance after credit note", 1300m, db.PartyBalance(partyId));
            db.PartyPayment(partyId, 300m, "cash");
            Eq("party balance after payment", 1000m, db.PartyBalance(partyId));
            int stockPreReturn = db.StockOf(mid);
            db.SalesReturn(pbill.Id, "wrong item");
            Check("return restores stock", db.StockOf(mid) == stockPreReturn + 10);
            Eq("party balance after return", 500m, db.PartyBalance(partyId));
            var ledger = db.PartyLedger(partyId);
            Check("party ledger opening first",
                ledger.Count == 5 && ledger[0].Kind == "Opening" && ledger[0].RunningBalance == 1000m,
                ledger.Count.ToString());
            Check("party ledger running balance ends at balance",
                ledger[ledger.Count - 1].RunningBalance == db.PartyBalance(partyId));
            Check("party ledger kinds in order",
                ledger[1].Kind == "Bill" && ledger[2].Kind == "CreditNote" &&
                ledger[3].Kind == "Payment" && ledger[4].Kind == "SalesReturn");
            bool doubleReturnBlocked = false;
            try { db.SalesReturn(pbill.Id, "again"); } catch (InvalidOperationException) { doubleReturnBlocked = true; }
            Check("double return blocked", doubleReturnBlocked);

            // Supplier purchase -> stock in + balance
            long supId = db.SaveSupplier(0, "ABC Distributors", "042-123");
            int preStock = db.StockOf(mid);
            db.RecordPurchase(supId, new List<BillLine> { new BillLine { MedicineId = mid, Name = "FEFO", PackQty = 5, UnitsPerPack = 10, CostPerUnit = 80m } }, 2000m, "B-99", DateTime.Today.AddMonths(9));
            Check("purchase stock in", db.StockOf(mid) == preStock + 50);
            var sup = db.ListSuppliers()[0];
            Eq("supplier balance", 4000m - 2000m, sup.Balance);

            // F8 purchase rate history: har purchase, latest oopar.
            db.RecordPurchase(supId, new List<PurchaseLine> { new PurchaseLine {
                MedicineId = mid, Name = "FEFO", Qty = 10, IsBox = true, FreeQty = 1,
                UnitsPerPack = 10, CostRate = 850m, DiscountPct = 12m,
                BatchNo = "B-100", Expiry = DateTime.Today.AddMonths(9) } }, 0m, 2m);
            var phist = db.PurchaseRateHistory(mid, 50);
            Check("purchase rate history latest first",
                phist.Count == 2 && phist[0].CostRate == 850m && phist[0].IsBox &&
                phist[0].Qty == 10 && phist[0].FreeQty == 1 &&
                phist[0].DiscountPct == 12m && phist[0].WholeDiscountPct == 2m &&
                phist[0].SupplierName == "ABC Distributors" &&
                phist[0].QtyText == "10 dabba +1 free",
                phist.Count.ToString());
            Check("purchase rate history older below",
                phist.Count == 2 && phist[1].CostRate == 800m && phist[1].Qty == 5);
            Check("purchase rate history empty for never-bought",
                db.PurchaseRateHistory(freeMid, 50).Count == 0);

            // Delete guards: history wala supplier/party delete nahi hota,
            // khaali wala ho jata hai (row Delete button).
            bool supDeleteBlocked = false;
            try { db.DeleteSupplier(supId); } catch (InvalidOperationException) { supDeleteBlocked = true; }
            Check("supplier with history delete blocked", supDeleteBlocked);
            long emptySup = db.SaveSupplier(0, "Empty Supplier", "");
            db.DeleteSupplier(emptySup);
            Check("empty supplier deleted", !db.ListSuppliers().Exists(x => x.Id == emptySup));
            bool partyDeleteBlocked = false;
            try { db.DeleteParty(partyId); } catch (InvalidOperationException) { partyDeleteBlocked = true; }
            Check("party with khata delete blocked", partyDeleteBlocked);
            long emptyParty = db.SaveParty(0, "Empty Party", "", 0m);
            db.DeleteParty(emptyParty);
            Check("empty party deleted", !db.ListParties().Exists(x => x.Id == emptyParty));

            // Reports
            var rep = db.SalesReport(DateTime.Today, DateTime.Today, "day");
            Check("report has today", rep.Count == 1 && rep[0].Sales > 0m);

            // Downloadable report: aggregation (naam set karke, header check ke liye)
            db.SetSetting("pharmacy_name", "City Pharmacy");
            var daily = db.BuildReport(DateTime.Today, DateTime.Today);
            Check("daily report one day row", daily.Days.Count == 1 && daily.IsDaily);
            Check("daily report sales match day row", daily.Sales == daily.Days[0].Sales && daily.Sales > 0m);
            Check("daily report bills list", daily.BillList.Count >= 2);
            Check("daily report returned bill marked",
                daily.BillList.Exists(b => b.Status == "Returned"));
            Check("daily report returns counted", daily.ReturnsCount == 2 && daily.ReturnsAmount == 9800m, // 800 party return + 9000 free-test return
                daily.ReturnsCount + "/" + daily.ReturnsAmount);
            Check("daily report top medicines", daily.TopMedicines.Count > 0);
            Check("daily report party udhaar",
                daily.PartyBalances.Exists(x => x.Name == "Al-Noor Medical Store" && x.Balance == 500m)
                && daily.TotalUdhaar >= 500m);
            Check("daily report walkin+wholesale split",
                daily.WalkInBills + daily.WholesaleBills == daily.Bills);
            Check("report filename", daily.FileBaseName ==
                "MOOSApro-Report-" + DateTime.Today.ToString("yyyy-MM-dd"), daily.FileBaseName);
            var weekly = db.BuildReport(DateTime.Today.AddDays(-6), DateTime.Today);
            Check("weekly report 7 day rows", weekly.Days.Count == 7);
            var monthly = db.BuildReport(new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1),
                new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(1).AddDays(-1));
            Check("monthly report day rows", monthly.Days.Count ==
                DateTime.DaysInMonth(DateTime.Today.Year, DateTime.Today.Month));

            // CSV / Excel / PDF generation
            string csvReport = ReportExport.ToCsv(daily);
            Check("csv has summary+total", csvReport.Contains("SUMMARY") && csvReport.Contains("TOTAL")
                && csvReport.Contains("TOP MEDICINES") && csvReport.Contains("PARTY UDHAAR"));
            byte[] xlsx = ReportExport.ToXlsx(daily);
            Check("xlsx is zip", xlsx.Length > 1000 && xlsx[0] == 'P' && xlsx[1] == 'K');
            using (var zip = new System.IO.Compression.ZipArchive(new MemoryStream(xlsx)))
            {
                Check("xlsx sheets", zip.GetEntry("xl/workbook.xml") != null
                    && zip.GetEntry("xl/worksheets/sheet1.xml") != null
                    && zip.GetEntry("xl/worksheets/sheet2.xml") != null);
                using (var rd = new StreamReader(zip.GetEntry("xl/worksheets/sheet2.xml").Open()))
                    Check("xlsx day sheet has TOTAL", rd.ReadToEnd().Contains("TOTAL"));
            }
            byte[] pdf = ReportExport.ToPdf(daily);
            string pdfText = System.Text.Encoding.ASCII.GetString(pdf);
            Check("pdf header/eof", pdfText.StartsWith("%PDF-1.4") && pdfText.Contains("%%EOF"));
            Check("pdf has pharmacy + totals", pdfText.Contains("City Pharmacy")
                && pdfText.Contains("TOTAL SALES") && pdfText.Contains("Page 1 of"));
            // Multi-page: 90 days + long bill list must paginate with repeated headers
            var big = new ReportData
            {
                PharmacyName = "Test Pharmacy", Title = "Monthly Sales Report",
                PeriodLabel = "Test", From = DateTime.Today.AddDays(-89), To = DateTime.Today,
                Sales = 123456m, Bills = 999, Profit = 20000m
            };
            for (int i = 0; i < 90; i++)
                big.Days.Add(new ReportDayRow { Date = big.From.AddDays(i), Bills = 10, Sales = 1000m, Profit = 150m });
            for (int i = 0; i < 80; i++)
                big.BillList.Add(new ReportBillRow { BillNo = i + 1, Date = DateTime.Today, Customer = "Customer, With Comma", Total = 500m, Status = "Completed" });
            string bigPdf = System.Text.Encoding.ASCII.GetString(ReportExport.ToPdf(big));
            Check("pdf multipage", bigPdf.Contains("Page 2 of") && bigPdf.Contains("/Count 3") || bigPdf.Contains("Page 3 of"));
            Check("csv escapes commas", ReportExport.ToCsv(big).Contains("\"Customer, With Comma\""));
            big.IncludeProfit = false;
            Check("csv hides profit for non-admin", !ReportExport.ToCsv(big).Contains("Profit (Munafa)"));

            // Pharmacy name optional: khaali naam par headers saaf, koi khaali
            // pehli line / "City Pharmacy" default nahi ana chahiye.
            db.SetSetting("pharmacy_name", "");
            db.SetSetting("pharmacy_setup_done", "1");
            var noName = db.BuildReport(DateTime.Today, DateTime.Today);
            Check("empty pharmacy name report me khaali", noName.PharmacyName == "");
            string noNameCsv = ReportExport.ToCsv(noName);
            Check("empty name csv pehli line title",
                noNameCsv.StartsWith(noName.Title), noNameCsv.Split('\n')[0]);
            string noNamePdf = System.Text.Encoding.ASCII.GetString(ReportExport.ToPdf(noName));
            Check("empty name pdf header saaf",
                !noNamePdf.Contains("City Pharmacy") && noNamePdf.Contains("TOTAL SALES"));
            byte[] noNameXlsx = ReportExport.ToXlsx(noName);
            using (var zip2 = new System.IO.Compression.ZipArchive(new MemoryStream(noNameXlsx)))
            using (var rd2 = new StreamReader(zip2.GetEntry("xl/worksheets/sheet1.xml").Open()))
            {
                string sheet1 = rd2.ReadToEnd();
                Check("empty name xlsx summary title se shuru",
                    !sheet1.Contains("City Pharmacy") && sheet1.Contains(noName.Title));
            }
            // Address/phone hon, naam na ho: wo header mein phir bhi ayen.
            var addrOnly = new ReportData
            {
                PharmacyName = "", PharmacyAddress = "Main Bazaar", PharmacyPhone = "0300-1234567",
                Title = "Sales Report", PeriodLabel = "Test",
                From = DateTime.Today, To = DateTime.Today
            };
            string addrCsv = ReportExport.ToCsv(addrOnly);
            Check("naam na ho to address/phone csv header mein",
                addrCsv.StartsWith("Main Bazaar") && addrCsv.Contains("0300-1234567"));

            // CSV import: SeaSoft format, messy rows
            string csv = "\"pcode\",\"name1\",\"pack\",\"unit\",\"tp\",\"rp\",\"Pur_Rate\",\"GenericCode\",\"BarCode1\",\"CompanyCode\"\n" +
                         "\"90001\",\"Test Med 10mg \",\"\",\"10\",\"85.00\",\"100.00\",\"0.00\",\"12\",\"90001\",\"3\"\n" +
                         "\"90001\",\"Duplicate Code Med\",\"\",\"10\",\"85\",\"100\",\"0\",\"12\",\"90001\",\"3\"\n" +
                         "\"90002\",\"\",\"\",\"1\",\"10\",\"20\",\"0\",\"0\",\"90002\",\"3\"\n" +
                         "\n" +
                         "\"90003\",\"Text Rate Med\",\"Strip\",\"5\",\"Rs 42.50\",\"50\",\"40\",\"0\",\"90003\",\"3\"\n";
            var rows = CsvImport.ReadCsv(new StringReader(csv));
            Check("seasoft headers pehchane", CsvImport.IsSeaSoft(rows[0]));
            Check("aam headers seasoft nahi",
                !CsvImport.IsSeaSoft(new[] { "Name", "Retail Rate", "Pack", "Barcode" }));
            var map = CsvImport.AutoMap(rows[0]);
            var problems = new ImportResult();
            var meds = CsvImport.RowsToMedicines(rows, map, true, problems);
            Check("csv parsed 2 valid", meds.Count == 2, meds.Count.ToString());
            Check("csv skipped dup+blank name", problems.SkippedCount == 2, problems.SkippedCount.ToString());
            var preview = db.PreviewImport(meds);
            Check("import preview new=2", preview.NewCount == 2);
            var imp = db.ImportMedicines(meds, null);
            Check("import new=2", imp.NewCount == 2);
            meds[0].RetailRate = 110m;
            var imp2 = db.ImportMedicines(meds, null);
            Check("re-import updates", imp2.UpdatedCount == 2 && imp2.NewCount == 0);
            Eq("rate updated", 110m, db.GetByBarcode("90001").RetailRate);
        }

        // Backup round-trip: copy file, reopen, data intact
        string backup = Path.Combine(dir, "backup.db");
        File.Copy(dbPath, backup);
        using (var db2 = OpenDb(backup))
        {
            Check("backup round-trip medicines", db2.CountMedicines() >= 33);
            Check("backup round-trip bills", db2.PreviousBills("", 10).Count >= 2);
        }

        // Real SeaSoft file: import + search performance (if provided)
        string seaSoft = args.Length > 0 ? args[0] : null;
        if (seaSoft != null && File.Exists(seaSoft))
        {
            string bigPath = Path.Combine(dir, "big.db");
            using (var db = OpenDb(bigPath))
            {
                var sw = Stopwatch.StartNew();
                List<string[]> rows;
                using (var sr = new StreamReader(seaSoft)) rows = CsvImport.ReadCsv(sr);
                var map = CsvImport.AutoMap(rows[0]);
                var problems = new ImportResult();
                var meds = CsvImport.RowsToMedicines(rows, map, true, problems);
                var imp = db.ImportMedicines(meds, null);
                sw.Stop();
                Console.WriteLine("SeaSoft import: rows=" + (rows.Count - 1) + " parsed=" + meds.Count +
                    " new=" + imp.NewCount + " skipped=" + problems.SkippedCount + " in " + sw.ElapsedMilliseconds + "ms");
                Check("seasoft imported >23000", imp.NewCount > 23000, imp.NewCount.ToString());
                Check("seasoft import under 30s", sw.ElapsedMilliseconds < 30000, sw.ElapsedMilliseconds + "ms");
                sw.Restart();
                int hits = 0;
                for (int i = 0; i < 50; i++) hits += db.SearchMedicines("panadol", 15).Count;
                sw.Stop();
                Console.WriteLine("Search x50: " + sw.ElapsedMilliseconds + "ms, hits=" + hits);
                Check("search fast (<50ms avg)", sw.ElapsedMilliseconds < 2500, sw.ElapsedMilliseconds + "ms/50");
                var artifen = db.GetByBarcode("01001");
                Check("seasoft sample Artifen", artifen != null && artifen.RetailRate == 980m && artifen.WholesaleRate == 833m && artifen.UnitsPerPack == 100);
            }
        }
        else Console.WriteLine("(SeaSoft file not provided; skipped big import test)");

        // --- QTY-P/QTY-L: mixed bill stock + reload, purani DB migration ---
        {
            string p2 = Path.Combine(dir, "packloose.db");
            using (var db2 = OpenDb(p2))
            {
                long m2 = db2.SaveMedicine(new Medicine { Name = "Mixed Med", UnitsPerPack = 10, RetailRate = 1000m, WholesaleRate = 850m, CostRate = 800m });
                db2.AddStock(m2, 100, "B1", DateTime.Today.AddMonths(6), 80m);
                var mb = db2.SaveBill(BillType.Wholesale, "Party", null, "Admin",
                    new List<BillLine> { new BillLine { MedicineId = m2, Name = "Mixed Med", PackQty = 2, LooseQty = 5, UnitsPerPack = 10, Rate = 850m, DiscountPct = 10m, CostPerUnit = 80m } },
                    0m, 0m, false, 0m, 0m);
                Eq("mixed bill total (2x850+5x85)-10%", 1912.50m, mb.Total);
                Check("mixed bill stock deducted 25 units", db2.StockOf(m2) == 75, db2.StockOf(m2).ToString());
                var reloaded = db2.GetBill(mb.Id);
                Check("mixed bill pack/loose reload",
                    reloaded.Lines[0].PackQty == 2 && reloaded.Lines[0].LooseQty == 5 &&
                    reloaded.Lines[0].Amount == 1912.50m);
                // Bill-level discount % save + reload (parchi par % dikhta hai)
                var dbill = db2.SaveBill(BillType.WalkIn, "Walk-in", null, "Admin",
                    new List<BillLine> { new BillLine { MedicineId = m2, Name = "Mixed Med", LooseQty = 10, UnitsPerPack = 10, Rate = 1000m, CostPerUnit = 80m } },
                    12m, 0m, false, 1000m, 880m);
                Eq("bill discount pct saved", 12m, db2.GetBill(dbill.Id).DiscountPct);
                Eq("bill discount total", 880m, dbill.Total);
                int preReturn = db2.StockOf(m2);
                db2.SalesReturn(mb.Id, "test");
                Check("mixed return restores 25 units", db2.StockOf(m2) == preReturn + 25);
            }

            // Purani (v1.6) DB: bill_items/draft_items mein pack_qty nahi tha,
            // rate pack rate tha — migration qty ko pack manay gi taake
            // reprint amount waisi hi rahe.
            string p3 = Path.Combine(dir, "old.db");
            using (var raw = new SqliteConnection("Data Source=" + p3))
            {
                raw.Open();
                void Raw(string sql) { using (var c = raw.CreateCommand()) { c.CommandText = sql; c.ExecuteNonQuery(); } }
                Raw("CREATE TABLE bills(id INTEGER PRIMARY KEY, bill_no INTEGER UNIQUE NOT NULL, date TEXT, type INTEGER, customer_name TEXT, party_id INTEGER, user_name TEXT, gross_paisa INTEGER, discount_paisa INTEGER, sales_tax_paisa INTEGER, total_paisa INTEGER, cash_paisa INTEGER, paid_paisa INTEGER, profit_paisa INTEGER, status TEXT DEFAULT 'Completed')");
                Raw("CREATE TABLE bill_items(id INTEGER PRIMARY KEY, bill_id INTEGER NOT NULL, medicine_id INTEGER, name TEXT, pack TEXT, qty INTEGER, is_box INTEGER, units_per_pack INTEGER, units_sold INTEGER, rate_paisa INTEGER, discount_bp INTEGER, sales_tax_paisa INTEGER, amount_paisa INTEGER, cost_paisa INTEGER)");
                Raw("CREATE TABLE drafts(id INTEGER PRIMARY KEY, updated TEXT, type INTEGER, customer_name TEXT, party_id INTEGER, discount_bp INTEGER)");
                Raw("CREATE TABLE draft_items(id INTEGER PRIMARY KEY, draft_id INTEGER, medicine_id INTEGER, name TEXT, pack TEXT, qty INTEGER, is_box INTEGER, units_per_pack INTEGER, rate_paisa INTEGER, discount_bp INTEGER, sales_tax_paisa INTEGER, cost_paisa INTEGER)");
                Raw("INSERT INTO bills VALUES(1,7,'2026-12-10 10:00:00',0,'Walk-in',NULL,'Admin',196000,0,0,196000,196000,196000,0,'Completed')");
                Raw("INSERT INTO bill_items VALUES(1,1,1,'Artifen','10x10',2,0,100,2,98000,0,0,196000,800)");
                Raw("INSERT INTO drafts VALUES(1,'2026-12-10 10:00:00',1,'Party',NULL,0)");
                Raw("INSERT INTO draft_items VALUES(1,1,1,'Artifen','10x10',3,1,100,83300,0,0,800)");
            }
            using (var db3 = OpenDb(p3))
            {
                var old = db3.GetBill(1);
                Check("old bill migrated as pack, amount unchanged",
                    old.Lines[0].PackQty == 2 && old.Lines[0].LooseQty == 0 &&
                    old.Lines[0].Amount == 1960m && old.Total == 1960m,
                    old.Lines[0].PackQty + "/" + old.Lines[0].LooseQty + " " + old.Lines[0].Amount);
                var oldDrafts = db3.ListDrafts();
                Check("old draft migrated as pack",
                    oldDrafts.Count == 1 && oldDrafts[0].Lines[0].PackQty == 3 &&
                    oldDrafts[0].Lines[0].LooseQty == 0);
                Check("old bill/draft free_qty migrated to 0",
                    old.Lines[0].FreeQty == 0 && oldDrafts[0].Lines[0].FreeQty == 0);
            }
        }


        // --- Deep round: search index, counts, shortage, backup, dup ---
        {
            string p4 = Path.Combine(dir, "deep.db");
            using (var db = OpenDb(p4))
            {
                long a = db.SaveMedicine(new Medicine { Name = "Panadol Extra", Generic = "Paracetamol", UnitsPerPack = 10, RetailRate = 100m, Barcode = "111" });
                long b = db.SaveMedicine(new Medicine { Name = "Xpanadol Syrup", Generic = "Other", UnitsPerPack = 1, RetailRate = 50m });
                long c = db.SaveMedicine(new Medicine { Name = "Brufen", Generic = "Panadol-jaisa generic", UnitsPerPack = 10, RetailRate = 80m });
                long d = db.SaveMedicine(new Medicine { Name = "100% Herbal", UnitsPerPack = 1, RetailRate = 10m });
                var hits = db.SearchMedicines("panadol", 10);
                Check("search rank name-prefix pehle",
                    hits.Count == 3 && hits[0].Id == a && hits[1].Id == c && hits[2].Id == b,
                    string.Join(",", hits.ConvertAll(h => h.Name)));
                Check("search % wildcard nahi, literal hai",
                    db.SearchMedicines("%", 10).Count == 1 &&
                    db.SearchMedicines("100%", 10)[0].Id == d);
                Check("search barcode se bhi", db.SearchMedicines("111", 10).Exists(m => m.Id == a));
                // Index refresh: rename + delete + naya
                var med = db.GetMedicine(b); med.Name = "Zzz Syrup"; db.SaveMedicine(med);
                Check("search rename ke baad purana naam nahi",
                    !db.SearchMedicines("xpanadol", 10).Exists(m => m.Id == b) &&
                    db.SearchMedicines("zzz", 10).Exists(m => m.Id == b));
                db.DeleteMedicine(d);
                Check("search delete ke baad nahi", db.SearchMedicines("herbal", 10).Count == 0);
                long e = db.SaveMedicine(new Medicine { Name = "Herbal New", UnitsPerPack = 1, RetailRate = 5m });
                Check("search naya save foran milta hai", db.SearchMedicines("herbal", 10).Exists(m => m.Id == e));

                // Chips counts = list counts
                db.AddStock(a, 5, "B1", DateTime.Today.AddDays(10), 5m);
                db.AddStock(c, 500, "B2", DateTime.Today.AddDays(10), 5m);
                Check("expiry count list jaisa", db.ExpirySoonCount(30) == db.ExpiryList(30, false).Count,
                    db.ExpirySoonCount(30) + " vs " + db.ExpiryList(30, false).Count);
                Check("low stock count list jaisa", db.LowStockCount() == db.LowStock().Count,
                    db.LowStockCount() + " vs " + db.LowStock().Count);

                // Stock shortage: record wali dawai par warning, seed-bina-record par nahi
                var shortLines = new List<BillLine> {
                    new BillLine { MedicineId = a, Name = "Panadol Extra", LooseQty = 50, UnitsPerPack = 10, Rate = 100m },
                    new BillLine { MedicineId = e, Name = "Herbal New", LooseQty = 50, UnitsPerPack = 1, Rate = 5m },
                    new BillLine { MedicineId = c, Name = "Brufen", LooseQty = 10, UnitsPerPack = 10, Rate = 80m },
                };
                var shortages = db.CheckStockShortages(shortLines);
                Check("shortage sirf stock-record wali par",
                    shortages.Count == 1 && shortages[0].MedicineId == a &&
                    shortages[0].StockUnits == 5 && shortages[0].WantedUnits == 50);

                // Draft discount alag, line discount alag (join collision)
                db.SaveDraft(0, BillType.Wholesale, "Party", null, 7m,
                    new List<BillLine> { new BillLine { MedicineId = a, Name = "Panadol Extra", PackQty = 1, UnitsPerPack = 10, Rate = 100m, DiscountPct = 3m } });
                var drafts2 = db.ListDrafts();
                Check("draft bill discount 7, line discount 3",
                    drafts2.Count == 1 && drafts2[0].DiscountPct == 7m &&
                    drafts2[0].Lines[0].DiscountPct == 3m,
                    drafts2.Count > 0 ? drafts2[0].DiscountPct + "/" + drafts2[0].Lines[0].DiscountPct : "none");

                // Import preview: file ke andar duplicate
                var dupMeds = new List<Medicine> {
                    new Medicine { Code = "D1", Name = "Dup Med", UnitsPerPack = 1, RetailRate = 10m },
                    new Medicine { Code = "D1", Name = "Dup Med", UnitsPerPack = 1, RetailRate = 12m },
                    new Medicine { Code = "D2", Name = "Other Med", UnitsPerPack = 1, RetailRate = 10m },
                };
                var dupPreview = db.PreviewImport(dupMeds);
                Check("import preview duplicate gin-ti",
                    dupPreview.DuplicateCount == 1 && dupPreview.NewCount == 2,
                    dupPreview.DuplicateCount + "/" + dupPreview.NewCount);
            }

            // Auto-backup: roz ek, 7 se purani saaf, doosri dafa nahi banti
            string bkFolder = Path.Combine(dir, "autobackup");
            string srcDb = Path.Combine(dir, "deep.db");
            var day0 = new DateTime(2026, 12, 1);
            for (int i = 0; i < 10; i++)
                AutoBackup.EnsureDailyBackup(srcDb, bkFolder, day0.AddDays(i));
            Check("auto-backup sirf 7 rehti hain",
                Directory.GetFiles(bkFolder, "moosapro-backup-*.db").Length == 7);
            Check("auto-backup aaj ki mojood, dobara nahi",
                AutoBackup.EnsureDailyBackup(srcDb, bkFolder, day0.AddDays(9)) == null);
            Check("auto-backup last sab se nayi",
                AutoBackup.LastBackup(bkFolder).EndsWith("2026-12-10.db"));
            File.WriteAllText(Path.Combine(bkFolder, "meri-apni-file.db"), "x");
            AutoBackup.Prune(bkFolder, 7);
            Check("auto-backup user ki file nahi chherti",
                File.Exists(Path.Combine(bkFolder, "meri-apni-file.db")));

            // Migration safety copy: purani DB khulne par .bak banti hai
            string p5 = Path.Combine(dir, "old2.db");
            using (var raw = new SqliteConnection("Data Source=" + p5))
            {
                raw.Open();
                using (var cmd = raw.CreateCommand())
                {
                    cmd.CommandText =
                        "CREATE TABLE bill_items(id INTEGER PRIMARY KEY, bill_id INTEGER NOT NULL, medicine_id INTEGER, name TEXT, pack TEXT, qty INTEGER, is_box INTEGER, units_per_pack INTEGER, units_sold INTEGER, rate_paisa INTEGER, discount_bp INTEGER, sales_tax_paisa INTEGER, amount_paisa INTEGER, cost_paisa INTEGER);" +
                        "CREATE TABLE draft_items(id INTEGER PRIMARY KEY, draft_id INTEGER, medicine_id INTEGER, name TEXT, pack TEXT, qty INTEGER, is_box INTEGER, units_per_pack INTEGER, rate_paisa INTEGER, discount_bp INTEGER, sales_tax_paisa INTEGER, cost_paisa INTEGER);";
                    cmd.ExecuteNonQuery();
                }
            }
            using (var db5 = OpenDb(p5)) { }
            Check("migration se pehle safety copy bani",
                Directory.GetFiles(dir, "old2.db.pre-migration-*.bak").Length == 1);
            using (var db5 = OpenDb(p5)) { }
            Check("migration safety copy dobara nahi banti",
                Directory.GetFiles(dir, "old2.db.pre-migration-*.bak").Length == 1);
        }

        // --- Licensing: Ed25519 sign/verify ---
        var rfcSeed = Licensing.FromHex("9d61b19deffebc3a642bda9f75b8b1e9a1a2c3d4e5f60718293a4b5c6d7e8f90a");
        var rfcPub = Ed25519.PublicKeyFromSeed(rfcSeed);
        Check("ed25519 pubkey derives", rfcPub.Length == 32);
        var msg = System.Text.Encoding.ASCII.GetBytes("PharmaPro test");
        var sig = Ed25519.Sign(rfcSeed, msg);
        Check("ed25519 sign/verify", Ed25519.Verify(rfcPub, msg, sig));
        var badSig = (byte[])sig.Clone(); badSig[10] ^= 1;
        Check("ed25519 forged sig rejected", !Ed25519.Verify(rfcPub, msg, badSig));

        // --- Licensing: code round-trip / wrong PC / expiry / trial / clock ---
        var testSeed = Licensing.FromHex("00112233445566778899aabbccddeeff00112233445566778899aabbccddeeff");
        var testPub = Ed25519.PublicKeyFromSeed(testSeed);
        var hashA = System.Security.Cryptography.SHA256.Create().ComputeHash(
            System.Text.Encoding.UTF8.GetBytes("machine-A"));
        var hashB = System.Security.Cryptography.SHA256.Create().ComputeHash(
            System.Text.Encoding.UTF8.GetBytes("machine-B"));
        var bindA = Licensing.PcBinding(hashA);
        var bindB = Licensing.PcBinding(hashB);
        var pcCode = Licensing.PcCode(hashA);
        byte[] parsedBind;
        Check("pc code round-trip", Licensing.TryParsePcCode(pcCode, out parsedBind) &&
            Licensing.ToHex(parsedBind) == Licensing.ToHex(bindA), pcCode);

        var today = new DateTime(2026, 12, 11);
        var code1y = Licensing.IssueCode(testSeed, bindA, today.AddYears(1));
        var info1y = Licensing.VerifyCode(code1y, bindA, today, testPub);
        Check("code verify ok", info1y != null && info1y.Status == LicenseStatus.Licensed && info1y.DaysLeft >= 364);
        Check("code wrong PC rejected", Licensing.VerifyCode(code1y, bindB, today, testPub) == null);
        var codePast = Licensing.IssueCode(testSeed, bindA, today.AddDays(-1));
        var infoPast = Licensing.VerifyCode(codePast, bindA, today, testPub);
        Check("expired code detected", infoPast != null && infoPast.Status == LicenseStatus.LicenseExpired);
        var codeLife = Licensing.IssueCode(testSeed, bindA, null);
        var infoLife = Licensing.VerifyCode(codeLife, bindA, today.AddYears(30), testPub);
        Check("lifetime code", infoLife != null && infoLife.IsLifetime && infoLife.Usable);
        var tampered = code1y.Substring(0, code1y.Length - 2) + (code1y.EndsWith("A") ? "B" : "A") + code1y.Substring(code1y.Length - 1);
        Check("tampered code rejected", Licensing.VerifyCode(tampered, bindA, today, testPub) == null);

        var trial = Licensing.Evaluate(today, today, today, null, bindA, testPub);
        Check("trial day 1", trial.Status == LicenseStatus.Trial && trial.DaysLeft == Licensing.TrialDays);
        var trialEnd = Licensing.Evaluate(today.AddDays(Licensing.TrialDays), today, today, null, bindA, testPub);
        Check("trial expired", trialEnd.Status == LicenseStatus.TrialExpired && !trialEnd.Usable);
        var clockBack = Licensing.Evaluate(today.AddDays(-30), today.AddDays(-60), today, code1y, bindA, testPub);
        Check("clock rollback flagged", clockBack.Status == LicenseStatus.ClockTampered);
        var warn = Licensing.Evaluate(today, today.AddDays(-10), today, null, bindA, testPub);
        Check("expiry warning in last 7 days", warn.WarnExpiring);

        // --- Printer auto-select (FAISAL: print par PDF save aa jata tha) ---
        Check("pdf printer virtual", PrinterPick.IsVirtual("Microsoft Print to PDF"));
        Check("xps virtual", PrinterPick.IsVirtual("Microsoft XPS Document Writer"));
        Check("fax virtual", PrinterPick.IsVirtual("Fax"));
        Check("onenote virtual", PrinterPick.IsVirtual("Send To OneNote 2016"));
        Check("thermal not virtual", !PrinterPick.IsVirtual("POS-58"));
        Check("hp not virtual", !PrinterPick.IsVirtual("HP LaserJet Pro M404"));
        Check("pos looks thermal", PrinterPick.LooksThermal("XP-80C"));
        Check("hp not thermal", !PrinterPick.LooksThermal("HP LaserJet Pro M404"));

        var pcPrinters = new List<string> {
            "Microsoft Print to PDF", "Microsoft XPS Document Writer",
            "HP LaserJet Pro M404", "POS-58" };
        // Default PDF hai, thermal parchi POS par jaye
        Check("thermal pick beats pdf default",
            PrinterPick.Pick(pcPrinters, "", "Microsoft Print to PDF", true) == "POS-58");
        // A4 HP par jaye, thermal par nahi
        Check("a4 pick non-thermal",
            PrinterPick.Pick(pcPrinters, "", "Microsoft Print to PDF", false) == "HP LaserJet Pro M404");
        // Settings mein chuna hua asal printer sab se pehle
        Check("saved printer wins",
            PrinterPick.Pick(pcPrinters, "HP LaserJet Pro M404", "POS-58", true) == "HP LaserJet Pro M404");
        // Saved virtual ho to ignore, asal chuna jaye
        Check("saved virtual ignored",
            PrinterPick.Pick(pcPrinters, "Microsoft Print to PDF", "Microsoft Print to PDF", true) == "POS-58");
        // Thermal naam na ho to Windows default (asal) chale
        Check("default real printer used",
            PrinterPick.Pick(new List<string> { "Microsoft Print to PDF", "Canon G2010", "HP DeskJet" },
                "", "HP DeskJet", true) == "HP DeskJet");
        // Sirf virtual hon to null (friendly message ayega, PDF save nahi)
        Check("only virtual gives null",
            PrinterPick.Pick(new List<string> { "Microsoft Print to PDF", "Fax" },
                "", "Microsoft Print to PDF", true) == null);
        Check("no printers gives null",
            PrinterPick.Pick(new List<string>(), "", null, true) == null);
        // Saved printer ab PC par na ho to auto par gir jaye
        Check("missing saved falls back",
            PrinterPick.Pick(pcPrinters, "Purana Printer", "Microsoft Print to PDF", true) == "POS-58");

        // ---- Print geometry: bill printable hisse ke andar ----
        // 80mm default: paper 302, printable 272 (origin 15),
        // content 240, donon taraf printable mein 16 margin.
        var g80 = PrintGeometry.Thermal(80, null, null);
        Check("80mm content inside printable",
            g80.LeftMarginInPrintable >= PrintGeometry.SafeMargin &&
            g80.RightMarginInPrintable >= PrintGeometry.SafeMargin,
            g80.LeftMarginInPrintable + "/" + g80.RightMarginInPrintable);
        Check("80mm content 240 centered in printable",
            g80.ContentWidth == 240 &&
            Math.Abs(g80.LeftMarginInPrintable - g80.RightMarginInPrintable) < 0.01);
        // Driver asal printable bataye (origin 20, width 260):
        var g80d = PrintGeometry.Thermal(80, 20, 260);
        Check("80mm driver area respected",
            g80d.LeftPad >= 20 + PrintGeometry.SafeMargin &&
            g80d.LeftPad + g80d.ContentWidth <= 20 + 260 - PrintGeometry.SafeMargin);
        // Tang printable (240) par content aur tang:
        var g80n = PrintGeometry.Thermal(80, 31, 240);
        Check("80mm narrow printable shrinks content",
            g80n.ContentWidth == 240 - 2 * PrintGeometry.SafeMargin &&
            g80n.LeftMarginInPrintable >= PrintGeometry.SafeMargin &&
            g80n.RightMarginInPrintable >= PrintGeometry.SafeMargin);
        // Borderless driver (poora paper printable) par bhi had:
        var g80b = PrintGeometry.Thermal(80, 0, 302);
        Check("80mm borderless still capped",
            g80b.ContentWidth == 240 && g80b.LeftPad == 31);
        var g58 = PrintGeometry.Thermal(58, null, null);
        Check("58mm content inside printable",
            g58.ContentWidth == 156 &&
            g58.LeftMarginInPrintable >= PrintGeometry.SafeMargin &&
            g58.RightMarginInPrintable >= PrintGeometry.SafeMargin,
            g58.LeftMarginInPrintable + "/" + g58.RightMarginInPrintable);
        var g58d = PrintGeometry.Thermal(58, 24, 170);
        Check("58mm driver area respected",
            g58d.LeftPad >= 24 + PrintGeometry.SafeMargin &&
            g58d.LeftPad + g58d.ContentWidth <= 24 + 170 - PrintGeometry.SafeMargin);
        var ga4 = PrintGeometry.A4();
        Check("A4 content inside printable",
            ga4.LeftMarginInPrintable >= PrintGeometry.SafeMargin &&
            ga4.RightMarginInPrintable >= PrintGeometry.SafeMargin);
        // Oopar khaali jagah kam (printer ka top margin bhi judta
        // hai), neeche teesre note ke baad cutter ki jagah lekin
        // lambi dum nahi (FAISAL).
        Check("thermal top pad zero",
            PrintGeometry.ThermalTopPad(false) == 0 &&
            PrintGeometry.ThermalTopPad(true) == 0);
        // Driver supported paper height: content ke qareeb
        // tareen bari height, had se zyada bari ho to custom.
        Check("media height nearest above",
            PrintGeometry.ChooseMediaHeight(620,
                new List<double> { 378, 567, 756, 1123 }) == 756);
        Check("media height too tall rejected",
            PrintGeometry.ChooseMediaHeight(600,
                new List<double> { 1123 }) == 0);
        Check("media height none",
            PrintGeometry.ChooseMediaHeight(600, null) == 0);
        Check("thermal note clearance sane",
            PrintGeometry.ThermalBottomPad + PrintGeometry.ThermalNoteFeed >= 30 &&
            PrintGeometry.ThermalBottomPad + PrintGeometry.ThermalNoteFeed <= 40);

        // ---- Print values: koi value kate/ghayab na ho ----
        // FREE Qty khaane mein paid+free (FAISAL: 10+1),
        // Description mein dobara nahi.
        Check("print qty text paid plus free",
            new BillLine { LooseQty = 10, FreeQty = 1 }.PrintQtyText == "10+1");
        Check("print qty text no free plain",
            new BillLine { LooseQty = 10 }.PrintQtyText == "10");
        Check("print qty text free only",
            new BillLine { FreeQty = 2 }.PrintQtyText == "0+2");
        Check("print description free only",
            new BillLine { Name = "FO", Pack = "10s", FreeQty = 2 }.PrintDescription
                == "FO 10s");
        Check("print description no free",
            new BillLine { Name = "Panadol", Pack = "100s" }.PrintDescription
                == "Panadol 100s");
        // Lamba bina-space lafz tukron mein (58mm desc ~7 harf/line)
        string broken = PrintLayout.BreakLongWords("ABCDEFGHIJKLMNOP", 6);
        Check("break long word chunks",
            broken.Replace("\u200B", "") == "ABCDEFGHIJKLMNOP"
            && broken.Split('\u200B').Length == 3, broken);
        Check("break short word untouched",
            PrintLayout.BreakLongWords("Brufen 100s", 6) == "Brufen 100s");
        // Wrap lines: lafz agli line par jaye to gina jaye
        Check("estimate lines word wrap",
            PrintLayout.EstimateLines("aaaa bbbb cccc", 9) == 2);
        Check("estimate lines long word",
            PrintLayout.EstimateLines("aaaaaaaaaaaaaaaaaaaa", 7) == 3);
        Check("estimate lines empty", PrintLayout.EstimateLines("", 10) == 1);
        // 58mm Description khaana (42-6 inner, 8.4 font): ~6-7 harf/line
        double cpl58 = PrintLayout.CharsPerLine(36, 8.4, true);
        Check("58mm desc chars per line", cpl58 > 5 && cpl58 < 8, cpl58.ToString());
        // Bara number fit: font chhota ho, floor se neeche nahi
        double fitAmt = PrintLayout.FitFontSize(12, 10.5, 34, true);
        Check("fit font shrinks big amount", fitAmt < 7 && fitAmt >= 5,
            fitAmt.ToString());
        Check("fit font keeps small amount",
            PrintLayout.FitFontSize(5, 10.5, 44, true) == 10.5);
        // Discount split: item + bill dono hon to alag rows
        decimal billPart;
        Check("discount split both",
            PrintLayout.DiscountSplit(500m, 300m, out billPart) && billPart == 200m);
        Check("discount split bill only",
            !PrintLayout.DiscountSplit(500m, 0m, out billPart) && billPart == 500m);
        Check("discount split item only",
            !PrintLayout.DiscountSplit(300m, 300m, out billPart) && billPart == 0m);
        var splitBill = new BillRecord { Discount = 500m };
        splitBill.Lines.Add(new BillLine { PackQty = 1, Rate = 3000m, DiscountPct = 10m });
        Eq("bill item discount total", 300m, splitBill.ItemDiscountTotal);
        Eq("bill discount part", 200m, splitBill.BillDiscountPart);
        // Cash kam diya to Baqi, zyada to Wapsi
        decimal cashAmt;
        Check("cash short is due",
            PrintLayout.CashIsDue(800m, 1000m, out cashAmt) && cashAmt == 200m);
        Check("cash over is change",
            !PrintLayout.CashIsDue(1500m, 1000m, out cashAmt) && cashAmt == 500m);
        Check("cash exact zero change",
            !PrintLayout.CashIsDue(1000m, 1000m, out cashAmt) && cashAmt == 0m);

        // ---- Bill modify + purchase free/discount/modify + history ----
        string dir3 = Path.Combine(Path.GetTempPath(), "pharmacy-tests3-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir3);
        using (var db3 = OpenDb(Path.Combine(dir3, "test.db")))
        {
            long medId = db3.SaveMedicine(new Medicine
            {
                Name = "ModifyMed", Pack = "10s", UnitsPerPack = 10,
                RetailRate = 500m, WholesaleRate = 450m, CostRate = 300m
            });
            db3.AddOpeningStock(medId, 10, 0, DateTime.Today.AddYears(1), 300m);
            Check("opening stock 100", db3.StockOf(medId) == 100);

            // Purchase: 10 dabba @300, 1 free dabba, item disc 10%,
            // poori purchase disc 5% -> gross 3000, item disc 300,
            // whole disc 135, total 2565. Stock +110 (free samait).
            long sup3 = db3.SaveSupplier(0, "Modify Supplier", "");
            long purId = db3.RecordPurchase(sup3, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = medId, Name = "ModifyMed", Pack = "10s",
                    Qty = 10, IsBox = true, FreeQty = 1, UnitsPerPack = 10,
                    CostRate = 300m, DiscountPct = 10m, BatchNo = "MB1",
                    Expiry = DateTime.Today.AddYears(1) } }, 1000m, 5m);
            var pur = db3.GetPurchase(purId);
            Eq("purchase gross", 3000m, pur.Gross);
            Eq("purchase discount item+whole", 435m, pur.Discount);
            Eq("purchase total", 2565m, pur.Total);
            Eq("purchase baqi", 1565m, pur.Baqi);
            Check("purchase stock paid+free", db3.StockOf(medId) == 210,
                db3.StockOf(medId).ToString());
            Check("purchase line free saved",
                pur.Lines.Count == 1 && pur.Lines[0].FreeQty == 1 &&
                pur.Lines[0].DiscountPct == 10m && pur.Lines[0].IsBox);
            Check("previous purchases list",
                db3.PreviousPurchases("", 10).Exists(x => x.Id == purId));

            // Bill: 2 pack wholesale party ko, paid 0 -> khata 900.
            long party3 = db3.SaveParty(0, "Modify Party", "", 0m);
            var bill3 = db3.SaveBill(BillType.Wholesale, "Modify Party", party3, "Admin",
                new List<BillLine> { new BillLine { MedicineId = medId, Name = "ModifyMed",
                    Pack = "10s", PackQty = 2, UnitsPerPack = 10, Rate = 450m,
                    CostPerUnit = 30m } }, 0m, 0m, false, 900m, 0m);
            Check("bill stock deducted", db3.StockOf(medId) == 190);
            Eq("party khata after bill", 900m, db3.PartyBalance(party3));

            // Bill modify: 2 pack ki jagah 3 pack, paid 500.
            // Stock 210-30=180, khata 1350-500=850, bill no wahi.
            var modBill = db3.UpdateBill(bill3.Id, BillType.Wholesale, "Modify Party",
                party3, "Admin",
                new List<BillLine> { new BillLine { MedicineId = medId, Name = "ModifyMed",
                    Pack = "10s", PackQty = 3, UnitsPerPack = 10, Rate = 450m,
                    CostPerUnit = 30m } }, 0m, 0m, false, 1350m, 500m);
            Check("bill modify same number", modBill.BillNo == bill3.BillNo);
            Eq("bill modify total", 1350m, modBill.Total);
            Check("bill modify stock adjusted", db3.StockOf(medId) == 180,
                db3.StockOf(medId).ToString());
            Eq("bill modify khata adjusted", 850m, db3.PartyBalance(party3));

            // Purchase modify: 10+1 free ki jagah 5 dabba, koi free
            // nahi, koi discount nahi, paid 1500. Stock: 180-110+50=120.
            var modPur = db3.UpdatePurchase(purId, sup3, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = medId, Name = "ModifyMed", Pack = "10s",
                    Qty = 5, IsBox = true, FreeQty = 0, UnitsPerPack = 10,
                    CostRate = 300m, DiscountPct = 0m, BatchNo = "MB1",
                    Expiry = DateTime.Today.AddYears(1) } }, 1500m, 0m);
            Eq("purchase modify total", 1500m, modPur.Total);
            Eq("purchase modify baqi", 0m, modPur.Baqi);
            Check("purchase modify stock adjusted", db3.StockOf(medId) == 120,
                db3.StockOf(medId).ToString());
            Eq("supplier balance after modify", 0m,
                db3.ListSuppliers().Find(x => x.Id == sup3).Balance);

            // Stock history: balance aakhir mein asal stock par,
            // har qadam ki detail mojood.
            var hist = db3.StockHistory(medId, 0);
            Check("history ends at actual stock",
                hist.Count > 0 && hist[hist.Count - 1].Balance == db3.StockOf(medId),
                hist.Count + " rows");
            Check("history has opening/purchase/sale/modify",
                hist.Exists(x => x.Kind == "Opening") &&
                hist.Exists(x => x.Kind == "Purchase") &&
                hist.Exists(x => x.Kind == "Sale") &&
                hist.Exists(x => x.Kind == "Bill Modify") &&
                hist.Exists(x => x.Kind == "Purchase Modify"));

            // Return shuda bill modify nahi hota.
            db3.SalesReturn(bill3.Id, "test");
            Check("return stock back", db3.StockOf(medId) == 150);
            bool modBlocked = false;
            try
            {
                db3.UpdateBill(bill3.Id, BillType.WalkIn, "", null, "Admin",
                    new List<BillLine> { new BillLine { MedicineId = medId,
                        Name = "ModifyMed", LooseQty = 1, UnitsPerPack = 10,
                        Rate = 50m } }, 0m, 0m, false, 50m, 50m);
            }
            catch (InvalidOperationException) { modBlocked = true; }
            Check("returned bill modify blocked", modBlocked);
            var hist2 = db3.StockHistory(medId, 0);
            Check("history after return ends at stock",
                hist2[hist2.Count - 1].Balance == 150 &&
                hist2.Exists(x => x.Kind == "Return"));
        }

        // ---- Audit round: purchase + billing validation/khata ----
        // (alag section — print tests se door, aakhir mein)
        string dir4 = Path.Combine(Path.GetTempPath(), "pharmacy-tests4-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir4);
        using (var db4 = OpenDb(Path.Combine(dir4, "test.db")))
        {
            long med4 = db4.SaveMedicine(new Medicine
            {
                Name = "AuditMed", Pack = "10s", UnitsPerPack = 10,
                RetailRate = 500m, WholesaleRate = 450m, CostRate = 300m
            });
            long sup4 = db4.SaveSupplier(0, "Audit Supplier", "");
            long party4 = db4.SaveParty(0, "Audit Party", "", 0m);

            // Sold-out (stock 0, record hai) par bhi shortage warning.
            db4.AddOpeningStock(med4, 1, 0, DateTime.Today.AddYears(1), 300m);
            db4.SaveBill(BillType.WalkIn, "", null, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med4, Name = "AuditMed",
                    PackQty = 1, UnitsPerPack = 10, Rate = 500m } },
                0m, 0m, false, 500m, 500m);
            Check("audit stock sold out zero", db4.StockOf(med4) == 0);
            var soldOutShort = db4.CheckStockShortages(new List<BillLine> {
                new BillLine { MedicineId = med4, Name = "AuditMed", LooseQty = 1,
                    UnitsPerPack = 10, Rate = 500m } });
            db4.AddStock(med4, 3, "OLD", DateTime.Today.AddDays(-1), 5m);
            Check("audit expired stock warning list",
                db4.CheckExpiredStock(new List<BillLine> {
                    new BillLine { MedicineId = med4, Name = "AuditMed", LooseQty = 1,
                        UnitsPerPack = 10, Rate = 500m } }).Count == 1);
            Check("audit shortage sold-out par bhi",
                soldOutShort.Count == 1 && soldOutShort[0].StockUnits == 0);

            // Walk-in bill party ke sath aye to bhi khata nahi lagega.
            var walkBill = db4.SaveBill(BillType.WalkIn, "Walk", party4, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med4, Name = "AuditMed",
                    LooseQty = 1, UnitsPerPack = 10, Rate = 500m } },
                0m, 0m, false, 50m, 0m);
            Check("audit walk-in party khata nahi",
                walkBill.PartyId == null && db4.PartyBalance(party4) == 0m);

            // Validation: negative paid, sirf-FREE bill, discount >100.
            bool negPaid = false, freeOnlyBlocked = false, discOver = false;
            try { db4.SaveBill(BillType.Wholesale, "Audit Party", party4, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med4, Name = "AuditMed",
                    PackQty = 1, UnitsPerPack = 10, Rate = 450m } },
                0m, 0m, false, 450m, -1m); } catch (ArgumentException) { negPaid = true; }
            try { db4.SaveBill(BillType.WalkIn, "", null, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med4, Name = "AuditMed",
                    FreeQty = 2, UnitsPerPack = 10, Rate = 500m } },
                0m, 0m, false, 0m, 0m); } catch (ArgumentException) { freeOnlyBlocked = true; }
            try { db4.SaveBill(BillType.WalkIn, "", null, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med4, Name = "AuditMed",
                    LooseQty = 1, UnitsPerPack = 10, Rate = 500m, DiscountPct = 150m } },
                0m, 0m, false, 0m, 0m); } catch (ArgumentException) { discOver = true; }
            Check("audit bill validation", negPaid && freeOnlyBlocked && discOver,
                negPaid + "/" + freeOnlyBlocked + "/" + discOver);

            // Rs discount mode bill + draft mein waisa hi roundtrip.
            var rsBill = db4.SaveBill(BillType.WalkIn, "", null, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med4, Name = "AuditMed",
                    PackQty = 2, UnitsPerPack = 10, Rate = 500m } },
                0m, 137m, true, 863m, 863m);
            Eq("audit rs discount total", 863m, rsBill.Total);
            Check("audit rs discount mode saved",
                rsBill.DiscountUseAmount && rsBill.BillDiscountAmount == 137m);
            db4.SaveDraft(0, BillType.WalkIn, "", party4, 0m, 137m, true,
                new List<BillLine> { new BillLine { MedicineId = med4, Name = "AuditMed",
                    PackQty = 2, UnitsPerPack = 10, Rate = 500m } });
            var auditDrafts = db4.ListDrafts();
            Check("audit draft rs discount + walk-in party nahi",
                auditDrafts.Count == 1 && auditDrafts[0].DiscountUseAmount &&
                auditDrafts[0].DiscountAmount == 137m &&
                auditDrafts[0].Total == 863m && auditDrafts[0].PartyId == null);

            // Purchase: whole discount cost mein shamil; delete par
            // stock + supplier khata wapis.
            int stockPrePur = db4.StockOf(med4);
            long pur4 = db4.RecordPurchase(sup4, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = med4, Name = "AuditMed", Pack = "10s",
                    Qty = 10, IsBox = true, FreeQty = 0, UnitsPerPack = 10,
                    CostRate = 300m, DiscountPct = 0m, BatchNo = "A1",
                    Expiry = DateTime.Today.AddYears(1) } }, 1000m, 10m);
            // Total 3000 - 10% = 2700; effective pack cost 270.
            Eq("audit purchase whole disc total", 2700m, db4.GetPurchase(pur4).Total);
            Eq("audit purchase cost whole disc samait", 270m,
                db4.GetMedicine(med4).CostRate);
            Check("audit purchase stock in", db4.StockOf(med4) == stockPrePur + 100);
            db4.DeletePurchase(pur4);
            Check("audit purchase delete stock wapis",
                db4.StockOf(med4) == stockPrePur && db4.GetPurchase(pur4) == null);
            Eq("audit purchase delete khata saaf", 0m,
                db4.ListSuppliers().Find(x => x.Id == sup4).Balance);
            var hist4 = db4.StockHistory(med4, 0);
            Check("audit history delete ke baad stock par",
                hist4.Count > 0 && hist4[hist4.Count - 1].Balance == db4.StockOf(med4) &&
                hist4.Exists(x => x.Kind == "Purchase Delete"));

            // Purchase validation + payment guards + medicine delete guard.
            bool purNeg = false, payZero = false, medDel = false;
            try { db4.RecordPurchase(sup4, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = med4, Name = "AuditMed", Qty = -1,
                    UnitsPerPack = 10, CostRate = 300m } }, 0m, 0m); }
            catch (ArgumentException) { purNeg = true; }
            try { db4.PaySupplier(sup4, 0m, ""); } catch (ArgumentException) { payZero = true; }
            try { db4.DeleteMedicine(med4); } catch (InvalidOperationException) { medDel = true; }
            Check("audit purchase/payment/delete guards", purNeg && payZero && medDel,
                purNeg + "/" + payZero + "/" + medDel);
        }


        // ---- GST (FAISAL): sale + purchase dono par GST % khaana ----
        {
            // Sale: 1000 gross, item disc 10% = 900, bill disc 0,
            // GST 18% discount ke baad wali rakam par = 162.
            var gt = Calculator.Compute(new List<BillLine> {
                new BillLine { Name = "G", PackQty = 1, UnitsPerPack = 1,
                    Rate = 1000m, DiscountPct = 10m, CostPerUnit = 600m } },
                0m, 0m, false, 0m, 18m);
            Eq("gst sale amount", 162m, gt.Gst);
            Eq("gst sale total", 1062m, gt.Total);
            Eq("gst sale profit mein nahi", 300m, gt.Profit);
            // GST 0 = purana total waisa hi.
            var gt0 = Calculator.Compute(new List<BillLine> {
                new BillLine { Name = "G", PackQty = 1, UnitsPerPack = 1,
                    Rate = 1000m, DiscountPct = 10m } }, 0m, 0m, false, 0m);
            Eq("gst zero total purana", 900m, gt0.Total);

            // Purchase: 1000 gross, item disc 10% = 900, whole 0,
            // GST 18% = 162, total 1062.
            var pt = PurchaseCalculator.Compute(new List<PurchaseLine> {
                new PurchaseLine { Name = "G", Qty = 10, IsBox = false,
                    UnitsPerPack = 1, CostRate = 100m, DiscountPct = 10m } },
                0m, 18m);
            Eq("gst purchase amount", 162m, pt.Gst);
            Eq("gst purchase total", 1062m, pt.Total);
            Eq("gst label", 0m, Gst.Label(18m) == "GST 18%" ? 0m : 1m);
        }
        string dir5 = Path.Combine(Path.GetTempPath(), "pharmacy-tests5-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir5);
        using (var db5 = OpenDb(Path.Combine(dir5, "test.db")))
        {
            long med5 = db5.SaveMedicine(new Medicine
            {
                Name = "GstMed", Pack = "10s", UnitsPerPack = 10,
                RetailRate = 1000m, WholesaleRate = 900m, CostRate = 600m
            });
            long sup5 = db5.SaveSupplier(0, "Gst Supplier", "");
            long party5 = db5.SaveParty(0, "Gst Party", "", 0m);
            db5.AddOpeningStock(med5, 10, 0, DateTime.Today.AddYears(1), 600m);

            // Purchase GST save + modify roundtrip; cost GST samait nahi.
            long pur5 = db5.RecordPurchase(sup5, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = med5, Name = "GstMed", Pack = "10s",
                    Qty = 2, IsBox = true, UnitsPerPack = 10, CostRate = 600m,
                    BatchNo = "G1", Expiry = DateTime.Today.AddYears(1) } },
                500m, 0m, 18m);
            var pur5r = db5.GetPurchase(pur5);
            Eq("gst purchase saved total", 1416m, pur5r.Total);
            Eq("gst purchase saved amount", 216m, pur5r.GstAmount);
            Check("gst purchase pct saved", pur5r.GstPct == 18m);
            Eq("gst purchase cost mein nahi", 600m, db5.GetMedicine(med5).CostRate);
            Eq("gst supplier khata total samait", 916m,
                db5.ListSuppliers().Find(x => x.Id == sup5).Balance);
            var pur5m = db5.UpdatePurchase(pur5, sup5, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = med5, Name = "GstMed", Pack = "10s",
                    Qty = 2, IsBox = true, UnitsPerPack = 10, CostRate = 600m,
                    BatchNo = "G1", Expiry = DateTime.Today.AddYears(1) } },
                1416m, 0m, 10m);
            Eq("gst purchase modify total", 1320m, pur5m.Total);
            Eq("gst purchase modify amount", 120m, pur5m.GstAmount);

            // Sale GST save + modify + draft roundtrip.
            var bill5 = db5.SaveBill(BillType.Wholesale, "Gst Party", party5, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med5, Name = "GstMed",
                    PackQty = 1, UnitsPerPack = 10, Rate = 900m, CostPerUnit = 60m } },
                0m, 0m, false, 1062m, 0m, 18m);
            Eq("gst bill total", 1062m, bill5.Total);
            Eq("gst bill amount saved", 162m, bill5.GstAmount);
            Check("gst bill pct saved", bill5.GstPct == 18m);
            Eq("gst party khata total samait", 1062m, db5.PartyBalance(party5));
            var bill5m = db5.UpdateBill(bill5.Id, BillType.Wholesale, "Gst Party",
                party5, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med5, Name = "GstMed",
                    PackQty = 1, UnitsPerPack = 10, Rate = 900m, CostPerUnit = 60m } },
                0m, 0m, false, 990m, 990m, 10m);
            Eq("gst bill modify total", 990m, bill5m.Total);
            Eq("gst bill modify amount", 90m, bill5m.GstAmount);

            long draft5 = db5.SaveDraft(0, BillType.WalkIn, "", null, 0m, 0m, false,
                new List<BillLine> { new BillLine { MedicineId = med5, Name = "GstMed",
                    PackQty = 1, UnitsPerPack = 10, Rate = 1000m } }, 18m);
            var drafts5 = db5.ListDrafts();
            Check("gst draft roundtrip", drafts5.Count == 1 &&
                drafts5[0].Id == draft5 && drafts5[0].GstPct == 18m &&
                drafts5[0].Total == 1180m);

            // Report: sale GST + purchase GST summary.
            var rep5 = db5.BuildReport(DateTime.Today, DateTime.Today);
            Eq("gst report sale", 90m, rep5.Gst);
            Eq("gst report purchase", 120m, rep5.PurchaseGst);
            Check("gst report csv", ReportExport.ToCsv(rep5).Contains("GST (sale)"));

            // Validation: GST >100 dono taraf band.
            bool gstBillBad = false, gstPurBad = false;
            try { db5.SaveBill(BillType.WalkIn, "", null, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med5, Name = "GstMed",
                    PackQty = 1, UnitsPerPack = 10, Rate = 1000m } },
                0m, 0m, false, 0m, 0m, 150m); }
            catch (ArgumentException) { gstBillBad = true; }
            try { db5.RecordPurchase(sup5, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = med5, Name = "GstMed", Qty = 1,
                    UnitsPerPack = 10, CostRate = 600m } }, 0m, 0m, 150m); }
            catch (ArgumentException) { gstPurBad = true; }
            Check("gst validation dono taraf", gstBillBad && gstPurBad);

            // GST per item (FAISAL): har item ka apna GST khaana,
            // jiska likha hai usi par lage, khaali par nahi.
            var gtItem = Calculator.Compute(new List<BillLine> {
                new BillLine { Name = "A", PackQty = 1, UnitsPerPack = 1,
                    Rate = 1000m, GstPct = 18m },
                new BillLine { Name = "B", PackQty = 1, UnitsPerPack = 1,
                    Rate = 500m } }, 0m, 0m, false, 0m);
            Eq("gst per item sirf likhe par", 180m, gtItem.Gst);
            Eq("gst per item total", 1680m, gtItem.Total);
            Check("gst per item uniform label", gtItem.GstPct == 18m);
            // Alag alag rate: 18% of 1000 + 5% of 500 = 205.
            var gtMixed = Calculator.Compute(new List<BillLine> {
                new BillLine { Name = "A", PackQty = 1, UnitsPerPack = 1,
                    Rate = 1000m, GstPct = 18m },
                new BillLine { Name = "B", PackQty = 1, UnitsPerPack = 1,
                    Rate = 500m, GstPct = 5m } }, 0m, 0m, false, 0m);
            Eq("gst per item alag rate", 205m, gtMixed.Gst);
            Check("gst mixed label sirf GST", gtMixed.GstPct == 0m);
            // Bill discount 10% ho to GST bhi tanasub se kam:
            // 1000 -10% = 900, GST 18% = 162.
            var gtDisc = Calculator.Compute(new List<BillLine> {
                new BillLine { Name = "A", PackQty = 1, UnitsPerPack = 1,
                    Rate = 1000m, GstPct = 18m } }, 10m, 0m, false, 0m);
            Eq("gst per item bill discount ke baad", 162m, gtDisc.Gst);
            Eq("gst per item bill discount total", 1062m, gtDisc.Total);

            // Purchase per item GST save + modify roundtrip.
            long purItem = db5.RecordPurchase(sup5, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = med5, Name = "GstMed", Pack = "10s",
                    Qty = 1, IsBox = true, UnitsPerPack = 10, CostRate = 1000m,
                    GstPct = 18m, BatchNo = "G2",
                    Expiry = DateTime.Today.AddYears(1) },
                new PurchaseLine { MedicineId = med5, Name = "GstMed", Pack = "10s",
                    Qty = 1, IsBox = true, UnitsPerPack = 10, CostRate = 500m,
                    BatchNo = "G2", Expiry = DateTime.Today.AddYears(1) } },
                0m, 0m);
            var purItemR = db5.GetPurchase(purItem);
            Eq("gst purchase per item total", 1680m, purItemR.Total);
            Eq("gst purchase per item amount", 180m, purItemR.GstAmount);
            Check("gst purchase per item line saved",
                purItemR.Lines.Count == 2 && purItemR.Lines[0].GstPct == 18m &&
                purItemR.Lines[1].GstPct == 0m);

            // Purchase invoice columns (FAISAL, Madina invoice):
            // Product ID snapshot + Value = discount ke baad + GST,
            // advance tax nahi. Qty 2, Bonus 1, TP 1981.17,
            // Discount 1.5%, GST 18% jesi misal.
            var invLine = new PurchaseLine { Name = "Meiji", Qty = 2,
                FreeQty = 1, CostRate = 1981.17m, DiscountPct = 1.5m,
                GstPct = 18m };
            Eq("purchase invoice value", 4605.42m, invLine.Value);
            // Discount TP rate par lagta hai (retail par nahi):
            // Qty 2 x TP 1981.17 = 3962.34, 1.5% discount = 59.44.
            Eq("discount tp rate par", 59.44m, invLine.DiscountAmount);
            long purInv = db5.RecordPurchase(sup5, new List<PurchaseLine> {
                new PurchaseLine { MedicineId = med5, Name = "GstMed",
                    Pack = "400 G", ProductCode = "1981", Qty = 2,
                    IsBox = true, FreeQty = 1, UnitsPerPack = 10,
                    CostRate = 1981.17m, DiscountPct = 1.5m, GstPct = 18m,
                    BatchNo = "9360000044",
                    Expiry = DateTime.Today.AddYears(1) } }, 0m, 0m);
            var purInvR = db5.GetPurchase(purInv);
            Check("purchase product id saved",
                purInvR.Lines.Count == 1 &&
                purInvR.Lines[0].ProductCode == "1981" &&
                purInvR.Lines[0].BatchNo == "9360000044" &&
                purInvR.Lines[0].FreeQty == 1);
            Eq("purchase invoice value saved", 4605.42m,
                purInvR.Lines[0].Value);

            // Sale per item GST save + draft roundtrip.
            var billItem = db5.SaveBill(BillType.WalkIn, "", null, "Admin",
                new List<BillLine> {
                    new BillLine { MedicineId = med5, Name = "GstMed",
                        PackQty = 1, UnitsPerPack = 10, Rate = 1000m, GstPct = 18m },
                    new BillLine { MedicineId = med5, Name = "GstMed",
                        PackQty = 1, UnitsPerPack = 10, Rate = 500m } },
                0m, 0m, false, 1680m, 1680m);
            Eq("gst bill per item total", 1680m, billItem.Total);
            Check("gst bill per item line saved",
                billItem.Lines.Count == 2 && billItem.Lines[0].GstPct == 18m &&
                billItem.Lines[1].GstPct == 0m);
            Check("gst parchi description mein",
                billItem.Lines[0].PrintDescription.Contains("GST 18%"));
            long draftItem = db5.SaveDraft(0, BillType.WalkIn, "", null,
                0m, 0m, false, new List<BillLine> {
                    new BillLine { MedicineId = med5, Name = "GstMed",
                        PackQty = 1, UnitsPerPack = 10, Rate = 1000m,
                        GstPct = 18m } });
            var draftsItem = db5.ListDrafts();
            var dItem = draftsItem.Find(x => x.Id == draftItem);
            Check("gst draft per item roundtrip", dItem != null &&
                dItem.Lines.Count == 1 && dItem.Lines[0].GstPct == 18m &&
                dItem.Total == 1180m);
            // Per-item GST validation.
            bool gstItemBad = false;
            try { db5.SaveBill(BillType.WalkIn, "", null, "Admin",
                new List<BillLine> { new BillLine { MedicineId = med5,
                    Name = "GstMed", PackQty = 1, UnitsPerPack = 10,
                    Rate = 1000m, GstPct = 150m } },
                0m, 0m, false, 0m, 0m); }
            catch (ArgumentException) { gstItemBad = true; }
            Check("gst per item validation", gstItemBad);
        }

        // --- Medicine default Discount/GST (FAISAL 23:19) ---
        {
            string path6 = Path.Combine(Path.GetTempPath(),
                "moosapro-test-meddefaults-" + Guid.NewGuid().ToString("N") + ".db");
            using (var db6 = OpenDb(path6))
            {
                long dm = db6.SaveMedicine(new Medicine
                {
                    Name = "Default Med", UnitsPerPack = 10,
                    RetailRate = 330m, WholesaleRate = 280m, CostRate = 280m,
                    DiscountPct = 15m, DiscountPct2 = 2m, GstPct = 18m
                });
                var got = db6.GetMedicine(dm);
                Check("medicine default discount/gst saved",
                    got.DiscountPct == 15m && got.DiscountPct2 == 2m && got.GstPct == 18m,
                    got.DiscountPct + "/" + got.DiscountPct2 + "/" + got.GstPct);
                Check("medicine default search mein bhi",
                    db6.SearchMedicines("default med", 5)[0].GstPct == 18m);
                // Edit karke badalna + khaali (0) karna.
                got.DiscountPct = 0m; got.DiscountPct2 = 0m; got.GstPct = 5m;
                db6.SaveMedicine(got);
                var got2 = db6.GetMedicine(dm);
                Check("medicine default edit/clear",
                    got2.DiscountPct == 0m && got2.GstPct == 5m);
                // Validation: 100 se zyada save na ho.
                bool badDisc = false, badGst = false;
                try { db6.SaveMedicine(new Medicine { Name = "Bad Disc", DiscountPct = 150m }); }
                catch (ArgumentException) { badDisc = true; }
                try { db6.SaveMedicine(new Medicine { Name = "Bad Gst", GstPct = -1m }); }
                catch (ArgumentException) { badGst = true; }
                Check("medicine default validation", badDisc && badGst);
                // Rates wali import (discount/GST file mein nahi)
                // set kiye hue default na udaye.
                got2.DiscountPct = 15m; got2.GstPct = 18m; db6.SaveMedicine(got2);
                db6.ImportMedicines(new List<Medicine>
                {
                    new Medicine { Name = "Default Med", UnitsPerPack = 10,
                        RetailRate = 340m, WholesaleRate = 290m, CostRate = 290m }
                }, null);
                var got3 = db6.GetMedicine(dm);
                Check("import default discount/gst mehfooz",
                    got3.RetailRate == 340m && got3.DiscountPct == 15m && got3.GstPct == 18m,
                    got3.RetailRate + "/" + got3.DiscountPct + "/" + got3.GstPct);
                // Import file mein discount/GST hon to set ho jayen.
                var rows = new List<string[]>
                {
                    new[] { "Name", "Retail", "Discount", "GST" },
                    new[] { "Import Default Med", "100", "10", "5" }
                };
                var map = CsvImport.AutoMap(rows[0]);
                var meds = CsvImport.RowsToMedicines(rows, map, true, null);
                Check("import discount/gst columns",
                    meds.Count == 1 && meds[0].DiscountPct == 10m && meds[0].GstPct == 5m);
            }
            try { File.Delete(path6); } catch { }
        }

        DateTime? exp;
        Check("month entry",ExpiryEntry.TryRead("0827",out exp) && exp==new DateTime(2027,8,31));
        Check("leap month entry",ExpiryEntry.TryRead("02/2028",out exp) && exp==new DateTime(2028,2,29));
        Check("preserve exact legacy date",ExpiryEntry.TryRead("18/09/2028",out exp) && ExpiryEntry.Display(exp)=="18/09/2028");
        Check("bad month rejected",!ExpiryEntry.TryRead("1328",out exp));
        string folder=Path.Combine(Path.GetTempPath(),"nordic-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        string file=Path.Combine(folder,"live.db"),saved=Path.Combine(folder,"backup.db");
        Func<string,System.Data.Common.DbConnection> connection=f=>new SqliteConnection("Data Source="+f+";Pooling=False");
        try
        {
            bool failReopen=false;
            using(var test=new PharmacyDb(file,()=>{ if(failReopen){ failReopen=false; throw new IOException("Simulated reopen failure"); } return connection(file); }))
            {
                long med=test.SaveMedicine(new Medicine { Name="Nordic mixed", UnitsPerPack=100,RetailRate=330 });
                long sup=test.SaveSupplier(0,"Supply A","");
                var row=new PurchaseLine { MedicineId=med,Name="Nordic mixed",UnitsPerPack=100,Qty=2,IsBox=true,
                    FreeQty=1,ExtraLoose=10,FreeLooseQty=5,BatchNo="AB",Expiry=DateTime.Today.AddDays(40),CostRate=280.50m };
                var rows=new List<PurchaseLine>{row};
                test.SetSetting("pending","recover me");
                long id=test.RecordPurchase(sup,rows,0,0,0,"pending");
                Check("clear autosave atomically",test.GetSetting("pending","none")=="");
                var pur=test.GetPurchase(id);
                Eq("mixed purchase gross",589.05m,pur.Total);
                Check("mixed purchase stock",test.StockOf(med)==315);
                Check("mixed purchase reloaded",pur.Lines[0].FreeUnits==105 && pur.Lines[0].PaidUnits==210);
                var tp=test.PurchaseRateHistory(med,1)[0];
                Check("mixed TP history",tp.ExtraLoose==10 && tp.FreeLooseQty==5);
                Check("duplicate same day",test.SimilarPurchase(sup,rows,DateTime.Today)==id);
                Check("different day",test.SimilarPurchase(sup,rows,DateTime.Today.AddDays(-1))==0);
                row.BatchNo="CD";
                Check("different batch",test.SimilarPurchase(sup,rows,DateTime.Today)==0);
                row.BatchNo="AB";
                var listed=test.ReturnList(DateTime.Today.AddDays(60));
                Check("expiry supplier and value",listed.Count==1 && listed[0].Supplier=="Supply A" && listed[0].Units==315 && listed[0].Cost>0);
                Check("expiry outside range",test.ReturnList(DateTime.Today.AddDays(20)).Count==0);
                var sale=new List<BillLine>{new BillLine { Name="Nordic mixed",MedicineId=med,PackQty=1,LooseQty=2,
                    FreeQty=1,FreeLooseQty=3,UnitsPerPack=100,Rate=330m }};
                test.SaveDraft(0,BillType.WalkIn,"Test",null,0,sale);
                Check("mixed draft",test.ListDrafts()[0].Lines[0].UnitsOut==205);
                var bill=test.SaveBill(BillType.WalkIn,"Test",null,"Admin",sale,0,0,false,500m,336.6m);
                Eq("mixed free not charged",336.60m,bill.Total);
                Check("mixed deducted",test.StockOf(med)==110 && test.GetBill(bill.Id).Lines[0].FreeLooseQty==3);
                bool blocked=false;
                try { test.UpdatePurchase(id,sup,rows,0,0); } catch(InvalidOperationException) { blocked=true; }
                Check("sold batch edit blocked",blocked && test.StockOf(med)==110);
                blocked=false;
                try { test.DeletePurchase(id); } catch(InvalidOperationException) { blocked=true; }
                Check("sold batch delete rolled back",blocked && test.GetPurchase(id)!=null && test.StockOf(med)==110);
                test.SalesReturn(bill.Id,"test");
                Check("mixed return restores stock",test.StockOf(med)==315);
                test.FlushBackup(); File.Copy(file,saved);
                test.DeletePurchase(id);
                Check("purchase delete after return",test.StockOf(med)==0);
                string bad=Path.Combine(folder,"bad.db");
                File.WriteAllText(bad,"invalid backup");
                blocked=false;
                try { test.RestoreChecked(bad,connection); } catch(Exception) { blocked=true; }
                Check("invalid backup leaves db usable",blocked && test.StockOf(med)==0);
                failReopen=true; blocked=false;
                try { test.RestoreChecked(saved,connection); } catch(IOException) { blocked=true; }
                Check("failed reopen rolls back restored file",blocked && test.StockOf(med)==0);
                var safety=test.RestoreChecked(saved,connection);
                Check("valid restore and safety copy",File.Exists(safety) && test.StockOf(med)==315);
            }
        }
        finally { Directory.Delete(folder,true); }
        Console.WriteLine("== " + passed + " passed, " + failed + " failed ==");
        return failed == 0 ? 0 : 1;
    }
}
