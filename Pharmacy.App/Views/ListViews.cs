using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Pharmacy.Core;

namespace Pharmacy.App.Views
{
    public static class ViewKit
    {
        public static DockPanel Page(string title, string subtitle)
        {
            var page = new DockPanel { Margin = new Thickness(16, 12, 16, 10) };
            var head = Ui.Col(Ui.T(title, 23, true, Ui.Ink),
                Ui.T(subtitle, 13.5, false, Ui.Muted, true));
            head.Margin = new Thickness(2, 0, 0, 10);
            DockPanel.SetDock(head, Dock.Top);
            page.Children.Add(head);
            return page;
        }

        // Grid card rows ke hisaab se hug kare — 2 rows par poori screen ka
        // khaali dabba na bane (FAISAL). Zyada rows hon to andar scroll hoga.
        // Soft mint background par safed row-cards alag alag nazar ate hain.
        public static Border HugCard(DataGrid grid)
        {
            grid.MaxHeight = 540;
            var card = Ui.Card(grid, 8);
            card.Background = Ui.Mint50;
            card.VerticalAlignment = VerticalAlignment.Top;
            return card;
        }

        // Har screen ka ek hi pattern (FAISAL): search/filter left,
        // add/action button right end par — har jagah ek hi jagah.
        public static DockPanel ToolbarRow(UIElement left, UIElement right = null)
        {
            var bar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            if (right != null)
            {
                DockPanel.SetDock(right, Dock.Right);
                bar.Children.Add(right);
            }
            if (left != null) bar.Children.Add(left);
            return bar;
        }

        // List ya khaali-message: dono ek host mein, jo haalat ho wahi dikhe.
        // Khaali list par khaali mega-card nahi banta.
        public static Grid ListHost(DataGrid grid, string emptyTitle, string emptySub = null,
            bool hug = true)
        {
            var host = new Grid();
            if (hug)
            {
                var card = HugCard(grid);
                // Card host ki height se bara na ho (125% screen chhoti
                // hai) — warna neeche wali rows kat jati hain; grid
                // andar scroll kar lega, slider nazar nahi ayega.
                host.SizeChanged += delegate
                {
                    if (host.ActualHeight > 0)
                        grid.MaxHeight = Math.Min(540, Math.Max(160, host.ActualHeight - 16));
                };
                host.Children.Add(card);
            }
            else
            {
                var card = Ui.Card(grid, 8);
                card.Background = Ui.Mint50;
                host.Children.Add(card);
            }
            var empty = Ui.EmptyState(emptyTitle, emptySub);
            empty.Visibility = Visibility.Collapsed;
            empty.Tag = "empty";
            host.Children.Add(empty);
            return host;
        }

        public static void SetListEmpty(Grid host, bool isEmpty, string title = null, string sub = null)
        {
            foreach (UIElement child in host.Children)
            {
                var fe = child as FrameworkElement;
                bool isEmptyCard = fe != null && (fe.Tag as string) == "empty";
                child.Visibility = (isEmpty == isEmptyCard)
                    ? Visibility.Visible : Visibility.Collapsed;
                if (isEmptyCard && isEmpty && title != null)
                {
                    var fresh = Ui.EmptyState(title, sub);
                    fresh.Tag = "empty";
                    host.Children.Remove(child);
                    host.Children.Add(fresh);
                    break;
                }
            }
        }

