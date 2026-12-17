using System;
using System.Collections.Generic;

namespace Pharmacy.Core
{
    public static class Money
    {
        public static decimal Round(decimal v) { return Math.Round(v, 2, MidpointRounding.AwayFromZero); }
        public static long ToPaisa(decimal rupees) { return (long)Math.Round(rupees * 100m, 0, MidpointRounding.AwayFromZero); }
        public static decimal FromPaisa(long paisa) { return paisa / 100m; }
        public static string Fmt(decimal rupees) { return "Rs " + Round(rupees).ToString("#,##0.00"); }
        public static bool TryParse(string s, out decimal value)
        {
            value = 0m;
            if (string.IsNullOrWhiteSpace(s)) return false;
            s = s.Trim().Replace(",", "").Replace("Rs", "").Replace("rs", "").Trim();
            return decimal.TryParse(s, System.Globalization.NumberStyles.Any,
                System.Globalization.CultureInfo.InvariantCulture, out value);
        }
    }

    public enum BillType { WalkIn = 0, Wholesale = 1 }
    public enum Role { User = 0, Admin = 1 }

    public class Medicine
    {
        public long Id; public string Code; public string Name; public string Generic;
        public string GenericCode; public string Company; public string CompanyCode;
        public string Pack; public int UnitsPerPack = 1;
        public decimal RetailRate; public decimal WholesaleRate; public decimal CostRate;
        public string Barcode; public int LowStockThreshold = 10;
        public decimal SalesTaxPerUnit; public string ItemGroup;
        // Per-medicine default Discount % (do walay) + GST %
        // (FAISAL 23:19): medicine edit mein set hon, billing/
        // purchase ki nayi line par khud aa jayen, wahan badal
        // sakte hain. Khaali/0 = koi default nahi.
        public decimal DiscountPct; public decimal DiscountPct2;
        public decimal GstPct;
        // Lock for Sale (SeaSoft): ye dawai bill par nahi bikegi
        // jab tak Admin unlock na kare. Purchase/stock chalega.
        public bool LockForSale;
        public int StockUnits; // filled by queries
        public bool HasBatch; // koi stock record hai ya nahi (filled by queries)
        public DateTime? NearestExpiry;
        public override string ToString() { return Name; }
    }


    // TP (FAISAL): Retail rate, TP rate/loose aur TP% discount.
    // Misal: Retail Rs 330, TP Rs 280/loose, TP 15.2% — TP% retail
    // se TP tak ka discount hai. TP rate wholesale rate hai
    // (na ho to cost rate), dono pack rate hain, /loose ke liye
    // units-per-pack se taqseem.
    public static class Tp
    {
        public static decimal RetailPerLoose(Medicine m)
        {
            if (m == null) return 0m;
            return m.RetailRate / Math.Max(1, m.UnitsPerPack);
        }
        public static decimal TpPackRate(Medicine m)
        {
            if (m == null) return 0m;
            return m.WholesaleRate > 0 ? m.WholesaleRate : m.CostRate;
        }
        public static decimal TpPerLoose(Medicine m)
        {
            if (m == null) return 0m;
            return TpPackRate(m) / Math.Max(1, m.UnitsPerPack);
        }
        public static decimal TpPct(Medicine m)
        {
            if (m == null || m.RetailRate <= 0) return 0m;
            decimal pct = (m.RetailRate - TpPackRate(m)) / m.RetailRate * 100m;
            return Math.Round(pct, 1, MidpointRounding.AwayFromZero);
        }
        // Medicine edit (FAISAL): retail badalte hi TP khud bane —
        // retail par itna % discount, default 15% (400 -> 340).
        // % khaana label ke sath hai, badal sakte hain.
        public const decimal DefaultTpPct = 15m;
        public static decimal FromRetail(decimal retailPack, decimal pct)
        {
            if (retailPack <= 0) return 0m;
            decimal p = Math.Max(0m, Math.Min(100m, pct));
            return Money.Round(retailPack * (1m - p / 100m));
        }
        // Values se (medicine edit mein live): retail/tp pack rates.
        public static decimal TpPct(decimal retailPack, decimal tpPack)
        {
            if (retailPack <= 0) return 0m;
            return Math.Round((retailPack - tpPack) / retailPack * 100m, 1,
                MidpointRounding.AwayFromZero);
        }
    }

