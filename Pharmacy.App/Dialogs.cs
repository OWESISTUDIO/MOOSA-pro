using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pharmacy.Core;

namespace Pharmacy.App
{
    public class DialogField
    {
        public string Label;
        public string Value = "";
        public bool Password;
        public DialogField(string label, string value = "", bool password = false)
        {
            Label = label; Value = value ?? ""; Password = password;
        }
    }

    public static class Dialogs
    {
        // Simple labelled-input dialog. Returns values in field order, or null if cancelled.
        public static string[] Ask(string title, string okText, params DialogField[] fields)
        {
            return AskMore(title, okText, null, fields);
        }

        public static string[] AskMore(string title, string okText, Action<string[]> saveNext, params DialogField[] fields)
        {
            var boxes = new List<Control>();
            var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            panel.Children.Add(Ui.T(title, 20, true, Ui.Ink, true));
            panel.Children.Add(new Border { Height = 12 });

            // Zyada fields hon to do columns — window lambi deewaar nahi banti,
            // medicine dialog jesi shakal rehti hai.
            bool twoCol = fields.Length >= 4;
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            if (twoCol) grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < fields.Length; i++)
            {
                var f = fields[i];
                Control box;
                if (f.Password)
                    box = new PasswordBox { Password = f.Value, MinHeight = 42 };
                else
                {
                    var tb = Ui.Input(f.Value);
                    tb.MinHeight = 42;
                    box = tb;
                }
                boxes.Add(box);
                var field = Ui.Field(f.Label, box);
                if (twoCol)
                {
                    if (i % 2 == 0) { grid.RowDefinitions.Add(new RowDefinition()); field.Margin = new Thickness(0, 0, 12, 8); }
                    Grid.SetRow(field, i / 2);
                    Grid.SetColumn(field, i % 2);
                }
                else
                {
                    grid.RowDefinitions.Add(new RowDefinition());
                    Grid.SetRow(field, i);
                }
                grid.Children.Add(field);
            }
            panel.Children.Add(grid);

            var ok = Ui.Btn(okText);
            ok.MinWidth = 140; ok.MinHeight = 46;
            var cancel = Ui.Btn("Band Karen", "GhostBtn");
            cancel.MinWidth = 110; cancel.MinHeight = 46;
            cancel.Margin = new Thickness(0, 0, 10, 0);
            var btnRow = Ui.Row(cancel, ok);
            btnRow.HorizontalAlignment = HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(btnRow);

