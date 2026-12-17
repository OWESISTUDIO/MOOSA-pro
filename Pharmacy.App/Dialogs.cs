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
                    if (e.Key == Key.Enter && Keyboard.Modifiers == ModifierKeys.Control &&
                        !Ui.EnterOnFocusedButton(e))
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

        // F9 (F6 bhi, FAISAL 2026-12-15): select dawai
        // WHOLESALERS ko kis ko kitne rate par lagayi — sab
        // wholesalers, sirf selected party nahi; walk-in
        // shamil nahi. Ek row = ek bill record, latest oopar.
        // Enter/double-click se chuna rate bill par lag jata
        // hai (purana behaviour barqarar). Returns chosen row
        // or null.
        public static RateHistoryRow RateHistory(long medicineId, string medicineName)
        {
            List<RateHistoryRow> rows;
            try { rows = App.Db.WholesaleRateHistory(medicineId, 300); }
            catch (Exception ex) { Ui.Err(ex); return null; }
            if (rows.Count == 0)
            {
                Ui.Info("Is dawai ki wholesalers ko abhi koi sale nahi hui — rate history khaali hai.");
                return null;
            }
            var vms = new List<WholesaleRateRowVm>();
            foreach (var r in rows) vms.Add(new WholesaleRateRowVm { Row = r });

            // Widths F8 jaisi — Date/Amount 125% zoom par bhi
            // kata na ho.
            var grid = Ui.Grid(
                Ui.Col("Date", "DateText", 126),
                Ui.Col("Wholesaler", "WhoText", 0),
                Ui.Col("Bill", "BillText", 62, null, true),
                Ui.Col("Qty", "QtyText", 126, null, true),
                Ui.Col("Rate", "RateText", 110, null, true),
                Ui.Col("Discount", "DiscText", 118, null, true),
                Ui.Col("Net Rate", "NetText", 110, null, true),
                Ui.Col("Amount", "AmountText", 128, null, true));
            grid.ItemsSource = vms;
            grid.SelectedIndex = 0;

            var panel = new DockPanel { Margin = new Thickness(22) };
            var head = Ui.Col(
                Ui.T("Wholesale Rate History — " + medicineName, 20, true, Ui.Ink, true),
                Ui.T("Sab wholesalers ko diye hue rates, latest sab se oopar. Enter ya double-click se chuna rate bill par lag jayega.",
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

            // Height rows ke hisaab se — khaali dabba nahi,
            // zyada rows par andar scroll.
            int f9Height = Math.Max(360, Math.Min(580, 280 + rows.Count * 48));
            var win = Ui.MakeDialog("Wholesale Rate History (F9)", panel, 1080, f9Height);
            win.MaxWidth = SystemParameters.WorkArea.Width - 12;
            win.MaxHeight = SystemParameters.WorkArea.Height - 16;
            RateHistoryRow chosen = null;
            Action pick = delegate
            {
                var vm = grid.SelectedItem as WholesaleRateRowVm;
                if (vm == null) return;
                chosen = vm.Row;
                win.DialogResult = true;
            };
            apply.Click += delegate { pick(); };
            close.Click += delegate { win.DialogResult = false; };
            grid.MouseDoubleClick += delegate { pick(); };
            win.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                // Tab se "Band Karen" par Enter = band, rate na lage.
                if (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e))
                { pick(); e.Handled = true; }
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
            // Net rate: TP par discount ke baad asal para rate
            // (280.5 par 55+2% = 123.7/item).
            public string NetRateText
            {
                get
                {
                    string per = Row.IsBox
                        ? Ui.PerItemText(Row.NetTpRate, Row.UnitsPerPack)
                        : Ui.Num(Row.NetTpPerLoose) + "/item";
                    return Ui.Num(Row.NetTpRate) + " " + Row.RateUnitText +
                           "\n" + per;
                }
            }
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

        public class WholesaleRateRowVm : Vm
        {
            public RateHistoryRow Row;
            public string DateText { get { return Row.Date.ToString("dd MMM yyyy"); } }
            public string WhoText
            {
                get
                {
                    return Row.WhoText +
                        (Row.Status == "Returned" ? "\nRETURNED" : "");
                }
            }
            public string BillText { get { return "#" + Row.BillNo; } }
            public string QtyText { get { return Row.QtyText; } }
            public string RateText
            {
                get
                {
                    string per = Ui.PerItemText(Row.Rate, Row.UnitsPerPack);
                    return Ui.Num(Row.Rate) + (per.Length > 0 ? "\n" + per : "");
                }
            }
            public string DiscText
            {
                get
                {
                    string s = Discounts.Text(Row.DiscountPct, Row.DiscountPct2);
                    if (Row.BillDiscountPct > 0)
                        s = (s.Length > 0 ? s + " + " : "") +
                            Row.BillDiscountPct.ToString("0.##") + "% bill";
                    if (Row.GstPct > 0)
                        s = (s.Length > 0 ? s + " · " : "") + "GST " + Gst.Text(Row.GstPct);
                    return s.Length > 0 ? s : "—";
                }
            }
            public string NetText
            {
                get
                {
                    string per = Ui.PerItemText(Row.NetRate, Row.UnitsPerPack);
                    return Ui.Num(Row.NetRate) + (per.Length > 0 ? "\n" + per : "");
                }
            }
            public string AmountText { get { return Ui.Rs(Row.Amount); } }
        }

        // F8 (FAISAL 2026-12-15): select dawai hamen kitne
        // ki aayi hui hai — SIRF purchase cost history, Sale
        // Rates wala toggle khatam (wholesalers ko diye hue
        // rates F9 par hain). Ek row = ek purchase record,
        // latest sab se oopar. Billing/Purchase/Medicines
        // jahan se bhi khule, yahi purchase history khulti
        // hai. Sirf dekhne ke liye — bill/purchase ka rate
        // nahi badalta.
        public static void MedicineRateHistory(long medicineId, string medicineName)
        {
            List<PurchaseRateHistoryRow> purRows;
            try { purRows = App.Db.PurchaseRateHistory(medicineId, 200); }
            catch (Exception ex) { Ui.Err(ex); return; }
            if (purRows.Count == 0)
            {
                Ui.Info("Is dawai ki abhi koi purchase nahi hui — purchase history khaali hai.");
                return;
            }

            var purVms = new List<PurchaseRateRowVm>();
            foreach (var r in purRows) purVms.Add(new PurchaseRateRowVm { Row = r });
            // Widths 125% zoom par bhi Date/Amount kata na ho
            // (FAISAL photo mein dono kat rahe thay).
            // Fixed 786 + Supplier star (min 150) = 936 < dialog ke
            // andar ~1005 — Amount right se kata na ho (pehle 858+150).
            var purGrid = Ui.Grid(
                Ui.Col("Date", "DateText", 118),
                Ui.Col("Supplier", "SupplierText", 0),
                Ui.Col("Qty", "QtyText", 104, null, true),
                Ui.Col("Retail", "RetailText", 92, null, true),
                Ui.Col("TP Rate", "TpRateText", 124, null, true),
                Ui.Col("Discount", "DiscText", 104, null, true),
                Ui.Col("Net Rate", "NetRateText", 124, null, true),
                Ui.Col("Amount", "AmountText", 120, null, true));
            purGrid.ItemsSource = purVms;
            purGrid.SelectedIndex = 0;

            // Header mein is purchase ka asal TP rate aur
            // discount ke baad net rate — master wholesale se
            // bana TP % nahi (FAISAL: 280.5 par 55+2% = 123.7,
            // 157.5 / TP 50% ghalat lagta tha).
            string purNote =
                "Retail " + Ui.Rs(purRows[0].RetailRate) +
                "  ·  Latest TP Rate " + Ui.Rs(purRows[0].CostRate) + " " +
                purRows[0].RateUnitText +
                (Discounts.Text(purRows[0].DiscountPct, purRows[0].DiscountPct2).Length > 0
                    ? "  ·  Discount " + Discounts.Text(purRows[0].DiscountPct, purRows[0].DiscountPct2)
                    : "") +
                "  ·  Net " + Ui.Rs(purRows[0].NetTpPerLoose) + "/item" +
                " (" + purRows[0].Date.ToString("dd MMM yyyy") + ")" +
                "  ·  Har purchase neeche hai, latest sab se oopar.";

            var panel = new DockPanel { Margin = new Thickness(22) };
            var head = new StackPanel();
            head.Children.Add(Ui.T("Purchase History — " + medicineName, 20, true, Ui.Ink, true));
            var note = Ui.T(purNote, 14, false, Ui.Muted, true);
            note.Margin = new Thickness(2, 10, 2, 10);
            head.Children.Add(note);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);

            var close = Ui.Btn("Band Karen (Esc)");
            close.MinHeight = 48;
            var btnRow = Ui.Row(close);
            btnRow.HorizontalAlignment = HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 14, 0, 0);
            DockPanel.SetDock(btnRow, Dock.Bottom);
            panel.Children.Add(btnRow);
            panel.Children.Add(Ui.Card(purGrid, 6));

            // Height rows ke hisaab se — 1 row par poori screen
            // ka khaali dabba nahi (FAISAL photo), zyada rows
            // par andar scroll.
            int dialogHeight = Math.Max(340, Math.Min(580, 260 + purRows.Count * 48));
            var win = Ui.MakeDialog("Purchase Rate History (F8)", panel, 1080, dialogHeight);
            win.MaxWidth = SystemParameters.WorkArea.Width - 12;
            win.MaxHeight = SystemParameters.WorkArea.Height - 16;
            close.Click += delegate { win.DialogResult = false; };
            win.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape ||
                    (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e)))
                { win.DialogResult = false; e.Handled = true; }
            };
            win.Loaded += delegate { purGrid.Focus(); };
            win.ShowDialog();
        }

        // Purana naam — wahi F8 purchase history.
        public static void PurchaseRateHistory(long medicineId, string medicineName)
        {
            MedicineRateHistory(medicineId, medicineName);
        }

        // F3 / nayi dawai / view / edit — shared dialog: Medicines,
        // Billing (sale) aur Purchases teeno se select dawai ki
        // direct edit yahin khulti hai (supplier/party
        // wali shakal). "Save and Add Next" se lagataar dawaiyan shamil
        // karna tez hota hai: save, form khaali, focus wapis Naam par,
        // dialog khula rehta hai. View sirf dekhna hai, kuch badalta nahi.
        public static bool EditMedicine(Medicine existing, bool viewOnly = false, Action afterSave = null)
        {
            Medicine full = existing;
            if (existing != null)
            {
                try { full = App.Db.GetMedicine(existing.Id) ?? existing; }
                catch (Exception ex) { Ui.Err(ex); return false; }
            }
            bool adding = full == null;
            bool saved = false;
            bool readOnly = viewOnly || !App.IsAdmin;
            var fields = new Dictionary<string, TextBox>();

            var panel = new StackPanel();
            var title = Ui.T(adding ? "New Medicine"
                    : (readOnly ? "Medicine Details" : "Medicine Edit"),
                20, true, Ui.Ink, true);
            panel.Children.Add(title);
            var status = Ui.T("", 14, true, Ui.Ink, true);
            status.Margin = new Thickness(0, 4, 0, 0);
            status.Visibility = Visibility.Collapsed;
            panel.Children.Add(status);
            panel.Children.Add(new Border { Height = 10 });

            Func<string, string, string, StackPanel> make = delegate(string key, string label, string value)
            {
                var tb = Ui.Input(value, 15.5);
                tb.MinHeight = 38;
                if (readOnly) tb.IsReadOnly = true;
                fields[key] = tb;
                return Ui.Field(label, tb);
            };
            Func<StackPanel[], Grid> rowOf = delegate(StackPanel[] cells)
            {
                var g = new Grid();
                for (int i = 0; i < cells.Length; i++)
                {
                    g.ColumnDefinitions.Add(new ColumnDefinition());
                    if (i < cells.Length - 1) cells[i].Margin = new Thickness(0, 0, 12, 8);
                    Grid.SetColumn(cells[i], i);
                    g.Children.Add(cells[i]);
                }
                return g;
            };

            panel.Children.Add(make("name", "Naam *", ""));
            panel.Children.Add(rowOf(new[]
            {
                make("generic", "Formula (generic)", ""),
                make("company", "Company", "")
            }));
            panel.Children.Add(rowOf(new[]
            {
                make("pack", "Pack (masalan Strip x10)", ""),
                make("units", "Units / Pack", "1")
            }));
            panel.Children.Add(rowOf(new[]
            {
                make("barcode", "Barcode", ""),
                make("code", "Code (optional)", "")
            }));
            // TP auto (FAISAL): "TP Rate (Wholesale)" label ke sath
            // chhota % khaana, default 15 — retail badalte hi TP
            // realtime khud banta hai (400 par 15% = 340), % badlen
            // to usi hisaab se. Dialog khulte hi purana TP nahi
            // badalta; sirf retail/% chhoone par auto lagta hai.
            var tpPctBox = Ui.Input(Ui.DecText(Tp.DefaultTpPct), 13.5);
            tpPctBox.Width = 44;
            tpPctBox.MinHeight = 24;
            tpPctBox.Padding = new Thickness(4, 1, 4, 1);
            tpPctBox.TextAlignment = TextAlignment.Center;
            tpPctBox.ToolTip = "Retail par itna % discount lag kar TP rate khud bane ga";
            if (readOnly) tpPctBox.IsReadOnly = true;
            Func<StackPanel> makeWholesale = delegate
            {
                var tb = Ui.Input("", 15.5);
                tb.MinHeight = 38;
                if (readOnly) tb.IsReadOnly = true;
                fields["wholesale"] = tb;
                var labelRow = new StackPanel { Orientation = Orientation.Horizontal };
                labelRow.Children.Add(Ui.T("TP Rate (Wholesale)", 13, true, Ui.Ink, true));
                tpPctBox.Margin = new Thickness(6, 0, 2, 0);
                labelRow.Children.Add(tpPctBox);
                labelRow.Children.Add(Ui.T("%", 13, true, Ui.Ink));
                var cell = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
                cell.Children.Add(labelRow);
                tb.Margin = new Thickness(0, 3, 0, 0);
                cell.Children.Add(tb);
                return cell;
            };
            // Cost sirf Admin ko dikhta hai — User ke view mein bilkul nahi.
            if (App.IsAdmin)
                panel.Children.Add(rowOf(new[]
                {
                    make("retail", "Retail Rate", ""),
                    makeWholesale(),
                    make("cost", "Cost Rate", "")
                }));
            else
                panel.Children.Add(rowOf(new[]
                {
                    make("retail", "Retail Rate", ""),
                    makeWholesale()
                }));
            bool tpLoading = true;
            Action applyAutoTp = delegate
            {
                if (tpLoading || readOnly) return;
                decimal retail, pct = Tp.DefaultTpPct;
                if (!Money.TryParse(fields["retail"].Text.Trim(), out retail) || retail < 0m)
                {
                    if (fields["retail"].Text.Trim().Length == 0)
                        fields["wholesale"].Text = "";
                    return;
                }
                string pctText = tpPctBox.Text.Trim();
                if (pctText.Length > 0 &&
                    (!Money.TryParse(pctText, out pct) || pct < 0m || pct > 100m))
                    return; // ghalat % par TP ko haath nahi lagana
                fields["wholesale"].Text = Ui.DecText(Tp.FromRetail(retail, pct));
            };
            fields["retail"].TextChanged += delegate { applyAutoTp(); };
            tpPctBox.TextChanged += delegate { applyAutoTp(); };
            // TP setup live (FAISAL): Retail, TP/loose, TP% — rate
            // badalte hi TP% khud hisaab ho jata hai.
            var tpLine = Ui.T("", 15, true, Ui.Ink, true);
            tpLine.Margin = new Thickness(2, 0, 0, 10);
            panel.Children.Add(tpLine);
            Action refreshTp = delegate
            {
                decimal retail = Ui.ParseDec(fields["retail"].Text);
                decimal tp = Ui.ParseDec(fields["wholesale"].Text);
                if (tp <= 0 && fields.ContainsKey("cost"))
                    tp = Ui.ParseDec(fields["cost"].Text);
                int units = Math.Max(1, Ui.ParseInt(fields["units"].Text));
                tpLine.Text = Ui.TpText(retail, tp, units);
            };
            fields["retail"].TextChanged += delegate { refreshTp(); };
            fields["wholesale"].TextChanged += delegate { refreshTp(); };
            fields["units"].TextChanged += delegate { refreshTp(); };
            if (fields.ContainsKey("cost"))
                fields["cost"].TextChanged += delegate { refreshTp(); };
            panel.Children.Add(rowOf(new[]
            {
                make("tax", "Sales Tax / unit", ""),
                make("low", "Low Stock Alert", "10"),
                make("group", "Group / Category", "")
            }));
            // Per-medicine default Discount + GST (FAISAL 23:19):
            // yahan set karo, billing/purchase mein dawai shamil
            // karte hi line par khud aa jayega (wahan badal sakte
            // hain). Khaali chhoro to koi default nahi.
            panel.Children.Add(rowOf(new[]
            {
                make("disc", "Discount % (default)", ""),
                make("disc2", "Discount 2 % (default)", ""),
                make("gst", "GST % (default)", "")
            }));
            var defHint = Ui.T("Discount/GST yahan set karen to billing aur purchase mein is dawai par khud lag jayega. Khaali = nahi lagega.",
                12.5, false, Ui.Muted, true);
            defHint.Margin = new Thickness(2, 0, 0, 8);
            panel.Children.Add(defHint);
            // Lock for Sale (SeaSoft): tick ho to ye dawai bill
            // par nahi bikegi jab tak unlock na ho.
            var lockBox = new CheckBox
            {
                Content = "Lock for Sale — ye dawai bill par nahi bikegi",
                FontSize = 15, FontWeight = FontWeights.Bold,
                Foreground = Ui.Red, Margin = new Thickness(2, 2, 0, 10),
                IsEnabled = !readOnly
            };
            panel.Children.Add(lockBox);

            // View/Edit mein stock ki mukhtasar tafseel bhi — batches aur
            // expiry yahin nazar aye, alag screen par jana na pare.
            if (full != null)
            {
                var lines = new List<string>();
                try
                {
                    var batches = App.Db.BatchesOf(full.Id);
                    int shown = 0;
                    foreach (var b in batches)
                    {
                        if (shown >= 4) break;
                        lines.Add("Batch " + (string.IsNullOrEmpty(b.BatchNo) ? "—" : b.BatchNo) +
                            "  ·  Expiry " + (b.Expiry.HasValue ? b.Expiry.Value.ToString("dd MMM yyyy") : "—") +
                            "  ·  Qty " + b.QtyUnits +
                            (App.IsAdmin ? "  ·  Cost/unit Rs " + Ui.Num(b.CostRate) : ""));
                        shown++;
                    }
                    if (batches.Count > shown)
                        lines.Add("+ " + (batches.Count - shown) + " aur batches (Stock button se dekhen)");
                }
                catch (Exception) { /* summary na mile to dialog phir bhi khule */ }
                var summary = new StackPanel();
                summary.Children.Add(Ui.T("Stock: " + full.StockUnits + " units" +
                    "  ·  Nearest expiry: " +
                    (full.NearestExpiry.HasValue ? full.NearestExpiry.Value.ToString("dd MMM yyyy") : "—"),
                    14.5, true, Ui.Ink, true));
                if (lines.Count == 0)
                    summary.Children.Add(Ui.T("Stock record nahi hai.", 13.5, false, Ui.Muted));
                else
                    foreach (var line in lines)
                        summary.Children.Add(Ui.T(line, 13.5, false, Ui.Muted, true));
                var summaryCard = new Border
                {
                    Background = Ui.Mint50,
                    BorderBrush = Ui.Line,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(12, 8, 12, 8),
                    Margin = new Thickness(0, 2, 0, 0),
                    Child = summary
                };
                panel.Children.Add(summaryCard);
            }

            // Discount/GST row ke baad dialog 125% zoom (614
            // logical height) se lamba hai — andar scroll (bar
            // chhupa hua) taake Save button kabhi na kate.
            var dialog = Ui.MakeDialog(
                (adding ? "New Medicine" : "Medicine") + " — MOOSApro",
                Ui.Card(new ScrollViewer
                {
                    Content = panel,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                }, 20), 660, adding ? 580 : 690);
            dialog.ResizeMode = ResizeMode.NoResize;
            // Height content ke hisaab se — status line aane par neeche
            // wale buttons na katen (125% screen chhoti hai).
            dialog.SizeToContent = SizeToContent.Height;
            dialog.MaxHeight = SystemParameters.WorkArea.Height - 16;

            Action fill = delegate
            {
                var m = full;
                fields["name"].Text = m != null ? m.Name ?? "" : "";
                fields["generic"].Text = m != null ? m.Generic ?? "" : "";
                fields["company"].Text = m != null ? m.Company ?? "" : "";
                fields["pack"].Text = m != null ? m.Pack ?? "" : "";
                fields["units"].Text = m != null ? Math.Max(1, m.UnitsPerPack).ToString() : "1";
                fields["barcode"].Text = m != null ? m.Barcode ?? "" : "";
                fields["code"].Text = m != null ? m.Code ?? "" : "";
                fields["retail"].Text = m != null ? Ui.DecText(m.RetailRate) : "";
                fields["wholesale"].Text = m != null ? Ui.DecText(m.WholesaleRate) : "";
                if (fields.ContainsKey("cost"))
                    fields["cost"].Text = m != null ? Ui.DecText(m.CostRate) : "";
                fields["tax"].Text = m != null ? Ui.DecText(m.SalesTaxPerUnit) : "";
                fields["low"].Text = m != null ? m.LowStockThreshold.ToString() : "10";
                fields["group"].Text = m != null ? m.ItemGroup ?? "" : "";
                fields["disc"].Text = m != null && m.DiscountPct > 0 ? Ui.DecText(m.DiscountPct) : "";
                fields["disc2"].Text = m != null && m.DiscountPct2 > 0 ? Ui.DecText(m.DiscountPct2) : "";
                fields["gst"].Text = m != null && m.GstPct > 0 ? Ui.DecText(m.GstPct) : "";
                lockBox.IsChecked = m != null && m.LockForSale;
            };
            fill();
            tpLoading = false;
            refreshTp();

            Func<bool, bool> save = delegate(bool addNext)
            {
                try
                {
                    string name = fields["name"].Text.Trim();
                    if (name.Length == 0)
                    {
                        Ui.Err("Dawai ka naam likhen.");
                        fields["name"].Focus();
                        return false;
                    }
                    var m = full ?? new Medicine();
                    m.Name = name;
                    m.Generic = NullIfEmpty(fields["generic"].Text);
                    m.Company = NullIfEmpty(fields["company"].Text);
                    m.Pack = NullIfEmpty(fields["pack"].Text);
                    m.UnitsPerPack = Math.Max(1, Ui.ParseInt(fields["units"].Text));
                    m.Barcode = NullIfEmpty(fields["barcode"].Text);
                    m.Code = NullIfEmpty(fields["code"].Text);
                    string tpPctText = tpPctBox.Text.Trim();
                    decimal tpPctVal;
                    if (tpPctText.Length > 0 &&
                        (!Money.TryParse(tpPctText, out tpPctVal) ||
                         tpPctVal < 0m || tpPctVal > 100m))
                    {
                        Ui.Err("TP % 0 se 100% ke andar likhen.");
                        tpPctBox.Focus();
                        tpPctBox.SelectAll();
                        return false;
                    }
                    m.RetailRate = Ui.ParseDec(fields["retail"].Text);
                    m.WholesaleRate = Ui.ParseDec(fields["wholesale"].Text);
                    if (fields.ContainsKey("cost"))
                        m.CostRate = Ui.ParseDec(fields["cost"].Text);
                    m.SalesTaxPerUnit = Ui.ParseDec(fields["tax"].Text);
                    m.LowStockThreshold = Ui.ParseInt(fields["low"].Text);
                    m.ItemGroup = NullIfEmpty(fields["group"].Text);
                    foreach (var key in new[] { "disc", "disc2", "gst" })
                    {
                        string txt = fields[key].Text.Trim();
                        decimal v;
                        if (txt.Length > 0 && (!Money.TryParse(txt, out v) || v < 0m || v > 100m))
                        {
                            Ui.Err((key == "gst" ? "GST %" : "Discount %") +
                                " 0 se 100% ke andar likhen, ya khaali chhor den.");
                            fields[key].Focus();
                            fields[key].SelectAll();
                            return false;
                        }
                    }
                    m.DiscountPct = Ui.ParseDec(fields["disc"].Text);
                    m.DiscountPct2 = Ui.ParseDec(fields["disc2"].Text);
                    m.GstPct = Ui.ParseDec(fields["gst"].Text);
                    m.LockForSale = lockBox.IsChecked == true;
                    App.Db.SaveMedicine(m);
                    saved = true;
                    if (afterSave != null) afterSave();
                    if (addNext)
                    {
                        // Agli dawai ke liye form khaali, dialog khula, focus Naam par.
                        full = null;
                        adding = true;
                        title.Text = "New Medicine";
                        tpLoading = true;
                        foreach (var tb in fields.Values) tb.Text = "";
                        tpPctBox.Text = Ui.DecText(Tp.DefaultTpPct);
                        tpLoading = false;
                        fields["units"].Text = "1";
                        fields["low"].Text = "10";
                        lockBox.IsChecked = false;
                        status.Text = "Save ho gayi: " + name + " — agli dawai likhen.";
                        status.Visibility = Visibility.Visible;
                        fields["name"].Focus();
                    }
                    else
                    {
                        dialog.DialogResult = true;
                    }
                    return true;
                }
                catch (Exception ex) { Ui.Err(ex); return false; }
            };

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 12, 0, 0)
            };
            var close = Ui.Btn("Band Karen", "GhostBtn");
            close.MinHeight = 44;
            close.Click += delegate { dialog.DialogResult = false; };
            btnRow.Children.Add(close);
            if (App.IsAdmin && !readOnly)
            {
                var saveBtn = Ui.Btn("Save Karen", "OutlineBtn");
                saveBtn.MinHeight = 44;
                saveBtn.Margin = new Thickness(10, 0, 0, 0);
                saveBtn.Click += delegate { save(false); };
                btnRow.Children.Add(saveBtn);
                if (adding)
                {
                    var next = Ui.Btn("Save and Add Next");
                    next.MinHeight = 44;
                    next.Margin = new Thickness(10, 0, 0, 0);
                    next.Click += delegate { save(true); };
                    btnRow.Children.Add(next);
                }
            }
            panel.Children.Add(btnRow);
            if (App.IsAdmin && !readOnly)
            {
                var hint = Ui.T(adding
                    ? "Enter / ↓ agla field · Ctrl+S = Save and Add Next · Esc band"
                    : "Enter / ↓ agla field · Ctrl+S = Save · Esc band",
                    12.5, false, Ui.Muted);
                hint.HorizontalAlignment = HorizontalAlignment.Right;
                hint.Margin = new Thickness(0, 8, 0, 0);
                panel.Children.Add(hint);
            }

            Ui.AttachArrowNav(panel,
                App.IsAdmin && !readOnly ? (Action)delegate { save(adding); } : null);
            dialog.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { dialog.DialogResult = false; e.Handled = true; }
                else if (App.IsAdmin && !readOnly && e.Key == Key.S &&
                         (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control)
                {
                    save(adding);
                    e.Handled = true;
                }
            };
            dialog.Loaded += delegate
            {
                if (readOnly) close.Focus();
                else { fields["name"].Focus(); fields["name"].SelectAll(); }
            };
            dialog.ShowDialog();
            if (afterSave != null) afterSave();
            return saved;
        }

        private static string NullIfEmpty(string s)
        {
            s = (s ?? "").Trim();
            return s.Length == 0 ? null : s;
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
                : (!string.IsNullOrEmpty(bill.CustomerName) &&
                   !string.Equals(bill.CustomerName.Trim(), "Walk-in",
                       StringComparison.OrdinalIgnoreCase)
                    ? bill.CustomerName : "Retail");
            var panel = new DockPanel { Margin = new Thickness(22) };
            var head = Ui.Col(
                Ui.T("Bill #" + bill.BillNo + "  ·  " + who, 20, true, Ui.Ink, true),
                Ui.T(bill.Date.ToString("dd MMM yyyy h:mm tt") + "  ·  " +
                     (bill.Type == BillType.Wholesale ? "Wholesale" : "Retail") +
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
                if (e.Key == Key.Escape ||
                    (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e)))
                { win.DialogResult = false; e.Handled = true; }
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
            string docLine = pur.Date.ToString("dd MMM yyyy h:mm tt");
            if (!string.IsNullOrWhiteSpace(pur.DocNo) || pur.DocDate.HasValue)
                docLine += "  ·  Doc No " + (string.IsNullOrWhiteSpace(pur.DocNo) ? "—" : pur.DocNo) +
                    (pur.DocDate.HasValue ? "  ·  Doc Date " + pur.DocDate.Value.ToString("dd MMM yyyy") : "");
            var head = Ui.Col(
                Ui.T("Purchase #" + pur.Id + "  ·  " + (pur.SupplierName ?? ""), 20, true, Ui.Ink, true),
                Ui.T(docLine, 14, false, Ui.Muted, true));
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
                // Tab se "Print Karen" par Enter = print, band nahi.
                if (e.Key == Key.Escape ||
                    (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e)))
                { win.DialogResult = false; e.Handled = true; }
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