    // Do discount (FAISAL): 15% aur 2% sath — pehle 15% lagta hai,
    // phir bachi raqam par 2% (1000 -> 850 -> 833, kul 167).
    public static class Discounts
    {
        public static decimal Clamp(decimal p) { return Math.Max(0m, Math.Min(100m, p)); }
        public static decimal Amount(decimal gross, decimal p1, decimal p2)
        {
            decimal after1 = Money.Round(gross * (1m - Clamp(p1) / 100m));
            decimal after2 = Money.Round(after1 * (1m - Clamp(p2) / 100m));
            return gross - after2;
        }
        // Discount ke baad asal rate: TP 280.5 par 55+2% =
        // 280.5 -> 126.225 -> 123.70 (FAISAL ki misal). Whole
        // discount bhi ho to wo bhi isi tartib se aakhir mein.
        public static decimal Net(decimal gross, decimal p1, decimal p2,
            decimal wholePct = 0m)
        {
            decimal net = gross * (1m - Clamp(p1) / 100m)
                              * (1m - Clamp(p2) / 100m)
                              * (1m - Clamp(wholePct) / 100m);
            return Math.Round(net, 2, MidpointRounding.AwayFromZero);
        }
        // Parchi/list par: "15+2%" dono hon to, warna "15%".
        public static string Text(decimal p1, decimal p2)
        {
            if (p1 > 0 && p2 > 0)
                return p1.ToString("0.##") + "+" + p2.ToString("0.##") + "%";
            if (p1 > 0) return p1.ToString("0.##") + "%";
            if (p2 > 0) return p2.ToString("0.##") + "%";
            return "";
        }
    }

    public class BillLine
    {
        public long MedicineId; public string Name; public string Pack;
        // SeaSoft parity (FAISAL): har row mein QTY-P (pack/dabba) aur
        // QTY-L (loose/unit) dono — ek hi row mein 2 pack + 5 loose bhi
        // ho sakta hai. Rate hamesha PACK rate hai (wholesale trade ya
        // retail, mode ke hisaab se); loose ki qeemat pack rate ke
        // tanasub se: loose x (pack rate / units-per-pack).
        // Misal SeaSoft: Basoquin QTY-L 70, pack 600, rate 2727, disc 12%
        //   -> 70/600 x 2727 = 318.15, -12% = 279.97.
        public int PackQty;           // QTY-P: pure pack/dabbe
        public int LooseQty;          // QTY-L: khule units
        // SeaSoft "Free" column (FAISAL): bonus pack muft diye jate hain —
        // amount 0, lekin stock se kat-te hain aur cost profit mein jati
        // hai. Bill par "+1 free" likha ata hai.
        public int FreeQty; public int FreeLooseQty;           // muft pack/dabbe
        public int UnitsPerPack = 1;
        public decimal Rate;          // pack rate (per dabba)
        public decimal DiscountPct;   // per-item discount 1 (FAISAL: do fields)
        public decimal DiscountPct2;  // per-item discount 2, pehle ke baad lagta hai
        // GST per item (FAISAL): FREE ki tarah har row mein apna
        // GST % khaana — jiska likhna hai likho, jiska nahi khaali.
        public decimal GstPct;
        public decimal SalesTaxPerUnit;
        public decimal CostPerUnit;   // cost per single unit, for profit

        // Purana Qty/IsBox sirf compatibility shim hai (purchases/tests):
        // Qty likhne se loose, IsBox=true ke sath pack ban jata hai.
        private bool _legacyBox;
        public int Qty
        {
            get { return PackQty > 0 ? PackQty : LooseQty; }
            set { if (_legacyBox) PackQty = value; else LooseQty = value; }
        }
        public bool IsBox
        {
            get { return PackQty > 0 && LooseQty == 0; }
            set
            {
                _legacyBox = value;
                if (value && PackQty == 0 && LooseQty > 0) { PackQty = LooseQty; LooseQty = 0; }
                if (!value && LooseQty == 0 && PackQty > 0) { LooseQty = PackQty; PackQty = 0; }
            }
        }