        public static StackPanel Toolbar(params UIElement[] children)
        {
            var bar = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 10)
            };
            foreach (var c in children)
            {
                var fe = c as FrameworkElement;
                if (fe != null && fe.Margin.Left == 0 && fe.Margin.Right == 0)
                    fe.Margin = new Thickness(0, 0, 10, 0);
                bar.Children.Add(c);
            }
            return bar;
        }
    }

    // ---------------- Drafts ----------------
    public class DraftsView : UserControl, IView
    {
        private readonly MainWindow _main;
        private DataGrid _grid;
        private TextBox _search;
        private Grid _host;
        private List<DraftVm> _all = new List<DraftVm>();

        public DraftsView(MainWindow main)
        {
            _main = main;
            var page = ViewKit.Page("Drafts", "Adhoore bill / quotation — Open dabayen, wahi se aage barhayen.");

            var searchBox = Ui.SearchBox("Customer naam ya date likhen…", 340, out _search);
            _search.TextChanged += delegate { ApplySearch(); };
            var bar = ViewKit.ToolbarRow(searchBox);
            DockPanel.SetDock(bar, Dock.Top);
            page.Children.Add(bar);

            // Open/Delete har draft ki row ke right side mein (FAISAL) — upar
            // wale buttons hata diye.
            // Widths 125% full-width grid (~1045) ke hisaab se: date
            // "11 Dec 2026 6:16 PM" poora, total bara bhi poora.
            _grid = Ui.Grid(
                Ui.Col("Date / Time", "DateText", 168),
                Ui.Col("Type", "TypeText", 104),
                Ui.Col("Customer", "CustomerText", 0),
                Ui.Col("Items", "ItemsText", 80, null, true),
                Ui.Col("Total", "TotalText", 124, null, true),
                Ui.ActionsCol(170,
                    new Ui.RowAction("Open", "PrimaryBtn",
                        delegate(object vm) { var v = vm as DraftVm; if (v != null) Resume(v.D); }),
                    new Ui.RowAction("Delete", "DangerBtn",
                        delegate(object vm) { var v = vm as DraftVm; if (v != null) Delete(v.D); })));
            _grid.MouseDoubleClick += delegate { Resume(Selected()); };
            _grid.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { Resume(Selected()); e.Handled = true; }
                else if (e.Key == Key.Delete) { Delete(Selected()); e.Handled = true; }
            };
            Ui.SearchToGrid(_search, _grid);
            _host = ViewKit.ListHost(_grid,
                "Koi draft nahi hai",
                "Billing mein Draft (F4) dabayen — adhoora bill yahan save ho jayega.");
            page.Children.Add(_host);
            Content = page;
        }

        public void Refresh()
        {
            try
            {
                _all = new List<DraftVm>();
                foreach (var d in App.Db.ListDrafts()) _all.Add(new DraftVm(d));
                ApplySearch();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void ApplySearch()
        {
            string q = (_search.Text ?? "").Trim().ToLowerInvariant();
            var rows = new List<DraftVm>();
            foreach (var vm in _all)
                if (q.Length == 0 ||
                    vm.CustomerText.ToLowerInvariant().Contains(q) ||
                    vm.DateText.ToLowerInvariant().Contains(q) ||
                    vm.TypeText.ToLowerInvariant().Contains(q))
                    rows.Add(vm);
            _grid.ItemsSource = rows;
            if (rows.Count > 0) _grid.SelectedIndex = 0;
            ViewKit.SetListEmpty(_host, rows.Count == 0,
                q.Length > 0 ? "Search se koi draft nahi mila" : "Koi draft nahi hai",
                q.Length > 0 ? "Naam ya date dobara likhen."
                    : "Billing mein Draft (F4) dabayen — adhoora bill yahan save ho jayega.");
        }

        private DraftRecord Selected()
        {
            var vm = _grid.SelectedItem as DraftVm;
            return vm != null ? vm.D : null;
        }

        private void Resume(DraftRecord d)
        {
            if (d == null) { Ui.Err("Pehle draft select karen."); return; }
            if (_main.Billing.HasUnsavedBill &&
                !Ui.Confirm("Billing mein adhoora bill hai jo save nahi hua. Draft kholen? (mojooda bill khatam ho jayega)"))
                return;
            _main.ShowView("Billing");
            _main.Billing.LoadBill(d.Type, d.CustomerName, d.PartyId, d.DiscountPct, d.Lines, d.Id,
                "Draft khul gaya — bill mukammal karke Print/Save karen. Draft khud delete ho jayega.",
                d.DiscountAmount, d.DiscountUseAmount, d.GstPct);
        }

        private void Delete(DraftRecord d)
        {
            if (d == null) { Ui.Err("Pehle draft select karen."); return; }
            if (!Ui.Confirm("Ye draft delete karen? (" + Ui.Rs(d.Total) + ")")) return;
            try { App.Db.DeleteDraft(d.Id); Refresh(); }
            catch (Exception ex) { Ui.Err(ex); }
        }
    }

    // ---------------- Previous Bills ----------------
    public class PreviousBillsView : UserControl, IView
    {
        private readonly MainWindow _main;
        private DataGrid _grid;
        private TextBox _search;
        private Grid _host;

        public PreviousBillsView(MainWindow main)
        {
            _main = main;
            var page = ViewKit.Page("Previous Bills", "Har bill modify, dobara print ya sales return karen.");

            var searchBox = Ui.SearchBox("Bill number ya customer naam likhen…", 360, out _search);
            var debounced = Ui.Debounce(150, Refresh);
            _search.TextChanged += delegate { debounced(); };
            var bar = ViewKit.ToolbarRow(searchBox);
            DockPanel.SetDock(bar, Dock.Top);
            page.Children.Add(bar);

            // Open/Reprint/Return har bill ki row ke right side mein (FAISAL) —
            // upar wale buttons hata diye. User column hataya (bill kholne par
            // naam wahan nazar ata hai) taake 1366 par sab fit ho.
            _grid = Ui.Grid(
                Ui.Col("Bill", "BillNoText", 60),
                Ui.Col("Date / Time", "DateText", 150),
                Ui.Col("Customer / Party", "CustomerText", 0),
                Ui.Col("Total", "TotalText", 104, null, true),
                Ui.Col("Baqi", "DueText", 92, null, true),
                Ui.Col("Status", "StatusText", 84),
                Ui.ActionsCol(292,
                    new Ui.RowAction("Open", "GhostBtn",
                        delegate(object vm) { View(vm as BillVm); }),
                    new Ui.RowAction("Modify", "OutlineBtn",
                        delegate(object vm) { Modify(vm as BillVm); }),
                    new Ui.RowAction("Reprint", "PrimaryBtn",
                        delegate(object vm) { Reprint(vm as BillVm); }),
                    new Ui.RowAction("Return", "DangerBtn",
                        delegate(object vm) { SalesReturn(vm as BillVm); })));
            _grid.MouseDoubleClick += delegate { View(_grid.SelectedItem as BillVm); };
            _grid.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter) { View(_grid.SelectedItem as BillVm); e.Handled = true; }
            };
            Ui.SearchToGrid(_search, _grid);
            _host = ViewKit.ListHost(_grid,
                "Koi bill nahi mila",
                "Pehla bill Billing se banayen — purane bill yahan dikhenge.");
            page.Children.Add(_host);
            Content = page;
        }

        public void Refresh()
        {
            try
            {
                var vms = new List<BillVm>();
                foreach (var b in App.Db.PreviousBills(_search.Text.Trim(), 200)) vms.Add(new BillVm(b));
                _grid.ItemsSource = vms;
                if (vms.Count > 0) _grid.SelectedIndex = 0;
                bool searching = _search.Text.Trim().Length > 0;
                ViewKit.SetListEmpty(_host, vms.Count == 0,
                    searching ? "Search se koi bill nahi mila" : "Koi bill nahi mila",
                    searching ? "Bill number ya naam dobara likhen."
                        : "Pehla bill Billing se banayen — purane bill yahan dikhenge.");
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private BillRecord Full(BillVm vm)
        {
            if (vm == null) { Ui.Err("Pehle bill select karen."); return null; }
            try { return App.Db.GetBill(vm.B.Id); }
            catch (Exception ex) { Ui.Err(ex); return null; }
        }

        private void View(BillVm vm)
        {
            var bill = Full(vm);
            if (bill != null) Dialogs.ViewBill(bill);
        }

        private void Reprint(BillVm vm)
        {
            var bill = Full(vm);
            if (bill != null) PrintService.PreviewAndPrint(bill);
        }

        private void SalesReturn(BillVm vm)
        {
            var bill = Full(vm);
            if (bill == null) return;
            if (bill.Status == "Returned") { Ui.Err("Ye bill pehle hi return ho chuka hai."); return; }
            var values = Dialogs.Ask("Sales Return — Bill #" + bill.BillNo, "Return Karen",
                new DialogField("Wajah (reason)", ""));
            if (values == null) return;
            if (!Ui.Confirm("Bill #" + bill.BillNo + " (" + Ui.Rs(bill.Total) +
                            ") return karen? Stock wapis aa jayega.")) return;
            try
            {
                App.Db.SalesReturn(bill.Id, values[0]);
                Ui.Info("Bill #" + bill.BillNo + " return ho gaya. Stock wapis aa gaya.");
                Refresh();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // Har bill modify (FAISAL): bill billing screen par khulta
        // hai, Save/Print par wahi bill update — stock/khata adjust.
        private void Modify(BillVm vm)
        {
            var bill = Full(vm);
            if (bill == null) return;
            if (bill.Status == "Returned")
            {
                Ui.Err("Return shuda bill modify nahi ho sakta.");
                return;
            }
            if (_main.Billing.HasUnsavedBill &&
                !Ui.Confirm("Billing mein adhoora bill hai jo save nahi hua. Bill modify kholen? (mojooda bill khatam ho jayega)"))
                return;
            _main.ShowView("Billing");
            _main.Billing.LoadBillForEdit(bill);
        }
    }

    // ---------------- Medicines & Stock (merged) ----------------
    // FAISAL: "stock aur medicine ko ek karo" — ek hi screen: dawaiyan,
    // rates, stock aur expiry sab yahin. Purani alag Stock screen aur
    // us ka "Stock Set Karen" option khatam (samajh nahi ata tha, kaam
    // ka bhi nahi tha) — stock Opening Stock aur Purchases se chadhta hai.
    public class MedicinesStockView : UserControl, IView
    {
        private DataGrid _grid;
        private TextBox _search;
        private TextBlock _count;
        private Grid _host;
        private string _filter = "all";
        private readonly List<Button> _chipBtns = new List<Button>();

        public MedicinesStockView()
        {
            var page = ViewKit.Page("Medicines & Stock",
                App.IsAdmin ? "Dawaiyan, rates, stock aur expiry — sab ek hi screen par."
                            : "Dawaiyan, rates aur stock dekhen (tabdeeli Admin karega).");

            var searchBox = Ui.SearchBox("Dawai ka naam, formula ya barcode likhen…", 420, out _search);
            var debounced = Ui.Debounce(120, Refresh);
            _search.TextChanged += delegate { debounced(); };
            _count = Ui.T("", 14.5, true, Ui.Ink);
            _count.Margin = new Thickness(14, 0, 0, 0);
            var leftBar = Ui.Row(searchBox, _count);

            var rightBar = new StackPanel { Orientation = Orientation.Horizontal };
            if (App.IsAdmin)
            {
                var opening = Ui.Btn("Opening Stock", "OutlineBtn");
                opening.MinHeight = 42;
                opening.Margin = new Thickness(0, 0, 10, 0);
                opening.Click += delegate { OpeningStockUi.Show(Refresh); };
                rightBar.Children.Add(opening);
                var add = Ui.Btn("+  New Medicine");
                add.MinHeight = 42;
                add.Click += delegate { OpenDialog(null); };
                rightBar.Children.Add(add);
            }
            var bar = ViewKit.ToolbarRow(leftBar, rightBar);
            DockPanel.SetDock(bar, Dock.Top);
            page.Children.Add(bar);

            // Filter chips — slim, ek line mein (FAISAL clean UI).
            var chips = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 0, 10)
            };
            AddChip(chips, "all", "Sab Dawaiyan");
            AddChip(chips, "low", "Low Stock");
            AddChip(chips, "expiry", "! Expiry Qareeb");
            AddChip(chips, "expired", "Expired");
            AddChip(chips, "nostock", "Stock Nahi");
            if(App.IsAdmin) { var returns=Ui.Btn("Return List","OutlineBtn"); returns.Click+=delegate { ReturnList.Show(); }; chips.Children.Add(returns); }
            DockPanel.SetDock(chips, Dock.Top);
            page.Children.Add(chips);

            // Redesign (FAISAL 21:22, photo): Formula khaana khaali,
            // Pack "Pack x1…" kata, stock "-281—" chipka, naam wala
            // hissa bohat khaali. Ab naam ke neeche formula+pack ek
            // chhoti line mein poora, stock rang wala pill centre
            // mein, rates right-aligned saaf. 125% par grid ~1045:
            // Retail 92 + Wholesale 104 + Stock 112 + Expiry 152 +
            // Actions 264 = 724, naam ko ~320 milta hai.
            var cols = new List<DataGridColumn>
            {
                MedicineCol(),
                PriceCol("Retail", "RetailText", "RetailPerItemText", true),
                PriceCol("TP", "WholesaleText", "TpPerItemText", false),
                Ui.Col("TP %", "TpPctText", 72, null, true),
                StockCol(),
                ExpiryCol()
            };
            if (App.IsAdmin)
                cols.Add(Ui.ActionsCol(250,
                    new Ui.RowAction("View", "GhostBtn",
                        delegate(object vm) { var v = vm as MedicineVm; if (v != null) OpenDialog(v.M, true); }),
                    new Ui.RowAction("Edit", "OutlineBtn",
                        delegate(object vm) { var v = vm as MedicineVm; if (v != null) OpenDialog(v.M, false); }),
                    new Ui.RowAction("Stock", "OutlineBtn",
                        delegate(object vm) { var v = vm as MedicineVm; if (v != null) OpenStock(v.M); }),
                    new Ui.RowAction("Delete", "DangerBtn",
                        delegate(object vm) { var v = vm as MedicineVm; if (v != null) Delete(v.M); })));
            else
                cols.Add(Ui.ActionsCol(148,
                    new Ui.RowAction("View", "GhostBtn",
                        delegate(object vm) { var v = vm as MedicineVm; if (v != null) OpenDialog(v.M, true); }),
                    new Ui.RowAction("Stock", "OutlineBtn",
                        delegate(object vm) { var v = vm as MedicineVm; if (v != null) OpenStock(v.M); })));
            _grid = Ui.Grid(cols.ToArray());
            _grid.MinRowHeight = 54; // do-line naam wali row, saans ke sath
            _grid.MouseDoubleClick += delegate
            {
                var vm = _grid.SelectedItem as MedicineVm;
                if (vm != null) OpenDialog(vm.M, true);
            };
            _grid.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                var vm = _grid.SelectedItem as MedicineVm;
                if (vm == null) return;
                if (e.Key == Key.Enter) { OpenDialog(vm.M, true); e.Handled = true; }
                else if (e.Key == Key.Delete && App.IsAdmin) { Delete(vm.M); e.Handled = true; }
            };
            Ui.SearchToGrid(_search, _grid);
            _host = ViewKit.ListHost(_grid,
                "Koi dawai nahi mili", "Naam, formula ya barcode dobara likhen.", false);
            // (F8 purchase rate history ke liye grid yahin rakha hai)
            page.Children.Add(_host);
            Content = page;
        }

        // F8: select ki hui dawai ki purchase rate history,
        // latest sab se oopar (Billing par bhi yahi F8 hai).
        public void PurchaseRateHistory()
        {
            var vm = _grid.SelectedItem as MedicineVm;
            if (vm == null)
            {
                Ui.Err("Pehle koi dawai select karen, phir F8 dabayen.");
                return;
            }
            Dialogs.PurchaseRateHistory(vm.M.Id, vm.M.Name);
            _grid.Focus();
        }

        // Naam (bold) + neeche formula/pack chhoti muted line.
        private static DataGridTemplateColumn MedicineCol()
        {
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var name = new FrameworkElementFactory(typeof(TextBlock));
            name.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("Name"));
            name.SetValue(TextBlock.FontSizeProperty, 15.0);
            name.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            name.SetValue(TextBlock.ForegroundProperty, Ui.Ink);
            name.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            name.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("Name"));
            panel.AppendChild(name);
            var sub = new FrameworkElementFactory(typeof(TextBlock));
            sub.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("SubText"));
            sub.SetBinding(UIElement.VisibilityProperty, new System.Windows.Data.Binding("SubVisibility"));
            sub.SetValue(TextBlock.FontSizeProperty, 12.0);
            sub.SetValue(TextBlock.ForegroundProperty, Ui.Muted);
            sub.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            sub.SetValue(FrameworkElement.MarginProperty, new Thickness(0, 1, 0, 0));
            panel.AppendChild(sub);
            return new DataGridTemplateColumn
            {
                Header = "Medicine",
                Width = new DataGridLength(1, DataGridLengthUnitType.Star),
                MinWidth = 170,
                CellTemplate = new DataTemplate { VisualTree = panel }
            };
        }

        // Price column do line: pack price bold, neeche 1 item
        // price (FAISAL: 100 price 12,370, 1 item 123.7 bhi).
        private static DataGridTemplateColumn PriceCol(string header,
            string packBinding, string perItemBinding, bool bold)
        {
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(packBinding));
            text.SetValue(TextBlock.FontSizeProperty, 15.0);
            if (bold) text.SetValue(TextBlock.FontWeightProperty, FontWeights.SemiBold);
            text.SetValue(TextBlock.ForegroundProperty, Ui.Ink);
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            panel.AppendChild(text);
            var per = new FrameworkElementFactory(typeof(TextBlock));
            per.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding(perItemBinding));
            per.SetValue(TextBlock.FontSizeProperty, 12.0);
            per.SetValue(TextBlock.ForegroundProperty, Ui.Muted);
            per.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            panel.AppendChild(per);
            var col = new DataGridTemplateColumn
            {
                Header = header,
                Width = new DataGridLength(106),
                CellTemplate = new DataTemplate { VisualTree = panel }
            };
            var hs = new Style(typeof(DataGridColumnHeader));
            hs.BasedOn = (Style)Application.Current.FindResource("GridHeader");
            hs.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,
                HorizontalAlignment.Right));
            col.HeaderStyle = hs;
            return col;
        }

        // Stock pill: haalat ka rang, centre mein — expiry se chipakta nahi.
        private static DataGridTemplateColumn StockCol()
        {
            var pill = new FrameworkElementFactory(typeof(Border));
            pill.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding("StockBg"));
            pill.SetBinding(FrameworkElement.ToolTipProperty, new System.Windows.Data.Binding("StockTip"));
            pill.SetValue(Border.CornerRadiusProperty, new CornerRadius(999));
            pill.SetValue(Border.PaddingProperty, new Thickness(12, 3, 12, 4));
            pill.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
            pill.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            pill.SetValue(FrameworkElement.MinWidthProperty, 64.0);
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("StockText"));
            text.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("StockFg"));
            text.SetValue(TextBlock.FontSizeProperty, 14.0);
            text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            text.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Center);
            pill.AppendChild(text);
            var col = new DataGridTemplateColumn
            {
                Header = "Stock",
                Width = new DataGridLength(102),
                CellTemplate = new DataTemplate { VisualTree = pill }
            };
            var hs = new Style(typeof(DataGridColumnHeader));
            hs.BasedOn = (Style)Application.Current.FindResource("GridHeader");
            hs.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,
                HorizontalAlignment.Center));
            col.HeaderStyle = hs;
            return col;
        }

        private static DataGridTemplateColumn ExpiryCol()
        {
            var text = new FrameworkElementFactory(typeof(TextBlock));
            text.SetBinding(TextBlock.TextProperty, new System.Windows.Data.Binding("ExpiryText"));
            text.SetBinding(TextBlock.ForegroundProperty, new System.Windows.Data.Binding("ExpiryBrush"));
            text.SetValue(TextBlock.FontSizeProperty, 13.5);
            text.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            text.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            text.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            return new DataGridTemplateColumn
            {
                Header = "Nearest Expiry",
                Width = new DataGridLength(139),
                CellTemplate = new DataTemplate { VisualTree = text }
            };
        }

        private void AddChip(StackPanel bar, string filter, string label)
        {
            var b = Ui.Btn(label, filter == _filter ? "PrimaryBtn" : "GhostBtn");
            b.MinHeight = 36;
            b.FontSize = 13.5;
            b.Padding = new Thickness(13, 5, 13, 6);
            b.Margin = new Thickness(0, 0, 8, 0);
            b.Tag = filter;
            b.Click += delegate { SetFilter(filter); };
            _chipBtns.Add(b);
            bar.Children.Add(b);
        }

        // Billing ke expiry/low-stock chips yahan sahi filter ke sath late hain.
        public void SetFilter(string filter)
        {
            _filter = filter;
            foreach (var b in _chipBtns)
                b.SetResourceReference(StyleProperty,
                    (string)b.Tag == _filter ? "PrimaryBtn" : "GhostBtn");
            Refresh();
        }

        public void Refresh()
        {
            try
            {
                string q = _search.Text.Trim();
                List<Medicine> meds;
                string emptyTitle, emptySub;
                switch (_filter)
                {
                    case "low":
                        meds = FilterBySearch(App.Db.LowStock(), q);
                        emptyTitle = "Kam stock wali koi dawai nahi";
                        emptySub = "Sab dawaiyon ka stock theek hai.";
                        break;
                    case "expiry":
                        meds = FilterBySearch(App.Db.ExpirySoonMedicines(60), q);
                        emptyTitle = "Expiry qareeb wali dawai koi nahi";
                        emptySub = "Agle 60 din mein expiry wali koi dawai nahi hai.";
                        break;
                    case "expired":
                        meds = FilterBySearch(App.Db.ExpiredMedicines(), q);
                        emptyTitle = "Expired dawai koi nahi";
                        emptySub = "Koi dawai expire nahi hui — sab theek hai.";
                        break;
                    case "nostock":
                        meds = App.Db.NoStockMedicines(q, 200);
                        emptyTitle = "Stock ke baghair koi dawai nahi";
                        emptySub = q.Length > 0
                            ? "Is naam ki dawai ka stock mojood hai."
                            : "Sab dawaiyon ka stock chadha hua hai.";
                        break;
                    default:
                        meds = App.Db.SearchMedicines(q, 100);
                        emptyTitle = "Koi dawai nahi mili";
                        emptySub = "Naam, formula ya barcode dobara likhen.";
                        break;
                }
                var vms = new List<MedicineVm>();
                foreach (var m in meds) vms.Add(new MedicineVm(m));
                _grid.ItemsSource = vms;
                if (vms.Count > 0 && _grid.SelectedIndex < 0) _grid.SelectedIndex = 0;
                _count.Text = _filter == "all"
                    ? App.Db.CountMedicines().ToString("#,##0") + " medicines"
                    : vms.Count.ToString("#,##0") + " dawaiyan";
                ViewKit.SetListEmpty(_host, vms.Count == 0, emptyTitle, emptySub);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private static List<Medicine> FilterBySearch(List<Medicine> meds, string q)
        {
            if (string.IsNullOrWhiteSpace(q)) return meds;
            q = q.Trim().ToLowerInvariant();
            var list = new List<Medicine>();
            foreach (var m in meds)
                if ((m.Name ?? "").ToLowerInvariant().Contains(q) ||
                    (m.Generic ?? "").ToLowerInvariant().Contains(q))
                    list.Add(m);
            return list;
        }

        // Row ka "Stock" button: batches ki tafseel + Admin ke liye
        // stock add karna. "Stock Set" wala confusing option nahi hai
        // (FAISAL) — stock Opening Stock / Purchases se chadhta hai.
        private void OpenStock(Medicine med)
        {
            Medicine full;
            try { full = App.Db.GetMedicine(med.Id) ?? med; }
            catch (Exception ex) { Ui.Err(ex); return; }

            var panel = new StackPanel();
            panel.Children.Add(Ui.T(Ui.CleanDisplay(full.Name, "(naam nahi)"),
                20, true, Ui.Ink, true));
            var sub = Ui.T("Stock: " + full.StockUnits + " units" +
                (string.IsNullOrEmpty(full.Pack) ? "" : "  ·  Pack: " + full.Pack) +
                "  ·  1 pack = " + Math.Max(1, full.UnitsPerPack) + " loose",
                14, false, Ui.Muted, true);
            sub.Margin = new Thickness(0, 2, 0, 10);
            panel.Children.Add(sub);

            // Kitna maal hai, kahan ja raha hai — poori detail
            // (FAISAL): kul aya / kul gaya / mojooda stock, phir har
            // movement ki line balance ke sath.
            var summary = Ui.T("", 15, true, Ui.Ink, true);
            summary.Margin = new Thickness(0, 0, 0, 8);
            panel.Children.Add(summary);

            var moveHead = Ui.T("Stock History — kab aya, kahan gaya", 15, true, Ui.Ink);
            moveHead.Margin = new Thickness(0, 0, 0, 6);
            panel.Children.Add(moveHead);
            var moveGrid = Ui.Grid(
                Ui.Col("Date / Time", "DateText", 128),
                Ui.Col("Kya Hua", "KindText", 118),
                Ui.Col("Detail", "RefText", 0),
                Ui.Col("Aya", "InText", 56, null, true),
                Ui.Col("Gaya", "OutText", 56, null, true),
                Ui.Col("Balance", "BalanceText", 72, null, true));
            moveGrid.MaxHeight = 230;
            var moveCard = Ui.Card(moveGrid, 6);
            moveCard.Background = Ui.Mint50;
            moveCard.Margin = new Thickness(0, 0, 0, 12);
            panel.Children.Add(moveCard);

            var batchHead = Ui.T("Batches (expiry ke hisaab se)", 15, true, Ui.Ink);
            batchHead.Margin = new Thickness(0, 0, 0, 6);
            panel.Children.Add(batchHead);
            var batchGrid = Ui.Grid(
                Ui.Col("Batch", "BatchNo", 110),
                Ui.Col("Expiry", "ExpiryText", 130),
                Ui.Col("Baqi Din", "DaysText", 130),
                Ui.Col("Qty (units)", "Qty", 96, null, true),
                Ui.Col("Cost/unit", "CostText", 96, null, true));
            batchGrid.MaxHeight = 170;
            var batchCard = Ui.Card(batchGrid, 6);
            batchCard.Background = Ui.Mint50;
            panel.Children.Add(batchCard);
            var empty = Ui.T("Is dawai ka stock record nahi hai. Opening Stock se pehla stock chadhayen.",
                13.5, false, Ui.Muted, true);
            empty.Margin = new Thickness(2, 8, 0, 0);
            panel.Children.Add(empty);

            Action load = delegate
            {
                var vms = new List<BatchVm>();
                foreach (var b in App.Db.BatchesOf(full.Id)) vms.Add(new BatchVm(b));
                batchGrid.ItemsSource = vms;
                empty.Visibility = vms.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
                var moves = new List<MovementVm>();
                int totalIn = 0, totalOut = 0;
                foreach (var m in App.Db.StockHistory(full.Id, 300))
                {
                    moves.Add(new MovementVm(m));
                    totalIn += m.QtyIn;
                    totalOut += m.QtyOut;
                }
                moves.Reverse(); // nayi movement sab se upar
                moveGrid.ItemsSource = moves;
                var fresh = App.Db.GetMedicine(full.Id);
                int stockNow = fresh != null ? fresh.StockUnits : full.StockUnits;
                int upp = Math.Max(1, full.UnitsPerPack);
                summary.Text = "Mojooda stock: " + stockNow + " units" +
                    (upp > 1 ? " (" + (stockNow / upp) + " pack + " + (stockNow % upp) + " loose)" : "") +
                    "   ·   Kul aya: " + totalIn + "   ·   Kul gaya: " + totalOut;
                if (fresh != null)
                    sub.Text = "Stock: " + fresh.StockUnits + " units" +
                        (string.IsNullOrEmpty(fresh.Pack) ? "" : "  ·  Pack: " + fresh.Pack) +
                        "  ·  1 pack = " + Math.Max(1, fresh.UnitsPerPack) + " loose";
            };
            load();

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                Margin = new Thickness(0, 14, 0, 0)
            };
            var close = Ui.Btn("Band Karen", "GhostBtn");
            close.MinHeight = 44;
            btnRow.Children.Add(close);
            if (App.IsAdmin)
            {
                var addBtn = Ui.Btn("+  Stock Add Karen", "OutlineBtn");
                addBtn.MinHeight = 44;
                addBtn.Margin = new Thickness(10, 0, 0, 0);
                addBtn.Click += delegate { AddStockBatch(full, load); };
                btnRow.Children.Add(addBtn);
                var openingBtn = Ui.Btn("Opening Stock");
                openingBtn.MinHeight = 44;
                openingBtn.Margin = new Thickness(10, 0, 0, 0);
                openingBtn.Click += delegate
                {
                    OpeningStockUi.Show(delegate { load(); Refresh(); }, full);
                };
                btnRow.Children.Add(openingBtn);
            }
            panel.Children.Add(btnRow);

            var dialog = Ui.MakeDialog("Stock Detail — " + Ui.CleanDisplay(full.Name, "Dawai"),
                Ui.Card(panel, 20), 760, 640);
            dialog.SizeToContent = SizeToContent.Height;
            dialog.MaxHeight = SystemParameters.WorkArea.Height - 16;
            close.Click += delegate { dialog.DialogResult = false; };
            dialog.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { dialog.DialogResult = false; e.Handled = true; }
            };
            dialog.Loaded += delegate { close.Focus(); };
            dialog.ShowDialog();
            Refresh();
        }

        private void AddStockBatch(Medicine med, Action after)
        {
            var values = Dialogs.Ask("Stock Add — " + Ui.CleanDisplay(med.Name, "Dawai"), "Add Karen",
                new DialogField("Qty (units) *", ""),
                new DialogField("Batch No", ""),
                new DialogField("Expiry (dd/MM/yyyy, khaali bhi chalega)", ""),
                new DialogField("Cost per unit (Rs)", Ui.DecText(
                    Calculator.PerUnitRate(med.CostRate, Math.Max(1, med.UnitsPerPack)))));
            if (values == null) return;
            try
            {
                DateTime? expiry = OpeningStockUi.ParseExpiry(values[2]);
                if (!string.IsNullOrWhiteSpace(values[2]) && !expiry.HasValue)
                {
                    Ui.Err("Expiry ki date samajh nahi aayi. Masalan: 31/12/2027");
                    return;
                }
                int qty = Ui.ParseInt(values[0]);
                if (qty <= 0) { Ui.Err("Qty likhen."); return; }
                App.Db.AddStock(med.Id, qty,
                    string.IsNullOrWhiteSpace(values[1]) ? null : values[1].Trim(), expiry,
                    Ui.ParseDec(values[3]));
                Ui.Info("Stock add ho gaya.");
                if (after != null) after();
                Refresh();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void Delete(Medicine m)
        {
            if (m == null) return;
            if (!Ui.Confirm("'" + m.Name + "' delete karen? Is ka stock bhi khatam ho jayega.")) return;
            try
            {
                App.Db.DeleteMedicine(m.Id);
                Refresh();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // Nayi dawai / view / edit — alag saaf dialog (supplier/party
        // wali shakal). "Save and Add Next" se lagataar dawaiyan shamil
        // karna tez hota hai: save, form khaali, focus wapis Naam par,
        // dialog khula rehta hai. View sirf dekhna hai, kuch badalta nahi.
        private void OpenDialog(Medicine existing, bool viewOnly = false)
        {
            Medicine full = existing;
            if (existing != null)
            {
                try { full = App.Db.GetMedicine(existing.Id) ?? existing; }
                catch (Exception ex) { Ui.Err(ex); return; }
            }
            bool adding = full == null;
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
            // Cost sirf Admin ko dikhta hai — User ke view mein bilkul nahi.
            if (App.IsAdmin)
                panel.Children.Add(rowOf(new[]
                {
                    make("retail", "Retail Rate", ""),
                    make("wholesale", "TP Rate (Wholesale)", ""),
                    make("cost", "Cost Rate", "")
                }));
            else
                panel.Children.Add(rowOf(new[]
                {
                    make("retail", "Retail Rate", ""),
                    make("wholesale", "TP Rate (Wholesale)", "")
                }));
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
            };
            fill();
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
                    App.Db.SaveMedicine(m);
                    Refresh();
                    if (addNext)
                    {
                        // Agli dawai ke liye form khaali, dialog khula, focus Naam par.
                        full = null;
                        adding = true;
                        title.Text = "New Medicine";
                        foreach (var tb in fields.Values) tb.Text = "";
                        fields["units"].Text = "1";
                        fields["low"].Text = "10";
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
            Refresh();
        }

        private static string NullIfEmpty(string s)
        {
            s = (s ?? "").Trim();
            return s.Length == 0 ? null : s;
        }
    }

    // ---------------- Opening Stock ----------------
    // Pehle din ka stock tez chadhana: dawai search karen, pack/loose
    // qty, expiry, cost (optional) — Enter se agla khaana, aakhri par
    // Save and Add Next, dialog khula rehta hai. Sirf keyboard se
    // poora stock chadh jata hai. Medicines & Stock screen aur Admin
    // dono se khulta hai.
    public static class OpeningStockUi
    {
        public static DateTime? ParseExpiry(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            DateTime parsed;
            if (DateTime.TryParseExact(text.Trim(),
                    new[] { "dd/MM/yyyy", "d/M/yyyy", "MM/yyyy", "M/yyyy", "yyyy-MM-dd" },
                    System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out parsed))
                return parsed;
            return null;
        }

        public static void Show(Action onSaved, Medicine preselect = null)
        {
            Medicine selected = preselect;
            int savedCount = 0;

            var panel = new StackPanel();
            panel.Children.Add(Ui.T("Opening Stock", 20, true, Ui.Ink, true));
            var hint = Ui.T("Dawai search karen, pack/loose qty aur expiry likhen, Enter dabate jayen — " +
                "aakhri khaane par Enter se save ho kar agli dawai ke liye tayar ho jayega.",
                13.5, false, Ui.Muted, true);
            hint.Margin = new Thickness(0, 2, 0, 10);
            panel.Children.Add(hint);

            var picker = new SearchPicker("Dawai ka naam, formula ya barcode likhen…", false);
            picker.RefocusAfterPick = false;
            picker.RateText = delegate(Medicine m) { return Ui.TpText(m) + "  ·  Stock: " + m.StockUnits; };
            panel.Children.Add(picker);

            var selectedLabel = Ui.T("Pehle dawai chunen.", 14.5, true, Ui.Ink, true);
            selectedLabel.Margin = new Thickness(2, 10, 0, 8);
            panel.Children.Add(selectedLabel);

            var packBox = Ui.Input("", 16); packBox.MinHeight = 42;
            var looseBox = Ui.Input("", 16); looseBox.MinHeight = 42;
            var expiryBox = Ui.Input("", 16); expiryBox.MinHeight = 42;
            var costBox = Ui.Input("", 16); costBox.MinHeight = 42;

            var row1 = new Grid();
            row1.ColumnDefinitions.Add(new ColumnDefinition());
            row1.ColumnDefinitions.Add(new ColumnDefinition());
            var packField = Ui.Field("Pack Qty (dabbe)", packBox);
            packField.Margin = new Thickness(0, 0, 12, 8);
            row1.Children.Add(packField);
            var looseField = Ui.Field("Loose Qty (units)", looseBox);
            looseField.Margin = new Thickness(0, 0, 0, 8);
            Grid.SetColumn(looseField, 1);
            row1.Children.Add(looseField);
            panel.Children.Add(row1);

            var row2 = new Grid();
            row2.ColumnDefinitions.Add(new ColumnDefinition());
            row2.ColumnDefinitions.Add(new ColumnDefinition());
            var expiryField = Ui.Field("Expiry (dd/MM/yyyy, khaali bhi chalega)", expiryBox);
            expiryField.Margin = new Thickness(0, 0, 12, 0);
            row2.Children.Add(expiryField);
            var costField = Ui.Field("Cost / Pack (Rs, optional)", costBox);
            Grid.SetColumn(costField, 1);
            row2.Children.Add(costField);
            panel.Children.Add(row2);

            var status = Ui.T("", 14, true, Ui.Ink, true);
            status.Margin = new Thickness(2, 10, 0, 0);
            status.Visibility = Visibility.Collapsed;
            panel.Children.Add(status);

            Action showSelected = delegate
            {
                if (selected == null)
                {
                    selectedLabel.Text = "Pehle dawai chunen.";
                    return;
                }
                selectedLabel.Text = Ui.CleanDisplay(selected.Name, "(naam nahi)") +
                    (string.IsNullOrEmpty(selected.Pack) ? "" : "  ·  " + selected.Pack) +
                    "  ·  1 pack = " + Math.Max(1, selected.UnitsPerPack) + " loose" +
                    "  ·  Mojooda stock: " + selected.StockUnits + " units";
                costBox.Text = selected.CostRate > 0 ? Ui.DecText(selected.CostRate) : "";
            };
            showSelected();

            picker.Picked += delegate(Medicine m)
            {
                selected = m;
                showSelected();
                status.Visibility = Visibility.Collapsed;
                packBox.Focus();
                packBox.SelectAll();
            };
            picker.Message += delegate(string msg) { Ui.Err(msg); };

            var dialog = Ui.MakeDialog("Opening Stock", Ui.Card(panel, 20), 640, 520);
            dialog.SizeToContent = SizeToContent.Height;
            dialog.MaxHeight = SystemParameters.WorkArea.Height - 16;

            Func<bool, bool> save = delegate(bool addNext)
            {
                try
                {
                    if (selected == null)
                    {
                        Ui.Err("Pehle dawai search karke chunen.");
                        picker.FocusSearch();
                        return false;
                    }
                    DateTime? expiry = ParseExpiry(expiryBox.Text);
                    if (!string.IsNullOrWhiteSpace(expiryBox.Text) && !expiry.HasValue)
                    {
                        Ui.Err("Expiry ki date samajh nahi aayi. Masalan: 31/12/2027");
                        expiryBox.Focus();
                        expiryBox.SelectAll();
                        return false;
                    }
                    decimal? cost = null;
                    if (!string.IsNullOrWhiteSpace(costBox.Text))
                        cost = Ui.ParseDec(costBox.Text);
                    int units = App.Db.AddOpeningStock(selected.Id,
                        Ui.ParseInt(packBox.Text), Ui.ParseInt(looseBox.Text), expiry, cost);
                    savedCount++;
                    string doneName = Ui.CleanDisplay(selected.Name, "(naam nahi)");
                    if (onSaved != null) onSaved();
                    if (addNext)
                    {
                        status.Text = "Save ho gaya: " + doneName + " — " + units +
                            " units stock chadh gaya. (" + savedCount + " dawaiyan ho gayin) Agli dawai likhen.";
                        status.Visibility = Visibility.Visible;
                        selected = null;
                        packBox.Text = ""; looseBox.Text = "";
                        expiryBox.Text = ""; costBox.Text = "";
                        showSelected();
                        picker.Clear();
                        picker.FocusSearch();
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
                Margin = new Thickness(0, 14, 0, 0)
            };
            var close = Ui.Btn("Band Karen", "GhostBtn");
            close.MinHeight = 44;
            close.Click += delegate { dialog.DialogResult = false; };
            btnRow.Children.Add(close);
            var saveBtn = Ui.Btn("Save Karen", "OutlineBtn");
            saveBtn.MinHeight = 44;
            saveBtn.Margin = new Thickness(10, 0, 0, 0);
            saveBtn.Click += delegate { save(false); };
            btnRow.Children.Add(saveBtn);
            var nextBtn = Ui.Btn("Save and Add Next");
            nextBtn.MinHeight = 44;
            nextBtn.Margin = new Thickness(10, 0, 0, 0);
            nextBtn.Click += delegate { save(true); };
            btnRow.Children.Add(nextBtn);
            panel.Children.Add(btnRow);

            var keyHint = Ui.T("Enter / ↓ agla khaana · aakhri par Enter = Save and Add Next · Esc band",
                12.5, false, Ui.Muted);
            keyHint.HorizontalAlignment = HorizontalAlignment.Right;
            keyHint.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(keyHint);

            // Enter field se field: Pack → Loose → Expiry → Cost → save+next.
            Ui.AttachArrowNav(panel, delegate { save(true); });
            dialog.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { dialog.DialogResult = false; e.Handled = true; }
            };
            dialog.Loaded += delegate
            {
                if (selected != null) { packBox.Focus(); }
                else picker.FocusSearch();
            };
            dialog.ShowDialog();
            if (onSaved != null) onSaved();
        }
    }
}
