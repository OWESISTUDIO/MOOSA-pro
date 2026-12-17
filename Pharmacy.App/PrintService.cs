using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Printing;
using Pharmacy.Core;

namespace Pharmacy.App
{
    // Thermal 80mm + A4 invoice as FlowDocuments.
    // Preview saaf window hai: upar title + Thermal/A4 toggle, neeche
    // Print/Close. Format preview ke andar hi badal sakte hain (FAISAL
    // clean-UI round) — pehle alag chooser window khulti thi.
    // Bill design pharmapro-bill-design.html ki rooh mein hai.
    public static class PrintService
    {
        public static void PreviewAndPrint(BillRecord bill)
        {
            decimal? partyBalance = null;
            if (bill.PartyId.HasValue)
            {
                try { partyBalance = App.Db.PartyBalance(bill.PartyId.Value); } catch { }
            }
            string fmt = App.Db.GetSetting("print_format", "thermal");
            if (fmt != "a4") fmt = "thermal";

            var viewer = new FlowDocumentPageViewer
            {
                // Toolbar halki hai: text gehra, warna safed ghayab.
                Foreground = Ui.DarkInk,
                Background = Ui.Bg,
                BorderThickness = new Thickness(0)
            };
            Action<string> show = delegate(string f)
            {
                fmt = f;
                viewer.Document = f == "a4"
                    ? BuildA4(bill, App.PharmacyName, partyBalance)
                    : BuildThermal(bill, App.PharmacyName, partyBalance);
            };

            // Header: title left, format toggle right.
            var thermalBtn = Ui.Btn("Thermal " + ThermalSizeMm() + "mm", "GhostBtn");
            var a4Btn = Ui.Btn("A4 Invoice", "GhostBtn");
            thermalBtn.MinHeight = 40; a4Btn.MinHeight = 40;
            a4Btn.Margin = new Thickness(8, 0, 0, 0);
            Action refreshToggle = delegate
            {
                thermalBtn.SetResourceReference(FrameworkElement.StyleProperty,
                    fmt == "thermal" ? "PrimaryBtn" : "GhostBtn");
                a4Btn.SetResourceReference(FrameworkElement.StyleProperty,
                    fmt == "a4" ? "PrimaryBtn" : "GhostBtn");
            };
            thermalBtn.Click += delegate { show("thermal"); refreshToggle(); };
            a4Btn.Click += delegate { show("a4"); refreshToggle(); };
            var toggle = Ui.Row(thermalBtn, a4Btn);
            toggle.HorizontalAlignment = HorizontalAlignment.Right;

            var head = new Grid { Margin = new Thickness(16, 12, 16, 10) };
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            head.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var title = Ui.T("Bill #" + bill.BillNo + " — Print Preview", 20, true, Ui.Ink, true);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            head.Children.Add(title);
            Grid.SetColumn(toggle, 1);
            head.Children.Add(toggle);

            var print = Ui.Btn("Print Karen");
            print.MinWidth = 170; print.MinHeight = 48;
            var close = Ui.Btn("Band Karen (Esc)", "GhostBtn");
            close.MinHeight = 48;
            close.Margin = new Thickness(0, 0, 10, 0);
            // Kaunsa printer khud chuna gaya, saaf dikhe — PDF wala
            // kabhi nahi (FAISAL: print par PDF save aa jata tha).
            var printerLabel = Ui.T("", 13.5, false, Ui.Muted, true);
            printerLabel.VerticalAlignment = VerticalAlignment.Center;
            printerLabel.Margin = new Thickness(0, 0, 14, 0);
            var bar = Ui.Row(printerLabel, close, print);
            bar.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Margin = new Thickness(16, 10, 16, 12);
            Action refreshPrinter = delegate
            {
                string picked = PickPrinterName(fmt == "thermal");
                if (picked != null)
                {
                    printerLabel.Text = "Printer: " + picked;
                    printerLabel.Foreground = Ui.Muted;
                }
                else
                {
                    printerLabel.Text = "Printer set nahi hai";
                    printerLabel.Foreground = Ui.Red;
                }
            };

            thermalBtn.Click += delegate { refreshPrinter(); };
            a4Btn.Click += delegate { refreshPrinter(); };

            var panel = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            DockPanel.SetDock(bar, Dock.Bottom);
            panel.Children.Add(bar);
            panel.Children.Add(viewer);

            var win = Ui.MakeDialog("Bill #" + bill.BillNo + " — Print Preview", panel, 900, 600);
            win.MaxHeight = SystemParameters.WorkArea.Height - 12;
            win.MaxWidth = SystemParameters.WorkArea.Width - 12;
            bool printing = false;
            Action doPrint = null;
            doPrint = delegate
            {
                if (printing) return; // double-click se do parchi na niklen
                printing = true;
                try
                {
                    try { App.Db.SetSetting("print_format", fmt); } catch { }
                    // Asal printer khud chunen — Windows ka default
                    // "Microsoft Print to PDF" ho to PDF save ka option
                    // aa jata tha, parchi nahi nikalti thi (FAISAL).
                    // Is liye Windows print window hi nahi khulti:
                    // seedha chune hue asal printer par print jata hai.
                    string picked = PickPrinterName(fmt == "thermal");
                    if (picked == null)
                    {
                        printing = false;
                        Ui.Info("Printer set nahi hai.\n\n" +
                            "Is PC par koi asal printer nahi mila — sirf PDF wala hai, " +
                            "us se parchi nahi niklegi.\n\n" +
                            "Printer ki USB cable laga kar on karen. Windows pehchan le " +
                            "to phir Print dabayen. Bill save ho gaya hai, sirf parchi reh gayi hai.");
                        return;
                    }
                    using (var server = new LocalPrintServer())
                    using (var queue = server.GetPrintQueue(picked))
                    {
                        var dlg = new PrintDialog { PrintQueue = queue };
                        FlowDocument printDoc = (FlowDocument)viewer.Document;
                        if (fmt == "thermal")
                        {
                            try
                            {
                                // Printer se asal printable area
                                // poochho — bill usi ke andar center
                                // hoga. Paper ke hisaab se center
                                // karne par daayan kinara kat jata
                                // tha, kyunke print head poora 80mm
                                // print nahi karta (FAISAL ki parchi
                                // bar bar right se kati).
                                double? origin = null, extent = null;
                                var mediaSizes = new List<PageMediaSize>();
                                try
                                {
                                    var caps = queue.GetPrintCapabilities(dlg.PrintTicket);
                                    if (caps != null && caps.PageImageableArea != null)
                                    {
                                        origin = caps.PageImageableArea.OriginWidth;
                                        extent = caps.PageImageableArea.ExtentWidth;
                                    }
                                    if (caps != null && caps.PageMediaSizeCapability != null)
                                        foreach (var ms in caps.PageMediaSizeCapability)
                                            if (ms.Width.HasValue && ms.Height.HasValue)
                                                mediaSizes.Add(ms);
                                }
                                catch { }
                                printDoc = BuildThermal(bill, App.PharmacyName,
                                    partyBalance, ThermalSizeMm(), origin, extent);
                                double w = printDoc.PageWidth;
                                // Page height bill ke asal content
                                // jitni (continuous roll). Pehle fixed
                                // 297mm thi: POS driver usay apni
                                // chhoti paper length par kaat deta
                                // tha aur neeche wale notes doosre
                                // page par reh jate thay (FAISAL ki
                                // asal parchi par notes nahi aye).
                                double h = printDoc.PageHeight;
                                // Driver custom height ignore karke
                                // apne default lambay paper par page
                                // center kar de to bill se pehle
                                // lambi khaali jagah ati hai (FAISAL
                                // ki parchi 2026-12-16: naam/phone/
                                // address na honay par bhi oopar
                                // khaali jagah thi — woh header ki
                                // nahi, driver ki centering thi).
                                // Is liye driver ke supported sizes
                                // mein se content se bari sab se
                                // chhoti height hamesha chuno aur
                                // document ki height bhi wahi rakho
                                // — content oopar se shuru hoga,
                                // bachi khaali jagah notes ke neeche
                                // jayegi, bill se pehle kabhi nahi.
                                var heights = new List<double>();
                                foreach (var ms in mediaSizes)
                                    if (Math.Abs(ms.Width.Value - w) <= 40)
                                        heights.Add(ms.Height.Value);
                                double mediaH = PrintGeometry.ChooseMediaHeight(h, heights);
                                PageMediaSize chosen = null;
                                if (mediaH > 0)
                                    foreach (var ms in mediaSizes)
                                        if (Math.Abs(ms.Width.Value - w) <= 40
                                            && ms.Height.Value == mediaH)
                                        { chosen = ms; break; }
                                if (chosen != null)
                                {
                                    printDoc.PageHeight = mediaH;
                                    dlg.PrintTicket.PageMediaSize = chosen;
                                }
                                else
                                    dlg.PrintTicket.PageMediaSize =
                                        new PageMediaSize(w, h);
                                // Borderless NAHI: us par driver
                                // page ko shift/scale kar deta tha
                                // aur kinara kat jata tha. Scaling
                                // 100% — driver bill ko chhota karke
                                // lakeerein halki na kare.
                                dlg.PrintTicket.PageScalingFactor = 100;
                            }
                            catch { printDoc = (FlowDocument)viewer.Document; }
                        }
                        else
                        {
                            try
                            {
                                // A4 hamesha A4 paper par — printer
                                // ka default Letter ho to bhi kinara
                                // na kate (content 706, margin 44).
                                dlg.PrintTicket.PageMediaSize =
                                    new PageMediaSize(PageMediaSizeName.ISOA4);
                                dlg.PrintTicket.PageScalingFactor = 100;
                            }
                            catch { }
                        }
                        dlg.PrintDocument(
                            ((IDocumentPaginatorSource)printDoc).DocumentPaginator,
                            "Bill #" + bill.BillNo);
                    }
                    win.DialogResult = true;
                }
                catch (Exception ex)
                {
                    Ui.LogError(ex);
                    printing = false;
                    // Saaf message + dobara koshish ka mauqa; bill save
                    // ho chuka hai, sirf parchi reh gayi hai.
                    if (Ui.Confirm("Print nahi ho saka. Printer on hai aur paper laga hai?\n\n" +
                                   "Bill save ho gaya hai, sirf parchi reh gayi hai. Dobara koshish karen?"))
                        doPrint();
                    return;
                }
                printing = false;
            };
            print.Click += delegate { doPrint(); };
            close.Click += delegate { win.DialogResult = false; };
            win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { win.DialogResult = false; e.Handled = true; }
                else if (e.Key == Key.P &&
                         (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                { doPrint(); e.Handled = true; }
            };
            show(fmt);
            refreshToggle();
            refreshPrinter();
            win.Loaded += delegate { print.Focus(); };
            win.ShowDialog();
        }

        private static Paragraph P(string text, double size, bool bold = false,
            TextAlignment align = TextAlignment.Left, Brush color = null, double spaceAfter = 2)
        {
            var p = new Paragraph(new Run(text ?? ""))
            {
                FontSize = size,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                TextAlignment = align,
                Foreground = color ?? Brushes.Black,
                Margin = new Thickness(0, 0, 0, spaceAfter),
                LineHeight = size * 1.25
            };
            // Tabular ank: Rate/Disc/Amount ke decimal ek seedh mein
            // rahen, har row mein jagah na badle (proper alignment).
            Typography.SetNumeralAlignment(p, FontNumeralAlignment.Tabular);
            return p;
        }

        // fitWidth diya ho to font khaane ke andar fit hota hai
        // (bara number do lines mein nahi tootta, kat-ta nahi).
        private static TableCell Cell(string text, double size, bool bold = false,
            TextAlignment align = TextAlignment.Left, Brush color = null, Brush bg = null,
            double fitWidth = 0)
        {
            if (fitWidth > 0) size = FitSize(text, size, fitWidth, bold);
            var cell = new TableCell(P(text, size, bold, align, color, 0))
            {
                Padding = new Thickness(5, 4, 5, 4),
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(0, 0, 0, 0.7)
            };
            if (bg != null) cell.Background = bg;
            return cell;
        }

        private static Table MakeTable(params double[] widths)
        {
            var table = new Table { CellSpacing = 0 };
            foreach (var w in widths)
                table.Columns.Add(new TableColumn { Width = new GridLength(w) });
            table.RowGroups.Add(new TableRowGroup());
            return table;
        }

        private static void AddRow(Table table, params TableCell[] cells)
        {
            var row = new TableRow();
            foreach (var c in cells) row.Cells.Add(c);
            table.RowGroups[0].Rows.Add(row);
        }

        // Per-unit rate: kam az kam 2 decimal (reference parchi
        // jesa), zaroorat par 4 decimal tak taake Qty x Rate
        // Gross se milta rahe (masalan 2727/600 = 4.545).
        private static string RateNum(decimal v)
        {
            return Math.Round(v, 4, MidpointRounding.AwayFromZero)
                .ToString("#,##0.00##", CultureInfo.InvariantCulture);
        }

        private static string Who(BillRecord bill)
        {
            if (!string.IsNullOrEmpty(bill.PartyName)) return bill.PartyName;
            if (!string.IsNullOrEmpty(bill.CustomerName) &&
                !string.Equals(bill.CustomerName.Trim(), "Walk-in",
                    StringComparison.OrdinalIgnoreCase))
                return bill.CustomerName;
            return "Retail Customer";
        }

        // ---------------- Thermal 80mm ----------------
        // Design: FAISAL ki reference parchi jesa — Inv #/Date, Qty |
        // Description | Rate | Disc | Amount table, Gross/Discount,
        // boxed Net Amount, Note. Neeche koi Shukriya/Powered by
        // line nahi (FAISAL: wo nahi likhna).
        public static int ThermalSizeMm()
        {
            // Default 80mm hai (FAISAL ka MASTER it M200 80mm hai,
            // reference parchi bhi 80mm); chhote printer wale
            // customers Settings se 58mm kar sakte hain. Saved
            // setting waisi hi rehti hai.
            try { return App.Db.GetSetting("printer_size", "80") == "58" ? 58 : 80; }
            catch { return 80; }
        }

        // PC par lage saare printers ke naam (Settings dropdown ke liye bhi).
        public static List<string> InstalledPrinterNames()
        {
            var names = new List<string>();
            try
            {
                using (var server = new LocalPrintServer())
                {
                    // Local + shared (network) dono — thermal printer
                    // aksar doosre PC se share hota hai.
                    foreach (var q in server.GetPrintQueues(new[]
                    {
                        EnumeratedPrintQueueTypes.Local,
                        EnumeratedPrintQueueTypes.Connections
                    }))
                    {
                        try { names.Add(q.Name); } catch { }
                        q.Dispose();
                    }
                }
            }
            catch { }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }

        public static string DefaultPrinterName()
        {
            try
            {
                using (var server = new LocalPrintServer())
                using (var q = server.DefaultPrintQueue)
                    return q != null ? q.Name : null;
            }
            catch { return null; }
        }

        // Bill ke liye printer: Settings wala chuna hua, warna thermal
        // parchi par thermal/POS printer, warna Windows default —
        // lekin PDF/XPS/Fax/OneNote jesa virtual kabhi nahi.
        // Koi asal printer na ho to null.
        public static string PickPrinterName(bool thermal)
        {
            string saved = null;
            try { saved = App.Db.GetSetting("printer_name", ""); } catch { }
            return PrinterPick.Pick(InstalledPrinterNames(), saved,
                DefaultPrinterName(), thermal);
        }

        public static FlowDocument BuildThermal(BillRecord bill, string pharmacy, decimal? partyBalance)
        {
            return BuildThermal(bill, pharmacy, partyBalance, ThermalSizeMm());
        }

        // Safe margins: 80mm printer asal mein ~72mm print karta hai,
        // 58mm wala ~48mm. Content printable hisse ke ANDAR, us ke
        // center mein, donon taraf mehfooz margin ke sath hai —
        // hisaab Pharmacy.Core/PrintGeometry mein hai aur tests se
        // verify hota hai. Sirf paper par center karna kaafi nahi
        // tha: daayan kinara phir bhi kat jata tha (FAISAL).
        public static FlowDocument BuildThermal(BillRecord bill, string pharmacy,
            decimal? partyBalance, int sizeMm)
        {
            return BuildThermal(bill, pharmacy, partyBalance, sizeMm, null, null);
        }

        public static FlowDocument BuildThermal(BillRecord bill, string pharmacy,
            decimal? partyBalance, int sizeMm,
            double? imageableOrigin, double? imageableWidth)
        {
            // FAISAL ki reference parchi (SeaSoft 80mm) jesa design:
            // Inv # + Date upar, Qty | Description | Rate | Disc |
            // Amount table (naam poora wrap), Total Items, Gross
            // Amount, Discount, bara boxed Net Amount, neeche Note.
            // 58mm par wahi design tang khaanon mein — kuch kat-ta nahi.
            bool small = sizeMm == 58;
            var geo = PrintGeometry.Thermal(sizeMm, imageableOrigin, imageableWidth);
            double pageW = geo.PageWidth;
            double contentW = geo.ContentWidth;
            double k = small ? 0.82 : 1.0;             // font scale
            var doc = new FlowDocument
            {
                Foreground = Ui.DarkInk,
                Background = Ui.White,
                PageWidth = pageW,
                // PageHeight neeche content ke hisaab se set hoti
                // hai (continuous roll) — fixed A4 height par POS
                // driver page kaat deta tha, notes reh jate thay.
                PageHeight = 1123,
                // Baayen/daayen pad printable hisse ke hisaab se
                // (barabar nahi hote agar driver ka printable hissa
                // paper ke center mein na ho) — content hamesha
                // printable ke center mein rehta hai. Upar sirf
                // halki si jagah (printer ka apna top margin bhi
                // judta hai, zyada rakha to bill se pehle khaali
                // jagah ati thi — FAISAL), neeche notes ke baad
                // cutter ki mehfooz jagah.
                PagePadding = new Thickness(geo.LeftPad,
                    PrintGeometry.ThermalTopPad(small),
                    geo.RightPad, PrintGeometry.ThermalBottomPad),
                ColumnWidth = contentW,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 11.5 * k
            };
            // Header: naam bara bold centre mein, address/phone
            // chhote centre mein, neeche double lakeer — parchi ka
            // pehla impression khoobsurat ho (FAISAL: proper banao,
            // khoobsurat). Naam optional hai: khaali ho to header
            // seedha double lakeer se shuru hota hai, gap nahi.
            // Expiry-check wali oopar ki line FAISAL ne 2026-12-16
            // ko hata di — parchi seedha naam/header se shuru hogi.
            // Software khud pehchanta hai (FAISAL 2026-12-16):
            // naam/phone/address diya gaya ho to header usi
            // hisaab se aye, na diya gaya ho (khaali ya sirf
            // spaces) to parchi par us ki jagah bilkul na le —
            // na khaali line, na double lakeer, na height mein
            // us ka hissa. Teeno na hon to parchi seedha Inv #
            // se shuru hoti hai.
            string headName = string.IsNullOrWhiteSpace(pharmacy)
                ? "" : pharmacy.Trim().ToUpperInvariant();
            string headAddr = (App.PharmacyAddress ?? "").Trim();
            string headPhone = string.IsNullOrWhiteSpace(App.PharmacyPhone)
                ? "" : "Phone: " + App.PharmacyPhone.Trim();
            bool hasHead = headName.Length > 0
                || headAddr.Length > 0 || headPhone.Length > 0;
            // Lamba naam/address wrap ho, bina space wala lamba
            // lafz kinare se bahar na nikle (kat-ta tha). Yehi
            // strings neeche height ke andaze mein bhi jati hain.
            if (headName.Length > 0)
                doc.Blocks.Add(P(BreakLongWords(headName,
                        Math.Max(6, (int)PrintLayout.CharsPerLine(contentW, 21 * k, true, true) - 1)),
                    21 * k, true, TextAlignment.Center, Brushes.Black, 3));
            if (headAddr.Length > 0)
                doc.Blocks.Add(P(BreakLongWords(headAddr,
                        Math.Max(8, (int)PrintLayout.CharsPerLine(contentW, 11 * k, true) - 1)),
                    11 * k, true, TextAlignment.Center, Brushes.Black, 1));
            if (headPhone.Length > 0)
                doc.Blocks.Add(P(BreakLongWords(headPhone,
                        Math.Max(8, (int)PrintLayout.CharsPerLine(contentW, 11 * k, true) - 1)),
                    11 * k, true, TextAlignment.Center, Brushes.Black, 0));
            if (hasHead) doc.Blocks.Add(DoubleRule());

            var meta = MakeTable(contentW * 0.52, contentW * 0.48);
            meta.Margin = new Thickness(0);
            string whoLine = bill.Type == BillType.Wholesale
                ? "WHOLESALE: " + Who(bill)
                : (string.IsNullOrEmpty(bill.CustomerName) ||
                   string.Equals(bill.CustomerName.Trim(), "Walk-in",
                       StringComparison.OrdinalIgnoreCase)
                    ? "Retail Customer" : "Customer: " + bill.CustomerName);
            string invLine = "Inv # " + bill.BillNo;
            string dateLine = "Date: " + bill.Date.ToString("dd/MM/yy");
            string timeLine = bill.Date.ToString("h:mm:ss tt");
            AddRow(meta,
                BareCell(invLine, 12.5 * k, true),
                BareCell(dateLine, 11.5 * k, true, TextAlignment.Right));
            AddRow(meta,
                BareCell(BreakLongWords(whoLine,
                        Math.Max(6, (int)PrintLayout.CharsPerLine(contentW * 0.52, 11.5 * k, true) - 1)),
                    11.5 * k, true),
                BareCell(timeLine, 11.5 * k, true, TextAlignment.Right));
            // "Counter: Admin" line nahi (FAISAL: bill print se
            // bilkul hata do).
            doc.Blocks.Add(meta);

            // Qty | Description | Rate | Disc | Amount — reference
            // parchi ke khaane. Amount sab se mehfooz: lakhon wala
            // amount bhi poora aye, is liye font hisaab se chhota.
            // Khaanon ki chaudai: Qty sirf plain paid units hai
            // (reference parchi jesa), is liye tang; Rate per-unit
            // hai aur 4 decimal tak ja sakta hai, is liye chaura.
            // Rate/Disc/Amount right-aligned tabular, header aur
            // value ka right kinara ek seedh mein.
            // Description ko sab se zyada jagah: aam dawai ka naam
            // ek hi line mein aye (FAISAL), sirf zyada bada naam
            // doosri/teesi line mein wrap ho.
            // Qty/Rate khaane chaure: asal parchi par "Qty" header
            // Qt/y aur Rate "136.00" do lines mein toot gaya tha.
            // Khaane content ki chaudai ke tanasub se — content
            // tang ho (chhota printable area) to sab khaane usi
            // hisaab se sikurte hain, Description ghayab nahi hota.
            double cw = contentW / (small ? 156.0 : 240.0);
            // Qty khaana "10+1" (paid+free) ke liye chaura.
            double qtyW = (small ? 32 : 40) * cw;
            double rateW = (small ? 32 : 42) * cw;
            double discW = (small ? 26 : 36) * cw;
            double amtW = (small ? 40 : 50) * cw;
            double descW = contentW - qtyW - rateW - discW - amtW;
            // Bill discount %: save shuda, warna purane bills par
            // amount se hisaab (line discount na ho to).
            decimal billDiscPct = bill.DiscountPct;
            if (billDiscPct <= 0 && bill.Discount > 0
                && !bill.Lines.Exists(x => x.DiscountPct > 0 || x.DiscountPct2 > 0)
                && bill.Gross + bill.SalesTax > 0)
                billDiscPct = Math.Round(bill.Discount / (bill.Gross + bill.SalesTax) * 100m, 2);
            var items = MakeTable(qtyW, descW, rateW, discW, amtW);
            items.Margin = new Thickness(0, 3, 0, 0);
            // Proper columns: har khaane ki apni vertical lakeer,
            // text column se aage kabhi nahi jata — lamba naam /
            // bara number usi khaane ke andar doosri line mein
            // wrap ho jata hai (FAISAL).
            AddRow(items,
                HeadCell("Qty", k, TextAlignment.Center, 0, qtyW),
                HeadCell("Description", k, TextAlignment.Left, 1, descW),
                HeadCell("Rate", k, TextAlignment.Right, 2, rateW),
                HeadCell("Disc", k, TextAlignment.Right, 3, discW),
                HeadCell("Amount", k, TextAlignment.Right, 4, amtW));
            // Naam ka font content tang hone par bhi sikurta hai
            // (chhota printable area): warna khaane sikur jate
            // thay, font waisa hi rehta tha aur naam kat jata tha.
            double nameSize = (small ? 8.4 : 8.7) * Math.Min(1.0, Math.Max(0.78, cw));
            // Bina space wale lafz ka tukra khaane mein aye: 58mm
            // par Description sirf ~42 DIP hai (~7 harf/line),
            // pehle 11 harf ka tukra banta tha jo bahar nikalta tha.
            int nameRun = Math.Max(4, Math.Min(16,
                (int)PrintLayout.CharsPerLine(descW - 6, nameSize, true) - 1));
            var itemEst = new List<string[]>();   // height andaze ke liye
            for (int i = 0; i < bill.Lines.Count; i++)
            {
                var l = bill.Lines[i];
                bool last = i == bill.Lines.Count - 1;
                string name = BreakLongWords(l.PrintDescription, nameRun);
                // Qty = paid+free (FAISAL: "10+1"), Rate per-unit.
                // Amount sirf paid units par hai.
                string amt = Ui.Num(l.Amount);
                string qty = l.PrintQtyText;
                string rate = RateNum(l.PrintRate);
                // Disc hamesha % ke sath (FAISAL: discount
                // percentage dikha nahi raha tha) — 0% bhi likha
                // ayega taake khaana khaali na lage.
                // Bill-level discount % (totals panel wala) bhi
                // Disc khaane mein dikhe — FAISAL wahi % lagata
                // hai, pehle wo parchi par kahin nahi ata tha.
                string disc = l.DiscountText.Length > 0 ? l.DiscountText
                    : billDiscPct.ToString("0.##", CultureInfo.InvariantCulture) + "%";
                // Table text chota (FAISAL): aam naam ek line mein,
                // lazmi nahi ke har naam do lines mein jaye. Sirf
                // zyada bada naam wrap hoga.
                itemEst.Add(new[] { qty, l.PrintDescription, rate, disc, amt });
                AddRow(items,
                    ItemCell(qty, FitSize(qty, 10.5 * k, qtyW - 6, true), true, TextAlignment.Center, 0, last),
                    ItemCell(name, nameSize, true, TextAlignment.Left, 1, last),
                    ItemCell(rate, FitSize(rate, 10 * k, rateW - 6, true), true, TextAlignment.Right, 2, last),
                    ItemCell(disc, FitSize(disc, 10 * k, discW - 6, true), true, TextAlignment.Right, 3, last),
                    ItemCell(amt, FitSize(amt, 10.5 * k, amtW - 6, true), true, TextAlignment.Right, 4, last));
            }
            doc.Blocks.Add(items);

            // Totals ka apna saaf dabba: left | label (chaura) |
            // value. Pehle label Rate+Disc ke tang khaane mein tha,
            // "Gross Amount:" do lines mein toot jata tha (asal
            // parchi photo). Ab label ek line mein, value right
            // kinare par Amount ki seedh ke qareeb.
            double sumLeftW = contentW * 0.36;
            double sumLabelW = contentW * 0.38;
            double sumValueW = contentW - sumLeftW - sumLabelW;
            var sums = MakeTable(sumLeftW, sumLabelW, sumValueW);
            sums.Margin = new Thickness(0, 2, 0, 0);
            var sumRows = new List<string[]>();  // left, label, value
            sumRows.Add(new[] { "Total Items: " + bill.Lines.Count,
                "Gross Amount:", Ui.Num(bill.Gross) });
            // Discount line hamesha (reference parchi jesi) —
            // discount na ho to 0, taake customer ko saaf dikhe.
            // Item discount aur bill discount dono hon to alag
            // alag rows: ek row par "Discount 5%:" ke sath kul
            // (item+bill) rakam gumrah-kun thi — 5% Gross par
            // nahi banta tha. Sirf ek ho to wahi ek row (design).
            decimal billDiscPart;
            if (PrintLayout.DiscountSplit(bill.Discount,
                    bill.ItemDiscountTotal, out billDiscPart))
            {
                sumRows.Add(new[] { "", "Item Discount:",
                    Ui.Num(bill.ItemDiscountTotal) });
                sumRows.Add(new[] { "", billDiscPct > 0
                    ? "Bill Discount " + billDiscPct.ToString("0.##", CultureInfo.InvariantCulture) + "%:"
                    : "Bill Discount:", Ui.Num(billDiscPart) });
            }
            else
            {
                sumRows.Add(new[] { "", billDiscPct > 0
                    ? "Discount " + billDiscPct.ToString("0.##", CultureInfo.InvariantCulture) + "%:"
                    : "Discount:", Ui.Num(bill.Discount) });
            }
            if (bill.SalesTax > 0)
                sumRows.Add(new[] { "", "Sales Tax:", Ui.Num(bill.SalesTax) });
            if (bill.GstAmount > 0)
                sumRows.Add(new[] { "", Gst.Label(bill.GstPct) + ":", Ui.Num(bill.GstAmount) });
            foreach (var r in sumRows)
                AddRow(sums, SumLeftCell(r[0], k, sumLeftW),
                    SumLabelCell(r[1], k, sumLabelW),
                    SumValueCell(r[2], k, sumValueW));
            doc.Blocks.Add(sums);

            doc.Blocks.Add(NetAmountBox(Ui.Num(bill.Total), contentW, k));

            var bal = MakeTable(sumLeftW, sumLabelW, sumValueW);
            bal.Margin = new Thickness(0, 0, 0, 2);
            var balRows = new List<string[]>();  // label, value, strong
            if (bill.PartyId.HasValue)
            {
                decimal due = bill.Total - bill.Paid;
                if (partyBalance.HasValue)
                    balRows.Add(new[] { "Previous Balance:",
                        Ui.Num(partyBalance.Value - due), "" });
                balRows.Add(new[] { "Paid:", Ui.Num(bill.Paid), "" });
                if (partyBalance.HasValue)
                    balRows.Add(new[] { "New Balance:",
                        Ui.Num(partyBalance.Value), "1" });
                else
                    balRows.Add(new[] { "Baqaya:", Ui.Num(due), "" });
            }
            else if (bill.Cash > 0)
            {
                balRows.Add(new[] { "Cash mila:", Ui.Num(bill.Cash), "" });
                // Cash mila ke neeche sirf "Baqaya" (FAISAL) —
                // cash kam ho to lena hai, zyada ho to wapis
                // dena hai, rakam dono soorat mein wahi farq hai.
                decimal cashAmt;
                PrintLayout.CashIsDue(bill.Cash, bill.Total, out cashAmt);
                balRows.Add(new[] { "Baqaya:", Ui.Num(cashAmt), "" });
            }
            for (int i = 0; i < balRows.Count; i++)
            {
                bool top = i == 0; // pehli row par upar ki lakeer (dabba band)
                bool strong = balRows[i][2] == "1";
                AddRow(bal, SumLeftCell("", k, sumLeftW, top),
                    SumLabelCell(balRows[i][0], k, sumLabelW, strong, top),
                    SumValueCell(balRows[i][1], k, sumValueW, strong, top));
            }
            if (balRows.Count > 0) doc.Blocks.Add(bal);
            if (bill.Status == "Returned")
                doc.Blocks.Add(P("*** RETURNED ***", 13 * k, true, TextAlignment.Center, Ui.B("#B42318"), 4));

            var noteRule = P("", 2, false, TextAlignment.Left, null, 3);
            noteRule.BorderBrush = Brushes.Black;
            noteRule.BorderThickness = new Thickness(0, 1.2, 0, 0);
            doc.Blocks.Add(noteRule);
            var noteHead = P("Note:", 10.5 * k, true, TextAlignment.Left, null, 2);
            noteHead.KeepWithNext = true;
            doc.Blocks.Add(noteHead);
            var note1 = NoteLine("1.", "Items will be returned with cash memo within 7 days.", k);
            note1.KeepWithNext = true;
            doc.Blocks.Add(note1);
            var note2 = NoteLine("2.", "Inhaler / loose tablets / fridge items will not be returned.", k);
            note2.KeepWithNext = true;
            doc.Blocks.Add(note2);
            // Notes ke baad halki si khaali feed: cutter aakhri
            // note ko na kaate, lekin lambi khaali dum bhi na ho.
            doc.Blocks.Add(P("", 10, false, TextAlignment.Left, null, 6));

            // Page height = asal content ki height (continuous
            // roll), fixed nahi. Har hisse ki height jod kar,
            // thoda buffer de kar set karte hain taake poora bill
            // — notes samait — ek hi page par aye. Zyada lamba
            // bill (bohat items) bhi ek hi parchi par niklega.
            // Andaza har jagah wrap lines gin-ta hai: lamba
            // pharmacy/customer naam, wrap hua number, tang
            // khaane — pehle ye sab ek line mana jata tha, height
            // kam par jati thi aur neeche wale notes POS driver
            // par doosre page par kat jate thay.
            double est = PrintGeometry.ThermalTopPad(small)
                + PrintGeometry.ThermalBottomPad;            // padding
            if (headName.Length > 0)
                est += EstLines(headName, contentW, 21 * k, true, true) * 21 * k * 1.25 + 3;
            if (headAddr.Length > 0)
                est += EstLines(headAddr, contentW, 11 * k, true) * 11 * k * 1.25 + 1;
            if (headPhone.Length > 0)
                est += EstLines(headPhone, contentW, 11 * k, true) * 11 * k * 1.25;
            if (hasHead) est += 23;                          // double rule
            // Meta rows: dono khaanon mein se jo zyada lines le.
            est += Math.Max(
                EstLines(invLine, contentW * 0.52, 12.5 * k, true) * 12.5 * k,
                EstLines(dateLine, contentW * 0.48, 11.5 * k, true) * 11.5 * k) * 1.25 + 2;
            est += Math.Max(
                EstLines(whoLine, contentW * 0.52, 11.5 * k, true) * 11.5 * k,
                EstLines(timeLine, contentW * 0.48, 11.5 * k, true) * 11.5 * k) * 1.25 + 2;
            // Items header (58mm par "Description" wrap ho sakta hai).
            double headH = 0;
            string[] headTexts = { "Qty", "Description", "Rate", "Disc", "Amount" };
            double[] headWidths = { qtyW, descW, rateW, discW, amtW };
            for (int i = 0; i < headTexts.Length; i++)
            {
                double hs = FitSize(headTexts[i], 10 * k, headWidths[i] - 6, true);
                headH = Math.Max(headH,
                    EstLines(headTexts[i], headWidths[i] - 6, hs, true) * hs * 1.25);
            }
            est += 3 + headH + 7;                            // margin + header
            foreach (var r in itemEst)
            {
                double rowH = EstLines(r[1], descW - 6, nameSize, true) * nameSize * 1.25;
                // Number khaane: fit size par bhi wrap ho to lines gino
                // (had se bara amount floor size par toot sakta hai).
                rowH = Math.Max(rowH, EstLines(r[0], qtyW - 6,
                    FitSize(r[0], 10.5 * k, qtyW - 6, true), true) * 10.5 * k * 1.25);
                rowH = Math.Max(rowH, EstLines(r[2], rateW - 6,
                    FitSize(r[2], 10 * k, rateW - 6, true), true) * 10 * k * 1.25);
                rowH = Math.Max(rowH, EstLines(r[3], discW - 6,
                    FitSize(r[3], 10 * k, discW - 6, true), true) * 10 * k * 1.25);
                rowH = Math.Max(rowH, EstLines(r[4], amtW - 6,
                    FitSize(r[4], 10.5 * k, amtW - 6, true), true) * 10.5 * k * 1.25);
                est += rowH + 5;                             // cell padding
            }
            foreach (var r in sumRows)
            {
                double rowH = EstLines(r[0], sumLeftW - 10,
                    FitSize(r[0], 11.5 * k, sumLeftW - 10, true), true) * 11.5 * k * 1.25;
                rowH = Math.Max(rowH, EstLines(r[1], sumLabelW - 10,
                    FitSize(r[1], 12 * k, sumLabelW - 10, true), true) * 12 * k * 1.25);
                rowH = Math.Max(rowH, EstLines(r[2], sumValueW - 8,
                    FitSize(r[2], 12 * k, sumValueW - 8, true), true) * 12 * k * 1.25);
                est += rowH + 6;
            }
            // Net Amount dabba: label/value jo zyada lines le.
            string netValue = Ui.Num(bill.Total);
            est += 4 + Math.Max(
                EstLines("Net Amount:", contentW * 0.42 - 14,
                    FitSize("Net Amount:", 16 * k, contentW * 0.42 - 14, true), true) * 16 * k * 1.25 + 14,
                EstLines(netValue, contentW * 0.58 - 14,
                    FitSize(netValue, 24 * k, contentW * 0.58 - 14, true), true) * 24 * k * 1.25 + 8);
            if (balRows.Count > 0)
            {
                est += 2;                                    // bal margin
                foreach (var r in balRows)
                {
                    double ls = (r[2] == "1" ? 13 : 12) * k;
                    double vs = (r[2] == "1" ? 14 : 12) * k;
                    double rowH = EstLines(r[0], sumLabelW - 10,
                        FitSize(r[0], ls, sumLabelW - 10, true), true) * ls * 1.25;
                    rowH = Math.Max(rowH, EstLines(r[1], sumValueW - 8,
                        FitSize(r[1], vs, sumValueW - 8, true), true) * vs * 1.25);
                    est += rowH + 6;
                }
            }
            if (bill.Status == "Returned") est += 13 * k * 1.25 + 4;
            est += 7 + 10.5 * k * 1.25 + 2;                 // note rule + "Note:"
            foreach (string note in new[]
            {
                "1.  Items will be returned with cash memo within 7 days.",
                "2.  Inhaler / loose tablets / fridge items will not be returned."
            })
                est += EstLines(note, contentW - 14 * k, 10.5 * k, true)
                    * 10.5 * k * 1.25 + 2;
            est += PrintGeometry.ThermalNoteFeed;            // feed
            // Halka mehfooz buffer taake aakhri note page ke
            // andar mukammal aye, lekin lambi khaali dum nahi
            // (andaza pehle hi wrap lines gin kar mehfooz hai).
            doc.PageHeight = Math.Ceiling(est * 1.04 + 16);
            return doc;
        }

        // Header aur row cells ki padding ek jesi — right kinara
        // har column mein header/value ek seedh mein. Upar se
        // aligned taake wrap hue naam ke sath qty/rate pehli line
        // par hi rahen.
        // Table header kaali patti, safed bold text — thermal par
        // saaf aur khoobsurat print hoti hai, khaane foran samajh
        // ate hain.
        private static TableCell HeadCell(string text, double k, TextAlignment align,
            int col, double colW)
        {
            // Kaali patti mein safed vertical lakeerein — har
            // column alag saaf dikhta hai, bahar wala kinara kala.
            // Header text bhi khaane ke andar fit hota hai.
            return new TableCell(P(text, FitSize(text, 10 * k, colW - 6, true),
                true, align, Brushes.White, 0))
            {
                Background = Brushes.Black,
                Padding = new Thickness(3, 3.5, 3, 3.5),
                BorderBrush = col == 0 ? Brushes.Black : Brushes.White,
                BorderThickness = new Thickness(col == 0 ? 1.4 : 1.1, 1.4,
                    col == 4 ? 1.4 : 0, 1.4),
                TextAlignment = align
            };
        }

        private static TableCell ItemCell(string text, double size, bool bold,
            TextAlignment align, int col, bool last)
        {
            var cell = new TableCell(P(text, size, bold, align, null, 0))
            {
                // Proper column: left vertical lakeer har khaane
                // par, aakhri khaane par right bhi; neeche halki
                // lakeer, table ke aakhir par moti. Text khaane
                // ke andar hi wrap hota hai, aage nahi jata.
                // Har lakeer khaalis kaali aur moti: pehle andar
                // wali lakeerein halki mint (Ui.Line) theen, thermal
                // par bilkul ghayab ho gayin (asal parchi photo).
                Padding = new Thickness(3, 2.5, 3, 2.5),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(col == 0 ? 1.4 : 1.1, 0,
                    col == 4 ? 1.4 : 0, last ? 1.6 : 1.0),
                TextAlignment = align
            };
            cell.Blocks.FirstBlock.Margin = new Thickness(0);
            return cell;
        }

        // Totals dabbe ke khaane: sab kaale bold, lakeerein kaali
        // moti, label hamesha ek line mein fit.
        private static TableCell SumLeftCell(string text, double k, double w, bool top = false)
        {
            double size = FitSize(text, 11.5 * k, w - 10, true);
            var cell = new TableCell(P(text, size, true, TextAlignment.Left, Brushes.Black, 0))
            {
                Padding = new Thickness(5, 3, 5, 3),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(1.4, top ? 1.4 : 0, 1.1, 1.0),
                TextAlignment = TextAlignment.Left
            };
            cell.Blocks.FirstBlock.Margin = new Thickness(0);
            return cell;
        }

        private static TableCell SumLabelCell(string text, double k, double w,
            bool strong = false, bool top = false)
        {
            double size = FitSize(text, (strong ? 13 : 12) * k, w - 10, true);
            var cell = new TableCell(P(text, size, true, TextAlignment.Right, Brushes.Black, 0))
            {
                Padding = new Thickness(5, 3, 5, 3),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(0, top ? 1.4 : 0, 1.1, 1.0),
                TextAlignment = TextAlignment.Right
            };
            cell.Blocks.FirstBlock.Margin = new Thickness(0);
            return cell;
        }

        private static TableCell SumValueCell(string value, double k, double amtW,
            bool strong = false, bool top = false)
        {
            double size = FitSize(value, (strong ? 14 : 12) * k, amtW - 8, true);
            var cell = new TableCell(P(value, size, true,
                TextAlignment.Right, Brushes.Black, 0))
            {
                Padding = new Thickness(5, 3, 5, 3),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(0, top ? 1.4 : 0, 1.4, 1.0),
                TextAlignment = TextAlignment.Right
            };
            cell.Blocks.FirstBlock.Margin = new Thickness(0);
            return cell;
        }

        // Bara number khaane se bahar na jaye: font itna chhota
        // ke poora number ek line mein khaane ke andar aye.
        // Asal naap FormattedText se hoti hai (wahi Segoe UI jo
        // print hoga) — sirf harf ginne wale andaze se ya to
        // number toot jata tha ya font be-wajah chhota ho jata
        // tha. Naap fail ho to Core ka mehfooz andaza.
        // baseSize asal (final) size hai; 58mm ka scale caller
        // baseSize mein hi de deta hai, innerW hamesha asal DIP.
        private static double FitSize(string text, double baseSize, double innerW, bool bold)
        {
            if (string.IsNullOrEmpty(text) || innerW <= 0) return baseSize;
            try
            {
                var ft = new FormattedText(text, CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    new Typeface(new FontFamily("Segoe UI"), FontStyles.Normal,
                        bold ? FontWeights.Bold : FontWeights.Normal,
                        FontStretches.Normal),
                    baseSize, Brushes.Black, 1.0);
                double w = ft.Width;
                if (w <= innerW) return baseSize;
                // 8% mehfooz margin: tabular ank aur asal render
                // mein halka farq ho sakta hai.
                double fit = baseSize * (innerW / w) * 0.92;
                return Math.Max(5.0, Math.Min(baseSize, fit));
            }
            catch
            {
                return PrintLayout.FitFontSize(text.Length, baseSize, innerW, bold);
            }
        }

        // Bina space wala lamba lafz khaane se bahar na nikle
        // (hisaab Core mein hai, tests se verify hota hai).
        private static string BreakLongWords(string text, int maxRun)
        {
            return PrintLayout.BreakLongWords(text, maxRun);
        }

        // Height ke andaze ke liye: text is chaudai/font par
        // kitni lines lega (mehfooz andaza, Core se).
        private static int EstLines(string text, double innerW, double size,
            bool bold, bool upperCase = false)
        {
            return PrintLayout.EstimateLines(text,
                PrintLayout.CharsPerLine(innerW, size, bold, upperCase));
        }

        // Note line hanging indent ke sath: doosri line number ke
        // neeche nahi, text ki seedh mein aati hai.
        private static Paragraph NoteLine(string num, string text, double k)
        {
            var p = P(num + "  " + text, 10.5 * k, true, TextAlignment.Left, Brushes.Black, 2);
            p.Margin = new Thickness(14 * k, 0, 0, 2);
            p.TextIndent = -14 * k;
            return p;
        }

        // Reference parchi ka bara boxed Net Amount.
        private static Table NetAmountBox(string value, double width, double k)
        {
            var table = MakeTable(width * 0.42, width * 0.58);
            table.Margin = new Thickness(0, 2, 0, 2);
            // "Net Amount:" ek hi line mein (asal parchi par do
            // lines mein toot gaya tha).
            double labelSize = FitSize("Net Amount:", 16 * k, width * 0.42 - 14, true);
            var l = new TableCell(P("Net Amount:", labelSize, true, TextAlignment.Left, Brushes.Black, 0))
            {
                Padding = new Thickness(10, 7, 4, 7),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(2, 2, 0, 2)
            };
            // Bara total bhi ek line mein dabbe ke andar — pehle
            // lambai ke hisaab se fixed size tha, 58mm par 6+
            // digit wala total do lines mein toot jata tha.
            double valueSize = FitSize(value, 24 * k, width * 0.58 - 14, true);
            var v = new TableCell(P(value, valueSize, true, TextAlignment.Right, Brushes.Black, 0))
            {
                Padding = new Thickness(4, 4, 10, 4),
                BorderBrush = Brushes.Black,
                BorderThickness = new Thickness(0, 2, 2, 2)
            };
            AddRow(table, l, v);
            return table;
        }

        // Header ke neeche double lakeer: upar moti, neeche patli —
        // classic parchi wali khoobsurati.
        private static Paragraph DoubleRule()
        {
            var p = P("", 2, false, TextAlignment.Left, null, 8);
            p.BorderBrush = Brushes.Black;
            p.BorderThickness = new Thickness(0, 3, 0, 1.2);
            p.Padding = new Thickness(0, 2.5, 0, 0);
            p.Margin = new Thickness(0, 8, 0, 8);
            return p;
        }

        private static TableCell BareCell(string text, double size, bool bold = false,
            TextAlignment align = TextAlignment.Left, Brush color = null)
        {
            return new TableCell(P(text, size, bold, align, color, 0))
            {
                Padding = new Thickness(0, 1, 0, 1),
                BorderThickness = new Thickness(0)
            };
        }

        // TOTAL ki gehri patti — design HTML jesi, bara amount safed mein.
        private static Table TotalBand(string label, string value, double width, double k = 1.0)
        {
            var table = MakeTable(width * 0.35, width * 0.65);
            table.Margin = new Thickness(0, 8, 0, 8);
            var l = new TableCell(P(label, 13 * k, true, TextAlignment.Left, Ui.White, 0))
            {
                Background = Ui.Teal900,
                Padding = new Thickness(10, 10, 4, 10),
                BorderThickness = new Thickness(0)
            };
            double valueSize = FitSize(value, 24 * k, width * 0.65 - 14, true);
            var v = new TableCell(P(value, valueSize, true, TextAlignment.Right, Ui.White, 0))
            {
                Background = Ui.Teal900,
                Padding = new Thickness(4, 6, 10, 6),
                BorderThickness = new Thickness(0)
            };
            AddRow(table, l, v);
            return table;
        }

        // ---------------- A4 invoice ----------------
        // Design: teal header patti (cross + naam left, INVOICE + bill no
        // right), party + previous balance, teal table header, zebra rows,
        // TOTAL band, balance lines, signature, footer.
        public static FlowDocument BuildA4(BillRecord bill, string pharmacy, decimal? partyBalance)
        {
            var doc = new FlowDocument
            {
                Foreground = Ui.DarkInk,
                Background = Ui.White,
                PageWidth = 794,               // A4 at 96dpi
                PageHeight = 1123,
                PagePadding = new Thickness(44),
                ColumnWidth = 706,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 14
            };

            var header = MakeTable(440, 266);
            var brand = new TableCell
            {
                Background = Ui.Teal800,
                Padding = new Thickness(20, 16, 12, 16),
                BorderThickness = new Thickness(0)
            };
            // Naam optional: khaali ho to sirf cross nishan, address/phone
            // (agar hon) neeche — khaali jagah ya ajeeb gap nahi.
            brand.Blocks.Add(P(string.IsNullOrWhiteSpace(pharmacy)
                    ? "+" : "+  " + BreakLongWords(pharmacy.Trim(), 22),
                26, true, TextAlignment.Left, Ui.White, 2));
            string addr = "";
            if (!string.IsNullOrWhiteSpace(App.PharmacyAddress))
                addr += App.PharmacyAddress.Trim();
            if (!string.IsNullOrWhiteSpace(App.PharmacyPhone))
                addr += (addr.Length > 0 ? "   ·   " : "")
                    + "Phone: " + App.PharmacyPhone.Trim();
            if (addr.Length > 0)
                brand.Blocks.Add(P(BreakLongWords(addr, 48), 13, false,
                    TextAlignment.Left, Ui.OnTealMuted, 0));
            var inv = new TableCell
            {
                Background = Ui.Teal800,
                Padding = new Thickness(12, 16, 20, 16),
                BorderThickness = new Thickness(0)
            };
            inv.Blocks.Add(P(bill.Type == BillType.Wholesale ? "WHOLESALE INVOICE" : "SALE INVOICE",
                12, true, TextAlignment.Right, Ui.OnTealMuted, 2));
            string billNoText = "Bill #" + bill.BillNo;
            inv.Blocks.Add(P(billNoText, FitSize(billNoText, 21, 234, true),
                true, TextAlignment.Right, Ui.White, 1));
            inv.Blocks.Add(P(bill.Date.ToString("dd MMM yyyy, h:mm tt"),
                13, false, TextAlignment.Right, Ui.OnTealMuted, 0));
            AddRow(header, brand, inv);
            doc.Blocks.Add(header);
            // Expiry-check wali line A4 par bhi nahi (FAISAL
            // 2026-12-16: thermal aur A4 dono se hata do).

            var meta = MakeTable(460, 246);
            meta.Margin = new Thickness(0, 16, 0, 6);
            var party = new TableCell { Padding = new Thickness(0), BorderThickness = new Thickness(0) };
            party.Blocks.Add(P(bill.PartyId.HasValue ? "PARTY" : "CUSTOMER",
                11, true, TextAlignment.Left, Ui.Muted, 1));
            party.Blocks.Add(P(BreakLongWords(Who(bill), 34), 19, true,
                TextAlignment.Left, Ui.Teal900, 0));
            TableCell balCell;
            if (bill.PartyId.HasValue && partyBalance.HasValue)
            {
                decimal due = bill.Total - bill.Paid;
                balCell = new TableCell
                {
                    Background = Ui.Mint50,
                    BorderBrush = Ui.Line,
                    BorderThickness = new Thickness(1),
                    Padding = new Thickness(14, 8, 14, 8)
                };
                balCell.Blocks.Add(P("PREVIOUS BALANCE", 11, true, TextAlignment.Right, Ui.Muted, 1));
                string prevBalText = Ui.Rs(partyBalance.Value - due);
                balCell.Blocks.Add(P(prevBalText, FitSize(prevBalText, 19, 218, true),
                    true, TextAlignment.Right, Ui.Teal800, 0));
            }
            else
            {
                balCell = new TableCell { Padding = new Thickness(0), BorderThickness = new Thickness(0) };
                balCell.Blocks.Add(P("", 12));
            }
            AddRow(meta, party, balCell);
            doc.Blocks.Add(meta);

            var table = MakeTable(30, 164, 64, 52, 52, 68, 80, 52, 52, 96);
            string[] heads = { "#", "Medicine", "Pack", "QTY-P", "QTY-L", "FREE", "Rate", "Disc", "GST", "Amount" };
            var headCells = new TableCell[heads.Length];
            for (int i = 0; i < heads.Length; i++)
                headCells[i] = Cell(heads[i], 12.5, true,
                    i >= 3 ? TextAlignment.Right : TextAlignment.Left, Ui.White, Ui.Teal700);
            AddRow(table, headCells);
            for (int i = 0; i < bill.Lines.Count; i++)
            {
                var l = bill.Lines[i];
                Brush bg = i % 2 == 1 ? Ui.Mint50 : null;
                // Lamba naam/pack khaane ke andar wrap ho, bina
                // space wala lafz bahar na nikle; bare number
                // font chhota karke ek line mein fit hon.
                AddRow(table,
                    Cell((i + 1).ToString(), 13.5, false, TextAlignment.Left, null, bg, 20),
                    Cell(BreakLongWords(l.Name ?? "", 22), 13.5, true, TextAlignment.Left, null, bg),
                    Cell(BreakLongWords(!string.IsNullOrEmpty(l.Pack) ? l.Pack
                        : (l.UnitsPerPack > 1 ? "x" + l.UnitsPerPack : ""), 9), 13,
                        false, TextAlignment.Left, null, bg),
                    Cell(l.PackQty.ToString(), 13.5, false, TextAlignment.Right, null, bg, 42),
                    Cell(l.LooseQty.ToString(), 13.5, false, TextAlignment.Right, null, bg, 42),
                    Cell(l.FreeLooseQty > 0 ? "+" + (l.UnitsOut - l.UnitsSold) + " loose" : l.FreeQty > 0 ? "+" + l.FreeQty + " free" : "—",
                        13.5, l.FreeQty > 0, TextAlignment.Right,
                        l.FreeQty > 0 ? Ui.Teal700 : null, bg, 58),
                    Cell(Ui.Num(l.Rate), 13.5, false, TextAlignment.Right, null, bg, 70),
                    Cell(l.DiscountText.Length > 0 ? l.DiscountText : "—",
                        13.5, false, TextAlignment.Right, null, bg, 42),
                    Cell(l.GstPct > 0 ? Gst.Text(l.GstPct) : "—",
                        13.5, l.GstPct > 0, TextAlignment.Right, null, bg, 42),
                    Cell(Ui.Num(l.Amount), 13.5, true, TextAlignment.Right, null, bg, 86));
            }
            doc.Blocks.Add(table);

            // Totals right side par, TOTAL band ke sath.
            var sums = MakeTable(386, 170, 150);
            sums.Margin = new Thickness(0, 12, 0, 0);
            // Bill discount % thermal jesa hi (save shuda, warna
            // purane bills par amount se hisaab).
            decimal billDiscPct = bill.DiscountPct;
            if (billDiscPct <= 0 && bill.Discount > 0
                && !bill.Lines.Exists(x => x.DiscountPct > 0 || x.DiscountPct2 > 0)
                && bill.Gross + bill.SalesTax > 0)
                billDiscPct = Math.Round(bill.Discount / (bill.Gross + bill.SalesTax) * 100m, 2);
            AddSumRow(sums, "Gross", Ui.Rs(bill.Gross),
                "Total Items: " + bill.Lines.Count);
            // Discount hamesha (thermal jesa), % ke sath; item +
            // bill dono hon to alag rows taake % gumrah na kare.
            decimal billDiscPart;
            if (PrintLayout.DiscountSplit(bill.Discount,
                    bill.ItemDiscountTotal, out billDiscPart))
            {
                AddSumRow(sums, "Item Discount", "−" + Ui.Rs(bill.ItemDiscountTotal));
                AddSumRow(sums, billDiscPct > 0
                    ? "Bill Discount " + billDiscPct.ToString("0.##", CultureInfo.InvariantCulture) + "%"
                    : "Bill Discount", "−" + Ui.Rs(billDiscPart));
            }
            else
                AddSumRow(sums, billDiscPct > 0
                    ? "Discount " + billDiscPct.ToString("0.##", CultureInfo.InvariantCulture) + "%"
                    : "Discount", "−" + Ui.Rs(bill.Discount));
            if (bill.SalesTax > 0) AddSumRow(sums, "Sales Tax (S.Tax)", Ui.Rs(bill.SalesTax));
            if (bill.GstAmount > 0) AddSumRow(sums, Gst.Label(bill.GstPct), Ui.Rs(bill.GstAmount));
            var bandL = new TableCell(P("TOTAL", 13, true, TextAlignment.Left, Ui.White, 0))
            {
                Background = Ui.Teal900,
                Padding = new Thickness(14, 12, 4, 12),
                BorderThickness = new Thickness(0)
            };
            string totalText = Ui.Rs(bill.Total);
            var bandV = new TableCell(P(totalText,
                FitSize(totalText, 24, 132, true),
                true, TextAlignment.Right, Ui.White, 0))
            {
                Background = Ui.Teal900,
                Padding = new Thickness(4, 8, 14, 8),
                BorderThickness = new Thickness(0)
            };
            var spacer = new TableCell(P("", 12)) { BorderThickness = new Thickness(0), Padding = new Thickness(0) };
            AddRow(sums, spacer, bandL, bandV);
            if (bill.PartyId.HasValue)
            {
                decimal due = bill.Total - bill.Paid;
                if (partyBalance.HasValue)
                    AddSumRow(sums, "Previous Balance", Ui.Rs(partyBalance.Value - due));
                AddSumRow(sums, "This Bill", Ui.Rs(bill.Total));
                AddSumRow(sums, "Paid", Ui.Rs(bill.Paid));
                if (partyBalance.HasValue)
                {
                    var nl = BareCell("New Balance", 16, true, TextAlignment.Left, Ui.Teal800);
                    nl.Padding = new Thickness(4, 8, 4, 4);
                    nl.BorderBrush = Ui.Teal700;
                    nl.BorderThickness = new Thickness(0, 2, 0, 0);
                    string newBalText = Ui.Rs(partyBalance.Value);
                    var nv = BareCell(newBalText, FitSize(newBalText, 18, 142, true),
                        true, TextAlignment.Right, Ui.Teal800);
                    nv.Padding = new Thickness(4, 8, 4, 4);
                    nv.BorderBrush = Ui.Teal700;
                    nv.BorderThickness = new Thickness(0, 2, 0, 0);
                    var sp2 = new TableCell(P("", 12)) { BorderThickness = new Thickness(0), Padding = new Thickness(0) };
                    AddRow(sums, sp2, nl, nv);
                }
                else AddSumRow(sums, "Baqaya", Ui.Rs(due));
            }
            else if (bill.Cash > 0)
            {
                AddSumRow(sums, "Cash mila", Ui.Rs(bill.Cash));
                decimal cashAmt;
                PrintLayout.CashIsDue(bill.Cash, bill.Total, out cashAmt);
                AddSumRow(sums, "Baqaya", Ui.Rs(cashAmt));
            }
            doc.Blocks.Add(sums);

            if (bill.Status == "Returned")
                doc.Blocks.Add(P("*** RETURNED ***", 16, true, TextAlignment.Center, Ui.B("#B42318"), 6));

            // Return notes thermal parchi wale hi — A4 par pehle
            // thay hi nahi, customer ko shartein nahi milti theen.
            var notes = new TableCell { Padding = new Thickness(0), BorderThickness = new Thickness(0) };
            notes.Blocks.Add(P("Note:", 13, true, TextAlignment.Left, Ui.Teal900, 3));
            notes.Blocks.Add(P("1.  Items will be returned with cash memo within 7 days.",
                12.5, false, TextAlignment.Left, Ui.Muted, 2));
            notes.Blocks.Add(P("2.  Inhaler / loose tablets / fridge items will not be returned.",
                12.5, false, TextAlignment.Left, Ui.Muted, 0));
            var noteTable = MakeTable(706);
            noteTable.Margin = new Thickness(0, 22, 0, 0);
            AddRow(noteTable, notes);
            doc.Blocks.Add(noteTable);

            var sign = MakeTable(353, 353);
            sign.Margin = new Thickness(0, 34, 0, 0);
            AddRow(sign,
                BareCell(string.IsNullOrEmpty(bill.UserName) ? "" : "Prepared by: " + BreakLongWords(bill.UserName, 40),
                    13, false, TextAlignment.Left, Ui.Muted),
                BareCell("Signature: ____________________", 13, false, TextAlignment.Right, Ui.Muted));
            doc.Blocks.Add(sign);

            return doc;
        }

        // ---------------- Purchase print (A4 landscape) ----------------
        // FAISAL (Madina invoice): columns usi tartib mein —
        // Product ID, Qty, Bonus, Product Name, Pack, Batch No,
        // Exp Date, TP Rate, Discount %, GST, Value.
        // Advance tax nahi lagta, is liye column bhi nahi.
        public static void PreviewPurchase(PurchaseRecord pur)
        {
            var viewer = new FlowDocumentPageViewer
            {
                Foreground = Ui.DarkInk,
                Background = Ui.Bg,
                BorderThickness = new Thickness(0),
                Document = BuildPurchaseA4(pur, App.PharmacyName)
            };
            // Title halki Bg par hai — safed text nazar hi nahi ata
            // tha; bill preview ki tarah Ink.
            var head = Ui.T("Purchase #" + pur.Id + " — Print Preview",
                20, true, Ui.Ink, true);
            head.Margin = new Thickness(16, 12, 16, 10);
            var print = Ui.Btn("Print Karen");
            print.MinWidth = 170; print.MinHeight = 48;
            var close = Ui.Btn("Band Karen (Esc)", "GhostBtn");
            close.MinHeight = 48;
            close.Margin = new Thickness(0, 0, 10, 0);
            string picked = PickPrinterName(false);
            var printerLabel = Ui.T(picked != null
                ? "Printer: " + picked : "Printer set nahi hai",
                13.5, false, picked != null ? Ui.Muted : Ui.Red, true);
            printerLabel.VerticalAlignment = VerticalAlignment.Center;
            printerLabel.Margin = new Thickness(0, 0, 14, 0);
            var bar = Ui.Row(printerLabel, close, print);
            bar.HorizontalAlignment = HorizontalAlignment.Right;
            bar.Margin = new Thickness(16, 10, 16, 12);
            var panel = new DockPanel();
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            DockPanel.SetDock(bar, Dock.Bottom);
            panel.Children.Add(bar);
            panel.Children.Add(viewer);
            var win = Ui.MakeDialog("Purchase #" + pur.Id + " — Print Preview",
                panel, 1080, 640);
            win.MaxHeight = SystemParameters.WorkArea.Height - 12;
            win.MaxWidth = SystemParameters.WorkArea.Width - 12;
            bool printing = false;
            Action doPrint = null;
            doPrint = delegate
            {
                if (printing) return;
                printing = true;
                try
                {
                    string name = PickPrinterName(false);
                    if (name == null)
                    {
                        printing = false;
                        Ui.Info("Printer set nahi hai.\n\nIs PC par koi asal printer nahi mila — sirf PDF wala hai.\n\nPrinter laga kar on karen, phir Print dabayen. Purchase save hai, sirf print reh gaya hai.");
                        return;
                    }
                    using (var server = new LocalPrintServer())
                    using (var queue = server.GetPrintQueue(name))
                    {
                        var dlg = new PrintDialog { PrintQueue = queue };
                        try
                        {
                            dlg.PrintTicket.PageMediaSize =
                                new PageMediaSize(PageMediaSizeName.ISOA4);
                            dlg.PrintTicket.PageOrientation =
                                PageOrientation.Landscape;
                            dlg.PrintTicket.PageScalingFactor = 100;
                        }
                        catch { }
                        dlg.PrintDocument(
                            ((IDocumentPaginatorSource)BuildPurchaseA4(pur, App.PharmacyName)).DocumentPaginator,
                            "Purchase #" + pur.Id);
                    }
                    win.DialogResult = true;
                }
                catch (Exception ex)
                {
                    Ui.LogError(ex);
                    printing = false;
                    if (Ui.Confirm("Print nahi ho saka. Printer on hai aur paper laga hai?\n\nPurchase save hai, sirf print reh gaya hai. Dobara koshish karen?"))
                        doPrint();
                    return;
                }
                printing = false;
            };
            print.Click += delegate { doPrint(); };
            close.Click += delegate { win.DialogResult = false; };
            win.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { win.DialogResult = false; e.Handled = true; }
                else if (e.Key == Key.P &&
                         (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                { doPrint(); e.Handled = true; }
            };
            win.Loaded += delegate { print.Focus(); };
            win.ShowDialog();
        }

        public static FlowDocument BuildPurchaseA4(PurchaseRecord pur, string pharmacy)
        {
            var doc = new FlowDocument
            {
                Foreground = Ui.DarkInk,
                Background = Ui.White,
                PageWidth = 1123,              // A4 landscape at 96dpi
                PageHeight = 794,
                PagePadding = new Thickness(36),
                ColumnWidth = 1051,
                FontFamily = new FontFamily("Segoe UI"),
                FontSize = 13
            };
            var header = MakeTable(651, 400);
            var brand = new TableCell
            {
                Background = Ui.Teal800,
                Padding = new Thickness(20, 14, 12, 14),
                BorderThickness = new Thickness(0)
            };
            brand.Blocks.Add(P(string.IsNullOrWhiteSpace(pharmacy)
                    ? "+" : "+  " + BreakLongWords(pharmacy.Trim(), 40),
                24, true, TextAlignment.Left, Ui.White, 2));
            brand.Blocks.Add(P("Supplier: " +
                BreakLongWords(pur.SupplierName ?? "", 60),
                14, false, TextAlignment.Left, Ui.OnTealMuted, 0));
            var inv = new TableCell
            {
                Background = Ui.Teal800,
                Padding = new Thickness(12, 14, 20, 14),
                BorderThickness = new Thickness(0)
            };
            inv.Blocks.Add(P("PURCHASE INVOICE", 12, true,
                TextAlignment.Right, Ui.OnTealMuted, 2));
            inv.Blocks.Add(P("Purchase #" + pur.Id, 21, true,
                TextAlignment.Right, Ui.White, 1));
            inv.Blocks.Add(P(pur.Date.ToString("dd MMM yyyy, h:mm tt"),
                13, false, TextAlignment.Right, Ui.OnTealMuted, 0));
            AddRow(header, brand, inv);
            doc.Blocks.Add(header);

            var table = MakeTable(70, 52, 54, 232, 76, 130, 92, 96, 78, 60, 111);
            table.Margin = new Thickness(0, 16, 0, 0);
            string[] heads = { "Product ID", "Qty", "Bonus", "Product Name",
                "Pack", "Batch No", "Exp Date", "TP Rate", "Discount %",
                "GST", "Value" };
            var headCells = new TableCell[heads.Length];
            for (int i = 0; i < heads.Length; i++)
                headCells[i] = Cell(heads[i], 12, true,
                    i == 3 || i == 4 || i == 5 || i == 6
                        ? TextAlignment.Left : TextAlignment.Right,
                    Ui.White, Ui.Teal700);
            AddRow(table, headCells);
            for (int i = 0; i < pur.Lines.Count; i++)
            {
                var l = pur.Lines[i];
                Brush bg = i % 2 == 1 ? Ui.Mint50 : null;
                string pid = !string.IsNullOrWhiteSpace(l.ProductCode)
                    ? l.ProductCode : l.MedicineId.ToString();
                string pack = !string.IsNullOrEmpty(l.Pack) ? l.Pack
                    : (l.UnitsPerPack > 1 ? "x" + l.UnitsPerPack : "—");
                AddRow(table,
                    Cell(pid, 12.5, false, TextAlignment.Right, null, bg, 60),
                    Cell(l.PaidText, 12.5, false,
                        TextAlignment.Right, null, bg, 44),
                    Cell(l.BonusText == "" ? "—" : l.BonusText, 12.5,
                        l.FreeQty > 0, TextAlignment.Right, null, bg, 44),
                    Cell(BreakLongWords(l.Name ?? "", 34), 13, true,
                        TextAlignment.Left, null, bg),
                    Cell(BreakLongWords(pack, 11), 12.5, false,
                        TextAlignment.Left, null, bg),
                    Cell(BreakLongWords(l.BatchNo ?? "—", 18), 12.5, false,
                        TextAlignment.Left, null, bg),
                    Cell(l.Expiry.HasValue
                        ? l.Expiry.Value.ToString("dd MMM yyyy") : "—",
                        12.5, false, TextAlignment.Left, null, bg, 82),
                    Cell(RateNum(l.CostRate), 12.5, false,
                        TextAlignment.Right, null, bg, 86),
                    Cell(l.DiscountText.Length > 0 ? l.DiscountText : "—",
                        12.5, false, TextAlignment.Right, null, bg, 68),
                    Cell(l.GstPct > 0 ? Gst.Text(l.GstPct) : "—", 12.5,
                        l.GstPct > 0, TextAlignment.Right, null, bg, 50),
                    Cell(Ui.Num(l.Value), 13, true,
                        TextAlignment.Right, null, bg, 101));
            }
            doc.Blocks.Add(table);

            var sums = MakeTable(651, 200, 200);
            sums.Margin = new Thickness(0, 14, 0, 0);
            AddPurchaseSum(sums, "Gross", Ui.Rs(pur.Gross),
                "Total Items: " + pur.Lines.Count);
            if (pur.Discount > 0)
                AddPurchaseSum(sums, pur.DiscountPct > 0
                    ? "Discount (poori purchase " +
                      pur.DiscountPct.ToString("0.##", CultureInfo.InvariantCulture) + "%)"
                    : "Discount", "−" + Ui.Rs(pur.Discount));
            if (pur.GstAmount > 0)
                AddPurchaseSum(sums, Gst.Label(pur.GstPct), Ui.Rs(pur.GstAmount));
            var bandL = new TableCell(P("NET", 13, true, TextAlignment.Left, Ui.White, 0))
            {
                Background = Ui.Teal900,
                Padding = new Thickness(14, 10, 4, 10),
                BorderThickness = new Thickness(0)
            };
            string netText = Ui.Rs(pur.Total);
            var bandV = new TableCell(P(netText, FitSize(netText, 22, 182, true),
                true, TextAlignment.Right, Ui.White, 0))
            {
                Background = Ui.Teal900,
                Padding = new Thickness(4, 8, 14, 8),
                BorderThickness = new Thickness(0)
            };
            var spacer = new TableCell(P("", 12))
            { BorderThickness = new Thickness(0), Padding = new Thickness(0) };
            AddRow(sums, spacer, bandL, bandV);
            AddPurchaseSum(sums, "Paid", Ui.Rs(pur.Paid));
            if (pur.Baqi != 0) AddPurchaseSum(sums, "Baqi", Ui.Rs(pur.Baqi));
            doc.Blocks.Add(sums);
            return doc;
        }

        private static void AddPurchaseSum(Table sums, string label,
            string value, string left = "")
        {
            var spacer = BareCell(left, 14, true, TextAlignment.Left, Ui.Teal900);
            spacer.Padding = new Thickness(0, 3, 4, 3);
            var l = BareCell(label, FitSize(label, 14, 192, false),
                false, TextAlignment.Left, Ui.Muted);
            l.Padding = new Thickness(4, 3, 4, 3);
            var v = BareCell(value, FitSize(value, 14, 192, true),
                true, TextAlignment.Right);
            v.Padding = new Thickness(4, 3, 4, 3);
            AddRow(sums, spacer, l, v);
        }

        private static void AddSumRow(Table sums, string label, string value,
            string left = "")
        {
            // Bara Rs amount / lamba label khaane mein fit ho —
            // pehle fixed 14.5 tha, lakhon wala amount wrap ho
            // jata tha. Label khaana 170, value 150 (padding 8).
            var spacer = BareCell(left, 14.5, true, TextAlignment.Left, Ui.Teal900);
            spacer.Padding = new Thickness(0, 3, 4, 3);
            var l = BareCell(label, FitSize(label, 14.5, 162, false),
                false, TextAlignment.Left, Ui.Muted);
            l.Padding = new Thickness(4, 3, 4, 3);
            var v = BareCell(value, FitSize(value, 14.5, 142, true),
                true, TextAlignment.Right);
            v.Padding = new Thickness(4, 3, 4, 3);
            AddRow(sums, spacer, l, v);
        }
    }
}