        public int UnitsSold { get { return PackQty * Math.Max(1, UnitsPerPack) + LooseQty; } }
        // Stock se kul kitne units nikle — paid + free pack. Stock
        // deduction, return aur profit cost isi par hai; amount/sales
        // tax sirf paid (UnitsSold) par rehta hai.
        public int UnitsOut
        {
            get { return checked(UnitsSold + FreeQty * Math.Max(1, UnitsPerPack) + FreeLooseQty); }
        }
        public decimal UnitRate
        {
            get { return Math.Max(1, UnitsPerPack) <= 1 ? Rate : Rate / Math.Max(1, UnitsPerPack); }
        }
        public decimal Gross
        {
            get { return Money.Round(PackQty * Rate + LooseQty * UnitRate); }
        }
        // Discount hamesha 0-100 ke andar — 100 se zyada likhne par
        // amount negative na ho jaye (save par validation bhi hai).
        public decimal DiscountAmount
        {
            get
            {
                return Discounts.Amount(Gross, DiscountPct, DiscountPct2);
            }
        }
        public decimal SalesTax { get { return Money.Round(UnitsSold * SalesTaxPerUnit); } }
        // Is item ka GST: item discount ke baad wali rakam par
        // (bill discount ho to Calculator usi tanasub se kam karta hai).
        public decimal GstAmount { get { return Gst.Amount(Gross - DiscountAmount, GstPct); } }
        public decimal Amount { get { return Gross - DiscountAmount + SalesTax; } }
        public string DiscountText { get { return Discounts.Text(DiscountPct, DiscountPct2); } }
        // "2 pack + 5 loose" / "70 loose" / "2 pack" — print aur lists ke
        // liye. Free pack ho to aakhir mein "+1 free" jud jata hai.
        public string QtyText
        {
            get
            {
                string s;
                if (PackQty > 0 && LooseQty > 0) s = PackQty + " pack + " + LooseQty + " loose";
                else if (PackQty > 0) s = PackQty + " pack";
                else if (LooseQty > 0) s = LooseQty + " loose";
                else s = "";
                if (FreeQty > 0)
                    s = (s.Length > 0 ? s + " " : "") + "+" + FreeQty + " free";
                if (FreeLooseQty > 0) s += " +" + FreeLooseQty + " loose free";
                return s.Length > 0 ? s : "0 loose";
            }
        }
        public string UnitLabel { get { return QtyText; } }
        // Parchi par Qty sirf plain paid units hota hai (FAISAL ki
        // reference parchi jesa: 1, 5, 21, 100) — pack/loose/free
        // ke nishan nahi. Free qty amount mein shamil nahi, is liye
        // parchi Qty mein bhi nahi; Rate per-unit hota hai taake
        // Qty x Rate - Disc = Amount saaf parha jaye.
        public int PrintQty { get { return UnitsSold; } }
        // Parchi Qty khaana: paid + free ek sath (FAISAL:
        // "quantity me quantity+free ho, jese 10+1"). Free na ho
        // to sirf plain number. Amount sirf paid par hai.
        public string PrintQtyText
        {
            get
            {
                if (FreeLooseQty > 0) return PrintQty + "+" + (UnitsOut - UnitsSold);
                return FreeQty > 0
                    ? PrintQty + "+" + FreeQty
                    : PrintQty.ToString();
            }
        }
        public decimal PrintRate { get { return UnitRate; } }
        // Thermal Description: naam + pack. FREE ab Qty khaane
        // mein "10+1" ban kar dikhta hai (FAISAL), naam ke sath
        // dobara nahi likhte.
        public string PrintDescription
        {
            get
            {
                return (Name ?? "")
                    + (string.IsNullOrEmpty(Pack) ? "" : " " + Pack)
                    + (GstPct > 0 ? "  GST " + Gst.Text(GstPct) : "");
            }
        }
    }

    public class BillTotals
    {
        public decimal Gross; public decimal ItemDiscount; public decimal SalesTax;
        public decimal Subtotal; public decimal BillDiscount; public decimal Total;
        // GST (FAISAL): bill par GST % khaana — discount ke baad
        // wali rakam par lagta hai, total mein judta hai, profit
        // mein nahi (tax sarkar ka hai, dukaan ki kamai nahi).
        public decimal GstPct; public decimal Gst;
        public decimal Cash; public decimal Change; public decimal Profit;
    }

    // GST % ki hifazat: 0-100 ke andar hi.
    public static class Gst
    {
        public static decimal Clamp(decimal pct)
        { return Math.Max(0m, Math.Min(100m, pct)); }
        public static decimal Amount(decimal taxable, decimal pct)
        { return Money.Round(Math.Max(0m, taxable) * Clamp(pct) / 100m); }
        public static string Text(decimal pct)
        {
            return pct > 0
                ? pct.ToString("0.##",
                    System.Globalization.CultureInfo.InvariantCulture) + "%"
                : "";
        }
        public static string Label(decimal pct)
        {
            return pct > 0
                ? "GST " + pct.ToString("0.##",
                    System.Globalization.CultureInfo.InvariantCulture) + "%"
                : "GST";
        }
    }