            int rows = twoCol ? (fields.Length + 1) / 2 : fields.Length;
            var win = Ui.MakeDialog(title, Ui.Card(panel, 4),
                twoCol || saveNext != null ? 640 : 460, 175 + rows * 82);
            win.ResizeMode = ResizeMode.NoResize;
            win.SizeToContent = SizeToContent.Height;
            win.MaxHeight = SystemParameters.WorkArea.Height - 16;
            Ui.AttachArrowNav(panel);
            string[] result = null;
            Func<string[]> collect = delegate
            {
                var values = new string[boxes.Count];
                for (int i = 0; i < boxes.Count; i++)
                {
                    var tb = boxes[i] as TextBox;
                    var pb = boxes[i] as PasswordBox;
                    values[i] = tb != null ? tb.Text.Trim() : (pb != null ? pb.Password : "");
                }
                return values;
            };
            Action submit = delegate { result = collect(); win.DialogResult = true; };
            if (saveNext != null)
            {
                var next = Ui.Btn("Save + Add Next");
                next.MinHeight = 46;
                next.Margin = new Thickness(10,0,0,0);
                next.ToolTip = "Ctrl+Enter";
                btnRow.Children.Add(next);
                Action more = delegate
                {
                    try { saveNext(collect()); }
                    catch (Exception ex) { Ui.Err(ex); return; }
                    for (int i=0; i<boxes.Count; i++)
                    {
                        if (boxes[i] is TextBox) ((TextBox)boxes[i]).Text = fields[i].Value;
                        else ((PasswordBox)boxes[i]).Clear();
                    }
                    boxes[0].Focus();
                };
                next.Click += delegate { more(); };
                win.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control)
                    { e.Handled = true; more(); }
                };
            }
            ok.Click += delegate { submit(); };
            cancel.Click += delegate { win.DialogResult = false; };
            win.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { win.DialogResult = false; e.Handled = true; }
                else if (e.Key == Key.Enter && boxes.Count > 0 &&
                         e.OriginalSource == boxes[boxes.Count - 1])
                { submit(); e.Handled = true; }
            };
            win.Loaded += delegate
            {
                if (boxes.Count > 0) boxes[0].Focus();
                var first = boxes.Count > 0 ? boxes[0] as TextBox : null;
                if (first != null) first.SelectAll();
            };
            return win.ShowDialog() == true ? result : null;
        }


        // First-run shop setup (Admin): name / address / phone, printed on bills.
        public static bool SetupPharmacy()
        {
            string existingName = App.Db.GetSetting("pharmacy_name", "");
            if (existingName == "City Pharmacy") existingName = ""; // purana default, asal naam nahi
            var name = Ui.Input(existingName, 17);
            name.MinHeight = 46;
            var address = Ui.Input(App.Db.GetSetting("pharmacy_address", ""), 16);
            address.MinHeight = 46;
            var phone = Ui.Input(App.Db.GetSetting("pharmacy_phone", ""), 16);
            phone.MinHeight = 46;
            var panel = new StackPanel { Margin = new Thickness(22, 18, 22, 18) };
            panel.Children.Add(Ui.T("MOOSApro", 26, true, Ui.Ink));
            panel.Children.Add(Ui.T("Khush aamdeed! Apni pharmacy ki maloomat likhen — ye bill par print hongi. Naam na rakhna chahen to khaali chhor den.",
                15, false, Ui.Muted, true));
            panel.Children.Add(new Border { Height = 16 });
            panel.Children.Add(Ui.Field("Pharmacy ka naam (optional)", name));
            panel.Children.Add(Ui.Field("Address", address));
            panel.Children.Add(Ui.Field("Phone", phone));
            var save = Ui.Btn("Save Karen");
            save.MinWidth = 170; save.MinHeight = 52; save.FontSize = 17;
            var skip = Ui.Btn("Baad me (Skip)", "GhostBtn");
            skip.MinHeight = 52; skip.Margin = new Thickness(0, 0, 10, 0);
            var row = Ui.Row(skip, save);
            row.HorizontalAlignment = HorizontalAlignment.Right;
            row.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(row);
            var win = Ui.MakeDialog("MOOSApro — Pharmacy Setup", Ui.Card(panel, 4), 500, 480);
            win.ResizeMode = ResizeMode.NoResize;
            win.SizeToContent = SizeToContent.Height;
            win.MaxHeight = SystemParameters.WorkArea.Height - 16;
            bool saved = false;
            Ui.AttachArrowNav(panel, delegate { save.RaiseEvent(
                new RoutedEventArgs(Button.ClickEvent)); });
            save.Click += delegate
            {
                try
                {
                    // Naam optional hai: khaali bhi save hota hai, setup mukammal.
                    App.Db.SetSetting("pharmacy_name", name.Text.Trim());
                    App.Db.SetSetting("pharmacy_address", address.Text.Trim());
                    App.Db.SetSetting("pharmacy_phone", phone.Text.Trim());
                    App.Db.SetSetting("pharmacy_setup_done", "1");
                    saved = true;
                    win.DialogResult = true;
                }
                catch (Exception ex) { Ui.Err(ex); }
            };
            skip.Click += delegate { win.DialogResult = false; };
            win.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { win.DialogResult = false; e.Handled = true; }
            };
            win.Loaded += delegate { name.Focus(); name.SelectAll(); };
            win.ShowDialog();
            return saved;
        }

        public class RateRowVm : Vm
        {
            public RateHistoryRow Row;
            public string DateText { get { return Row.Date.ToString("dd MMM yyyy"); } }
            public string BillText { get { return "#" + Row.BillNo; } }
            public string QtyText { get { return Row.QtyText; } }
            public string RateText { get { return Ui.Rs(Row.Rate); } }
            public string DiscText { get { string s = Discounts.Text(Row.DiscountPct, Row.DiscountPct2); return s.Length > 0 ? s : "—"; } }
        }

        // F9 (F6 bhi): previous rates for this party + medicine. Returns chosen row or null.
        public static RateHistoryRow RateHistory(long partyId, string partyName, long medicineId, string medicineName)
        {
            List<RateHistoryRow> rows;
            try { rows = App.Db.RateHistory(partyId, medicineId, 50); }
            catch (Exception ex) { Ui.Err(ex); return null; }
            if (rows.Count == 0)
            {
                Ui.Info("Is party ko ye dawai pehle kabhi nahi di — rate history khaali hai.");
                return null;
            }
            var vms = new List<RateRowVm>();
            foreach (var r in rows) vms.Add(new RateRowVm { Row = r });

            var grid = Ui.Grid(
                Ui.Col("Date", "DateText", 124),
                Ui.Col("Bill", "BillText", 76),
                Ui.Col("Qty (P/L)", "QtyText", 168, null, true),
                Ui.Col("Rate", "RateText", 124, null, true),
                Ui.Col("Disc", "DiscText", 76, null, true));
            grid.ItemsSource = vms;
            grid.SelectedIndex = 0;

            var panel = new DockPanel { Margin = new Thickness(22) };
            var head = Ui.Col(
                Ui.T("Rate History — " + medicineName, 20, true, Ui.Ink, true),
                Ui.T(partyName + " ko pehle ye rates diye thay. Enter ya double-click se rate bill par lag jayega.",
                    14, false, Ui.Muted, true));
            head.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);

            var apply = Ui.Btn("Ye Rate Lagayen (Enter)");
            apply.MinHeight = 48;
            var close = Ui.Btn("Band Karen (Esc)", "GhostBtn");
            close.MinHeight = 48;
            close.Margin = new Thickness(0, 0, 10, 0);
            var btnRow = Ui.Row(close, apply);
            btnRow.HorizontalAlignment = HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 14, 0, 0);
            DockPanel.SetDock(btnRow, Dock.Bottom);
            panel.Children.Add(btnRow);
            panel.Children.Add(Ui.Card(grid, 6));

            var win = Ui.MakeDialog("Rate History (F9)", panel, 660, 520);
            win.MaxHeight = SystemParameters.WorkArea.Height - 16;
            RateHistoryRow chosen = null;
            Action pick = delegate
            {
                var vm = grid.SelectedItem as RateRowVm;
                if (vm == null) return;
                chosen = vm.Row;
                win.DialogResult = true;
            };
            apply.Click += delegate { pick(); };
            close.Click += delegate { win.DialogResult = false; };
            grid.MouseDoubleClick += delegate { pick(); };
            win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { pick(); e.Handled = true; }
                else if (e.Key == Key.Escape) { win.DialogResult = false; e.Handled = true; }
            };
            win.Loaded += delegate { grid.Focus(); };
            return win.ShowDialog() == true ? chosen : null;
        }

        public class PurchaseRateRowVm : Vm
        {
            public PurchaseRateHistoryRow Row;
            public string DateText { get { return Row.Date.ToString("dd MMM yyyy"); } }
            public string SupplierText
            { get { return string.IsNullOrEmpty(Row.SupplierName) ? "—" : Row.SupplierName; } }
            public string QtyText { get { return Row.QtyText; } }
            public string RateText { get { return Ui.Rs(Row.CostRate) + " " + Row.RateUnitText; } }
            // F8 TP (FAISAL): Retail, TP rate, TP% discount —
            // pack price ke sath 1 item price bhi (100 = 12,370,
            // 1 item 123.7).
            public string RetailText
            {
                get
                {
                    if (Row.RetailRate <= 0) return "—";
                    string per = Ui.PerItemText(Row.RetailRate, Row.UnitsPerPack);
                    return Ui.Num(Row.RetailRate) + (per.Length > 0 ? "\n" + per : "");
                }
            }
            public string TpRateText
            {
                get
                {
                    string per = Row.IsBox
                        ? Ui.PerItemText(Row.CostRate, Row.UnitsPerPack)
                        : Ui.Num(Row.TpPerLoose) + "/item";
                    return Ui.Num(Row.CostRate) + " " + Row.RateUnitText +
                           "\n" + per;
                }
            }
            public string TpPctText { get { return DiscText; } }
            public string DiscText
            {
                get
                {
                    string s = Discounts.Text(Row.DiscountPct, Row.DiscountPct2);
                    if (Row.GstPct > 0)
                        s = (s.Length > 0 ? s + " · " : "") + "GST " + Gst.Text(Row.GstPct);
                    if (Row.WholeDiscountPct > 0)
                        s = (s.Length > 0 ? s + " + " : "") +
                            Row.WholeDiscountPct.ToString("0.##") + "% poori";
                    return s.Length > 0 ? s : "—";
                }
            }
            public string AmountText { get { return Row.Amount > 0 ? Ui.Rs(Row.Amount) : "—"; } }
        }

        // F8: selected dawai ki purchase rate history — har
        // purchase, latest sab se oopar. Sirf dekhne ke liye hai,
        // bill ka rate nahi badalta.
        public static void PurchaseRateHistory(long medicineId, string medicineName)
        {
            List<PurchaseRateHistoryRow> rows;
            try { rows = App.Db.PurchaseRateHistory(medicineId, 200); }
            catch (Exception ex) { Ui.Err(ex); return; }
            if (rows.Count == 0)
            {
                Ui.Info("Is dawai ki abhi koi purchase nahi hui — purchase rate history khaali hai.");
                return;
            }
            var vms = new List<PurchaseRateRowVm>();
            foreach (var r in rows) vms.Add(new PurchaseRateRowVm { Row = r });

            var grid = Ui.Grid(
                Ui.Col("Date", "DateText", 124),
                Ui.Col("Supplier", "SupplierText", 0),
                Ui.Col("Qty", "QtyText", 140, null, true),
                Ui.Col("Retail", "RetailText", 132, null, true),
                Ui.Col("TP Rate", "TpRateText", 152, null, true),
                Ui.Col("TP % Discount", "TpPctText", 150, null, true),
                Ui.Col("Amount", "AmountText", 124, null, true));
            grid.ItemsSource = vms;
            grid.SelectedIndex = 0;

            var latest = rows[0];
            var panel = new DockPanel { Margin = new Thickness(22) };
            var head = Ui.Col(
                Ui.T("TP Rate — " + medicineName, 20, true, Ui.Ink, true),
                Ui.T(Ui.TpText(latest.RetailRate, latest.TpRate, latest.UnitsPerPack),
                    16, true, Ui.Ink, true),
                Ui.T("Latest TP rate: " + Ui.Rs(latest.CostRate) + " " + latest.RateUnitText +
                     "  ·  " + Ui.Num(latest.TpPerLoose) + "/item" +
                     "  (" + latest.Date.ToString("dd MMM yyyy") + ")" +
                     "  ·  Har purchase neeche hai, latest sab se oopar.",
                    14, false, Ui.Muted, true));
            head.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);

            var close = Ui.Btn("Band Karen (Esc)");
            close.MinHeight = 48;
            var btnRow = Ui.Row(close);
            btnRow.HorizontalAlignment = HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 14, 0, 0);
            DockPanel.SetDock(btnRow, Dock.Bottom);
            panel.Children.Add(btnRow);
            panel.Children.Add(Ui.Card(grid, 6));

            var win = Ui.MakeDialog("TP Rate History (F8)", panel, 980, 560);
            win.MaxHeight = SystemParameters.WorkArea.Height - 16;
            close.Click += delegate { win.DialogResult = false; };
            win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape || e.Key == Key.Enter)
                { win.DialogResult = false; e.Handled = true; }
            };
            win.Loaded += delegate { grid.Focus(); };
            win.ShowDialog();
        }

        public class BillLineVm2 : Vm
        {
            public BillLine Line;
            public int Index { get; set; }
            public string Name { get { return Line.Name; } }
            public string Pack { get { return !string.IsNullOrEmpty(Line.Pack) ? Line.Pack : (Line.UnitsPerPack > 1 ? "x" + Line.UnitsPerPack : ""); } }
            public string QtyText { get { return Line.QtyText; } }
            public string RateText
            {
                get
                {
                    string per = Ui.PerItemText(Line.Rate, Line.UnitsPerPack);
                    return Ui.Num(Line.Rate) + (per.Length > 0 ? "\n" + per : "");
                }
            }
            public string DiscText { get { return Line.DiscountText.Length > 0 ? Line.DiscountText : "—"; } }
            public string GstText { get { return Line.GstPct > 0 ? Gst.Text(Line.GstPct) : "—"; } }
            public string AmountText { get { return Ui.Rs(Line.Amount); } }
        }

        // Read-only bill view (Previous Bills -> View).
        public static void ViewBill(BillRecord bill)
        {
            var vms = new List<BillLineVm2>();
            for (int i = 0; i < bill.Lines.Count; i++)
                vms.Add(new BillLineVm2 { Line = bill.Lines[i], Index = i + 1 });

            var grid = Ui.Grid(
                Ui.Col("#", "Index", 40),
                Ui.Col("Medicine", "Name", 0),
                Ui.Col("Pack", "Pack", 84),
                Ui.Col("Qty (P/L)", "QtyText", 172, null, true),
                Ui.Col("Rate", "RateText", 124, null, true),
                Ui.Col("Disc", "DiscText", 72, null, true),
                Ui.Col("GST", "GstText", 64, null, true),
                Ui.Col("Amount", "AmountText", 128, null, true));
            grid.ItemsSource = vms;

            string who = !string.IsNullOrEmpty(bill.PartyName) ? bill.PartyName
                : (!string.IsNullOrEmpty(bill.CustomerName) ? bill.CustomerName : "Walk-in");
            var panel = new DockPanel { Margin = new Thickness(22) };
            var head = Ui.Col(
                Ui.T("Bill #" + bill.BillNo + "  ·  " + who, 20, true, Ui.Ink, true),
                Ui.T(bill.Date.ToString("dd MMM yyyy h:mm tt") + "  ·  " +
                     (bill.Type == BillType.Wholesale ? "Wholesale" : "Walk-in") +
                     "  ·  " + (bill.UserName ?? "") +
                     (bill.Status == "Returned" ? "  ·  RETURNED" : ""), 14, false, Ui.Muted, true));
            head.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);

            var totals = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            totals.Children.Add(TotalRow("Gross", Ui.Rs(bill.Gross)));
            if (bill.Discount > 0) totals.Children.Add(TotalRow("Discount", "−" + Ui.Rs(bill.Discount)));
            if (bill.SalesTax > 0) totals.Children.Add(TotalRow("Sales Tax", Ui.Rs(bill.SalesTax)));
            if (bill.GstAmount > 0) totals.Children.Add(TotalRow(Gst.Label(bill.GstPct), Ui.Rs(bill.GstAmount)));
            totals.Children.Add(TotalRow("TOTAL", Ui.Rs(bill.Total), true));
            totals.Children.Add(TotalRow("Paid", Ui.Rs(bill.Paid)));
            if (bill.Total - bill.Paid != 0) totals.Children.Add(TotalRow("Baqi (Due)", Ui.Rs(bill.Total - bill.Paid)));
            if (bill.Type == BillType.WalkIn && bill.Cash > 0)
            {
                totals.Children.Add(TotalRow("Cash mila", Ui.Rs(bill.Cash)));
                if (bill.Cash - bill.Total != 0)
                    totals.Children.Add(TotalRow(bill.Cash > bill.Total ? "Wapsi (Change)" : "Baqi (cash kam)",
                        Ui.Rs(Math.Abs(bill.Cash - bill.Total))));
            }
            var close = Ui.Btn("Band Karen (Esc)");
            close.MinHeight = 46; close.MinWidth = 180;
            close.HorizontalAlignment = HorizontalAlignment.Right;
            close.Margin = new Thickness(0, 14, 0, 0);
            totals.Children.Add(close);
            DockPanel.SetDock(totals, Dock.Bottom);
            panel.Children.Add(totals);
            panel.Children.Add(Ui.Card(grid, 6));

            var win = Ui.MakeDialog("Bill #" + bill.BillNo, panel, 980, 600);
            win.MaxHeight = SystemParameters.WorkArea.Height - 16;
            close.Click += delegate { win.DialogResult = false; };
            win.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape || e.Key == Key.Enter) { win.DialogResult = false; e.Handled = true; }
            };
            win.Loaded += delegate { close.Focus(); };
            win.ShowDialog();
        }

        public class PurchaseLineVm2 : Vm
        {
            public PurchaseLine Line;
            public int Index { get; set; }
            public string Name { get { return Line.Name; } }
            // Invoice columns (FAISAL): Product ID, Qty, Bonus,
            // Product Name, Pack, Batch No, Exp Date, TP Rate,
            // Discount %, GST, Value. Advance tax nahi.
            public string ProductIdText
            {
                get
                {
                    return !string.IsNullOrWhiteSpace(Line.ProductCode)
                        ? Line.ProductCode : Line.MedicineId.ToString();
                }
            }
            public string QtyOnlyText
            { get { return Line.PaidText; } }
            public string BonusText
            { get { return Line.BonusText == "" ? "—" : Line.BonusText; } }
            public string PackText
            {
                get
                {
                    return !string.IsNullOrEmpty(Line.Pack) ? Line.Pack
                        : (Line.UnitsPerPack > 1 ? "x" + Line.UnitsPerPack : "—");
                }
            }
            public string BatchOnlyText
            { get { return string.IsNullOrEmpty(Line.BatchNo) ? "—" : Line.BatchNo; } }
            public string ExpText
            {
                get
                {
                    return Line.Expiry.HasValue
                        ? Line.Expiry.Value.ToString("dd MMM yyyy") : "—";
                }
            }
            public string ValueText { get { return Ui.Rs(Line.Value); } }
            public string QtyText { get { return Line.QtyText; } }
            public string CostText
            {
                get
                {
                    string per = Line.IsBox
                        ? Ui.PerItemText(Line.CostRate, Line.UnitsPerPack) : "";
                    return Ui.Num(Line.CostRate) + (per.Length > 0 ? "\n" + per : "");
                }
            }
            public string DiscText { get { return Line.DiscountText.Length > 0 ? Line.DiscountText : "—"; } }
            public string GstText { get { return Line.GstPct > 0 ? Gst.Text(Line.GstPct) : "—"; } }
            public string BatchText
            {
                get
                {
                    string b = Line.BatchNo ?? "";
                    if (Line.Expiry.HasValue)
                        b += (b.Length > 0 ? " · " : "") + "Exp " + Line.Expiry.Value.ToString("dd MMM yyyy");
                    return b.Length > 0 ? b : "—";
                }
            }
            public string AmountText { get { return Ui.Rs(Line.Amount); } }
        }

        // Read-only purchase view (Purani Purchases -> View) —
        // modify khole baghair poori tafseel.
        public static void ViewPurchase(PurchaseRecord pur)
        {
            var vms = new List<PurchaseLineVm2>();
            for (int i = 0; i < pur.Lines.Count; i++)
                vms.Add(new PurchaseLineVm2 { Line = pur.Lines[i], Index = i + 1 });
            var grid = Ui.Grid(
                Ui.Col("Product ID", "ProductIdText", 64, null, true),
                Ui.Col("Qty", "QtyOnlyText", 76, null, true),
                Ui.Col("Free", "BonusText", 52, null, true),
                Ui.Col("Product Name", "Name", 0),
                Ui.Col("Pack", "PackText", 64),
                Ui.Col("Batch No", "BatchOnlyText", 104),
                Ui.Col("Exp Date", "ExpText", 92),
                Ui.Col("TP Rate", "CostText", 104, null, true),
                Ui.Col("Discount %", "DiscText", 76, null, true),
                Ui.Col("GST", "GstText", 56, null, true),
                Ui.Col("Value", "ValueText", 112, null, true));
            grid.ItemsSource = vms;
            var panel = new DockPanel { Margin = new Thickness(22) };
            var head = Ui.Col(
                Ui.T("Purchase #" + pur.Id + "  ·  " + (pur.SupplierName ?? ""), 20, true, Ui.Ink, true),
                Ui.T(pur.Date.ToString("dd MMM yyyy h:mm tt"), 14, false, Ui.Muted, true));
            head.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);
            var totals = new StackPanel { Margin = new Thickness(0, 14, 0, 0) };
            totals.Children.Add(TotalRow("Gross", Ui.Rs(pur.Gross)));
            if (pur.Discount > 0)
                totals.Children.Add(TotalRow("Discount" +
                    (pur.DiscountPct > 0 ? " (poori purchase " + pur.DiscountPct.ToString("0.##") + "%)" : ""),
                    "−" + Ui.Rs(pur.Discount)));
            if (pur.GstAmount > 0)
                totals.Children.Add(TotalRow(Gst.Label(pur.GstPct), Ui.Rs(pur.GstAmount)));
            totals.Children.Add(TotalRow("TOTAL", Ui.Rs(pur.Total), true));
            totals.Children.Add(TotalRow("Paid", Ui.Rs(pur.Paid)));
            if (pur.Baqi != 0) totals.Children.Add(TotalRow("Baqi", Ui.Rs(pur.Baqi)));
            var print = Ui.Btn("Print Karen (A4)");
            print.MinHeight = 46; print.MinWidth = 180;
            print.Click += delegate { PrintService.PreviewPurchase(pur); };
            var close = Ui.Btn("Band Karen (Esc)", "GhostBtn");
            close.MinHeight = 46; close.MinWidth = 180;
            close.Margin = new Thickness(10, 0, 0, 0);
            var btnRow = Ui.Row(print, close);
            btnRow.HorizontalAlignment = HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 14, 0, 0);
            totals.Children.Add(btnRow);
            DockPanel.SetDock(totals, Dock.Bottom);
            panel.Children.Add(totals);
            panel.Children.Add(Ui.Card(grid, 6));
            var win = Ui.MakeDialog("Purchase #" + pur.Id, panel, 1080, 620);
            win.MaxWidth = SystemParameters.WorkArea.Width - 12;
            win.MaxHeight = SystemParameters.WorkArea.Height - 16;
            close.Click += delegate { win.DialogResult = false; };
            win.PreviewKeyDown += delegate(object s2, KeyEventArgs e)
            {
                if (e.Key == Key.Escape || e.Key == Key.Enter) { win.DialogResult = false; e.Handled = true; }
            };
            win.Loaded += delegate { close.Focus(); };
            win.ShowDialog();
        }

        public static Grid TotalRow(string label, string value, bool big = false)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var l = Ui.T(label, big ? 18 : 15.5, big, big ? Ui.Ink : Ui.Muted);
            var v = Ui.T(value, big ? 22 : 16, true, big ? Ui.Ink : Ui.Ink);
            Grid.SetColumn(v, 1);
            g.Children.Add(l);
            g.Children.Add(v);
            return g;
        }
    }
}
