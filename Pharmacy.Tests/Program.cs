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
    static bool Throws<TEx>(Action a) where TEx : Exception
    { try { a(); return false; } catch (TEx) { return true; } }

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
        // Balance / Total Balance (FAISAL): purana 20,000, bill
        // 5,000 save se pehle Balance 20,000 hi; Total Balance
        // paid ke hisaab se. Modify mein purana baqi minus.
        Eq("balance purana 20000", 20000m,
            Calculator.PreviousBalance(20000m, 0m, false));
        Eq("total balance 20000+5000", 25000m,
            Calculator.TotalBalance(20000m, 5000m, 0m));
        Eq("total balance paid 2000", 23000m,
            Calculator.TotalBalance(20000m, 5000m, 2000m));
        Eq("total balance poora paid", 20000m,
            Calculator.TotalBalance(20000m, 5000m, 5000m));
        Eq("total balance zyada paid", 19000m,
            Calculator.TotalBalance(20000m, 5000m, 6000m));
        Eq("modify balance purana baqi minus", 20000m,
            Calculator.PreviousBalance(25000m, 5000m, true));
        Eq("modify doosri party balance pura", 25000m,
            Calculator.PreviousBalance(25000m, 5000m, false));
        // Duplicate dawai bill mein dobara na aye (FAISAL):
        // mojood dawai ka row mile, nayi dawai ka na mile.
        var dupLines = new List<BillLine>
        {
            new BillLine { MedicineId = 11, Name = "Panadol", LooseQty = 2 },
            new BillLine { MedicineId = 22, Name = "Brufen", LooseQty = 1 }
        };
        Check("duplicate dawai row mil gaya",
            Calculator.IndexOfMedicine(dupLines, 22) == 1);
        Check("nayi dawai duplicate nahi",
            Calculator.IndexOfMedicine(dupLines, 33) == -1);
        Check("khaali bill mein duplicate nahi",
            Calculator.IndexOfMedicine(new List<BillLine>(), 11) == -1);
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
        // TP auto (FAISAL): retail 400 par 15% = TP 340, % badle to
        // usi hisaab se; 0 retail = 0 TP.
        Eq("tp auto 400 par 15%", 340m, Tp.FromRetail(400m, Tp.DefaultTpPct));
        Eq("tp auto 400 par 20%", 320m, Tp.FromRetail(400m, 20m));
        Eq("tp auto retail 0", 0m, Tp.FromRetail(0m, 15m));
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

            // F9 wholesale rate history (FAISAL 2026-12-15):
            // select dawai SAB wholesalers ko kis ko kitne rate
            // par lagayi — walk-in sale shamil NAHI, latest
            // oopar. F8 sirf purchase history hai: jo dawai
            // sirf biki ho, khareedi na ho, us ki purchase
            // history khaali rehti hai.
            long f8Mid = db.SaveMedicine(new Medicine { Name = "F8 History Med", UnitsPerPack = 10, RetailRate = 1000m, WholesaleRate = 900m, CostRate = 800m });
            db.AddStock(f8Mid, 500, "F8-1", DateTime.Today.AddMonths(6), 80m);
            db.SaveBill(BillType.WalkIn, "Walk Customer", null, "Admin",
                new List<BillLine> { new BillLine { MedicineId = f8Mid, Name = "F8 History Med", LooseQty = 5, UnitsPerPack = 10, Rate = 1000m, DiscountPct = 10m, GstPct = 18m, CostPerUnit = 80m } },
                0m, 0m, false, 1000m, 450m);
            long f8Party = db.SaveParty(0, "F8 Party Store", "", 0m);
            db.SaveBill(BillType.Wholesale, "F8 Party Store", f8Party, "Admin",
                new List<BillLine> { new BillLine { MedicineId = f8Mid, Name = "F8 History Med", PackQty = 2, FreeQty = 1, UnitsPerPack = 10, Rate = 900m, DiscountPct = 15m, DiscountPct2 = 2m, GstPct = 18m, CostPerUnit = 80m } },
                0m, 0m, false, 0m, 0m);
            long f9Party2 = db.SaveParty(0, "F9 Second Store", "", 0m);
            var f9Bill2 = db.SaveBill(BillType.Wholesale, "F9 Second Store", f9Party2, "Admin",
                new List<BillLine> { new BillLine { MedicineId = f8Mid, Name = "F8 History Med", PackQty = 1, UnitsPerPack = 10, Rate = 850m, DiscountPct = 5m, CostPerUnit = 80m } },
                0m, 0m, false, 0m, 0m);
            var saleHist = db.WholesaleRateHistory(f8Mid, 50);
            Check("F9 sab wholesalers, walk-in shamil nahi",
                saleHist.Count == 2 &&
                saleHist[0].WhoText == "F9 Second Store" && saleHist[0].Type == BillType.Wholesale &&
                saleHist[0].Rate == 850m && saleHist[0].DiscountPct == 5m &&
                saleHist[0].NetRate == 807.50m &&
                saleHist[1].WhoText == "F8 Party Store" && saleHist[1].Type == BillType.Wholesale &&
                saleHist[1].Rate == 900m && saleHist[1].DiscountPct == 15m &&
                saleHist[1].DiscountPct2 == 2m && saleHist[1].GstPct == 18m &&
                saleHist[1].NetRate == 749.70m && saleHist[1].FreeQty == 1 &&
                !saleHist.Exists(h => h.Type == BillType.WalkIn || h.WhoText == "Walk Customer"),
                saleHist.Count.ToString());
            Check("F9 empty for never-sold-to-wholesaler",
                db.WholesaleRateHistory(expMid, 50).Count == 0);
            Check("F8 purchase-only: sirf biki dawai ki purchase history khaali",
                db.PurchaseRateHistory(f8Mid, 50).Count == 0);
            // Returned wholesale bill bhi F9 mein status ke sath
            // dikhta hai (detail adhoori na rahe).
            db.SalesReturn(f9Bill2.Id, "f9 return test");
            var saleHist2 = db.WholesaleRateHistory(f8Mid, 50);
            Check("F9 returned wholesale status ke sath",
                saleHist2.Count == 2 && saleHist2[0].Status == "Returned" &&
                saleHist2[0].WhoText == "F9 Second Store",
                saleHist2.Count.ToString());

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
            Check("daily report returns counted", daily.ReturnsCount == 3 && daily.ReturnsAmount == 10607.50m, // 800 party + 9000 free-test + 807.50 F9 return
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

        // --- Activation update bug (FAISAL): valid code dobara na mange ---
        // Purana code legacy binding (first-MAC wala) par bana tha; nayi
        // stable binding alag hai, lekin dono candidate hon to code chale.
        var legacyBind = Licensing.PcBinding(System.Security.Cryptography.SHA256.Create()
            .ComputeHash(System.Text.Encoding.UTF8.GetBytes("machine-A-first-mac")));
        var legacyLife = Licensing.IssueCode(testSeed, legacyBind, null);
        var legacyOk = Licensing.Evaluate(today, today.AddDays(-60), today,
            new[] { legacyLife }, new[] { bindA, legacyBind }, testPub);
        Check("legacy binding forever code update ke baad bhi chale",
            legacyOk.Status == LicenseStatus.Licensed && legacyOk.IsLifetime &&
            legacyOk.ActivationCodeUsed == legacyLife);
        // Ek copy khaali/kharab, doosri copy mein valid code: valid jeete.
        var mirrorOk = Licensing.Evaluate(today, today.AddDays(-60), today,
            new[] { "", "PP1-KHARAB", legacyLife }, new[] { bindA, legacyBind }, testPub);
        Check("kharab copy valid code ko na chhupaye",
            mirrorOk.Status == LicenseStatus.Licensed &&
            mirrorOk.ActivationCodeUsed == legacyLife);
        // Forever code par PC clock peeche ho to bhi lock na ho.
        var lifeClock = Licensing.Evaluate(today.AddDays(-30), today.AddDays(-60), today,
            new[] { legacyLife }, new[] { legacyBind }, testPub);
        Check("forever code clock peeche par bhi activated",
            lifeClock.Status == LicenseStatus.Licensed && lifeClock.Usable);
        // Kharab stored code trial ke dauran lock na kare.
        var corruptTrial = Licensing.Evaluate(today, today, today,
            new[] { "PP1-KHARAB" }, new[] { bindA }, testPub);
        Check("kharab code trial mein lock na kare",
            corruptTrial.Status == LicenseStatus.Trial && corruptTrial.Usable);
        // Doosre PC ka code phir bhi na chale (binding check kamzor nahi).
        var otherPc = Licensing.Evaluate(today, today.AddDays(-60), today,
            new[] { legacyLife }, new[] { bindB }, testPub);
        Check("doosre PC ka code phir bhi reject",
            otherPc.Status == LicenseStatus.InvalidCode && !otherPc.Usable);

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
        // Driver supported paper height: content se bari sab
        // se chhoti height hamesha — chahe kitni hi bari ho.
        // Custom size par girne se driver page center karke
        // bill se pehle khaali jagah deta tha (FAISAL ki
        // parchi 2026-12-16), is liye lamba supported size
        // bhi custom se behtar hai: khaali jagah notes ke
        // neeche jati hai, oopar nahi.
        Check("media height nearest above",
            PrintGeometry.ChooseMediaHeight(620,
                new List<double> { 378, 567, 756, 1123 }) == 756);
        Check("media height tall still chosen",
            PrintGeometry.ChooseMediaHeight(600,
                new List<double> { 1123 }) == 1123);
        Check("media height below content skipped",
            PrintGeometry.ChooseMediaHeight(600,
                new List<double> { 378, 567 }) == 0);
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

        // ---- Invoice number/date haath se badalna (FAISAL) ----
        // Default sequence waisi hi: #100 ki jagah #10005 likho to
        // agla bill phir #100, us ke baad #101.
        string dirInv = Path.Combine(Path.GetTempPath(), "pharmacy-tests-inv-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirInv);
        using (var dbInv = OpenDb(Path.Combine(dirInv, "test.db")))
        {
            long medInv = dbInv.SaveMedicine(new Medicine
            {
                Name = "InvoiceMed", Pack = "10s", UnitsPerPack = 10,
                RetailRate = 500m, WholesaleRate = 450m, CostRate = 300m
            });
            dbInv.AddStock(medInv, 100, "INV1", DateTime.Today.AddYears(1), 300m);
            Func<List<BillLine>> invLines = delegate
            {
                return new List<BillLine> { new BillLine
                {
                    MedicineId = medInv, Name = "InvoiceMed", Pack = "10s",
                    LooseQty = 1, UnitsPerPack = 10, Rate = 50m
                } };
            };
            dbInv.SetSetting("next_bill_no", "100");
            var customDate = DateTime.Today.AddDays(-3).AddHours(11);
            var customBill = dbInv.SaveBill(BillType.WalkIn, "", null, "Admin",
                invLines(), 0m, 0m, false, 50m, 50m, 0m, 10005, customDate);
            Check("custom invoice number", customBill.BillNo == 10005);
            Check("custom invoice date", customBill.Date.Date == customDate.Date);
            Check("sequence unchanged after custom", dbInv.NextBillNo() == 100,
                dbInv.NextBillNo().ToString());
            var nextBill = dbInv.SaveBill(BillType.WalkIn, "", null, "Admin",
                invLines(), 0m, 0m, false, 50m, 50m);
            Check("next bill original sequence 100", nextBill.BillNo == 100);
            Check("default date today", nextBill.Date.Date == DateTime.Today);
            Check("sequence advances after default", dbInv.NextBillNo() == 101);
            bool dupBlocked = false;
            try
            {
                dbInv.SaveBill(BillType.WalkIn, "", null, "Admin",
                    invLines(), 0m, 0m, false, 50m, 50m, 0m, 10005, null);
            }
            catch (ArgumentException) { dupBlocked = true; }
            Check("duplicate invoice blocked", dupBlocked);
            Check("sequence unchanged after duplicate try", dbInv.NextBillNo() == 101);
            // Modify mein number/date badlo — sequence phir bhi wahi.
            var modInv = dbInv.UpdateBill(nextBill.Id, BillType.WalkIn, "", null,
                "Admin", invLines(), 0m, 0m, false, 50m, 50m, 0m,
                200, DateTime.Today.AddDays(-1).AddHours(9));
            Check("modify invoice number", modInv.BillNo == 200);
            Check("modify invoice date",
                modInv.Date.Date == DateTime.Today.AddDays(-1));
            Check("sequence unchanged after modify", dbInv.NextBillNo() == 101);
            // Draft mein custom number/date barqarar.
            long draftInv = dbInv.SaveDraft(0, BillType.WalkIn, "", null,
                0m, 0m, false, invLines(), 0m, 30005, customDate);
            var draftRow = dbInv.ListDrafts().Find(x => x.Id == draftInv);
            Check("draft custom invoice preserved",
                draftRow != null && draftRow.InvoiceNo == 30005 &&
                draftRow.BillDate.HasValue &&
                draftRow.BillDate.Value.Date == customDate.Date);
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

        // ---- SeaSoft missing + TP fix + F10 (FAISAL 2026-12-15) ----
        // TP misal: Retail 315, TP rate 280.5, discount 55+2%
        // -> net 123.7/item, 100 qty amount 12,370.05.
        Eq("tp net 280.5 par 55+2", 123.70m, Discounts.Net(280.5m, 55m, 2m));
        string dirF = Path.Combine(Path.GetTempPath(), "pharmacy-testsF-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirF);
        using (var dbF = OpenDb(Path.Combine(dirF, "test.db")))
        {
            long titan = dbF.SaveMedicine(new Medicine
            {
                Name = "Titan Inj 500mg IM", Code = "TITAN1", UnitsPerPack = 1,
                RetailRate = 315m, WholesaleRate = 157.5m, CostRate = 157.5m
            });
            long supF = dbF.SaveSupplier(0, "faisal enter", "");
            var purLines = new List<PurchaseLine> {
                new PurchaseLine { MedicineId = titan, Name = "Titan Inj 500mg IM",
                    Qty = 100, IsBox = true, UnitsPerPack = 1, CostRate = 280.5m,
                    DiscountPct = 55m, DiscountPct2 = 2m, BatchNo = "T1",
                    Expiry = DateTime.Today.AddYears(1) } };
            long purF = dbF.RecordPurchase(supF, purLines, 12370.05m, 0m, 0m, null,
                "INV-9", DateTime.Today.AddDays(-1));
            var purRec = dbF.GetPurchase(purF);
            Check("doc no/date save", purRec.DocNo == "INV-9" &&
                purRec.DocDate == DateTime.Today.AddDays(-1));
            Eq("tp purchase total 12370.05", 12370.05m, purRec.Total);
            Check("doc no search purani purchases",
                dbF.PreviousPurchases("INV-9", 10).Exists(x => x.Id == purF));
            var tpHist = dbF.PurchaseRateHistory(titan, 5);
            Check("tp history ek row", tpHist.Count == 1);
            Eq("tp history asal TP rate 280.5", 280.5m, tpHist[0].CostRate);
            Eq("tp history net rate 123.70", 123.70m, tpHist[0].NetTpRate);
            Eq("tp history net per item 123.70", 123.70m, tpHist[0].NetTpPerLoose);
            Eq("tp history amount 12370.05", 12370.05m, tpHist[0].Amount);
            Check("tp history discount 55+2",
                tpHist[0].DiscountPct == 55m && tpHist[0].DiscountPct2 == 2m);
            // Doc modify
            dbF.UpdatePurchase(purF, supF, purLines, 12370.05m, 0m, 0m,
                "INV-10", DateTime.Today);
            var purMod = dbF.GetPurchase(purF);
            Check("doc no/date modify", purMod.DocNo == "INV-10" &&
                purMod.DocDate == DateTime.Today);

            // Lock for Sale: bill block, draft save ho sakta hai
            // lekin draft se bill nahi, unlock par bik jaye.
            var titanMed = dbF.GetMedicine(titan);
            titanMed.LockForSale = true;
            dbF.SaveMedicine(titanMed);
            Check("lock for sale save + list",
                dbF.GetMedicine(titan).LockForSale &&
                dbF.LockedMedicines("Titan", 10).Count == 1);
            var billLines = new List<BillLine> {
                new BillLine { MedicineId = titan, Name = "Titan Inj 500mg IM",
                    LooseQty = 1, UnitsPerPack = 1, Rate = 315m, CostPerUnit = 123.70m } };
            bool lockBlocked = false;
            try
            {
                dbF.SaveBill(BillType.WalkIn, "", null, "Admin", billLines,
                    0m, 0m, false, 315m, 315m);
            }
            catch (InvalidOperationException) { lockBlocked = true; }
            Check("lock for sale bill block", lockBlocked);
            long draftF = dbF.SaveDraft(0, BillType.WalkIn, "", null, 0m, billLines);
            Check("lock draft save ho jata hai", draftF > 0);
            // Rates import se lock na ude
            dbF.ImportMedicines(new List<Medicine> {
                new Medicine { Name = "Titan Inj 500mg IM", Code = "TITAN1",
                    UnitsPerPack = 1, RetailRate = 320m, WholesaleRate = 160m } }, null);
            Check("import se lock mehfooz", dbF.GetMedicine(titan).LockForSale);
            titanMed = dbF.GetMedicine(titan);
            titanMed.LockForSale = false;
            dbF.SaveMedicine(titanMed);
            var billF = dbF.SaveBill(BillType.WalkIn, "", null, "Admin", billLines,
                0m, 0m, false, 315m, 315m);
            Check("unlock par bill ban gaya", billF.Id > 0);
            // F10 Today Sale ke bill
            Check("f10 aaj ke bill",
                dbF.BillsOnDate(DateTime.Today, 50).Exists(x => x.Id == billF.Id));
            Check("f10 kal ke bill mein aaj ka nahi",
                !dbF.BillsOnDate(DateTime.Today.AddDays(-1), 50).Exists(x => x.Id == billF.Id));
            // Dobara lock: modify bhi block
            titanMed = dbF.GetMedicine(titan);
            titanMed.LockForSale = true;
            dbF.SaveMedicine(titanMed);
            lockBlocked = false;
            try
            {
                dbF.UpdateBill(billF.Id, BillType.WalkIn, "", null, "Admin",
                    billLines, 0m, 0m, false, 315m, 315m);
            }
            catch (InvalidOperationException) { lockBlocked = true; }
            Check("lock for sale modify block", lockBlocked);
            titanMed.LockForSale = false;
            dbF.SaveMedicine(titanMed);

            // Hold Invoice: stock/khata nahi badalta, adhoori
            // (qty 0, supplier khaali) bhi hold ho jati hai.
            int stockBefore = dbF.StockOf(titan);
            decimal supBalBefore = dbF.ListSuppliers()[0].Balance;
            var holdLines = new List<PurchaseLine> {
                new PurchaseLine { MedicineId = titan, Name = "Titan Inj 500mg IM",
                    Qty = 0, IsBox = true, UnitsPerPack = 1, CostRate = 280.5m,
                    DiscountPct = 55m, DiscountPct2 = 2m } };
            long holdF = dbF.SavePurchaseHold(0, 0, holdLines, 0m, 0m,
                "HOLD-DOC", DateTime.Today);
            Check("hold save stock/khata same",
                dbF.StockOf(titan) == stockBefore &&
                dbF.ListSuppliers()[0].Balance == supBalBefore);
            var holdRec = dbF.GetPurchaseHold(holdF);
            Check("hold khulti hai doc samait", holdRec != null &&
                holdRec.DocNo == "HOLD-DOC" && holdRec.Lines.Count == 1);
            holdLines[0].Qty = 5;
            long holdF2 = dbF.SavePurchaseHold(holdF, supF, holdLines, 100m, 0m,
                "HOLD-DOC", DateTime.Today);
            Check("hold dobara wahi update", holdF2 == holdF &&
                dbF.ListPurchaseHolds().Count == 1 &&
                dbF.GetPurchaseHold(holdF).Lines[0].Qty == 5);
            dbF.DeletePurchaseHold(holdF);
            Check("hold delete", dbF.ListPurchaseHolds().Count == 0);

            // Cash In / Cash Out / Expense -> Net Profit
            var repBefore = dbF.BuildReport(DateTime.Today, DateTime.Today);
            long cashIn = dbF.AddCashEntry("CashIn", 1000m, "purana udhaar mila", "Admin");
            dbF.AddCashEntry("CashOut", 200m, "cash payment", "Admin");
            dbF.AddCashEntry("Expense", 300m, "bijli bill", "Admin");
            var repAfter = dbF.BuildReport(DateTime.Today, DateTime.Today);
            Eq("cash in report", 1000m, repAfter.CashIn);
            Eq("cash out report", 200m, repAfter.CashOut);
            Eq("expense report", 300m, repAfter.Expense);
            Eq("net profit = profit+1000-200-300",
                repBefore.Profit + 500m, repAfter.NetProfit);
            Check("cash list", dbF.ListCashEntries(10).Count == 3);
            dbF.DeleteCashEntry(cashIn);
            Eq("cash delete ke baad net",
                repBefore.Profit - 500m,
                dbF.BuildReport(DateTime.Today, DateTime.Today).NetProfit);
            bool cashBad = false;
            try { dbF.AddCashEntry("Expense", 0m, "", "Admin"); }
            catch (ArgumentException) { cashBad = true; }
            Check("cash amount 0 block", cashBad);
        }
        try { Directory.Delete(dirF, true); } catch { }

        // ---- Audit bug-fix batch (2026-12-16) ----
        // 1+6: rates-only import mojooda fields na udaye,
        // preview gin-ti = asal import gin-ti.
        string dirG = Path.Combine(Path.GetTempPath(), "pharmacy-testsG-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirG);
        using (var dbG = OpenDb(Path.Combine(dirG, "test.db")))
        {
            long impMed = dbG.SaveMedicine(new Medicine
            {
                Code = "IMP1", Name = "Import Preserve Med", Generic = "Paracetamol",
                GenericCode = "G1", Company = "GSK", CompanyCode = "C1",
                Pack = "Strip x10", UnitsPerPack = 10, RetailRate = 100m,
                WholesaleRate = 80m, CostRate = 75m, Barcode = "111",
                LowStockThreshold = 25, SalesTaxPerUnit = 2m, ItemGroup = "Tabs",
                DiscountPct = 15m, GstPct = 18m, LockForSale = true
            });
            var ratesRows = new List<string[]>
            {
                new[] { "Name", "Retail" },
                new[] { "Import Preserve Med", "120" }
            };
            var ratesMeds = CsvImport.RowsToMedicines(ratesRows,
                CsvImport.AutoMap(ratesRows[0]), true, null);
            var ratesPreview = dbG.PreviewImport(ratesMeds);
            var ratesImp = dbG.ImportMedicines(ratesMeds, null);
            Check("rates-only preview=actual",
                ratesPreview.UpdatedCount == 1 && ratesImp.UpdatedCount == 1 &&
                ratesPreview.NewCount == ratesImp.NewCount);
            var kept = dbG.GetMedicine(impMed);
            Check("rates-only import fields mehfooz",
                kept.RetailRate == 120m && kept.WholesaleRate == 80m &&
                kept.CostRate == 75m && kept.Code == "IMP1" &&
                kept.Generic == "Paracetamol" && kept.GenericCode == "G1" &&
                kept.Company == "GSK" && kept.CompanyCode == "C1" &&
                kept.Pack == "Strip x10" && kept.UnitsPerPack == 10 &&
                kept.Barcode == "111" && kept.LowStockThreshold == 25 &&
                kept.SalesTaxPerUnit == 2m && kept.ItemGroup == "Tabs" &&
                kept.DiscountPct == 15m && kept.GstPct == 18m && kept.LockForSale,
                kept.RetailRate + "/" + kept.WholesaleRate + "/" + kept.CostRate +
                "/" + kept.Pack + "/" + kept.UnitsPerPack + "/" + kept.Barcode);
            // Asal nayi values hon to wohi lagen, baqi mehfooz.
            var updRows = new List<string[]>
            {
                new[] { "Code", "Name", "Retail", "Wholesale", "Generic", "Units" },
                new[] { "IMP1", "Import Preserve Med", "130", "90", "New Generic", "20" }
            };
            dbG.ImportMedicines(CsvImport.RowsToMedicines(updRows,
                CsvImport.AutoMap(updRows[0]), true, null), null);
            kept = dbG.GetMedicine(impMed);
            Check("import asal values lagti hain",
                kept.RetailRate == 130m && kept.WholesaleRate == 90m &&
                kept.Generic == "New Generic" && kept.UnitsPerPack == 20 &&
                kept.CostRate == 75m && kept.Pack == "Strip x10");
            // Nayi dawai par 85% andaza pehle jaisa.
            var newRows = new List<string[]>
            {
                new[] { "Name", "Retail" },
                new[] { "Brand New Med", "200" }
            };
            dbG.ImportMedicines(CsvImport.RowsToMedicines(newRows,
                CsvImport.AutoMap(newRows[0]), true, null), null);
            var brandNew = dbG.SearchMedicines("Brand New Med", 5)[0];
            Check("nayi dawai TP 85% andaza",
                brandNew.WholesaleRate == 170m && brandNew.CostRate == 170m &&
                brandNew.UnitsPerPack == 1 && brandNew.LowStockThreshold == 10);
            // Preview identity = import identity: ek naam do code,
            // barcode duplicate, khaali naam skip.
            var dupList = new List<Medicine>
            {
                new Medicine { Code = "DUP-A", Name = "Dup Name Med", RetailRate = 10m },
                new Medicine { Code = "DUP-B", Name = "Dup Name Med", RetailRate = 12m },
                new Medicine { Code = "DUP-B", Name = "Other Name", RetailRate = 14m },
                new Medicine { Name = "Barcode Med", Barcode = "999", RetailRate = 20m },
                new Medicine { Name = "Barcode Med 2", Barcode = "999", RetailRate = 22m },
                new Medicine { Name = "  ", RetailRate = 5m }
            };
            var dupPrev = dbG.PreviewImport(dupList);
            Check("preview list ko nahi badalta", dupList[0].Id == 0);
            var dupImp = dbG.ImportMedicines(dupList, null);
            Check("preview gin-ti = asal gin-ti (duplicate samait)",
                dupPrev.NewCount == dupImp.NewCount &&
                dupPrev.UpdatedCount == dupImp.UpdatedCount &&
                dupPrev.SkippedCount == dupImp.SkippedCount &&
                dupPrev.DuplicateCount == dupImp.DuplicateCount &&
                dupImp.NewCount == 2 && dupImp.UpdatedCount == 3 &&
                dupImp.DuplicateCount == 3 && dupImp.SkippedCount == 1,
                dupPrev.NewCount + "/" + dupPrev.UpdatedCount + "/" +
                dupPrev.DuplicateCount + " vs " + dupImp.NewCount + "/" +
                dupImp.UpdatedCount + "/" + dupImp.DuplicateCount);
            var otherName = dbG.SearchMedicines("Other Name", 5);
            Check("ek naam do code: aakhri jeeta, code update",
                otherName.Count == 1 && otherName[0].Code == "DUP-B" &&
                otherName[0].RetailRate == 14m);
            var barcodeMed = dbG.GetByBarcode("999");
            Check("barcode duplicate update hua, naya nahi bana",
                barcodeMed != null && barcodeMed.Name == "Barcode Med 2" &&
                barcodeMed.RetailRate == 22m && dbG.CountMedicines() == 4,
                dbG.CountMedicines().ToString());
            // Negative rate file mein: 0 (nahi diya), import na ruke.
            var negRows = new List<string[]>
            {
                new[] { "Name", "Retail", "Wholesale" },
                new[] { "Neg Rate Med", "-50", "-10" }
            };
            var negMeds = CsvImport.RowsToMedicines(negRows,
                CsvImport.AutoMap(negRows[0]), true, null);
            Check("csv negative rate 0 ho gaya",
                negMeds[0].RetailRate == 0m && negMeds[0].WholesaleRate == 0m);
        }
        try { Directory.Delete(dirG, true); } catch { }

        // 4+5+7 + zero-paisa: ghost party/supplier, future bill
        // TodaySales mein nahi, negative rates block.
        string dirH = Path.Combine(Path.GetTempPath(), "pharmacy-testsH-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirH);
        using (var dbH = OpenDb(Path.Combine(dirH, "test.db")))
        {
            long medH = dbH.SaveMedicine(new Medicine
            { Name = "Ghost Med", UnitsPerPack = 1, RetailRate = 100m, WholesaleRate = 80m });
            long partyH = dbH.SaveParty(0, "Asal Party", "", 0m);
            long supH = dbH.SaveSupplier(0, "Asal Supplier", "");
            var billLineH = new List<BillLine> { new BillLine
                { MedicineId = medH, Name = "Ghost Med", LooseQty = 1, UnitsPerPack = 1, Rate = 100m } };
            var purLineH = new List<PurchaseLine> { new PurchaseLine
                { MedicineId = medH, Name = "Ghost Med", Qty = 1, UnitsPerPack = 1, CostRate = 80m } };
            Check("ghost party bill block", Throws<ArgumentException>(() =>
                dbH.SaveBill(BillType.Wholesale, "Ghost", 999999, "Admin",
                    billLineH, 0m, 0m, false, 0m, 0m)));
            Check("ghost supplier purchase block", Throws<ArgumentException>(() =>
                dbH.RecordPurchase(999999, purLineH, 0m, 0m)));
            Check("ghost supplier payment block", Throws<ArgumentException>(() =>
                dbH.PaySupplier(999999, 100m, "")));
            Check("ghost party payment block", Throws<ArgumentException>(() =>
                dbH.PartyPayment(999999, 100m, "")));
            Check("ghost party credit note block", Throws<ArgumentException>(() =>
                dbH.CreditNote(999999, 100m, "")));
            Check("negative retail block", Throws<ArgumentException>(() =>
                dbH.SaveMedicine(new Medicine { Name = "Neg1", RetailRate = -1m })));
            Check("negative wholesale block", Throws<ArgumentException>(() =>
                dbH.SaveMedicine(new Medicine { Name = "Neg2", WholesaleRate = -1m })));
            Check("negative cost block", Throws<ArgumentException>(() =>
                dbH.SaveMedicine(new Medicine { Name = "Neg3", CostRate = -1m })));
            Check("negative sales tax block", Throws<ArgumentException>(() =>
                dbH.SaveMedicine(new Medicine { Name = "Neg4", SalesTaxPerUnit = -1m })));
            Check("negative low stock block", Throws<ArgumentException>(() =>
                dbH.SaveMedicine(new Medicine { Name = "Neg5", LowStockThreshold = -1 })));
            Check("zero-paisa cash block", Throws<ArgumentException>(() =>
                dbH.AddCashEntry("CashIn", 0.001m, "", "Admin")));
            Check("zero-paisa party payment block", Throws<ArgumentException>(() =>
                dbH.PartyPayment(partyH, 0.004m, "")));
            Check("zero-paisa supplier payment block", Throws<ArgumentException>(() =>
                dbH.PaySupplier(supH, 0.001m, "")));
            Check("zero-paisa credit note block", Throws<ArgumentException>(() =>
                dbH.CreditNote(partyH, 0.001m, "")));
            Check("ek paisa cash chal gaya",
                dbH.AddCashEntry("CashIn", 0.01m, "", "Admin") > 0);
            // TodaySales: aaj ka 100, kal ka 300, aane wala 500.
            dbH.SaveBill(BillType.WalkIn, "", null, "Admin", billLineH,
                0m, 0m, false, 100m, 100m);
            var bill500 = new List<BillLine> { new BillLine
                { MedicineId = medH, Name = "Ghost Med", LooseQty = 5, UnitsPerPack = 1, Rate = 100m } };
            dbH.SaveBill(BillType.WalkIn, "", null, "Admin", bill500,
                0m, 0m, false, 500m, 500m, 0m, null, DateTime.Today.AddDays(1).AddHours(10));
            dbH.SaveBill(BillType.WalkIn, "", null, "Admin", bill500,
                0m, 0m, false, 500m, 500m, 0m, null, DateTime.Today.AddDays(-1).AddHours(10));
            Eq("today sales sirf aaj (future nahi)", 100m, dbH.TodaySales());
        }
        try { Directory.Delete(dirH, true); } catch { }

        // 8+9: draft validation/orphan, hold/draft atomic conversion.
        string dirI = Path.Combine(Path.GetTempPath(), "pharmacy-testsI-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirI);
        using (var dbI = OpenDb(Path.Combine(dirI, "test.db")))
        {
            long medI = dbI.SaveMedicine(new Medicine
            { Name = "Atomic Med", UnitsPerPack = 10, RetailRate = 1000m, WholesaleRate = 800m, CostRate = 700m });
            long supI = dbI.SaveSupplier(0, "Atomic Supplier", "");
            dbI.AddStock(medI, 100, "B1", DateTime.Today.AddYears(1), 70m);
            var draftLine = new List<BillLine> { new BillLine
                { MedicineId = medI, Name = "Atomic Med", LooseQty = 2, UnitsPerPack = 10, Rate = 100m } };
            Check("ghayab draft id par orphan nahi", Throws<ArgumentException>(() =>
                dbI.SaveDraft(999999, BillType.WalkIn, "", null, 0m, draftLine)) &&
                dbI.ListDrafts().Count == 0);
            Check("draft negative qty block", Throws<ArgumentException>(() =>
                dbI.SaveDraft(0, BillType.WalkIn, "", null, 0m,
                    new List<BillLine> { new BillLine { MedicineId = medI,
                        Name = "Atomic Med", LooseQty = -1, UnitsPerPack = 10, Rate = 100m } })));
            Check("draft discount 150 block", Throws<ArgumentException>(() =>
                dbI.SaveDraft(0, BillType.WalkIn, "", null, 0m,
                    new List<BillLine> { new BillLine { MedicineId = medI,
                        Name = "Atomic Med", LooseQty = 1, UnitsPerPack = 10,
                        Rate = 100m, DiscountPct = 150m } })));
            Check("draft ghayab dawai block", Throws<ArgumentException>(() =>
                dbI.SaveDraft(0, BillType.WalkIn, "", null, 0m,
                    new List<BillLine> { new BillLine { MedicineId = 999999,
                        Name = "Ghayab", LooseQty = 1, UnitsPerPack = 1, Rate = 100m } })));
            long qty0Draft = dbI.SaveDraft(0, BillType.WalkIn, "", null, 0m,
                new List<BillLine> { new BillLine { MedicineId = medI,
                    Name = "Atomic Med", LooseQty = 0, UnitsPerPack = 10, Rate = 100m } });
            Check("draft qty 0 line chalti hai", qty0Draft > 0);
            dbI.DeleteDraft(qty0Draft);

            // Hold -> purchase atomic.
            var holdLines = new List<PurchaseLine> { new PurchaseLine
                { MedicineId = medI, Name = "Atomic Med", Qty = 5, IsBox = true,
                  UnitsPerPack = 10, CostRate = 800m, BatchNo = "H1",
                  Expiry = DateTime.Today.AddYears(1) } };
            long holdI = dbI.SavePurchaseHold(0, supI, holdLines, 0m, 0m);
            int stockBeforeHold = dbI.StockOf(medI);
            long purI = dbI.RecordPurchaseFromHold(holdI, supI, holdLines, 0m, 0m, 0m);
            Check("hold se purchase + hold khatam (atomic)",
                purI > 0 && dbI.GetPurchaseHold(holdI) == null &&
                dbI.StockOf(medI) == stockBeforeHold + 50);
            int purCount = dbI.PreviousPurchases("", 50).Count;
            Check("ghayab hold se purchase nahi banti", Throws<ArgumentException>(() =>
                dbI.RecordPurchaseFromHold(999999, supI, holdLines, 0m, 0m, 0m)) &&
                dbI.PreviousPurchases("", 50).Count == purCount);
            long holdI2 = dbI.SavePurchaseHold(0, supI, holdLines, 0m, 0m);
            Check("hold conversion fail to hold mehfooz", Throws<ArgumentException>(() =>
                dbI.RecordPurchaseFromHold(holdI2, 999999, holdLines, 0m, 0m, 0m)) &&
                dbI.GetPurchaseHold(holdI2) != null);
            dbI.DeletePurchaseHold(holdI2);

            // Draft -> bill atomic.
            long draftI = dbI.SaveDraft(0, BillType.WalkIn, "", null, 0m, draftLine);
            int stockBeforeBill = dbI.StockOf(medI);
            var billI = dbI.SaveBillFromDraft(draftI, BillType.WalkIn, "", null, "Admin",
                draftLine, 0m, 0m, false, 200m, 200m, 0m, null, null);
            Check("draft se bill + draft khatam (atomic)",
                billI.Total == 20m && dbI.ListDrafts().Count == 0 &&
                dbI.StockOf(medI) == stockBeforeBill - 2);
            long draftI2 = dbI.SaveDraft(0, BillType.WalkIn, "", null, 0m, draftLine);
            Check("draft bill fail (duplicate invoice) to draft mehfooz",
                Throws<ArgumentException>(() =>
                    dbI.SaveBillFromDraft(draftI2, BillType.WalkIn, "", null, "Admin",
                        draftLine, 0m, 0m, false, 200m, 200m, 0m, billI.BillNo, null)) &&
                dbI.ListDrafts().Count == 1);
            var billI2 = dbI.UpdateBillFromDraft(draftI2, billI.Id, BillType.WalkIn, "",
                null, "Admin", draftLine, 0m, 0m, false, 200m, 200m, 0m, null, null);
            Check("draft se bill modify + draft khatam",
                billI2.Id == billI.Id && dbI.ListDrafts().Count == 0);
        }
        try { Directory.Delete(dirI, true); } catch { }

        // 10: purchase delete/modify par cost dobara hisaab.
        string dirJ = Path.Combine(Path.GetTempPath(), "pharmacy-testsJ-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirJ);
        using (var dbJ = OpenDb(Path.Combine(dirJ, "test.db")))
        {
            long medJ = dbJ.SaveMedicine(new Medicine
            { Name = "Cost Med", UnitsPerPack = 10, RetailRate = 1000m, WholesaleRate = 850m, CostRate = 800m });
            long supJ = dbJ.SaveSupplier(0, "Cost Supplier", "");
            Func<decimal, List<PurchaseLine>> costLine = rate =>
                new List<PurchaseLine> { new PurchaseLine
                    { MedicineId = medJ, Name = "Cost Med", Qty = 1, IsBox = true,
                      UnitsPerPack = 10, CostRate = rate, BatchNo = "C" + rate,
                      Expiry = DateTime.Today.AddYears(1) } };
            long purJ1 = dbJ.RecordPurchase(supJ, costLine(700m), 0m, 0m);
            Eq("purchase1 cost 700", 700m, dbJ.GetMedicine(medJ).CostRate);
            long purJ2 = dbJ.RecordPurchase(supJ, costLine(600m), 0m, 0m);
            Eq("purchase2 cost 600", 600m, dbJ.GetMedicine(medJ).CostRate);
            dbJ.DeletePurchase(purJ2);
            Eq("purchase2 delete: cost wapis 700", 700m, dbJ.GetMedicine(medJ).CostRate);
            dbJ.DeletePurchase(purJ1);
            Eq("koi purchase nahi: cost TP fallback 850", 850m, dbJ.GetMedicine(medJ).CostRate);
            // Modify mein dawai hat jaye to us ki cost bhi dobara.
            long medJ2 = dbJ.SaveMedicine(new Medicine
            { Name = "Cost Med 2", UnitsPerPack = 10, RetailRate = 500m, WholesaleRate = 400m, CostRate = 350m });
            var bothLines = new List<PurchaseLine>
            {
                new PurchaseLine { MedicineId = medJ, Name = "Cost Med", Qty = 1,
                    IsBox = true, UnitsPerPack = 10, CostRate = 700m, BatchNo = "M1",
                    Expiry = DateTime.Today.AddYears(1) },
                new PurchaseLine { MedicineId = medJ2, Name = "Cost Med 2", Qty = 1,
                    IsBox = true, UnitsPerPack = 10, CostRate = 300m, BatchNo = "M2",
                    Expiry = DateTime.Today.AddYears(1) }
            };
            long purJ3 = dbJ.RecordPurchase(supJ, bothLines, 0m, 0m);
            Eq("modify se pehle med2 cost 300", 300m, dbJ.GetMedicine(medJ2).CostRate);
            dbJ.UpdatePurchase(purJ3, supJ, costLine(700m), 0m, 0m);
            Eq("modify mein hati dawai cost TP fallback 400",
                400m, dbJ.GetMedicine(medJ2).CostRate);
        }
        try { Directory.Delete(dirJ, true); } catch { }

        // 11: SHORT batch ek hi, restock offset, purchase delete wapis.
        string dirK = Path.Combine(Path.GetTempPath(), "pharmacy-testsK-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirK);
        using (var dbK = OpenDb(Path.Combine(dirK, "test.db")))
        {
            long medK = dbK.SaveMedicine(new Medicine
            { Name = "Short Med", UnitsPerPack = 1, RetailRate = 10m, WholesaleRate = 8m });
            long supK = dbK.SaveSupplier(0, "Short Supplier", "");
            Func<int, List<BillLine>> saleK = qty => new List<BillLine>
                { new BillLine { MedicineId = medK, Name = "Short Med",
                    LooseQty = qty, UnitsPerPack = 1, Rate = 10m } };
            dbK.SaveBill(BillType.WalkIn, "", null, "Admin", saleK(5), 0m, 0m, false, 50m, 50m);
            dbK.SaveBill(BillType.WalkIn, "", null, "Admin", saleK(3), 0m, 0m, false, 30m, 30m);
            var shorts = dbK.BatchesOf(medK).FindAll(b => b.BatchNo == "SHORT");
            Check("SHORT batch ek hi, -8",
                dbK.StockOf(medK) == -8 && shorts.Count == 1 && shorts[0].QtyUnits == -8,
                shorts.Count + " batches, stock " + dbK.StockOf(medK));
            dbK.AddStock(medK, 10, "R1", DateTime.Today.AddYears(1), 8m);
            shorts = dbK.BatchesOf(medK).FindAll(b => b.BatchNo == "SHORT");
            Check("restock SHORT offset: stock 2, SHORT 0",
                dbK.StockOf(medK) == 2 && shorts.Count == 1 && shorts[0].QtyUnits == 0);
            dbK.SaveBill(BillType.WalkIn, "", null, "Admin", saleK(5), 0m, 0m, false, 50m, 50m);
            shorts = dbK.BatchesOf(medK).FindAll(b => b.BatchNo == "SHORT");
            Check("dobara kami wahi SHORT: -3",
                dbK.StockOf(medK) == -3 && shorts.Count == 1 && shorts[0].QtyUnits == -3);
            long purK = dbK.RecordPurchase(supK, new List<PurchaseLine>
                { new PurchaseLine { MedicineId = medK, Name = "Short Med", Qty = 10,
                    UnitsPerPack = 1, CostRate = 8m, BatchNo = "P1",
                    Expiry = DateTime.Today.AddYears(1) } }, 0m, 0m);
            Check("purchase restock offset: stock 7",
                dbK.StockOf(medK) == 7 &&
                dbK.BatchesOf(medK).FindAll(b => b.BatchNo == "SHORT")[0].QtyUnits == 0);
            dbK.DeletePurchase(purK);
            Check("purchase delete: SHORT wapis -3",
                dbK.StockOf(medK) == -3 &&
                dbK.BatchesOf(medK).FindAll(b => b.BatchNo == "SHORT")[0].QtyUnits == -3);
        }
        try { Directory.Delete(dirK, true); } catch { }

        // 2+3: pooled connection par restore + search index refresh,
        // doosri session ho to restore phir bhi ruke.
        string dirL = Path.Combine(Path.GetTempPath(), "pharmacy-testsL-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirL);
        string liveL = Path.Combine(dirL, "live.db"), backupL = Path.Combine(dirL, "backup.db");
        Func<string, System.Data.Common.DbConnection> openL =
            f => new SqliteConnection("Data Source=" + f + ";Pooling=False");
        using (var dbL = new PharmacyDb(liveL,
            () => new SqliteConnection("Data Source=" + liveL))) // pooling ON (default)
        {
            long oldMedL = dbL.SaveMedicine(new Medicine { Name = "Restore Old Med", RetailRate = 10m });
            Check("restore se pehle search", dbL.SearchMedicines("Restore Old", 5).Count == 1);
            dbL.FlushBackup();
            File.Copy(liveL, backupL);
            dbL.SaveMedicine(new Medicine { Name = "Restore New Med", RetailRate = 20m });
            dbL.DeleteMedicine(oldMedL);
            Check("restore se pehle nayi dawai search mein",
                dbL.SearchMedicines("Restore New", 5).Count == 1 &&
                dbL.SearchMedicines("Restore Old", 5).Count == 0);
            string safetyL = dbL.RestoreChecked(backupL, openL);
            Check("pooled connection par restore ho gaya",
                File.Exists(safetyL) && dbL.SearchMedicines("Restore Old", 5).Count == 1);
            Check("restore ke baad search index taza",
                dbL.SearchMedicines("Restore New", 5).Count == 0);
            using (var dbL2 = new PharmacyDb(liveL,
                () => new SqliteConnection("Data Source=" + liveL)))
            {
                Check("doosri session khuli ho to restore ruke",
                    Throws<IOException>(() => dbL.RestoreChecked(backupL, openL)));
            }
            string safetyL2 = dbL.RestoreChecked(backupL, openL);
            Check("doosri session band, restore phir ho gaya",
                File.Exists(safetyL2) && dbL.SearchMedicines("Restore Old", 5).Count == 1);
        }
        try { Directory.Delete(dirL, true); } catch { }

        // LOW: CSV formula injection, xlsx control chars, printer naam.
        var formulaReport = new ReportData
        {
            PharmacyName = "=2+5", From = DateTime.Today, To = DateTime.Today,
            PeriodLabel = "Test"
        };
        formulaReport.PartyBalances.Add(new ReportPartyBalance
            { Name = "@SUM(A1:A2)", Phone = "+923001234567", Balance = -500m });
        formulaReport.BillList.Add(new ReportBillRow
            { BillNo = 1, Date = DateTime.Now, Customer = "-cmd", Total = 100m, Status = "Completed" });
        string formulaCsv = ReportExport.ToCsv(formulaReport);
        Check("csv formula injection escape",
            formulaCsv.Contains("'=2+5") && formulaCsv.Contains("'@SUM(A1:A2)") &&
            formulaCsv.Contains("'+923001234567") && formulaCsv.Contains("'-cmd"));
        Check("csv negative number number hi raha",
            formulaCsv.Contains("-500.00") && !formulaCsv.Contains("'-500"));
        var ctrlReport = new ReportData
        {
            PharmacyName = "Test\u0001Pharmacy\u0002", From = DateTime.Today,
            To = DateTime.Today, PeriodLabel = "Test"
        };
        string sheetXml;
        using (var zip = new System.IO.Compression.ZipArchive(
            new MemoryStream(ReportExport.ToXlsx(ctrlReport)),
            System.IO.Compression.ZipArchiveMode.Read))
        using (var reader = new StreamReader(zip.GetEntry("xl/worksheets/sheet1.xml").Open()))
            sheetXml = reader.ReadToEnd();
        Check("xlsx control chars hat gaye",
            sheetXml.Contains("TestPharmacy") && sheetXml.IndexOf('\u0001') < 0 &&
            sheetXml.IndexOf('\u0002') < 0);
        Check("a4 model 80 substring thermal nahi",
            !PrinterPick.LooksThermal("Brother HL-L2380DW") &&
            !PrinterPick.LooksThermal("Epson L805"));
        Check("postscript driver thermal nahi",
            !PrinterPick.LooksThermal("HP PostScript Driver") &&
            PrinterPick.LooksThermal("POS Printer"));
        Check("asal thermal naam thermal hai",
            PrinterPick.LooksThermal("POS-80") &&
            PrinterPick.LooksThermal("80mm Thermal Printer") &&
            PrinterPick.LooksThermal("Printer 58"));
        Check("parchi thermal par, a4 a4 par",
            PrinterPick.Pick(new List<string> { "Brother HL-L2380DW", "POS-80" },
                "", "Brother HL-L2380DW", true) == "POS-80" &&
            PrinterPick.Pick(new List<string> { "Brother HL-L2380DW", "POS-80" },
                "", "POS-80", false) == "Brother HL-L2380DW");

        // ---------- Undo / Redo (FAISAL: poora software) ----------
        string undoPath = Path.Combine(dir, "undo.db");
        using (var db = OpenDb(undoPath))
        {
            Check("undo khaali par null", db.PerformUndo() == null && !db.CanUndo);
            Check("redo khaali par null", db.PerformRedo() == null && !db.CanRedo);

            // Dawai add + stock, phir delete — undo se dawai aur
            // stock dono wapis, redo se phir delete.
            long um = db.SaveMedicine(new Medicine { Name = "Undo Test Med", UnitsPerPack = 10, RetailRate = 400m, WholesaleRate = 340m, CostRate = 300m });
            db.CloseUndoGroup();
            db.AddStock(um, 50, "UB-1", DateTime.Today.AddMonths(6), 30m, "Opening");
            db.CloseUndoGroup();
            Check("undo stock add", db.PerformUndo() != null && db.StockOf(um) == 0);
            Check("redo stock add", db.PerformRedo() != null && db.StockOf(um) == 50);
            db.DeleteMedicine(um);
            db.CloseUndoGroup();
            Check("dawai delete ho gayi", db.GetMedicine(um) == null);
            string undoLabel = db.PerformUndo();
            Check("deleted dawai undo se wapis", db.GetMedicine(um) != null &&
                db.GetMedicine(um).RetailRate == 400m && db.StockOf(um) == 50,
                undoLabel ?? "null");
            Check("undo label Dawai", undoLabel == "Dawai", undoLabel ?? "null");
            Check("redo se dawai phir delete", db.PerformRedo() != null && db.GetMedicine(um) == null);
            Check("undo se dawai dobara wapis", db.PerformUndo() != null && db.GetMedicine(um) != null);

            // Dawai edit undo/redo.
            var edit = db.GetMedicine(um); edit.RetailRate = 500m;
            db.SaveMedicine(edit); db.CloseUndoGroup();
            Check("edit undo purana rate", db.PerformUndo() != null && db.GetMedicine(um).RetailRate == 400m);
            Check("edit redo naya rate", db.PerformRedo() != null && db.GetMedicine(um).RetailRate == 500m);
            db.PerformUndo();

            // Bill save undo: bill ghayab, stock wapis, khata wapis.
            long up = db.SaveParty(0, "Undo Party", "", 0m); db.CloseUndoGroup();
            var ubill = db.SaveBill(BillType.Wholesale, "Undo Party", up, "Admin",
                new List<BillLine> { new BillLine { MedicineId = um, Name = "Undo Test Med", PackQty = 1, Rate = 340m, UnitsPerPack = 10, CostPerUnit = 30m } },
                0m, 0m, false, 0m, 0m);
            db.CloseUndoGroup();
            Check("bill ke baad stock/khata", db.StockOf(um) == 40 && db.PartyBalance(up) == 340m);
            // Saved bill undo se kabhi nahi hatega (FAISAL).
            Check("saved bill undo blocked pehchan", db.NextUndoIsSavedBill);
            Check("saved bill undo nahi hua", db.PerformUndo() == null &&
                db.GetBill(ubill.Id) != null && db.StockOf(um) == 40 && db.PartyBalance(up) == 340m);
            // Bill Modify ka undo chalta hai — bill rehta hai,
            // sirf purani halat wapis aati hai.
            db.UpdateBill(ubill.Id, BillType.Wholesale, "Undo Party", up, "Admin",
                new List<BillLine> { new BillLine { MedicineId = um, Name = "Undo Test Med", PackQty = 2, Rate = 340m, UnitsPerPack = 10, CostPerUnit = 30m } },
                0m, 0m, false, 0m, 0m);
            db.CloseUndoGroup();
            Check("bill modify ke baad stock/khata", db.StockOf(um) == 30 && db.PartyBalance(up) == 680m);
            Check("bill modify undo, bill mehfooz", db.PerformUndo() != null &&
                db.GetBill(ubill.Id) != null && db.StockOf(um) == 40 && db.PartyBalance(up) == 340m);
            Check("bill modify redo", db.PerformRedo() != null && db.StockOf(um) == 30);
            db.PerformUndo();

            // Party payment undo/redo.
            db.PartyPayment(up, 340m, "cash"); db.CloseUndoGroup();
            Check("payment ke baad balance 0", db.PartyBalance(up) == 0m);
            Check("payment undo", db.PerformUndo() != null && db.PartyBalance(up) == 340m);
            Check("payment redo", db.PerformRedo() != null && db.PartyBalance(up) == 0m);

            // Purchase undo: stock aur supplier khata wapis.
            long us = db.SaveSupplier(0, "Undo Supplier", ""); db.CloseUndoGroup();
            db.RecordPurchase(us, new List<BillLine> { new BillLine { MedicineId = um, Name = "Undo Test Med", PackQty = 2, UnitsPerPack = 10, CostPerUnit = 30m } },
                0m, "UB-2", DateTime.Today.AddMonths(9));
            db.CloseUndoGroup();
            Check("purchase ke baad stock", db.StockOf(um) == 60, db.StockOf(um).ToString());
            Check("purchase undo", db.PerformUndo() == "Purchase" && db.StockOf(um) == 40);
            Check("purchase redo", db.PerformRedo() != null && db.StockOf(um) == 60);

            // Cash entry delete undo.
            long uc = db.AddCashEntry("Expense", 250m, "chai", "Admin"); db.CloseUndoGroup();
            db.DeleteCashEntry(uc); db.CloseUndoGroup();
            Check("cash delete undo", db.PerformUndo() != null && db.ListCashEntries(10).Count == 1);

            // Nayi tabdeeli redo khatam kar deti hai.
            db.PerformUndo(); // cash add undo -> redo mojood
            Check("redo mojood hai", db.CanRedo);
            db.SaveParty(0, "Doosri Party", "", 0m); db.CloseUndoGroup();
            Check("nayi tabdeeli par redo khatam", !db.CanRedo && db.PerformRedo() == null);

            // Settings (license/password) undo se kabhi na badle.
            db.SetSetting("license_code", "TEST-CODE");
            db.SaveParty(0, "Teesri Party", "", 0m); db.CloseUndoGroup();
            db.PerformUndo();
            Check("license setting mehfooz", db.GetSetting("license_code", "") == "TEST-CODE");

            // Ek scope = ek step, chahe andar kitni tabdeeliyan hon.
            using (db.UndoScope("Dawai"))
            {
                db.SaveMedicine(new Medicine { Name = "Scope Med A", UnitsPerPack = 1, RetailRate = 10m });
                db.SaveMedicine(new Medicine { Name = "Scope Med B", UnitsPerPack = 1, RetailRate = 20m });
            }
            int beforeScopeUndo = (int)db.CountMedicines();
            db.PerformUndo();
            Check("scope ek hi undo step", db.CountMedicines() == beforeScopeUndo - 2);
            db.PerformRedo();
            Check("scope redo dono wapis", db.CountMedicines() == beforeScopeUndo);

            // Import bhi ek undo step hai.
            int beforeImport = (int)db.CountMedicines();
            db.ImportMedicines(new List<Medicine>
            {
                new Medicine { Name = "Import Undo A", UnitsPerPack = 1, RetailRate = 10m },
                new Medicine { Name = "Import Undo B", UnitsPerPack = 1, RetailRate = 20m },
                new Medicine { Name = "Import Undo C", UnitsPerPack = 1, RetailRate = 30m }
            }, null);
            db.CloseUndoGroup();
            Check("import ho gaya", db.CountMedicines() == beforeImport + 3);
            Check("import undo", db.PerformUndo() != null && db.CountMedicines() == beforeImport);
            Check("import redo", db.PerformRedo() != null && db.CountMedicines() == beforeImport + 3);
        }
        // Software band karke kholen to bhi undo yaad rahe.
        using (var db = OpenDb(undoPath))
        {
            Check("restart ke baad undo mojood", db.CanUndo);
            Check("restart ke baad undo chala", db.PerformUndo() != null);
        }

        // Admin password Settings se khatam / dobara lagana
        // (FAISAL): khatam ho to restart ya backup restore par
        // admin123 khud wapis na aye.
        string dirPass = Path.Combine(Path.GetTempPath(),
            "pharmacy-tests-pass-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dirPass);
        string livePass = Path.Combine(dirPass, "live.db");
        string backupPass = Path.Combine(dirPass, "backup.db");
        Func<string, System.Data.Common.DbConnection> openPass =
            f => new SqliteConnection("Data Source=" + f + ";Pooling=False");
        using (var db = new PharmacyDb(livePass,
            () => new SqliteConnection("Data Source=" + livePass)))
        {
            Check("admin password pehle on", db.AdminPasswordEnabled &&
                db.CheckAdminPassword("admin123"));
            Check("ghalat password se khatam nahi hota",
                Throws<ArgumentException>(() => db.DisableAdminPassword("nope")) &&
                db.AdminPasswordEnabled);
            db.DisableAdminPassword("admin123");
            Check("admin password khatam ho gaya", !db.AdminPasswordEnabled &&
                !db.CheckAdminPassword("admin123") &&
                db.GetSetting("admin_pass_hash", "") == "");
            db.FlushBackup();
            File.Copy(livePass, backupPass);
            db.SaveMedicine(new Medicine { Name = "Password Restore Marker", RetailRate = 10m });
            string safetyPass = db.RestoreChecked(backupPass, openPass);
            Check("bina password wali backup restore ho gayi",
                File.Exists(safetyPass) && !db.AdminPasswordEnabled &&
                db.SearchMedicines("Password Restore Marker", 5).Count == 0);
        }
        using (var db = OpenDb(livePass))
        {
            Check("restart par admin123 wapis nahi aya",
                !db.AdminPasswordEnabled && !db.CheckAdminPassword("admin123"));
            db.SetAdminPassword("newpass");
            Check("naya password laga kar dobara on",
                db.AdminPasswordEnabled && db.CheckAdminPassword("newpass") &&
                !db.CheckAdminPassword("admin123"));
        }
        using (var db = OpenDb(livePass))
        {
            Check("dobara laga password restart ke baad bhi on",
                db.AdminPasswordEnabled && db.CheckAdminPassword("newpass"));
        }
        try { Directory.Delete(dirPass, true); } catch { }


        // --- Voice Assistant parser (FAISAL: Urdu/Roman Urdu) ---
        {
            var c1 = VoiceParser.Parse("wholesale bill banao");
            Check("voice wholesale bill", c1.Count == 1 &&
                c1[0].Action == VoiceAction.NewBill && c1[0].Mode == "Wholesale");
            var c2 = VoiceParser.Parse("retail bill banana hai");
            Check("voice retail bill", c2[0].Action == VoiceAction.NewBill &&
                c2[0].Mode == "Retail");
            var c3 = VoiceParser.Parse(
                "panadol 2 dabba 12 percent aur 2 percent discount");
            Check("voice dawai do discount", c3.Count == 1 &&
                c3[0].Action == VoiceAction.AddMedicine &&
                c3[0].Text == "panadol" && c3[0].Dabba == 2 &&
                c3[0].Disc1 == 12m && c3[0].Disc2 == 2m &&
                c3[0].Rate == null && c3[0].Gst == null);
            var c4 = VoiceParser.Parse("augmentin 625mg 5 loose rate 250 kar do");
            Check("voice loose rate strength", c4[0].Action == VoiceAction.AddMedicine &&
                c4[0].Text.Contains("augmentin") && c4[0].Text.Contains("625") &&
                c4[0].Loose == 5 && c4[0].Rate == 250m && c4[0].Dabba == null);
            var c5 = VoiceParser.Parse("discount 15 kar do");
            Check("voice sirf discount select row", c5[0].Action == VoiceAction.SetLineField &&
                c5[0].Disc1 == 15m);
            var c6 = VoiceParser.Parse("rate do sau pachas kar do");
            Check("voice alfaaz number rate", c6[0].Action == VoiceAction.SetLineField &&
                c6[0].Rate == 250m);
            var c7 = VoiceParser.Parse(
                "wholesale bill banao, panadol 2 dabba, print karo");
            Check("voice ek jumla kai kaam", c7.Count == 3 &&
                c7[0].Action == VoiceAction.NewBill &&
                c7[1].Action == VoiceAction.AddMedicine &&
                c7[2].Action == VoiceAction.Print);
            var c8 = VoiceParser.Parse("panadol do dabba ek free dabba gst 18");
            Check("voice free gst", c8[0].Dabba == 2 && c8[0].FreeDabba == 1 &&
                c8[0].Gst == 18m);
            var c9 = VoiceParser.Parse("15 plus 2 percent discount panadol");
            Check("voice 15 plus 2", c9[0].Disc1 == 15m && c9[0].Disc2 == 2m &&
                c9[0].Text == "panadol");
            var c10 = VoiceParser.Parse("party dr hashim");
            Check("voice party naam", c10[0].Action == VoiceAction.SetParty &&
                c10[0].Text == "dr hashim");
            var c11 = VoiceParser.Parse("cash 5000");
            Check("voice cash", c11[0].Action == VoiceAction.SetCash &&
                c11[0].Number == 5000m);
            var c12 = VoiceParser.Parse("aaj ki sale dikhao");
            Check("voice today sale", c12[0].Action == VoiceAction.TodaySale);
            var c13 = VoiceParser.Parse("stock kam dikhao");
            Check("voice low stock", c13[0].Action == VoiceAction.MedicineFilter &&
                c13[0].Text == "Low");
            var c14 = VoiceParser.Parse("undo karo");
            Check("voice undo", c14[0].Action == VoiceAction.Undo);
            var c15 = VoiceParser.Parse("bill bana do");
            Check("voice bana do number nahi", c15[0].Action == VoiceAction.NewBill);
            var c16 = VoiceParser.Parse("panadol 2");
            Check("voice akela number qty", c16[0].Action == VoiceAction.AddMedicine &&
                c16[0].Dabba == 2 && c16[0].BareQty);
            var c17 = VoiceParser.Parse("reports kholo");
            Check("voice reports screen", c17[0].Action == VoiceAction.Navigate &&
                c17[0].Text == "Reports");
            var c18 = VoiceParser.Parse("ye hatao");
            Check("voice row hatao", c18[0].Action == VoiceAction.DeleteLine);
            var c19 = VoiceParser.Parse("voice band karo");
            Check("voice band", c19[0].Action == VoiceAction.StopVoice);
            var c20 = VoiceParser.Parse("panadol paanch sau mg 1 dabba");
            Check("voice strength alfaaz", c20[0].Text.Contains("500") &&
                c20[0].Dabba == 1);
            // Fuzzy match: ghalat suna naam, qareebi naam par choice
            var meds = new List<Medicine> {
                new Medicine { Id = 1, Name = "Panadol 500mg Tab" },
                new Medicine { Id = 2, Name = "Panadol Extra Tab" },
                new Medicine { Id = 3, Name = "Augmentin 625 Tab" },
            };
            var r1 = VoiceMatcher.Rank("augmentin 625", meds, 5);
            Check("voice match augmentin confident",
                r1.Count > 0 && r1[0].Medicine.Id == 3 &&
                VoiceMatcher.Confident(r1));
            var r2 = VoiceMatcher.Rank("panadol", meds, 5);
            Check("voice match panadol choice mangega",
                r2.Count >= 2 && !VoiceMatcher.Confident(r2));
            // "print kro" dawai nahi hai — sirf print (FAISAL)
            var cp = VoiceParser.Parse("print kro");
            Check("voice print kro dawai nahi", cp.Count == 1 &&
                cp[0].Action == VoiceAction.Print);
            var cp2 = VoiceParser.Parse("پرنٹ کرو");
            Check("voice urdu print kro", cp2.Count == 1 &&
                cp2[0].Action == VoiceAction.Print);
            // Whisper Urdu script dawai naam -> Roman match
            var cu = VoiceParser.Parse("پیناڈول دو ڈبہ بارہ فیصد ڈسکاؤنٹ");
            Check("voice urdu script dawai", cu.Count == 1 &&
                cu[0].Action == VoiceAction.AddMedicine &&
                cu[0].Dabba == 2 && cu[0].Disc1 == 12m);
            var ru = VoiceMatcher.Rank(cu[0].Text, meds, 5);
            Check("voice urdu naam panadol match",
                ru.Count > 0 && (ru[0].Medicine.Id == 1 ||
                                 ru[0].Medicine.Id == 2));
            var r3 = VoiceMatcher.Rank("augmentn", meds, 5);
            Check("voice match halki ghalti", r3.Count > 0 &&
                r3[0].Medicine.Id == 3);
            // Form synonyms (2026-12-17 exact test): user
            // "syrup/tablet" bolta hai, DB mein "Syp/Tab"
            // hai. Pehle "calpol syrup" par choice mein
            // sirf Calpol Tab ati thi (Syp score 0.44,
            // cutoff 0.45 se neeche) — bill wahin rukta tha.
            var formMeds = new List<Medicine> {
                new Medicine { Id = 11, Name = "Calpol Syp 100 ml" },
                new Medicine { Id = 12, Name = "Calpol 6 + Syp 90ml" },
                new Medicine { Id = 13, Name = "Calpol Tab" },
                new Medicine { Id = 14, Name = "Brufen Tab 400mg" },
                new Medicine { Id = 15, Name = "Brufen Syp 120ml" },
                new Medicine { Id = 16, Name = "Brufen Cream 30g" },
                new Medicine { Id = 17, Name = "Testmed Cap 250mg" },
                new Medicine { Id = 18, Name = "Testmed Inj 1gm" },
                new Medicine { Id = 19, Name = "Testmed Drop" },
                new Medicine { Id = 20, Name = "Testmed Oint 15g" },
                new Medicine { Id = 21, Name = "Testmed Susp 60ml" },
                new Medicine { Id = 22, Name = "Testmed Tab 500mg" },
            };
            var rsyp = VoiceMatcher.Rank("calpol syrup", formMeds, 5);
            Check("voice syrup=syp plain syp pehle, tab nahi",
                rsyp.Count >= 1 && rsyp[0].Medicine.Id == 11);
            Check("voice syrup score tab se upar, tab cutoff se neeche",
                VoiceMatcher.Score("calpol syrup", "Calpol Syp 100 ml") >
                VoiceMatcher.Score("calpol syrup", "Calpol Tab") &&
                VoiceMatcher.Score("calpol syrup", "Calpol Tab") < 0.45);
            var rtab = VoiceMatcher.Rank("calpol tablet", formMeds, 5);
            Check("voice tablet=tab choice sirf tab wali",
                rtab.Count == 1 && rtab[0].Medicine.Id == 13 &&
                VoiceMatcher.Confident(rtab));
            var rbsyp = VoiceMatcher.Rank("brufen syrup", formMeds, 5);
            Check("voice brufen syrup sirf syp, cream/tab nahi",
                rbsyp.Count == 1 && rbsyp[0].Medicine.Id == 15 &&
                VoiceMatcher.Confident(rbsyp));
            var rbtab = VoiceMatcher.Rank("brufen tablet", formMeds, 5);
            Check("voice brufen tablet sirf tab",
                rbtab.Count == 1 && rbtab[0].Medicine.Id == 14);
            // Form na kahi ho to purana rawaiya: choice
            // mangega, andaza nahi (Brufen akela = sahi
            // choice pending, ghalti nahi).
            var rbnone = VoiceMatcher.Rank("brufen", formMeds, 5);
            Check("voice brufen bina form choice mangega",
                rbnone.Count >= 3 && !VoiceMatcher.Confident(rbnone));
            Check("voice choice order plain form pehle",
                rbnone[0].Medicine.Id == 15 ||
                rbnone[0].Medicine.Id == 14);
            var rcap = VoiceMatcher.Rank("testmed capsule", formMeds, 5);
            Check("voice capsule=cap",
                rcap.Count == 1 && rcap[0].Medicine.Id == 17);
            var rinj = VoiceMatcher.Rank("testmed injection", formMeds, 5);
            Check("voice injection=inj",
                rinj.Count == 1 && rinj[0].Medicine.Id == 18);
            var rdrop = VoiceMatcher.Rank("testmed drops", formMeds, 5);
            Check("voice drops=drop",
                rdrop.Count == 1 && rdrop[0].Medicine.Id == 19);
            var roint = VoiceMatcher.Rank("testmed ointment", formMeds, 5);
            Check("voice ointment=oint",
                roint.Count == 1 && roint[0].Medicine.Id == 20);
            var rsusp = VoiceMatcher.Rank("testmed suspension", formMeds, 5);
            Check("voice suspension=susp",
                rsusp.Count == 1 && rsusp[0].Medicine.Id == 21);
            // Plain variant khud chuna jaye (exact test
            // 2026-12-17): "calpol syrup" par Calpol Syp
            // plain hai, Calpol 6+ mein "6 +" bola hi nahi
            // gaya — choice par bill rukna nahi chahye.
            Check("voice calpol syrup plain confident",
                rsyp[0].Medicine.Id == 11 &&
                VoiceMatcher.Confident(rsyp));
            // Do plain strengths barabar hon to choice:
            // Augmentin Syp 156 vs 312.5 — andaza nahi.
            var augMeds = new List<Medicine> {
                new Medicine { Id = 31, Name = "Augmentin Syp 156mg 90ml" },
                new Medicine { Id = 32, Name = "Augmentin Syp 312.5mg 90ml" },
                new Medicine { Id = 33, Name = "Augmentin BD Syp 35ML" },
                new Medicine { Id = 34, Name = "Augmentin Drop" },
            };
            var raug = VoiceMatcher.Rank("augmentin syrup", augMeds, 5);
            Check("voice augmentin syrup do strengths choice",
                raug.Count == 2 && !VoiceMatcher.Confident(raug) &&
                raug[0].Medicine.Id == 31);
            var raug2 = VoiceMatcher.Rank("augmentin syrup 312", augMeds, 5);
            Check("voice augmentin syrup 312 confident",
                raug2.Count > 0 && raug2[0].Medicine.Id == 32 &&
                VoiceMatcher.Confident(raug2));
            // "بروفین دی رب دس" — syrup "di rb" suna gaya.
            var cdirb = VoiceParser.Parse("بروفین دی رب دس");
            Check("voice di rb syrup hai",
                cdirb.Count == 1 &&
                cdirb[0].Action == VoiceAction.AddMedicine &&
                cdirb[0].Text.Contains("brufen") &&
                cdirb[0].Text.Contains("syrup") &&
                cdirb[0].Dabba == 10);
            // FAISAL ki asal awaaz (2026-12-16) — ek jumle mein
            // 3 dawaiyan + sab par discount. Pehle saaf Urdu,
            // phir Whisper base model ki asal ghalat transcript.
            var cm = VoiceParser.Parse(
                "کالپول سیرپ دس بروفین سیرپ بیس آگمنٹن سیرپ تیس " +
                "ڈسکاؤنٹ بارہ پرسنٹ کر دیں سب کے اوپر");
            Check("voice 3 dawaiyan sab discount", cm.Count == 3 &&
                cm[0].Action == VoiceAction.AddMedicine &&
                cm[0].Text.Contains("calpol") && cm[0].Dabba == 10 &&
                cm[1].Text.Contains("brufen") && cm[1].Dabba == 20 &&
                cm[2].Text.Contains("augmentin") && cm[2].Dabba == 30 &&
                cm[0].Disc1 == 12m && cm[1].Disc1 == 12m &&
                cm[2].Disc1 == 12m);
            var cm2 = VoiceParser.Parse(
                "کالپول چیرپ دارسہ بروفین چیرپ بیس آگمنٹن چیرپ تیس " +
                "اور دیسکاؤنٹ بارا پرسنٹ کر دیں سب کے اوپر");
            Check("voice whisper ghaltiyan bhi samjhe", cm2.Count == 3 &&
                cm2[0].Dabba == 10 && cm2[1].Dabba == 20 &&
                cm2[2].Dabba == 30 && cm2[0].Disc1 == 12m &&
                cm2[2].Disc1 == 12m);
            var cm3 = VoiceParser.Parse(
                "calpol syrup 10 brufen syrup 20 augmentin syrup 30 " +
                "sab par 12 percent discount print karo");
            Check("voice multi roman print sath", cm3.Count == 4 &&
                cm3[3].Action == VoiceAction.Print &&
                cm3[0].Disc1 == 12m);
            // FAISAL ki doosri asal awaaz (2026-12-17):
            // "Brufen 5, discount 12 percent aur 2 percent,
            // free mein 1, aur Calpol syrup 3 aur 5 free
            // mein, 10 percent discount, print kar do" —
            // Whisper base (nayi prompt) ki asal transcript.
            var cv = VoiceParser.Parse(
                "بروفین پانچ دسکاؤنٹ بارہ برسنٹ اور دو برسنٹ " +
                "فری میں ایک اور کالپول سیرپ تین اور پانچ فری " +
                "میں دس پرسنٹ دسکاؤنٹ اور اس کو جو پرنٹ کر دو پر");
            Check("voice brufen calpol free discount print",
                cv.Count == 3 &&
                cv[0].Action == VoiceAction.AddMedicine &&
                cv[0].Text.Contains("brufen") && cv[0].Dabba == 5 &&
                cv[0].Disc1 == 12m && cv[0].Disc2 == 2m &&
                cv[0].FreeDabba == 1 &&
                cv[1].Text.Contains("calpol") && cv[1].Dabba == 3 &&
                cv[1].FreeDabba == 5 && cv[1].Disc1 == 10m &&
                cv[2].Action == VoiceAction.Print);
            // Wohi awaaz, exact-test harness ki asal
            // transcript (2026-12-17): aakhir mein
            // "اس کوجوہ پرنٹ کرتے پر" suna gaya tha aur
            // "kojoh krte" naam ki jhooti dawai ban gayi
            // thi. Ab sirf 2 dawaiyan + print.
            var cv2 = VoiceParser.Parse(
                "بروفین پانچ دسکاؤنٹ بارہ برسنٹ اور دو برسنٹ " +
                "فری میں ایک اور کالپول سیرپ تین اور پانچ فری " +
                "میں دس پرسنٹ دسکاؤنٹ اور اس کوجوہ پرنٹ کرتے پر");
            Check("voice kojoh krte jhooti dawai nahi",
                cv2.Count == 3 &&
                cv2[0].Action == VoiceAction.AddMedicine &&
                cv2[0].Text.Contains("brufen") &&
                cv2[1].Text.Contains("calpol") &&
                cv2[2].Action == VoiceAction.Print);
            var csab = VoiceParser.Parse("discount 12 percent sab par");
            Check("voice sab par discount akela",
                csab[0].Action == VoiceAction.SetLineField &&
                csab[0].Text == "sab" && csab[0].Disc1 == 12m);
            // FAISAL typed (2026-12-17): "discount 12 our 2"
            // par "our" dawai ban gaya tha. "our"/"or" = aur,
            // aur doosra discount bina percent ke bhi Disc2.
            var cour = VoiceParser.Parse("discount 12 our 2");
            Check("voice discount 12 our 2 dawai nahi",
                cour.Count == 1 &&
                cour[0].Action == VoiceAction.SetLineField &&
                cour[0].Disc1 == 12m && cour[0].Disc2 == 2m &&
                cour[0].Dabba == null);
            var cour2 = VoiceParser.Parse("discount 12 percent aur 2");
            Check("voice discount percent aur bina percent",
                cour2.Count == 1 && cour2[0].Disc1 == 12m &&
                cour2[0].Disc2 == 2m);
            var cour3 = VoiceParser.Parse(
                "panadol 2 dabba discount 12 our 2");
            Check("voice dawai sath discount our",
                cour3.Count == 1 &&
                cour3[0].Action == VoiceAction.AddMedicine &&
                cour3[0].Text.Contains("panadol") &&
                cour3[0].Dabba == 2 && cour3[0].Disc1 == 12m &&
                cour3[0].Disc2 == 2m);
            // Context conditions (FAISAL 2026-12-17): print
            // party ki wajah se ruka, phir naam kaha gaya —
            // naam party hai, dawai nahi.
            var cpn = VoiceParser.Parse("party ka name dr hashim likhdo");
            Check("voice party ka name likhdo", cpn.Count == 1 &&
                cpn[0].Action == VoiceAction.SetParty &&
                cpn[0].Text == "dr hashim" && cpn[0].Mode == "Wholesale");
            var cpn2 = VoiceParser.Parse(
                "party ka naam dr hashim likh do print karo");
            Check("voice party naam phir print", cpn2.Count == 2 &&
                cpn2[0].Action == VoiceAction.SetParty &&
                cpn2[0].Text == "dr hashim" &&
                cpn2[1].Action == VoiceAction.Print);
            var cpn3 = VoiceParser.Parse("customer ka naam ali likh do");
            Check("voice customer naam retail", cpn3.Count == 1 &&
                cpn3[0].Action == VoiceAction.SetParty &&
                cpn3[0].Text == "ali" && cpn3[0].Mode == "");
            var cpn4 = VoiceParser.Parse("nayi party banao al madina");
            Check("voice nayi party banao", cpn4.Count == 1 &&
                cpn4[0].Action == VoiceAction.SetParty &&
                cpn4[0].CreateParty && cpn4[0].Text == "al madina");
            var cpn5 = VoiceParser.Parse("پارٹی کا نام ڈاکٹر ہاشم لکھ دو");
            Check("voice urdu party naam", cpn5.Count == 1 &&
                cpn5[0].Action == VoiceAction.SetParty &&
                cpn5[0].Text.Length > 0 &&
                !cpn5[0].Text.Contains("naam"));
            // Pending sawal ke jawab: sirf naam bhi party hai.
            var pa1 = VoiceParser.ExtractPartyAnswer("dr hashim");
            Check("voice party jawab sirf naam", pa1 != null &&
                pa1.Text == "dr hashim");
            var pa2 = VoiceParser.ExtractPartyAnswer(
                "party ka name ye dr hashim likhdo");
            Check("voice party jawab poora jumla", pa2 != null &&
                pa2.Text == "dr hashim");
            var pa3 = VoiceParser.ExtractPartyAnswer("nayi party hai al madina banao");
            Check("voice party jawab nayi party", pa3 != null &&
                pa3.CreateParty && pa3.Text == "al madina");
            Check("voice party jawab dawai hukm nahi",
                VoiceParser.ExtractPartyAnswer(
                    "panadol 2 dabba") == null);
            Check("voice party jawab print hukm nahi",
                VoiceParser.ExtractPartyAnswer("print karo") == null);
            Check("voice party jawab retail hukm nahi",
                VoiceParser.ExtractPartyAnswer("retail kar do") == null);
            Check("voice cancel pehchana",
                VoiceParser.IsCancel("rehne do") &&
                VoiceParser.IsCancel("cancel") &&
                !VoiceParser.IsCancel("dr hashim"));
            // Beech kaam mein reports (FAISAL 2026-12-17):
            // bill banate banate "poore hafte ki reports
            // dikhao" — period sath, bill mehfooz, phir wapis.
            var cr1 = VoiceParser.Parse("poore hafte ki reports dikhao");
            Check("voice hafte ki reports", cr1.Count == 1 &&
                cr1[0].Action == VoiceAction.Navigate &&
                cr1[0].Text == "Reports" && cr1[0].Mode == "week");
            var cr2 = VoiceParser.Parse("mahine ki report dikhao");
            Check("voice mahine ki report", cr2[0].Text == "Reports" &&
                cr2[0].Mode == "month");
            var cr3 = VoiceParser.Parse("aaj ki report dikhao");
            Check("voice aaj ki report", cr3[0].Text == "Reports" &&
                cr3[0].Mode == "today");
            var cr4 = VoiceParser.Parse("پورے ہفتے کی رپورٹ دکھاؤ");
            Check("voice urdu hafte report", cr4.Count == 1 &&
                cr4[0].Text == "Reports" && cr4[0].Mode == "week");
            var cr5 = VoiceParser.Parse("poore hafte ki reports");
            Check("voice reports bina dikhao", cr5[0].Text == "Reports" &&
                cr5[0].Mode == "week");
            var cr6 = VoiceParser.Parse(
                "reports dikhao phir wapis bill par jao");
            Check("voice reports phir wapis bill", cr6.Count == 2 &&
                cr6[0].Text == "Reports" &&
                cr6[1].Action == VoiceAction.Navigate &&
                cr6[1].Text == "Billing");
            var cr7 = VoiceParser.Parse(
                "panadol 2 dabba phir poore hafte ki reports dikhao");
            Check("voice dawai phir reports", cr7.Count == 2 &&
                cr7[0].Action == VoiceAction.AddMedicine &&
                cr7[1].Text == "Reports" && cr7[1].Mode == "week");
            Check("voice reports lookaway hai",
                VoiceParser.IsLookAway(cr1) &&
                VoiceParser.IsLookAway(cr6) &&
                !VoiceParser.IsLookAway(cr7));
            Check("voice party jawab reports nahi",
                VoiceParser.ExtractPartyAnswer(
                    "poore hafte ki reports dikhao") == null);
            var cr8 = VoiceParser.Parse("wapis billing par aao");
            Check("voice wapis billing", cr8[0].Action ==
                VoiceAction.Navigate && cr8[0].Text == "Billing");

            // Urdu combinations (FAISAL 2026-12-17): print
            // kar/karo/kar do/karen/isko print karo — har
            // cheez ke sath har aam shakl wohi hukm de.
            // Har combination alag test hai.
            {
                string[] printForms = {
                    "print kar", "print karo", "print kardo",
                    "print kar do", "print karen", "print karein",
                    "print karain", "print kren", "print kijiye",
                    "print kar dijiye", "print karlo",
                    "print karlen", "print kro", "print krdo",
                    "printkaro", "printkardo", "printkaren",
                    "parchi nikalo", "parchi nikaal do",
                    "bill nikalo", "raseed nikalo",
                    "chhaap do", "chhaapo", "chhapdo",
                    "پرنٹ کرو", "پرنٹ کر دو", "پرنٹ کریں",
                    "اس کو پرنٹ کرو", "پرچی نکالو", "چھاپ دو",
                    "رسید نکالو",
                };
                string[] prefixes = { "", "isko ", "is ko ",
                    "ye ", "zara ", "please ", "abhi " };
                foreach (var pre in prefixes)
                    foreach (var form in printForms)
                    {
                        var cc = VoiceParser.Parse(pre + form);
                        Check("voice combo print [" + pre + form + "]",
                            cc.Count == 1 &&
                            cc[0].Action == VoiceAction.Print,
                            cc.Count + "/" + cc[0].Action);
                    }
                string[] saveForms = {
                    "save karo", "save kar do", "save karen",
                    "save karlo", "savekaro", "mehfooz karo",
                    "mehfooz kar do", "محفوظ کرو", "bill save karo",
                };
                foreach (var form in saveForms)
                {
                    var cc = VoiceParser.Parse(form);
                    Check("voice combo save [" + form + "]",
                        cc.Count == 1 &&
                        cc[0].Action == VoiceAction.Save,
                        cc.Count + "/" + cc[0].Action);
                }
                string[] deleteForms = {
                    "ye hatao", "isko hatao", "ye hata do",
                    "ye mitao", "ye mita do", "ye delete karo",
                    "ye delete kar do", "ye khatam karo",
                    "یہ ہٹاؤ", "یہ مٹاؤ",
                };
                foreach (var form in deleteForms)
                {
                    var cc = VoiceParser.Parse(form);
                    Check("voice combo delete [" + form + "]",
                        cc.Count == 1 &&
                        cc[0].Action == VoiceAction.DeleteLine,
                        cc.Count + "/" + cc[0].Action);
                }
                string[] reportForms = {
                    "reports dikhao", "reports dikha do",
                    "reports kholo", "reports khol do",
                    "report dikhao", "poore hafte ki reports dikha do",
                    "mahine ki reports kholo",
                    "رپورٹ دکھاؤ", "رپورٹس کھولو",
                };
                foreach (var form in reportForms)
                {
                    var cc = VoiceParser.Parse(form);
                    Check("voice combo reports [" + form + "]",
                        cc.Count == 1 &&
                        cc[0].Action == VoiceAction.Navigate &&
                        cc[0].Text == "Reports",
                        cc.Count + "/" + cc[0].Action + "/" + cc[0].Text);
                }
                string[] searchForms = {
                    "panadol search karo", "panadol dhoondo",
                    "panadol talash karo", "panadol talaash karo",
                    "search panadol", "پیناڈول تلاش کرو",
                };
                foreach (var form in searchForms)
                {
                    var cc = VoiceParser.Parse(form);
                    Check("voice combo search [" + form + "]",
                        cc.Count == 1 &&
                        cc[0].Action == VoiceAction.SearchMedicine,
                        cc.Count + "/" + cc[0].Action);
                }
                string[] billForms = {
                    "naya bill banao", "bill bana do",
                    "bill banao", "wholesale bill shuru karo",
                    "retail bill shuru kar do", "naya bill shuru karo",
                    "بل بناؤ", "نیا بل بناؤ",
                };
                foreach (var form in billForms)
                {
                    var cc = VoiceParser.Parse(form);
                    Check("voice combo bill [" + form + "]",
                        cc.Count >= 1 &&
                        cc[0].Action == VoiceAction.NewBill,
                        cc.Count + "/" + cc[0].Action);
                }
                string[] modeForms = {
                    "wholesale kar do", "wholesale karo",
                    "wholesale karen", "retail kar do",
                    "retail karlo", "wholesale mode karo",
                };
                foreach (var form in modeForms)
                {
                    var cc = VoiceParser.Parse(form);
                    Check("voice combo mode [" + form + "]",
                        cc.Count == 1 &&
                        cc[0].Action == VoiceAction.SetMode,
                        cc.Count + "/" + cc[0].Action);
                }
                // Mana wala jumla hukm nahi: print/save/delete
                // kabhi na chale.
                string[] negForms = {
                    "print mat karo", "print nahi karna",
                    "print na karen", "save mat karo",
                    "ye mat hatao", "پرنٹ مت کرو",
                    "پرنٹ نہیں کرنا",
                };
                foreach (var form in negForms)
                {
                    var cc = VoiceParser.Parse(form);
                    Check("voice combo mana [" + form + "]",
                        cc[0].Action == VoiceAction.Unknown,
                        cc[0].Action.ToString());
                }
                // Dawai ke sath verb shaklen naam na bigaren.
                var cmed = VoiceParser.Parse(
                    "panadol 2 dabba laga do print karen");
                Check("voice combo dawai print karen",
                    cmed.Count == 2 &&
                    cmed[0].Action == VoiceAction.AddMedicine &&
                    cmed[0].Text == "panadol" &&
                    cmed[1].Action == VoiceAction.Print,
                    cmed.Count + "/" + cmed[0].Text);
            }

            // VAD (FAISAL log 2026-12-17): lagataar shor bolna
            // na bane, warna 30s record + 34s Whisper.
            {
                var vad = new VoiceVad();
                bool started = false;
                for (int i = 0; i < 300; i++)
                    if (vad.Feed(450) == VoiceVadAction.Start)
                        started = true;
                Check("vad lagataar shor bolna nahi", !started &&
                    !vad.Speaking, "floor " + vad.NoiseFloor);
                // Shor ke upar asal awaaz: shuru bhi ho, chup
                // honay par 2.2s mein khatam bhi.
                var vad2 = new VoiceVad();
                for (int i = 0; i < 20; i++) vad2.Feed(450);
                bool st = false;
                for (int i = 0; i < 20; i++)
                    if (vad2.Feed(2500) == VoiceVadAction.Start) st = true;
                bool fin = false; int finAt = -1;
                for (int i = 0; i < 40 && !fin; i++)
                    if (vad2.Feed(450) == VoiceVadAction.Finished)
                    { fin = true; finAt = i; }
                Check("vad shor mein awaaz shuru+khatam",
                    st && fin && finAt >= 20 && finAt <= 24,
                    st + "/" + fin + "/" + finAt);
                // Khamosh kamra, halki awaaz.
                var vad3 = new VoiceVad();
                for (int i = 0; i < 20; i++) vad3.Feed(60);
                bool st3 = false;
                for (int i = 0; i < 10; i++)
                    if (vad3.Feed(600) == VoiceVadAction.Start) st3 = true;
                Check("vad khamoshi mein halki awaaz", st3);
                // Trim: 10s khamoshi + 2s awaaz + 10s khamoshi
                // Whisper ko chhota jaye.
                var pcm = new byte[32000 * 22];
                for (int i = 32000 * 10; i < 32000 * 12; i += 2)
                { pcm[i] = 0x00; pcm[i + 1] = 0x10; }
                var trimmed = VoiceAudio.TrimAndCompress(pcm, 100);
                Check("audio trim khamoshi kati",
                    trimmed.Length <= 32000 * 4,
                    (trimmed.Length / 32000.0) + "s");
                Check("audio ctx chhota jumla",
                    VoiceAudio.AudioContextFor(2) == 512 &&
                    VoiceAudio.AudioContextFor(30) == 1500);
            }
            // Purchase / har tab-screen (FAISAL screenshot:
            // "برچیز کنو" dawai ban gaya tha).
            {
                var cpur = VoiceParser.Parse("برچیز کنو");
                Check("voice purchase bigra suna",
                    cpur[0].Action == VoiceAction.Navigate &&
                    cpur[0].Text == "Purchases", cpur[0].Action.ToString());
                var cpur2 = VoiceParser.Parse("purchase bill banao");
                Check("voice purchase bill screen",
                    cpur2[0].Action == VoiceAction.Navigate &&
                    cpur2[0].Text == "Purchases", cpur2[0].Action.ToString());
                var cp3 = VoiceParser.Parse("حول سیل بل بناؤ");
                Check("voice wholesale bigra suna",
                    cp3[0].Action == VoiceAction.NewBill &&
                    cp3[0].Mode == "Wholesale", cp3[0].Action.ToString());
                string[][] screens = {
                    new[] { "billing kholo", "Billing" },
                    new[] { "drafts kholo", "Drafts" },
                    new[] { "draft list dikhao", "Drafts" },
                    new[] { "purane bill dikhao", "Previous" },
                    new[] { "medicines stock kholo", "Medicines" },
                    new[] { "purchases kholo", "Purchases" },
                    new[] { "suppliers kholo", "Suppliers" },
                    new[] { "parties khata kholo", "Parties" },
                    new[] { "reports dikhao", "Reports" },
                    new[] { "settings kholo", "Admin" },
                    new[] { "سپلائرز کھولو", "Suppliers" },
                    new[] { "سیٹنگ کھولو", "Admin" },
                };
                foreach (var sc in screens)
                {
                    var cc = VoiceParser.Parse(sc[0]);
                    Check("voice screen [" + sc[0] + "]",
                        cc[0].Action == VoiceAction.Navigate &&
                        cc[0].Text == sc[1],
                        cc[0].Action + "/" + cc[0].Text);
                }
            }

            // Whisper crash code saada alfaaz mein (log/panel).
            Check("whisper exit dll missing",
                WhisperExit.Describe(unchecked((int)0xC0000135))
                    .Contains("DLL"));
            Check("whisper exit purana cpu",
                WhisperExit.Describe(unchecked((int)0xC000001D))
                    .Contains("processor"));
            Check("whisper exit crash",
                WhisperExit.Describe(unchecked((int)0xC0000005))
                    .Contains("crash"));
            Check("whisper exit aam code",
                WhisperExit.Describe(2).Contains("2"));
        }

        Console.WriteLine("== " + passed + " passed, " + failed + " failed ==");
        return failed == 0 ? 0 : 1;
    }
}