    public static class Calculator
    {
        // discountMode: bill discount given as % (discountPct) OR fixed amount (discountAmount>0 wins if useAmount)
        public static BillTotals Compute(IList<BillLine> lines, decimal billDiscountPct, decimal billDiscountAmount, bool useAmount, decimal cash)
        {
            return Compute(lines, billDiscountPct, billDiscountAmount, useAmount, cash, 0m);
        }
        public static BillTotals Compute(IList<BillLine> lines, decimal billDiscountPct, decimal billDiscountAmount, bool useAmount, decimal cash, decimal gstPct)
        {
            var t = new BillTotals();
            foreach (var l in lines)
            {
                t.Gross += l.Gross; t.ItemDiscount += l.DiscountAmount; t.SalesTax += l.SalesTax;
                // Cost paid + free dono units ki — free pack bhi khareeda hua hai.
                t.Profit += (l.Gross - l.DiscountAmount) - Money.Round(l.UnitsOut * l.CostPerUnit);
            }
            t.Subtotal = t.Gross - t.ItemDiscount + t.SalesTax;
            if (useAmount) t.BillDiscount = Money.Round(Math.Max(0m, Math.Min(billDiscountAmount, t.Subtotal)));
            else
            {
                decimal pct = Math.Max(0m, Math.Min(100m, billDiscountPct));
                t.BillDiscount = Money.Round(t.Subtotal * pct / 100m);
            }
            // GST per item (FAISAL): har item ka apna GST % usi
            // item ki discount ke baad wali rakam par; bill
            // discount bhi usi tanasub se GST ki rakam kam karta
            // hai. Per-unit sales tax par GST nahi (tax par tax
            // nahi). gstPct purana bill-level hai — sirf un items
            // par lagta hai jinka apna GST khaali ho (purane bill
            // modify par total waisa hi rahe).
            decimal legacyGst = Gst.Clamp(gstPct);
            decimal gstFactor = t.Subtotal > 0
                ? Math.Max(0m, (t.Subtotal - t.BillDiscount) / t.Subtotal) : 1m;
            decimal uniformGst = -1m; bool mixedGst = false;
            foreach (var l in lines)
            {
                decimal lineGstPct = l.GstPct > 0 ? Gst.Clamp(l.GstPct) : legacyGst;
                if (lineGstPct <= 0) continue;
                t.Gst += Gst.Amount((l.Gross - l.DiscountAmount) * gstFactor, lineGstPct);
                if (uniformGst < 0) uniformGst = lineGstPct;
                else if (uniformGst != lineGstPct) mixedGst = true;
            }
            t.Gst = Money.Round(t.Gst);
            // Sab taxed items ka ek hi rate ho to label mein % aye,
            // alag alag hon to sirf "GST" (parchi par har item ke
            // naam ke sath uska % likha hota hai).
            t.GstPct = (!mixedGst && uniformGst > 0) ? uniformGst : 0m;
            t.Total = t.Subtotal - t.BillDiscount + t.Gst;
            t.Cash = cash; t.Change = Money.Round(cash - t.Total);
            t.Profit = Money.Round(t.Profit - t.BillDiscount);
            return t;
        }
        // Billing Balance (FAISAL/SeaSoft): party ka purana
        // balance bill bante waqt nahi badalta — is bill ka asar
        // save honay par ata hai, agle bill par updated Balance
        // dikhta hai. Modify mein is bill ka purana baqi pehle
        // se khate mein hai, is liye purana Balance nikalne ke
        // liye wo minus hota hai (dohra hisaab na ho).
        public static decimal PreviousBalance(decimal currentBalance,
            decimal editingBillDue, bool editingSameParty)
        {
            return Money.Round(currentBalance -
                (editingSameParty ? editingBillDue : 0m));
        }
        // Total Balance preview: purana Balance + is bill ka
        // baqi (Total - Paid). Zyada paid ho to balance kam.
        public static decimal TotalBalance(decimal previousBalance,
            decimal billTotal, decimal paid)
        {
            return Money.Round(previousBalance + billTotal - paid);
        }
        // Bill mein wahi dawai dobara na aye (FAISAL): pehle se
        // mojood dawai ka row number (0 se), na ho to -1.
        // Billing screen isi par duplicate add rokta hai —
        // qty khud nahi barhti, Enter se usi row par jate hain.
        public static int IndexOfMedicine(IList<BillLine> lines, long medicineId)
        {
            if (lines == null) return -1;
            for (int i = 0; i < lines.Count; i++)
                if (lines[i] != null && lines[i].MedicineId == medicineId)
                    return i;
            return -1;
        }
        public static decimal PerUnitRate(decimal packRate, int unitsPerPack)
        {
            if (unitsPerPack <= 1) return Money.Round(packRate);
            return Math.Round(packRate / unitsPerPack, 4, MidpointRounding.AwayFromZero);
        }
    }

    public class UserAccount { public long Id; public string Name; public Role Role; public bool HasPassword; }
    public class Supplier { public long Id; public string Name; public string Phone; public decimal TotalPurchased; public decimal TotalPaid; public decimal Balance { get { return TotalPurchased - TotalPaid; } } }
    public class Party { public long Id; public string Name; public string Phone; public decimal Balance; }
    public class PartyLedgerEntry
    {
        public long Id; public DateTime? Date; public string Kind; public string Ref;
        public decimal Amount; public string Note; public decimal RunningBalance;
    }
    public class BatchInfo { public long Id; public long MedicineId; public string MedicineName; public string BatchNo; public DateTime? Expiry; public int QtyUnits; public decimal CostRate; }
    public class BillRecord
    {
        public long Id; public long BillNo; public DateTime Date; public BillType Type;
        public string CustomerName; public long? PartyId; public string PartyName; public string UserName;
        public decimal Gross; public decimal Discount; public decimal SalesTax; public decimal Total;
        // GST (FAISAL): bill par laga GST % aur us ki rakam.
        // SalesTax sirf per-unit wala hai, GST alag hai.
        public decimal GstPct; public decimal GstAmount;
        public decimal DiscountPct; // bill-level discount % (parchi par dikhane ke liye)
        // Bill discount Rs mein diya tha ya % mein — modify par
        // waisa hi wapis khule, warna % mein badalne se total
        // chand paisay idhar-udhar ho jata tha.
        public bool DiscountUseAmount;
        public decimal BillDiscountAmount;
        public decimal Cash; public decimal Paid; public string Status;
        public List<BillLine> Lines = new List<BillLine>();
        // Print ke liye discount ke hisse: Discount kul hai
        // (item + bill); parchi par dono alag dikhane ke liye.
        public decimal ItemDiscountTotal
        {
            get { decimal s = 0m; foreach (var l in Lines) s += l.DiscountAmount; return s; }
        }
        public decimal BillDiscountPart
        {
            get { decimal p; PrintLayout.DiscountSplit(Discount, ItemDiscountTotal, out p); return p; }
        }
    }
    public class DraftRecord
    {
        public long Id; public DateTime Updated; public BillType Type; public string CustomerName;
        public long? PartyId; public decimal DiscountPct; public List<BillLine> Lines = new List<BillLine>();
        public bool DiscountUseAmount; public decimal DiscountAmount;
        public decimal GstPct;
        // FAISAL: draft mein haath se likha invoice number/date
        // bhi save ho — draft khule to wahi number/date aye.
        // Null = default (agla number / aaj ki date).
        public long? InvoiceNo; public DateTime? BillDate;
        public decimal Total;
    }
    public class ReportRow { public string Label; public int Bills; public decimal Sales; public decimal Profit; }

    // ---- Downloadable report (PDF / Excel / CSV / WhatsApp) ----
    public class ReportDayRow
    {
        public DateTime Date; public int Bills; public decimal Sales; public decimal Profit;
        public decimal Discount; public decimal SalesTax; public decimal Gst;
        public int Returns; public decimal ReturnsAmount;
        public string Label { get { return Date.ToString("dd MMM yyyy (ddd)", System.Globalization.CultureInfo.InvariantCulture); } }
    }
    public class ReportBillRow
    {
        public long BillNo; public DateTime Date; public BillType Type; public string Customer;
        public decimal Total; public decimal Discount; public decimal SalesTax;
        public decimal Gst; public string Status;
    }
    public class ReportTopMedicine { public string Name; public int Units; public decimal Amount; }
    public class ReportPartyBalance { public string Name; public string Phone; public decimal Balance; }
    public class ReportData
    {
        public string PharmacyName = ""; public string PharmacyAddress = ""; public string PharmacyPhone = "";
        public string Title = "Sales Report"; public string PeriodLabel = "";
        public DateTime From; public DateTime To; public DateTime Generated = DateTime.Now;
        public bool IncludeProfit = true;
        public int Bills; public decimal Sales; public decimal Gross; public decimal Profit;
        public decimal Discount; public decimal SalesTax; public decimal Gst;
        public decimal PurchaseGst; // purchase par diya GST (input)
        // Cash book (SeaSoft Accounts): Cash In / Cash Out /
        // Expense — Net Profit = sale profit + Cash In
        // - Cash Out - Expense.
        public decimal CashIn; public decimal CashOut; public decimal Expense;
        public decimal NetProfit { get { return Money.Round(Profit + CashIn - CashOut - Expense); } }
        public int ReturnsCount; public decimal ReturnsAmount;
        public int WalkInBills; public decimal WalkInSales;
        public int WholesaleBills; public decimal WholesaleSales;
        public decimal TotalUdhaar;
        public List<ReportDayRow> Days = new List<ReportDayRow>();
        public List<ReportBillRow> BillList = new List<ReportBillRow>(); // daily report only
        public List<ReportTopMedicine> TopMedicines = new List<ReportTopMedicine>();
        public List<ReportPartyBalance> PartyBalances = new List<ReportPartyBalance>();
        public bool IsDaily { get { return From.Date == To.Date; } }
        public string FileBaseName
        {
            get
            {
                return IsDaily
                    ? "MOOSApro-Report-" + From.ToString("yyyy-MM-dd")
                    : "MOOSApro-Report-" + From.ToString("yyyy-MM-dd") + "_to_" + To.ToString("yyyy-MM-dd");
            }
        }
    }
    public class RateHistoryRow
    {
        public DateTime Date; public long BillNo;
        public int PackQty; public int LooseQty; public int FreeQty; public int FreeLooseQty;
        public int Qty { get { return PackQty > 0 ? PackQty : LooseQty; } }
        public bool IsBox { get { return PackQty > 0 && LooseQty == 0; } }
        public string QtyText
        {
            get
            {
                string s;
                if (PackQty > 0 && LooseQty > 0) s = PackQty + " pack + " + LooseQty + " loose";
                else if (PackQty > 0) s = PackQty + " pack";
                else if (LooseQty > 0) s = LooseQty + " loose";
                else s = "";
                if (FreeQty > 0)
                    s = (s.Length > 0 ? s + " " : "") + "+" + FreeQty + " free";
                if (FreeLooseQty > 0) s += " +" + FreeLooseQty + " loose free";
                return s.Length > 0 ? s : "0 loose";
            }
        }
        public decimal Rate; public decimal DiscountPct; public decimal DiscountPct2;
        // F9 (FAISAL): sab wholesalers ko di hui rates ki
        // poori detail — kis ko, kab, kitne ki, discount
        // kitna tha (walk-in shamil nahi).
        public string PartyName; public string CustomerName;
        public BillType Type; public string UserName; public string Status;
        public decimal GstPct; public decimal Amount;
        public decimal BillDiscountPct; public int UnitsPerPack = 1;
        public string WhoText
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(PartyName)) return PartyName;
                if (!string.IsNullOrWhiteSpace(CustomerName) &&
                    !string.Equals(CustomerName.Trim(), "Walk-in",
                        StringComparison.OrdinalIgnoreCase))
                    return CustomerName;
                return "Retail";
            }
        }
        // Discount ke baad asal pack rate jo para.
        public decimal NetRate
        {
            get
            {
                decimal net = Rate
                    * (1m - Math.Max(0m, Math.Min(100m, DiscountPct)) / 100m)
                    * (1m - Math.Max(0m, Math.Min(100m, DiscountPct2)) / 100m);
                return Math.Round(net, 2);
            }
        }
    }

    // F8: selected dawai ki purchase rate history — har purchase
    // jab client ne ye dawai khareedi, latest sab se oopar.
    public class PurchaseRateHistoryRow
    {
        public DateTime Date; public long PurchaseId;
        public string SupplierName;
        public int Qty; public bool IsBox; public int FreeQty; public int FreeLooseQty;
        public int ExtraLoose;
        public string PaidText { get { return Qty + (IsBox ? " dabba" : " loose") + (ExtraLoose > 0 ? " + " + ExtraLoose + " loose" : ""); } }
        public string BonusText { get { return (FreeQty > 0 ? FreeQty + (IsBox ? " dabba" : " loose") : "") +
            (FreeLooseQty > 0 ? (FreeQty > 0 ? " + " : "") + FreeLooseQty + " loose" : ""); } }
        public int UnitsPerPack = 1;
        public decimal CostRate;        // per dabba (IsBox) ya per loose
        public decimal DiscountPct;     // per-item discount 1 %
        public decimal DiscountPct2;    // per-item discount 2 %
        public decimal WholeDiscountPct; // poori purchase ka discount %
        public decimal GstPct;          // is item ka GST %
        public decimal Amount;
        // F8 TP display (FAISAL): medicine ke mojooda Retail/TP.
        public decimal RetailRate;      // pack rate
        public decimal TpRate;          // pack rate (wholesale/cost)
        public decimal RetailPerLoose
        { get { return RetailRate / Math.Max(1, UnitsPerPack); } }
        public decimal TpPerLoose
        {
            get
            {
                // Is purchase ka TP rate/loose (dabba ho to taqseem).
                return CostRate / (IsBox ? Math.Max(1, UnitsPerPack) : 1);
            }
        }
        public decimal MasterTpPerLoose
        { get { return TpRate / Math.Max(1, UnitsPerPack); } }
        public decimal MasterTpPct { get { return Tp.TpPct(RetailRate, TpRate); } }
        // Asal TP hisaab (FAISAL): is purchase ka TP rate
        // CostRate hai (280.5), us par Discount 55+2% lag kar
        // Net 123.7/item para. Master wholesale (157.5) aur
        // us se bana TP 50% yahan nahi dikhana — wo is
        // purchase ka rate nahi hai.
        public decimal NetTpRate
        { get { return Discounts.Net(CostRate, DiscountPct, DiscountPct2, WholeDiscountPct); } }
        public decimal NetTpPerLoose
        { get { return NetTpRate / (IsBox ? Math.Max(1, UnitsPerPack) : 1); } }
        public string QtyText
        {
            get
            {
                if (ExtraLoose > 0 || FreeLooseQty > 0) return PaidText + (BonusText == "" ? "" : " + " + BonusText + " free");
                string s = Qty + (IsBox ? " dabba" : " loose");
                if (FreeQty > 0) s += " +" + FreeQty + " free";
                return s;
            }
        }
        public string RateUnitText { get { return IsBox ? "/dabba" : "/loose"; } }
    }
    public class ImportResult { public int NewCount; public int UpdatedCount; public int SkippedCount; public int DuplicateCount; public List<string> Problems = new List<string>(); }

    // ---- Purchase (supplier se khareed) ----
    // FAISAL: purchase mein bhi FREE (bonus) khaana aur discount —
    // har item par bhi, poori purchase par bhi. Qty dabba ya loose
    // (IsBox), FreeQty bhi usi unit mein (dabba tick hai to free
    // dabbe, warna free loose). CostRate usi unit ki qeemat hai.
    // Free maal stock mein aata hai, amount mein nahi.
    public class PurchaseLine
    {
        public long MedicineId; public string Name; public string Pack;
        // Product ID (FAISAL invoice): dawai ka code, purchase par
        // snapshot — baad mein code badle to purani purchase waisi rahe.
        public string ProductCode;
        public int Qty; public bool IsBox; public int FreeQty; public int FreeLooseQty;
        public int ExtraLoose;
        public string PaidText { get { return Qty + (IsBox ? " dabba" : " loose") + (ExtraLoose > 0 ? " + " + ExtraLoose + " loose" : ""); } }
        public string BonusText { get { return (FreeQty > 0 ? FreeQty + (IsBox ? " dabba" : " loose") : "") +
            (FreeLooseQty > 0 ? (FreeQty > 0 ? " + " : "") + FreeLooseQty + " loose" : ""); } }
        public int UnitsPerPack = 1;
        public decimal CostRate;      // per dabba (IsBox) ya per loose
        public decimal DiscountPct;   // per-item discount 1 %
        public decimal DiscountPct2;  // per-item discount 2 %
        // GST per item (FAISAL): har row mein apna GST % khaana,
        // jiska likhna hai likho jiska nahi khaali.
        public decimal GstPct;
        public string BatchNo; public DateTime? Expiry;
        public long BatchId;          // stock batch jo is line se bana
        public int ShortOffset;       // kitna stock SHORT kami mein offset hua

        public int PaidUnits { get { return checked(Qty * (IsBox ? Math.Max(1, UnitsPerPack) : 1) + ExtraLoose); } }
        public int FreeUnits { get { return checked(FreeQty * (IsBox ? Math.Max(1, UnitsPerPack) : 1) + FreeLooseQty); } }
        public int TotalUnits { get { return checked(PaidUnits + FreeUnits); } }
        public decimal Gross { get { return Money.Round(Qty * CostRate + ExtraLoose * CostRate / (IsBox ? Math.Max(1, UnitsPerPack) : 1)); } }
        public decimal DiscountAmount
        {
            get
            {
                return Discounts.Amount(Gross, DiscountPct, DiscountPct2);
            }
        }
        public decimal Amount { get { return Gross - DiscountAmount; } }
        // Is item ka GST discount ke baad wali rakam par (poori
        // purchase discount Calculator mein tanasub se kam hota hai).
        public decimal GstAmount { get { return Gst.Amount(Amount, GstPct); } }
        // Invoice VALUE (FAISAL): discount ke baad + GST.
        // Advance tax nahi lagta.
        public decimal Value { get { return Amount + GstAmount; } }
        public string DiscountText { get { return Discounts.Text(DiscountPct, DiscountPct2); } }
        // Ek unit ki asal cost: discount ke baad, free maal samait
        // (bonus se cost halki ho jati hai — profit sahi rehta hai).
        public decimal EffectiveCostPerUnit
        {
            get { return TotalUnits > 0 ? Amount / TotalUnits : 0m; }
        }
        public string QtyText
        {
            get
            {
                if (ExtraLoose > 0 || FreeLooseQty > 0) return PaidText + (BonusText == "" ? "" : " + " + BonusText + " free");
                string s = Qty + (IsBox ? " dabba" : " loose");
                if (FreeQty > 0) s += " +" + FreeQty + " free";
                return s;
            }
        }
    }

    public class PurchaseRecord
    {
        public long Id; public long SupplierId; public string SupplierName;
        public DateTime Date;
        // Doc No / Doc Date (SeaSoft): supplier invoice ka
        // number aur us ki date — purchase date se alag.
        public string DocNo; public DateTime? DocDate;
        public decimal Gross; public decimal Discount; public decimal DiscountPct;
        // GST (FAISAL): purchase par GST % khaana — discount ke
        // baad wali rakam par, supplier total mein judta hai.
        // Batch cost mein shamil nahi (input tax hai).
        public decimal GstPct; public decimal GstAmount;
        public decimal Total; public decimal Paid;
        public decimal Baqi { get { return Total - Paid; } }
        public List<PurchaseLine> Lines = new List<PurchaseLine>();
    }

    // Hold Invoice (SeaSoft purchase): adhoori purchase hold
    // par rakh do — stock/khata nahi badalta, baad mein khol
    // kar mukammal karke Save kar do.
    public class PurchaseHoldRecord
    {
        public long Id; public DateTime Updated;
        public long SupplierId; public string SupplierName;
        public string DocNo; public DateTime? DocDate;
        public decimal DiscountPct; public decimal Paid; public decimal Total;
        public List<PurchaseLine> Lines = new List<PurchaseLine>();
    }

    // Cash book entry (SeaSoft Accounts): CashIn = doosri
    // aamdani, CashOut = cash payment, Expense = kharcha.
    public class CashEntry
    {
        public long Id; public DateTime Date; public string Kind;
        public decimal Amount; public string Note; public string UserName;
        public string KindText
        {
            get
            {
                if (Kind == "CashIn") return "Cash In";
                if (Kind == "CashOut") return "Cash Out";
                if (Kind == "Expense") return "Expense";
                return Kind ?? "";
            }
        }
    }

    // Purchase totals: item discount har line mein, phir poori
    // purchase par discount %, phir GST % discount ke baad wali
    // rakam par (FAISAL: GST khaana purchase par bhi).
    public class PurchaseTotalsResult
    {
        public decimal Gross; public decimal ItemDiscount;
        public decimal WholeDiscount; public decimal Discount;
        public decimal Taxable; public decimal GstPct; public decimal Gst;
        public decimal Total;
    }
    public static class PurchaseCalculator
    {
        public static PurchaseTotalsResult Compute(IList<PurchaseLine> lines,
            decimal wholeDiscountPct, decimal gstPct)
        {
            var r = new PurchaseTotalsResult();
            foreach (var l in lines)
            { r.Gross += l.Gross; r.ItemDiscount += l.DiscountAmount; }
            decimal subtotal = r.Gross - r.ItemDiscount;
            decimal pct = Math.Max(0m, Math.Min(100m, wholeDiscountPct));
            r.WholeDiscount = Money.Round(subtotal * pct / 100m);
            r.Discount = r.ItemDiscount + r.WholeDiscount;
            r.Taxable = subtotal - r.WholeDiscount;
            // GST per item (FAISAL): har item ka apna GST %;
            // poori purchase discount tanasub se kam karta hai.
            // gstPct purana purchase-level hai — sirf khaali GST
            // wale items par (purani purchase modify total waisa).
            decimal legacyGst = Gst.Clamp(gstPct);
            decimal gstFactor = subtotal > 0
                ? Math.Max(0m, r.Taxable / subtotal) : 1m;
            decimal uniformGst = -1m; bool mixedGst = false;
            foreach (var l in lines)
            {
                decimal lineGstPct = l.GstPct > 0 ? Gst.Clamp(l.GstPct) : legacyGst;
                if (lineGstPct <= 0) continue;
                r.Gst += Gst.Amount(l.Amount * gstFactor, lineGstPct);
                if (uniformGst < 0) uniformGst = lineGstPct;
                else if (uniformGst != lineGstPct) mixedGst = true;
            }
            r.Gst = Money.Round(r.Gst);
            r.GstPct = (!mixedGst && uniformGst > 0) ? uniformGst : 0m;
            r.Total = r.Taxable + r.Gst;
            return r;
        }
    }

    // Stock movement: kitna maal aya, kahan gaya (FAISAL: sab detail).
    public class StockMovement
    {
        public long Id; public long MedicineId; public DateTime Date;
        public string Kind;   // Opening / Purchase / Sale / Return / Bill Modify / Purchase Modify / Stock Add
        public string Ref;    // Bill # / Purchase # / supplier / party
        public int QtyIn; public int QtyOut; public int Balance;
        public string Note;
    }

    // Bill save se pehle stock kam parne wali dawai (warning ke liye).
    public class StockShortage
    {
        public long MedicineId; public string Name;
        public int StockUnits; public int WantedUnits;
    }
}
