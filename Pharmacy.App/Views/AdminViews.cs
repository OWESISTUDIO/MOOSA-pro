using System;
using System.Collections.Generic;
using System.Data;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using ExcelDataReader;
using Microsoft.Win32;
using Pharmacy.Core;

namespace Pharmacy.App.Views
{
    // ---------------- Purchases ----------------
    public partial class PurchasesView : UserControl, IView
    {
        private ComboBox _supplierCombo;
        private TextBlock _supplierHint;
        private SearchPicker _search;
        private StackPanel _rowsPanel;
        private TextBox _batch, _paid, _wholeDisc, _docNo;
        private DatePicker _docDate;
        private TextBox _expiry;
        private TextBlock _balance;
        private LineVm _active;
        private Expander _defaults;
        private TextBlock _totalLabel, _subLabel, _status;
        private Button _saveBtn, _cancelEditBtn, _newTabBtn, _listTabBtn, _holdTabBtn, _holdBtn;
        private Grid _newPanel, _listPanel, _listHost, _holdPanel, _holdHost;
        private DataGrid _listGrid, _holdGrid;
        private long _holdId; // khuli hui hold invoice (Save par khatam)
        private TextBox _listSearch;
        private bool _saving;
        private bool _loadingEdit, _applyingSide;
        // Purchase modify mode (FAISAL): purani purchase yahin
        // khulti hai, Save par wahi purchase update — stock adjust.
        private long _editPurchaseId;
        private readonly List<LineVm> _lines = new List<LineVm>();
        // Hati hui row ka undo/redo (Ctrl+Z / Ctrl+Y).
        private readonly Stack<KeyValuePair<int, LineVm>> _removedUndo =
            new Stack<KeyValuePair<int, LineVm>>();
        private readonly Stack<KeyValuePair<int, LineVm>> _removedRedo =
            new Stack<KeyValuePair<int, LineVm>>();

        private class LineVm
        {
            public Medicine Med;
            public TextBox QtyBox, CostBox, FreeBox, DiscBox, Disc2Box, GstBox, BatchBox;
            public TextBox Packs, FreePacks, Exp;
            public TextBox[] Fields;
            public Border Row;
            public bool BatchTouched, ExpiryTouched;
            public TextBlock AmountLabel;
            public string StartQty = "", StartPacks = "", StartFreePacks = "", StartCost, StartFree = "", StartDisc = "", StartDisc2 = "", StartGst = "", StartBatch = "";
            public DateTime? StartExpiry;
            public int PackSize;
            public int Qty { get { return Count(QtyBox); } }
            public int FreeQty { get { return Count(FreeBox); } }
            public static int Count(TextBox b)
            {
                int n;
                return b != null && int.TryParse(b.Text, out n) && n > 0 ? n : 0;
            }
            public decimal DiscPct
            {
                get { return Math.Max(0m, Math.Min(100m, Ui.ParseDec(DiscBox != null ? DiscBox.Text : StartDisc))); }
            }
            public decimal DiscPct2
            {
                get { return Math.Max(0m, Math.Min(100m, Ui.ParseDec(Disc2Box != null ? Disc2Box.Text : StartDisc2))); }
            }
            public decimal GstPct
            {
                get { return Math.Max(0m, Math.Min(100m, Ui.ParseDec(GstBox != null ? GstBox.Text : StartGst))); }
            }
            public decimal CostDisplay { get { return Math.Max(0m, Ui.ParseDec(CostBox.Text)); } }
            public decimal Gross { get { return Money.Round(Count(Packs) * CostDisplay + Qty * CostDisplay / PackSize); } }
            public decimal Amount
            { get { return Gross - Discounts.Amount(Gross, DiscPct, DiscPct2); } }
            public decimal GstAmount { get { return Gst.Amount(Amount, GstPct); } }
        }

        public PurchasesView()
        {
            var page = new DockPanel { Margin = new Thickness(12,8,12,10) };
            var topGrid = new DockPanel();
            _search = new SearchPicker("Dawai ka naam likhen…", false);
            _search.RefocusAfterPick = false;
            _search.RateText = delegate(Medicine m) { return Ui.TpText(m); };
            _search.Picked += AddLine;
            _search.Message += delegate(string msg) { SetStatus(msg, true); };
            _status = Ui.T("", 13, false, Ui.Muted, true);
            _status.Margin = new Thickness(4, 3, 0, 3);
            _rowsPanel = new StackPanel();
            _supplierCombo = new ComboBox
            {
                MinHeight = 44, FontSize = 16, DisplayMemberPath = "Name",
                IsEditable = true, IsTextSearchEnabled = true
            };
            // List har dafa khulne par taza load ho — Suppliers tab
            // se naya supplier banaya ho to yahan foran aye, purani
            // khaali list chipki na rahe (FAISAL: list aa hi nahi rahi).
            TextSearch.SetTextPath(_supplierCombo, "Name");
            _supplierCombo.DropDownOpened += delegate
            {
                LoadSuppliers(SelectedSupplierId());
            };
            // Naam type karke chhor diya ho aur wahi supplier mojood
            // ho to khud select ho jaye — sirf likha naam save par
            // "supplier chunen" error na de.
            _supplierCombo.LostFocus += delegate { ResolveSupplierText(); };
            _supplierCombo.MinHeight = 34;
            _supplierCombo.FontSize = 14;
            _supplierHint = Ui.T("Pehle supplier banayen", 13, true, Ui.AmberInk);
            _supplierHint.Visibility = Visibility.Collapsed;
            var newSupplier = Ui.Btn("+ Naya Supplier", "GhostBtn");
            newSupplier.Click += delegate { QuickAddSupplier(); };
            _batch = Ui.Input();
            _expiry = Ui.Input();
            _batch.TextChanged += delegate { ApplyDefaults(false); };
            _expiry.TextChanged += delegate { ApplyDefaults(true); };
            _defaults = new Expander { Header = "Batch & Expiry (sab items)", FontSize = 14,
                Foreground = Ui.Ink, Width = 265, Margin = new Thickness(10,4,0,0),
                Content = Ui.Row(Ui.Field("Batch No",_batch,125), Ui.Field("Expiry MM/YY",_expiry,125)) };
            var searchBar = new DockPanel();
            DockPanel.SetDock(_defaults, Dock.Right);
            searchBar.Children.Add(_defaults);
            searchBar.Children.Add(_search);
            DockPanel.SetDock(searchBar, Dock.Top);
            topGrid.Children.Add(searchBar);
            DockPanel.SetDock(_status, Dock.Top);
            topGrid.Children.Add(_status);
            // Doc No / Doc Date (SeaSoft): supplier invoice ka
            // number aur date — ek slim line, khaali bhi chalega.
            _docNo = Ui.Input();
            _docNo.MaxLength = 40;
            _docDate = new DatePicker { MinHeight = 36, Width = 150, FontSize = 14 };
            var docRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(2, 0, 0, 6)
            };
            var docNoField = Ui.Field("Doc No", _docNo);
            docNoField.Width = 190;
            docRow.Children.Add(docNoField);
            var docDateField = Ui.Col(Ui.T("Doc Date", 13, true), _docDate);
            docDateField.Margin = new Thickness(12, 0, 0, 0);
            docRow.Children.Add(docDateField);
            var docHint = Ui.T("Supplier invoice ka number/date (khaali bhi chalega)",
                12.5, false, Ui.Muted, true);
            docHint.VerticalAlignment = VerticalAlignment.Bottom;
            docHint.Margin = new Thickness(12, 0, 0, 8);
            docRow.Children.Add(docHint);
            DockPanel.SetDock(docRow, Dock.Top);
            topGrid.Children.Add(docRow);

            _wholeDisc = Ui.Input();
            _paid = Ui.Input("", 17);
            _paid.FontWeight = FontWeights.Bold;
            _wholeDisc.TextChanged += delegate { Recalc(); };
            _paid.TextChanged += delegate { Recalc(); };
            _totalLabel = Ui.T("Rs 0", 22, true, Ui.Ink);
            _subLabel = Ui.T("Rs 0", 16, true, Ui.Muted);
            _balance = Ui.T("Rs 0", 17, true, Ui.AmberInk);
            _saveBtn = Ui.Btn("Save Purchase");
            _saveBtn.MinHeight = 46;
            _saveBtn.Click += delegate { Save(); };
            _cancelEditBtn = Ui.Btn("Cancel Edit", "GhostBtn");
            _cancelEditBtn.Visibility = Visibility.Collapsed;
            _cancelEditBtn.Click += delegate
            {
                bool wasHold = _holdId > 0;
                ClearForm();
                if (wasHold) ShowHold(); else ShowList();
            };
            _holdBtn = Ui.Btn("Hold Invoice", "OutlineBtn");
            _holdBtn.MinHeight = 46;
            _holdBtn.ToolTip = "Adhoori purchase hold par rakh den — stock/khata nahi badlega, Hold tab se wapis khulegi.";
            _holdBtn.Click += delegate { HoldInvoice(); };
            var pay = new Grid();
            int index = 0;
            foreach (var item in new FrameworkElement[] { Ui.Field("Discount %", _wholeDisc),
                AmountField("GST",_subLabel,Ui.CardBg), AmountField("Total",_totalLabel,Ui.Mint100),
                Ui.Field("Paid",_paid), AmountField("Balance",_balance,Ui.AmberBg),_holdBtn,_saveBtn })
            {
                pay.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(
                    new double[]{0.95,1.05,1.55,1.25,1.5,1.35,1.5}[index], GridUnitType.Star) });
                Grid.SetColumn(item,index++);
                item.Margin = new Thickness(5,0,5,0);
                item.VerticalAlignment = VerticalAlignment.Center;
                pay.Children.Add(item);
            }
            var footer = Ui.Card(pay,9);
            footer.Margin = new Thickness(0,8,0,0);
            DockPanel.SetDock(footer,Dock.Bottom);
            topGrid.Children.Add(footer);
            var head = Header();
            DockPanel.SetDock(head,Dock.Top);
            topGrid.Children.Add(head);
            topGrid.Children.Add(new ScrollViewer { Content = _rowsPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
            _newTabBtn = Ui.Btn("Nayi Purchase", "PrimaryBtn");
            _listTabBtn = Ui.Btn("Purani Purchases", "GhostBtn");
            _holdTabBtn = Ui.Btn("Hold Invoices", "GhostBtn");
            _newTabBtn.MinHeight = _listTabBtn.MinHeight = _holdTabBtn.MinHeight = 40;
            _listTabBtn.Margin = new Thickness(8, 0, 0, 0);
            _holdTabBtn.Margin = new Thickness(8, 0, 0, 0);
            _newTabBtn.Click += delegate { ShowNew(); };
            _listTabBtn.Click += delegate { ShowList(); };
            _holdTabBtn.Click += delegate { ShowHold(); };
            var tabs = new DockPanel { Margin = new Thickness(0,0,0,7) };
            var supplier = Ui.T("Supplier *",14,true);
            supplier.VerticalAlignment = VerticalAlignment.Center;
            supplier.Margin = new Thickness(16,0,8,0);
            tabs.Children.Add(_newTabBtn);
            tabs.Children.Add(_listTabBtn);
            tabs.Children.Add(_holdTabBtn);
            tabs.Children.Add(_cancelEditBtn);
            tabs.Children.Add(supplier);
            DockPanel.SetDock(newSupplier,Dock.Right);
            newSupplier.Margin = new Thickness(8,0,0,0);
            tabs.Children.Add(newSupplier);
            tabs.Children.Add(Ui.Col(_supplierCombo,_supplierHint));
            DockPanel.SetDock(tabs,Dock.Top);
            page.Children.Add(tabs);

            _newPanel = new Grid();
            _newPanel.Children.Add(topGrid);

            _listPanel = new Grid();
            _listPanel.Visibility = Visibility.Collapsed;
            var listDock = new DockPanel();
            var listSearchBox = Ui.SearchBox("Purchase / Doc number ya supplier naam likhen…", 380, out _listSearch);
            var debounced = Ui.Debounce(150, RefreshList);
            _listSearch.TextChanged += delegate { debounced(); };
            var listBar = ViewKit.ToolbarRow(listSearchBox);
            DockPanel.SetDock(listBar, Dock.Top);
            listDock.Children.Add(listBar);
            // 1366x768@125% (~1053 grid): fixed 834 + Supplier star
            // (min 150) = 984 — View/Modify/Delete poore dikhen.
            // Pehle fixed 1018 + 150 = 1168 tha, actions right se
            // kat jate thay (buttons asal mein ~183 chahiye).
            _listGrid = Ui.Grid(
                Ui.Col("Purchase", "NoText", 68),
                Ui.Col("Date / Time", "DateText", 150),
                Ui.Col("Supplier", "SupplierText", 0),
                Ui.Col("Doc No / Date", "DocText", 128),
                Ui.Col("Total", "TotalText", 104, null, true),
                Ui.Col("Paid", "PaidText", 92, null, true),
                Ui.Col("Baqi", "BaqiText", 92, null, true),
                Ui.ActionsCol(200,
                    new Ui.RowAction("View", "GhostBtn",
                        delegate(object vm) { var v = vm as PurchaseVm; if (v != null) ViewPurchase(v.P.Id); }),
                    new Ui.RowAction("Modify", "PrimaryBtn",
                        delegate(object vm) { var v = vm as PurchaseVm; if (v != null) LoadForEdit(v.P.Id); }),
                    new Ui.RowAction("Delete", "DangerBtn",
                        delegate(object vm) { var v = vm as PurchaseVm; if (v != null) DeletePurchase(v.P); })));
            _listGrid.MouseDoubleClick += delegate
            {
                var v = _listGrid.SelectedItem as PurchaseVm;
                if (v != null) LoadForEdit(v.P.Id);
            };
            _listGrid.PreviewKeyDown += delegate(object s2, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e))
                {
                    var v = _listGrid.SelectedItem as PurchaseVm;
                    if (v != null) LoadForEdit(v.P.Id);
                    e.Handled = true;
                }
            };
            Ui.SearchToGrid(_listSearch, _listGrid);
            _listHost = ViewKit.ListHost(_listGrid,
                "Koi purchase nahi hai",
                "Nayi Purchase se pehli purchase karen — purani yahan dikhengi.");
            listDock.Children.Add(_listHost);
            _listPanel.Children.Add(listDock);

            _holdPanel = new Grid();
            _holdPanel.Visibility = Visibility.Collapsed;
            var holdDock = new DockPanel();
            var holdNote = Ui.T("Hold par rakhi adhoori purchases — Open karke mukammal karen, phir Save Purchase dabayen. Hold se stock/khata nahi badalta.",
                13.5, false, Ui.Muted, true);
            holdNote.Margin = new Thickness(2, 0, 0, 10);
            DockPanel.SetDock(holdNote, Dock.Top);
            holdDock.Children.Add(holdNote);
            _holdGrid = Ui.Grid(
                Ui.Col("Hold", "NoText", 68),
                Ui.Col("Date / Time", "DateText", 150),
                Ui.Col("Supplier", "SupplierText", 0),
                Ui.Col("Doc No / Date", "DocText", 128),
                Ui.Col("Total", "TotalText", 104, null, true),
                Ui.Col("Paid", "PaidText", 92, null, true),
                Ui.ActionsCol(196,
                    new Ui.RowAction("Open", "PrimaryBtn",
                        delegate(object vm) { var v = vm as PurchaseHoldVm; if (v != null) OpenHold(v.H.Id); }),
                    new Ui.RowAction("Delete", "DangerBtn",
                        delegate(object vm) { var v = vm as PurchaseHoldVm; if (v != null) DeleteHold(v.H); })));
            _holdGrid.MouseDoubleClick += delegate
            {
                var v = _holdGrid.SelectedItem as PurchaseHoldVm;
                if (v != null) OpenHold(v.H.Id);
            };
            _holdGrid.PreviewKeyDown += delegate(object s2, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e))
                {
                    var v = _holdGrid.SelectedItem as PurchaseHoldVm;
                    if (v != null) OpenHold(v.H.Id);
                    e.Handled = true;
                }
            };
            _holdHost = ViewKit.ListHost(_holdGrid,
                "Koi hold invoice nahi hai",
                "Nayi Purchase mein Hold Invoice dabayen — adhoori purchase yahan mehfooz rahegi.");
            holdDock.Children.Add(_holdHost);
            _holdPanel.Children.Add(holdDock);

            // Dono panels ek hi host mein (ek ke oopar ek, jo active
            // wahi dikhe). Pehle dono seedha page DockPanel mein thay:
            // DockPanel sirf AAKHRI child ko fill karta hai, pehla
            // (_newPanel) left dock ho kar sirf content jitna chaura
            // rehta tha — is liye sab left aur right half khaali tha
            // (FAISAL photo). Host aakhri child hai, poori chaudai
            // aur oonchai fill karega; panels us ke andar stretch.
            var panelHost = new Grid();
            panelHost.Children.Add(_newPanel);
            panelHost.Children.Add(_listPanel);
            panelHost.Children.Add(_holdPanel);
            page.Children.Add(panelHost);

            Content = page;
            page.PreviewKeyDown += Navigate;
            // Header/footer khaanon (supplier, Doc No/Date, Discount,
            // Paid) mein bhi arrow travel; row ke khaane Navigate
            // pehle sambhal leta hai (Handled), is liye takrao nahi.
            Ui.AttachArrowNav(page);
            EnableRecovery();
            RebuildRows();
        }

        public void Refresh()
        {
            LoadSuppliers(SelectedSupplierId());
            if (_listPanel.Visibility == Visibility.Visible) RefreshList();
            if (_holdPanel.Visibility == Visibility.Visible) RefreshHold();
        }

        private void ShowNew()
        {
            _newPanel.Visibility = Visibility.Visible;
            _listPanel.Visibility = Visibility.Collapsed;
            _holdPanel.Visibility = Visibility.Collapsed;
            _newTabBtn.SetResourceReference(StyleProperty, "PrimaryBtn");
            _listTabBtn.SetResourceReference(StyleProperty, "GhostBtn");
            _holdTabBtn.SetResourceReference(StyleProperty, "GhostBtn");
        }

        private void ShowHold()
        {
            _newPanel.Visibility = Visibility.Collapsed;
            _listPanel.Visibility = Visibility.Collapsed;
            _holdPanel.Visibility = Visibility.Visible;
            _newTabBtn.SetResourceReference(StyleProperty, "GhostBtn");
            _listTabBtn.SetResourceReference(StyleProperty, "GhostBtn");
            _holdTabBtn.SetResourceReference(StyleProperty, "PrimaryBtn");
            RefreshHold();
        }

        private void RefreshHold()
        {
            try
            {
                var vms = new List<PurchaseHoldVm>();
                foreach (var h in App.Db.ListPurchaseHolds()) vms.Add(new PurchaseHoldVm(h));
                _holdGrid.ItemsSource = vms;
                if (vms.Count > 0) _holdGrid.SelectedIndex = 0;
                ViewKit.SetListEmpty(_holdHost, vms.Count == 0);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void ShowList()
        {
            _newPanel.Visibility = Visibility.Collapsed;
            _listPanel.Visibility = Visibility.Visible;
            _holdPanel.Visibility = Visibility.Collapsed;
            _newTabBtn.SetResourceReference(StyleProperty, "GhostBtn");
            _listTabBtn.SetResourceReference(StyleProperty, "PrimaryBtn");
            _holdTabBtn.SetResourceReference(StyleProperty, "GhostBtn");
            RefreshList();
        }

        private void RefreshList()
        {
            try
            {
                var vms = new List<PurchaseVm>();
                foreach (var p in App.Db.PreviousPurchases(_listSearch.Text.Trim(), 200))
                    vms.Add(new PurchaseVm(p));
                _listGrid.ItemsSource = vms;
                if (vms.Count > 0) _listGrid.SelectedIndex = 0;
                ViewKit.SetListEmpty(_listHost, vms.Count == 0);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void ViewPurchase(long purchaseId)
        {
            try
            {
                var pur = App.Db.GetPurchase(purchaseId);
                if (pur == null) { Ui.Err("Purchase nahi mili."); return; }
                Dialogs.ViewPurchase(pur);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void DeletePurchase(PurchaseRecord pur)
        {
            if (pur == null) return;
            if (!Ui.Confirm("Purchase #" + pur.Id + " (" + Ui.Rs(pur.Total) +
                            ") delete karen? Stock wapis kat jayega aur supplier khata theek ho jayega."))
                return;
            try
            {
                App.Db.DeletePurchase(pur.Id);
                if (_editPurchaseId == pur.Id) ClearForm();
                Ui.Info("Purchase #" + pur.Id + " delete ho gayi. Stock aur khata adjust ho gaya.");
                RefreshList();
                LoadSuppliers(SelectedSupplierId());
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // Purani purchase form mein kholo — Save par wahi purchase
        // update hogi, stock khud adjust (FAISAL).
        private void LoadForEdit(long purchaseId)
        {
            if (_lines.Count > 0 && _editPurchaseId != purchaseId &&
                !Ui.Confirm("Purchase form mein items hain jo save nahi hue. Purani purchase kholen? (mojooda items khatam ho jayenge)"))
                return;
            try
            {
                var pur = App.Db.GetPurchase(purchaseId);
                if (pur == null) { Ui.Err("Purchase nahi mili."); return; }
                foreach (var line in pur.Lines)
                    if (App.Db.GetMedicine(line.MedicineId)==null)
                    { Ui.Err("Dawai record missing hai. Purchase edit nahi ho sakti."); return; }
                if (_editPurchaseId==0 && _lines.Count>0) App.Db.SetSetting(RecoveryKey,"");
                _recoveryTimer.Stop();
                _loadingEdit = true;
                _lines.Clear(); _removedUndo.Clear(); _removedRedo.Clear();
                // Side batch/expiry pehle saaf — pichli purchase ya
                // nayi typing ka batch is purchase par na chipke.
                _batch.Text = "";
                _expiry.Clear();
                int skipped = 0;
                foreach (var l in pur.Lines)
                {
                    var med = App.Db.GetMedicine(l.MedicineId);
                    if (med == null) { skipped++; continue; }
                    _lines.Add(new LineVm
                    {
                        Med = med,
                        PackSize = Math.Max(1, l.UnitsPerPack),
                        StartQty = (l.ExtraLoose + (l.IsBox ? 0 : l.Qty)).ToString(),
                        StartPacks = l.IsBox ? l.Qty.ToString() : "",
                        StartFree = (l.FreeLooseQty + (l.IsBox ? 0 : l.FreeQty)).ToString(),
                        StartFreePacks = l.IsBox ? l.FreeQty.ToString() : "",
                        StartDisc = l.DiscountPct > 0 ? Ui.DecText(l.DiscountPct) : "",
                        StartDisc2 = l.DiscountPct2 > 0 ? Ui.DecText(l.DiscountPct2) : "",
                        // Purana purchase-level GST har item par aa
                        // jaye taake modify par total waisa hi rahe.
                        StartGst = l.GstPct > 0 ? Ui.DecText(l.GstPct)
                            : (pur.GstPct > 0 ? Ui.DecText(pur.GstPct) : ""),
                        StartCost = Ui.DecText4(l.IsBox ? l.CostRate : l.CostRate * Math.Max(1,l.UnitsPerPack)),
                        StartBatch = l.BatchNo ?? "", StartExpiry = l.Expiry,
                        BatchTouched = true, ExpiryTouched = true
                    });
                }
                _editPurchaseId = pur.Id;
                _holdId = 0;
                _docNo.Text = pur.DocNo ?? "";
                _docDate.SelectedDate = pur.DocDate;
                LoadSuppliers(pur.SupplierId);
                _wholeDisc.Text = pur.DiscountPct > 0 ? Ui.DecText(pur.DiscountPct) : "";
                _paid.Text = Ui.DecText(pur.Paid);
                _loadingEdit = false;
                _saveBtn.Content = "Modify Save Karen";
                _cancelEditBtn.Content = "Cancel Edit";
                _cancelEditBtn.Visibility = Visibility.Visible;
                ShowNew();
                RebuildRows();
                Recalc();
                SetStatus("Purchase #" + pur.Id + " MODIFY ho rahi hai — tabdeeli karke Modify Save dabayen. Stock khud adjust ho jayega." +
                    (skipped > 0 ? "  ! " + skipped + " line ki dawai delete ho chuki hai, wo line nahi khuli — save karne par wo purchase se nikal jayegi." : ""),
                    skipped > 0);
            }
            catch (Exception ex) { _loadingEdit = false; Ui.Err(ex); }
        }

        private void ClearForm()
        {
            _recoveryTimer.Stop();
            _lines.Clear(); _removedUndo.Clear(); _removedRedo.Clear();
            _editPurchaseId = 0;
            _holdId = 0;
            _docNo.Text = "";
            _docDate.SelectedDate = null;
            _paid.Text = "";
            _batch.Text = "";
            _wholeDisc.Text = "";
            _loadingEdit = true;
            _expiry.Clear();
            _loadingEdit = false;
            _saveBtn.Content = "Save Purchase";
            _cancelEditBtn.Content = "Cancel Edit";
            _cancelEditBtn.Visibility = Visibility.Collapsed;
            RebuildRows();
            Recalc();
        }

        private void SetStatus(string msg, bool error)
        {
            _status.Text = msg ?? "";
            _status.Foreground = error ? Ui.Red : Ui.Ink;
            _status.ToolTip = string.IsNullOrEmpty(msg) ? null : msg;
        }

        private void LoadSuppliers(long? keepId)
        {
            try
            {
                var vms = new List<SupplierVm>();
                foreach (var s in App.Db.ListSuppliers()) vms.Add(new SupplierVm(s));
                if (_supplierHint != null)
                    _supplierHint.Visibility = vms.Count == 0
                        ? Visibility.Visible : Visibility.Collapsed;
                // List wahi hai to ItemsSource dobara na lagayen —
                // warna dropdown khulte hi type kiya naam/selection
                // ur jata hai. Sirf tab badlen jab supplier badle hon.
                var current = _supplierCombo.ItemsSource as List<SupplierVm>;
                bool same = current != null && current.Count == vms.Count;
                if (same)
                    for (int i = 0; i < vms.Count; i++)
                        if (current[i].S.Id != vms[i].S.Id ||
                            current[i].S.Name != vms[i].S.Name) { same = false; break; }
                if (!same) _supplierCombo.ItemsSource = vms;
                if (keepId.HasValue)
                    foreach (var vm in (List<SupplierVm>)_supplierCombo.ItemsSource)
                        if (vm.S.Id == keepId.Value) { _supplierCombo.SelectedItem = vm; break; }
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // Type kiya naam kisi mojood supplier se bilkul mile to
        // wahi select kar den (list se click karna lazmi na ho).
        private void ResolveSupplierText()
        {
            if (_supplierCombo.SelectedItem != null) return;
            string text = (_supplierCombo.Text ?? "").Trim();
            if (text.Length == 0) return;
            var items = _supplierCombo.ItemsSource as List<SupplierVm>;
            if (items == null) return;
            foreach (var vm in items)
                if (string.Equals(vm.S.Name.Trim(), text,
                        StringComparison.OrdinalIgnoreCase))
                { _supplierCombo.SelectedItem = vm; return; }
        }

        private long? SelectedSupplierId()
        {
            var vm = _supplierCombo.SelectedItem as SupplierVm;
            if (vm != null) return vm.S.Id;
            // Selection na ho lekin type kiya naam mojood supplier
            // ka ho to wahi supplier hai.
            string text = (_supplierCombo.Text ?? "").Trim();
            var items = _supplierCombo.ItemsSource as List<SupplierVm>;
            if (text.Length > 0 && items != null)
                foreach (var item in items)
                    if (string.Equals(item.S.Name.Trim(), text,
                            StringComparison.OrdinalIgnoreCase))
                        return item.S.Id;
            return null;
        }

        private void QuickAddSupplier()
        {
            var values = Dialogs.Ask("Naya Supplier", "Supplier Banayen",
                new DialogField("Supplier ka naam *"), new DialogField("Phone"));
            if (values == null) return;
            try
            {
                long id = App.Db.SaveSupplier(0, values[0], values[1]);
                LoadSuppliers(id);
                SetStatus("Supplier ban gaya: " + values[0], false);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void AddLine(Medicine med)
        {
            DateTime? expiry;
            if (!ExpiryEntry.TryRead(_expiry.Text,out expiry))
            {
                _defaults.IsExpanded = true;
                BadPurchaseInput(_expiry,"Expiry MM/YY likhen.");
                return;
            }
            var line = new LineVm
            {
                Med = med, PackSize = Math.Max(1, med.UnitsPerPack),
                StartCost = Ui.DecText4(Tp.TpPackRate(med)),
                StartBatch = _batch.Text.Trim(), StartExpiry = expiry,
                StartDisc = med.DiscountPct > 0 ? Ui.DecText(med.DiscountPct) : "",
                StartDisc2 = med.DiscountPct2 > 0 ? Ui.DecText(med.DiscountPct2) : "",
                StartGst = med.GstPct > 0 ? Ui.DecText(med.GstPct) : ""
            };
            _lines.Add(line);
            if (_lines.Count == 1) _rowsPanel.Children.Clear();
            _rowsPanel.Children.Add(BuildRow(line));
            Recalc();
            SaveRecovery();
            FocusQty(line);
        }

        // Dawai add hotay hi focus QTY par (value selected) —
        // search ka refocus is ke baad queue se haarega (FAISAL:
        // quantity/free mein likha nahi ja raha tha).
        private void FocusQty(LineVm vm)
        {
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (vm.Packs != null && _lines.Contains(vm))
                {
                    vm.Packs.BringIntoView();
                    vm.Packs.Focus();
                    vm.Packs.SelectAll();
                }
            }), System.Windows.Threading.DispatcherPriority.Input);
        }

        private static StackPanel AmountField(string title, TextBlock text, System.Windows.Media.Brush fill)
        {
            return Ui.Col(Ui.T(title,13,true),new Border { Background=fill, CornerRadius=new CornerRadius(7),
                Padding=new Thickness(7,3,7,3), Height=38, Child=new Viewbox { Child=text,
                HorizontalAlignment=System.Windows.HorizontalAlignment.Left, StretchDirection=StretchDirection.DownOnly } });
        }

        private void ApplyDefaults(bool date)
        {
            if (_loadingEdit) return;
            _applyingSide = true;
            try
            {
                foreach (var v in _lines)
                {
                    if (date && !v.ExpiryTouched) v.Exp.Text = _expiry.Text;
                    if (!date && !v.BatchTouched) v.BatchBox.Text = _batch.Text;
                }
            }
            finally { _applyingSide=false; }
        }

        private static Grid Columns()
        {
            var g = new Grid();
            foreach (int width in new[]{210,57,57,57,57,106,113,88,58,58,56,118,35})
                g.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(width,GridUnitType.Star) });
            return g;
        }

        private static Border Header()
        {
            var grid = Columns();
            int i=0;
            foreach (var label in new[]{"Medicine","Qty\nDabba","Qty\nLoose","Free\nDabba","Free\nLoose",
                "Batch No","Expiry","TP Rate\n/ Dabba","Disc 1\n%","Disc 2\n%","GST\n%","Amount",""})
            {
                var t=Ui.T(label,12.5,true,Ui.White,true);
                t.TextAlignment=i==0 ? TextAlignment.Left : TextAlignment.Center;
                t.VerticalAlignment=VerticalAlignment.Center;
                Grid.SetColumn(t,i++); grid.Children.Add(t);
            }
            return new Border { Background=Ui.B("#23597F"), Padding=new Thickness(9,5,9,5),
                CornerRadius=new CornerRadius(8), Child=grid };
        }

        private void RebuildRows()
        {
            _active=null;
            _rowsPanel.Children.Clear();
            if (_lines.Count==0) _rowsPanel.Children.Add(Ui.EmptyState("Purchase khaali hai","Dawai search karke shamil karen."));
            foreach (var v in _lines) _rowsPanel.Children.Add(BuildRow(v));
        }

        private void SelectRow(LineVm v)
        {
            if (_active!=null && _active!=v) _active.Row.Background=Ui.Mint50;
            _active=v;
            v.Row.Background=Ui.RowSelected;
            v.Row.BringIntoView();
            ShowUnits(v);
        }

        private void ShowUnits(LineVm v)
        {
            long free=(long)LineVm.Count(v.FreePacks)*v.PackSize+v.FreeQty;
            long add=(long)LineVm.Count(v.Packs)*v.PackSize+v.Qty+free;
            SetStatus("Pack "+v.PackSize+"   ·   Retail "+Ui.Rs(v.Med.RetailRate)+"   ·   Stock "+v.Med.StockUnits+
                "   ·   Is row mein "+add+" units ("+free+" free)"+(_editPurchaseId>0 ? "   ·   Edit #"+_editPurchaseId : ""),false);
        }

        private Border BuildRow(LineVm v)
        {
            var g=Columns();
            var id=string.IsNullOrWhiteSpace(v.Med.Code)?v.Med.Id.ToString():v.Med.Code;
            var label=Ui.Col(Ui.T(v.Med.Name,14,true,Ui.Ink,true), Ui.T(id+"  ·  Pack "+v.PackSize,12,false,Ui.Muted,true));
            label.Margin=new Thickness(0,0,5,0);
            g.Children.Add(label);
            // Tarteeb (FAISAL): pehle Dabba, phir Loose — Qty aur
            // Free dono mein; Enter/arrow bhi isi tarteeb se chalega.
            v.Fields=new[]{
                v.Packs=Ui.Input(v.StartPacks), v.QtyBox=Ui.Input(v.StartQty),
                v.FreePacks=Ui.Input(v.StartFreePacks), v.FreeBox=Ui.Input(v.StartFree),
                v.BatchBox=Ui.Input(v.StartBatch), v.Exp=Ui.Input(ExpiryEntry.Display(v.StartExpiry)),
                v.CostBox=Ui.Input(v.StartCost), v.DiscBox=Ui.Input(v.StartDisc),
                v.Disc2Box=Ui.Input(v.StartDisc2), v.GstBox=Ui.Input(v.StartGst) };
            v.Exp.ToolTip="0827 = 08/2027 · dd/MM/yyyy";
            v.Exp.LostKeyboardFocus+=delegate {
                DateTime? date;
                if (ExpiryEntry.TryRead(v.Exp.Text,out date))
                {
                    bool touched=v.ExpiryTouched;
                    v.Exp.Text=ExpiryEntry.Display(date);
                    v.ExpiryTouched=touched;
                }
            };
            int col=1;
            foreach (var box in v.Fields)
            {
                box.FontSize=14;
                box.MaxLength=box==v.BatchBox ? 80 : box==v.Exp ? 10 : box==v.CostBox ? 12 : 9;
                box.GotKeyboardFocus+=delegate { box.BorderBrush=Ui.Teal500; };
                box.LostKeyboardFocus+=delegate { box.ClearValue(BorderBrushProperty); };
                box.Margin=new Thickness(2,0,2,0);
                box.Padding=new Thickness(2,2,2,2);
                box.MinHeight=33;
                box.TextAlignment=TextAlignment.Center;
                box.VerticalAlignment=VerticalAlignment.Center;
                Grid.SetColumn(box,col++);
                g.Children.Add(box);
                box.GotKeyboardFocus+=delegate { SelectRow(v); box.SelectAll(); };
                box.TextChanged+=delegate {
                    if (box==v.BatchBox) { if (!_applyingSide) v.BatchTouched=true; return; }
                    if (box==v.Exp) { if (!_applyingSide) v.ExpiryTouched=true; return; }
                    Recalc();
                    if (_active==v) ShowUnits(v);
                };
            }
            v.AmountLabel=Ui.T("",15,true);
            var amount=new Viewbox { Child=v.AmountLabel, StretchDirection=StretchDirection.DownOnly, Margin=new Thickness(4) };
            Grid.SetColumn(amount,11); g.Children.Add(amount);
            // Billing wale x jesa IconBtn: GhostBtn + local laal text
            // press par kale background mein ghayab ho jata tha.
            var remove=Ui.Btn("×","IconBtn");
            remove.FontSize=18;
            remove.Padding=new Thickness(0); remove.MinWidth=0; remove.MinHeight=26;
            remove.ToolTip="Remove item";
            remove.Click+=delegate { Remove(v); };
            Grid.SetColumn(remove,12); g.Children.Add(remove);
            return v.Row=new Border { Background=Ui.Mint50, Child=g, BorderThickness=new Thickness(1),
                BorderBrush=Ui.Line, Padding=new Thickness(8,6,8,6), CornerRadius=new CornerRadius(8), Margin=new Thickness(0,4,0,0) };
        }

        private void Remove(LineVm v)
        {
            if (!Ui.Confirm(v.Med.Name+" ko is purchase se hatayen?")) return;
            // Likhi hui values mehfooz kar len taake Ctrl+Z par
            // row bilkul waisi hi wapis aye.
            if (v.Fields!=null)
            {
                v.StartPacks=v.Packs.Text; v.StartQty=v.QtyBox.Text;
                v.StartFreePacks=v.FreePacks.Text; v.StartFree=v.FreeBox.Text;
                v.StartBatch=v.BatchBox.Text;
                DateTime? exp;
                if (ExpiryEntry.TryRead(v.Exp.Text,out exp)) v.StartExpiry=exp;
                v.StartCost=v.CostBox.Text; v.StartDisc=v.DiscBox.Text;
                v.StartDisc2=v.Disc2Box.Text; v.StartGst=v.GstBox.Text;
            }
            _removedUndo.Push(new KeyValuePair<int, LineVm>(_lines.IndexOf(v), v));
            _removedRedo.Clear();
            _rowsPanel.Children.Remove(v.Row);
            _lines.Remove(v);
            SaveRecovery();
            _active=null;
            if (_lines.Count==0) RebuildRows();
            Recalc(); SetStatus(v.Med.Name+" hata di. Ctrl+Z se wapis aa jayegi.",false);
            _search.FocusSearch();
        }

        public bool TryLocalUndo()
        {
            if (_removedUndo.Count==0) return false;
            var item=_removedUndo.Pop();
            if (_lines.Contains(item.Value)) return true;
            _lines.Insert(Math.Min(item.Key,_lines.Count), item.Value);
            _removedRedo.Push(item);
            RebuildRows(); SaveRecovery(); Recalc();
            SetStatus(item.Value.Med.Name+" purchase mein wapis aa gayi.",false);
            return true;
        }

        public bool TryLocalRedo()
        {
            if (_removedRedo.Count==0) return false;
            var item=_removedRedo.Pop();
            if (!_lines.Contains(item.Value)) return true;
            _lines.Remove(item.Value);
            _removedUndo.Push(item);
            RebuildRows(); SaveRecovery(); Recalc();
            SetStatus(item.Value.Med.Name+" purchase se phir hata di.",false);
            return true;
        }

        private void Navigate(object sender, KeyEventArgs e)
        {
            var box=e.OriginalSource as TextBox;
            if (_newPanel.Visibility!=Visibility.Visible) return;
            if (e.Key==Key.Enter && _supplierCombo.IsKeyboardFocusWithin && !_supplierCombo.IsDropDownOpen)
            { ResolveSupplierText(); _search.FocusSearch(); e.Handled=true; return; }
            if (box==null) return;
            if (e.Key==Key.Enter && (box==_batch || box==_expiry))
            {
                e.Handled=true;
                if (box==_batch) _expiry.Focus();
                else { _defaults.IsExpanded=false; _search.FocusSearch(); }
                return;
            }
            if (e.Key==Key.Enter && box==_docNo)
            { e.Handled=true; _docDate.Focus(); return; }
            if (e.Key==Key.Enter && (box==_wholeDisc || box==_paid))
            {
                e.Handled=true;
                if (box==_paid) Save(); else _paid.Focus();
                return;
            }
            if (_active==null) return;
            int i=Array.IndexOf(_active.Fields,box);
            if (i<0) return;
            // Delete (FAISAL): select dawai purchase se hate,
            // confirmation ke baad ek Enter se delete.
            if (e.Key==Key.Delete &&
                (Keyboard.Modifiers==ModifierKeys.None ||
                 Keyboard.Modifiers==ModifierKeys.Control))
            { e.Handled=true; Remove(_active); return; }
            if (e.Key==Key.Up || e.Key==Key.Down)
            {
                int row=_lines.IndexOf(_active)+(e.Key==Key.Up?-1:1);
                if (row>=0 && row<_lines.Count)
                {
                    var target=_lines[row].Fields[i];
                    if (_lines[row].Row!=null) _lines[row].Row.BringIntoView();
                    target.Focus(); target.SelectAll();
                }
                e.Handled=true;
                return;
            }
            if ((e.Key==Key.Left || e.Key==Key.Right) &&
                Keyboard.Modifiers==ModifierKeys.None)
            {
                // Text ke beech mein caret pehle; kinare par ya poori
                // value select ho to agla/pichla khaana (FAISAL).
                string text=box.Text ?? "";
                bool allSelected=text.Length>0 && box.SelectionLength>=text.Length;
                if (!allSelected)
                {
                    if (e.Key==Key.Right && box.CaretIndex<text.Length) return;
                    if (e.Key==Key.Left && box.SelectionStart>0) return;
                }
                int rowIndex=_lines.IndexOf(_active);
                int nextField=i+(e.Key==Key.Right?1:-1);
                e.Handled=true;
                if (nextField>=0 && nextField<_active.Fields.Length)
                {
                    var target=_active.Fields[nextField];
                    target.Focus(); target.SelectAll();
                }
                else if (e.Key==Key.Right && rowIndex+1<_lines.Count)
                {
                    var target=_lines[rowIndex+1].Fields[0];
                    if (_lines[rowIndex+1].Row!=null)
                        _lines[rowIndex+1].Row.BringIntoView();
                    target.Focus(); target.SelectAll();
                }
                else if (e.Key==Key.Left && rowIndex>0)
                {
                    var prev=_lines[rowIndex-1];
                    var target=prev.Fields[prev.Fields.Length-1];
                    if (prev.Row!=null) prev.Row.BringIntoView();
                    target.Focus(); target.SelectAll();
                }
                else if (e.Key==Key.Right) _search.FocusSearch();
                return;
            }
            if (e.Key!=Key.Enter && e.Key!=Key.Tab) return;
            e.Handled=true;
            DateTime? expiry;
            if (box==_active.Exp && !ExpiryEntry.TryRead(box.Text,out expiry))
            { BadPurchaseInput(box,"Expiry 0827 ya 08/2027 ki tarah likhen."); return; }
            int next=i+((Keyboard.Modifiers&ModifierKeys.Shift)!=0?-1:1);
            if (next<0 || next>=_active.Fields.Length) _search.FocusSearch();
            else _active.Fields[next].Focus();
        }

        // F3 (FAISAL): purchase mein select (active) dawai ki
        // direct edit — rates waghaira yahin badal len. Save ho
        // to is purchase ki us dawai wali har row par naya TP
        // rate/discount/GST khud lag jata hai, qty/batch/expiry
        // jo likha tha waisa hi rehta hai.
        private void EditSelectedMedicine()
        {
            // Search list mein highlight dawai pehle, warna active row.
            Medicine med = _search.HighlightedMedicine;
            var active = _active;
            if (med==null && active==null)
            {
                Ui.Err("Pehle dawai select karen (search list ya purchase ki row), phir F3 dabayen.");
                return;
            }
            if (med==null) med = active.Med;
            if (!Dialogs.EditMedicine(med)) { _search.FocusSearch(); return; }
            Medicine fresh;
            try { fresh = App.Db.GetMedicine(med.Id); }
            catch (Exception ex) { Ui.Err(ex); return; }
            if (fresh==null) { _search.FocusSearch(); return; }
            // Rows dobara banti hain — pehle likhi hui values
            // Start* mein mehfooz kar len taake kuch ghayab na ho.
            foreach (var v in _lines)
            {
                if (v.Fields==null) continue;
                v.StartQty=v.QtyBox.Text; v.StartPacks=v.Packs.Text;
                v.StartFree=v.FreeBox.Text; v.StartFreePacks=v.FreePacks.Text;
                v.StartBatch=v.BatchBox.Text;
                DateTime? exp;
                if (ExpiryEntry.TryRead(v.Exp.Text,out exp)) v.StartExpiry=exp;
                v.StartCost=v.CostBox.Text; v.StartDisc=v.DiscBox.Text;
                v.StartDisc2=v.Disc2Box.Text; v.StartGst=v.GstBox.Text;
                if (v.Med.Id==fresh.Id)
                {
                    v.Med=fresh;
                    v.PackSize=Math.Max(1,fresh.UnitsPerPack);
                    v.StartCost=Ui.DecText4(Tp.TpPackRate(fresh));
                    v.StartDisc=fresh.DiscountPct>0 ? Ui.DecText(fresh.DiscountPct) : "";
                    v.StartDisc2=fresh.DiscountPct2>0 ? Ui.DecText(fresh.DiscountPct2) : "";
                    v.StartGst=fresh.GstPct>0 ? Ui.DecText(fresh.GstPct) : "";
                }
            }
            RebuildRows();
            Recalc();
            SaveRecovery();
            SetStatus(fresh.Name+" edit ho gayi — naya TP rate purchase par lag gaya.",false);
            if (active!=null && _lines.Contains(active))
            {
                _active=active;
                if (active.Row!=null) SelectRow(active);
                if (active.Med.Id==fresh.Id) FocusQty(active);
                else _search.FocusSearch();
            }
            else _search.FocusSearch();
        }

        public bool HandleShortcut(Key key, bool ctrl)
        {
            // Search ab Ctrl+F hai; F3 select dawai ki edit hai.
            if (ctrl && key==Key.F)
            {
                // Hold mein chhupi hui Nayi Purchase search par focus
                // na jaye — hold grid par hi rahe.
                if (_listPanel.IsVisible) _listSearch.Focus();
                else if (_holdPanel.IsVisible) _holdGrid.Focus();
                else _search.FocusSearch();
                return true;
            }
            if (_holdPanel.IsVisible)
            {
                if (key==Key.Escape) ShowNew();
                else if (key==Key.F2 && _holdGrid.SelectedItem is PurchaseHoldVm)
                    OpenHold(((PurchaseHoldVm)_holdGrid.SelectedItem).H.Id);
                else if (key==Key.F2)
                    Ui.Err("Pehle hold invoice select karen, phir F2 dabayen.");
                // F3/F8 yahan bhi roken — pehle ye global handler se
                // Billing par jump kar dete thay (List panel ki tarah).
                else if (key==Key.F3 || key==Key.F8)
                    Ui.Err("Pehle Hold invoice Open karen ya Nayi Purchase mein dawai select karen, phir " +
                           (key==Key.F3 ? "F3 (edit)" : "F8 (purchase history)") + " dabayen.");
                else if (key==Key.F12 || (ctrl && key==Key.S))
                    Ui.Err("Yahan save nahi hoga — pehle Hold invoice Open karen, phir F12 / Ctrl+S se Save Purchase karen.");
                else if (key==Key.F4 || key==Key.F6)
                    Ui.Err("Supplier / Paid sirf Nayi Purchase mein hain — pehle Hold invoice Open karen.");
                else return false;
                return true;
            }
            if (_listPanel.IsVisible)
            {
                if (key==Key.F2 && _listGrid.SelectedItem is PurchaseVm) LoadForEdit(((PurchaseVm)_listGrid.SelectedItem).P.Id);
                else if (key==Key.F2)
                    Ui.Err("Pehle purani purchase select karen, phir F2 dabayen.");
                else if (key==Key.Escape) ShowNew();
                else if (key==Key.F3 || key==Key.F8)
                    Ui.Err("Pehle Nayi Purchase mein dawai select karen, phir " +
                           (key==Key.F3 ? "F3 (edit)" : "F8 (purchase history)") + " dabayen.");
                // F12/Ctrl+S khamoshi se nigal na len — wajah batayen.
                else if (key==Key.F12 || (ctrl && key==Key.S))
                    Ui.Err("Yahan save nahi hoga — Nayi Purchase mein purchase likh kar F12 / Ctrl+S dabayen, ya purani purchase Modify kholen.");
                else if (key==Key.F4 || key==Key.F6)
                    Ui.Err("Supplier / Paid sirf Nayi Purchase mein hain — purani purchase Modify kholen ya Nayi Purchase par jayen.");
                else return false;
                return true;
            }
            if (key==Key.F12 || (ctrl && key==Key.S)) Save();
            else if (key==Key.F3) EditSelectedMedicine();
            else if (key==Key.F4) _supplierCombo.Focus();
            else if (key==Key.F6) { _paid.Focus(); _paid.SelectAll(); }
            else if (key==Key.F8)
            {
                Medicine med = _search.HighlightedMedicine;
                if (med!=null) Dialogs.MedicineRateHistory(med.Id,med.Name);
                else if (_active!=null) Dialogs.MedicineRateHistory(_active.Med.Id,_active.Med.Name);
                else Ui.Err("Pehle dawai select karen (search list ya purchase ki row), phir F8 dabayen.");
            }
            else if (key==Key.F2) { if (_lines.Count>0) FocusQty(_active??_lines[0]); }
            else if (key==Key.Escape && _supplierCombo.IsDropDownOpen) _supplierCombo.IsDropDownOpen=false;
            else if (key==Key.Escape && _search.IsKeyboardFocusWithin) _search.Clear();
            else return false;
            return true;
        }


        // ---- Hold Invoice (SeaSoft): adhoori purchase mehfooz ----
        private void HoldInvoice()
        {
            if (_saving) return;
            if (_editPurchaseId != 0)
            { Ui.Err("Purani purchase MODIFY ho rahi hai — pehle Modify Save ya Cancel Edit karen, phir Hold karen."); return; }
            if (_lines.Count == 0)
            { Ui.Err("Hold ke liye pehle dawai shamil karen."); _search.FocusSearch(); return; }
            decimal wholeCheck, paidCheck;
            if (_wholeDisc.Text.Trim().Length > 0 &&
                (!Money.TryParse(_wholeDisc.Text, out wholeCheck) || wholeCheck < 0m || wholeCheck > 100m))
            { BadPurchaseInput(_wholeDisc, "Poori purchase discount 0 se 100% ke andar likhen."); return; }
            if (_paid.Text.Trim().Length > 0 &&
                (!Money.TryParse(_paid.Text, out paidCheck) || paidCheck < 0m))
            { BadPurchaseInput(_paid, "Paid sahi amount likhen."); return; }
            var lines = new List<PurchaseLine>();
            foreach (var vm in _lines)
            {
                int q; decimal d;
                foreach (var field in new[] { vm.Packs, vm.FreePacks })
                    if (field.Text.Trim() != "" && (!int.TryParse(field.Text, out q) || q < 0))
                    { BadPurchaseInput(field, "Dabba quantity sahi likhen."); return; }
                if (vm.QtyBox.Text.Trim().Length > 0 &&
                    (!int.TryParse(vm.QtyBox.Text.Trim(), out q) || q < 0))
                { BadPurchaseInput(vm.QtyBox, vm.Med.Name + ": QTY sahi number likhen."); return; }
                if (vm.FreeBox.Text.Trim().Length > 0 &&
                    (!int.TryParse(vm.FreeBox.Text.Trim(), out q) || q < 0))
                { BadPurchaseInput(vm.FreeBox, vm.Med.Name + ": BONUS sahi number likhen."); return; }
                if (vm.CostBox.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.CostBox.Text, out d) || d < 0m))
                { BadPurchaseInput(vm.CostBox, vm.Med.Name + ": TP RATE sahi likhen."); return; }
                foreach (var field in new[] { vm.DiscBox, vm.Disc2Box, vm.GstBox })
                    if (field.Text.Trim().Length > 0 &&
                        (!Money.TryParse(field.Text, out d) || d < 0m || d > 100m))
                    { BadPurchaseInput(field, vm.Med.Name + ": Discount/GST 0 se 100% ke andar likhen."); return; }
                DateTime? expiry;
                if (!ExpiryEntry.TryRead(vm.Exp.Text, out expiry))
                { BadPurchaseInput(vm.Exp, "Expiry MM/YY likhen."); return; }
                lines.Add(new PurchaseLine
                {
                    MedicineId = vm.Med.Id, Name = vm.Med.Name, Pack = vm.Med.Pack,
                    ProductCode = !string.IsNullOrWhiteSpace(vm.Med.Code)
                        ? vm.Med.Code.Trim() : vm.Med.Id.ToString(),
                    Qty = LineVm.Count(vm.Packs), ExtraLoose = vm.Qty,
                    IsBox = true, FreeQty = LineVm.Count(vm.FreePacks),
                    FreeLooseQty = vm.FreeQty, UnitsPerPack = vm.PackSize,
                    CostRate = vm.CostDisplay,
                    DiscountPct = vm.DiscPct, DiscountPct2 = vm.DiscPct2,
                    GstPct = vm.GstPct,
                    BatchNo = vm.BatchBox != null &&
                        !string.IsNullOrWhiteSpace(vm.BatchBox.Text)
                        ? vm.BatchBox.Text.Trim() : null,
                    Expiry = expiry
                });
            }
            var supplierId = SelectedSupplierId();
            if (!supplierId.HasValue && (_supplierCombo.Text ?? "").Trim().Length > 0)
            { Ui.Err("Supplier list se chunen ya naam khaali chhor kar Hold karen — sirf likha naam hold mein save nahi hoga."); _supplierCombo.Focus(); return; }
            try
            {
                long id = App.Db.SavePurchaseHold(_holdId,
                    supplierId.HasValue ? supplierId.Value : 0, lines,
                    Ui.ParseDec(_paid.Text),
                    Math.Max(0m, Math.Min(100m, Ui.ParseDec(_wholeDisc.Text))),
                    _docNo.Text.Trim(),
                    _docDate.SelectedDate.HasValue
                        ? _docDate.SelectedDate.Value.Date : (DateTime?)null);
                ClearForm();
                // Hold ho gayi to auto-recovery wali copy bhi khatam.
                App.Db.SetSetting(RecoveryKey, "");
                ShowHold();
                Ui.Info("Purchase Hold #" + id + " par rakh di gayi. Stock/khata nahi badla — Hold Invoices se Open karke mukammal karen.");
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void OpenHold(long holdId)
        {
            if (_lines.Count > 0 &&
                !Ui.Confirm("Purchase form mein items hain jo save nahi hue. Hold invoice kholen? (mojooda items khatam ho jayenge)"))
                return;
            try
            {
                var hold = App.Db.GetPurchaseHold(holdId);
                if (hold == null) { Ui.Err("Hold invoice nahi mili."); RefreshHold(); return; }
                foreach (var line in hold.Lines)
                    if (App.Db.GetMedicine(line.MedicineId) == null)
                    { Ui.Err("Dawai record missing hai. Hold invoice nahi khul sakti."); return; }
                if (_editPurchaseId == 0 && _holdId == 0 && _lines.Count > 0)
                    App.Db.SetSetting(RecoveryKey, "");
                _recoveryTimer.Stop();
                _loadingEdit = true;
                _lines.Clear(); _removedUndo.Clear(); _removedRedo.Clear();
                _batch.Text = "";
                _expiry.Clear();
                foreach (var l in hold.Lines)
                {
                    var med = App.Db.GetMedicine(l.MedicineId);
                    _lines.Add(new LineVm
                    {
                        Med = med,
                        PackSize = Math.Max(1, l.UnitsPerPack),
                        StartQty = (l.ExtraLoose + (l.IsBox ? 0 : l.Qty)).ToString(),
                        StartPacks = l.IsBox ? l.Qty.ToString() : "",
                        StartFree = (l.FreeLooseQty + (l.IsBox ? 0 : l.FreeQty)).ToString(),
                        StartFreePacks = l.IsBox ? l.FreeQty.ToString() : "",
                        StartDisc = l.DiscountPct > 0 ? Ui.DecText(l.DiscountPct) : "",
                        StartDisc2 = l.DiscountPct2 > 0 ? Ui.DecText(l.DiscountPct2) : "",
                        StartGst = l.GstPct > 0 ? Ui.DecText(l.GstPct) : "",
                        StartCost = Ui.DecText4(l.IsBox ? l.CostRate
                            : l.CostRate * Math.Max(1, l.UnitsPerPack)),
                        StartBatch = l.BatchNo ?? "", StartExpiry = l.Expiry,
                        BatchTouched = true, ExpiryTouched = true
                    });
                }
                _editPurchaseId = 0;
                _holdId = hold.Id;
                _docNo.Text = hold.DocNo ?? "";
                _docDate.SelectedDate = hold.DocDate;
                if (hold.SupplierId > 0) LoadSuppliers(hold.SupplierId);
                else { _supplierCombo.SelectedItem = null; _supplierCombo.Text = ""; }
                _wholeDisc.Text = hold.DiscountPct > 0 ? Ui.DecText(hold.DiscountPct) : "";
                _paid.Text = Ui.DecText(hold.Paid);
                _loadingEdit = false;
                _saveBtn.Content = "Save Purchase";
                _cancelEditBtn.Content = "Cancel Hold";
                _cancelEditBtn.Visibility = Visibility.Visible;
                ShowNew();
                RebuildRows();
                Recalc();
                SetStatus("Hold #" + hold.Id + " khul gayi — mukammal karke Save Purchase dabayen, hold khud khatam ho jayegi. Dobara Hold dabayen to yehi hold update hogi.", false);
            }
            catch (Exception ex) { _loadingEdit = false; Ui.Err(ex); }
        }

        private void DeleteHold(PurchaseHoldRecord hold)
        {
            if (hold == null) return;
            if (!Ui.Confirm("Hold #" + hold.Id + " (" + Ui.Rs(hold.Total) +
                            ") delete karen? Stock/khata par koi asar nahi hoga."))
                return;
            try
            {
                App.Db.DeletePurchaseHold(hold.Id);
                if (_holdId == hold.Id) ClearForm();
                Ui.Info("Hold #" + hold.Id + " delete ho gayi.");
                RefreshHold();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void Recalc()
        {
            decimal gross = 0m, subtotal = 0m;
            foreach (var vm in _lines)
            {
                gross += vm.Gross;
                subtotal += vm.Amount;
                if (vm.AmountLabel != null)
                {
                    vm.AmountLabel.Text = Ui.Rs(vm.Amount + vm.GstAmount);
                    vm.AmountLabel.ToolTip = vm.GstPct > 0
                        ? Ui.Rs(vm.Amount) + " + GST " + Gst.Text(vm.GstPct) + " " + Ui.Rs(vm.GstAmount)
                        : Ui.Rs(vm.Amount);
                    vm.AmountLabel.FontSize = vm.AmountLabel.Text.Length <= 11 ? 15
                        : vm.AmountLabel.Text.Length <= 13 ? 13.5 : 12;
                }
            }
            decimal wholePct = Math.Max(0m, Math.Min(100m, Ui.ParseDec(_wholeDisc.Text)));
            decimal wholeDisc = Money.Round(subtotal * wholePct / 100m);
            // GST per item: har item ka GST, poori purchase
            // discount ke tanasub se kam ho kar.
            decimal gstFactor = subtotal > 0
                ? Math.Max(0m, (subtotal - wholeDisc) / subtotal) : 1m;
            decimal gstAmt = 0m;
            foreach (var vm in _lines)
                gstAmt += Gst.Amount(vm.Amount * gstFactor, vm.GstPct);
            gstAmt = Money.Round(gstAmt);
            decimal total = subtotal - wholeDisc + gstAmt;
            decimal itemDisc = gross - subtotal;
            decimal paidNow = Ui.ParseDec(_paid.Text);
            decimal baqi = total - paidNow;
            _subLabel.Text = Ui.Rs(gstAmt);
            _subLabel.ToolTip = "Gross " + Ui.Rs(gross) + " · Discount " + Ui.Rs(itemDisc + wholeDisc);
            _totalLabel.Text = Ui.Rs(total);
            _balance.Text = (baqi < 0 ? "Advance " : "Baqi ") + Ui.Rs(Math.Abs(baqi));
        }

        private bool BadPurchaseInput(TextBox box, string msg)
        {
            Ui.Err(msg);
            if (box != null) { box.Focus(); box.SelectAll(); }
            return false;
        }

        private void Save()
        {
            if (_saving) return; // double-click se double purchase na ho
            var supplierId = SelectedSupplierId();
            if (!supplierId.HasValue) { Ui.Err("Supplier list se chunen — sirf naam likhne se naya supplier nahi banta. Naya ho to + Naya Supplier dabaa kar banayen."); _supplierCombo.Focus(); return; }
            // Ghalat likhai chup chaap 0/clamp ban kar save na ho.
            foreach (var vm in _lines)
            {
                int q; decimal d;
                foreach (var field in new[] { vm.Packs, vm.FreePacks })
                    if (field.Text.Trim() != "" && (!int.TryParse(field.Text, out q) || q < 0))
                    { BadPurchaseInput(field, "Dabba quantity sahi likhen."); return; }
                if (((long)LineVm.Count(vm.Packs) + LineVm.Count(vm.FreePacks)) * vm.PackSize + vm.Qty + vm.FreeQty > int.MaxValue)
                { BadPurchaseInput(vm.Packs,"Quantity bohat zyada hai."); return; }
                if (vm.QtyBox.Text.Trim().Length > 0 &&
                    (!int.TryParse(vm.QtyBox.Text.Trim(), out q) || q < 0))
                { BadPurchaseInput(vm.QtyBox, vm.Med.Name + ": QTY sahi number likhen."); return; }
                if (vm.FreeBox.Text.Trim().Length > 0 &&
                    (!int.TryParse(vm.FreeBox.Text.Trim(), out q) || q < 0))
                { BadPurchaseInput(vm.FreeBox, vm.Med.Name + ": BONUS sahi number likhen."); return; }
                if (vm.CostBox.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.CostBox.Text, out d) || d < 0m))
                { BadPurchaseInput(vm.CostBox, vm.Med.Name + ": TP RATE sahi likhen."); return; }
                if (vm.DiscBox.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.DiscBox.Text, out d) || d < 0m || d > 100m))
                { BadPurchaseInput(vm.DiscBox, vm.Med.Name + ": Discount % 0 se 100% ke andar likhen."); return; }
                if (vm.Disc2Box.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.Disc2Box.Text, out d) || d < 0m || d > 100m))
                { BadPurchaseInput(vm.Disc2Box, vm.Med.Name + ": doosra Discount % 0 se 100% ke andar likhen."); return; }
                if (vm.GstBox.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.GstBox.Text, out d) || d < 0m || d > 100m))
                { BadPurchaseInput(vm.GstBox, vm.Med.Name + ": GST 0 se 100% ke andar likhen."); return; }
            }
            decimal wholeCheck, paidCheck;
            if (_wholeDisc.Text.Trim().Length > 0 &&
                (!Money.TryParse(_wholeDisc.Text, out wholeCheck) || wholeCheck < 0m || wholeCheck > 100m))
            { BadPurchaseInput(_wholeDisc, "Poori purchase discount 0 se 100% ke andar likhen."); return; }
            if (_paid.Text.Trim().Length > 0 &&
                (!Money.TryParse(_paid.Text, out paidCheck) || paidCheck < 0m))
            { BadPurchaseInput(_paid, "Paid sahi amount likhen."); return; }
            var lines = new List<PurchaseLine>();
            foreach (var vm in _lines)
            {
                DateTime? expiry;
                if (!ExpiryEntry.TryRead(vm.Exp.Text,out expiry))
                { BadPurchaseInput(vm.Exp, "Expiry MM/YY likhen."); return; }
                if (vm.Qty == 0 && vm.FreeQty == 0 && LineVm.Count(vm.Packs) == 0 && LineVm.Count(vm.FreePacks) == 0)
                { BadPurchaseInput(vm.Packs, "Quantity likhen ya row remove karen."); return; }
                lines.Add(new PurchaseLine
                {
                    MedicineId = vm.Med.Id,
                    Name = vm.Med.Name,
                    Pack = vm.Med.Pack,
                    ProductCode = !string.IsNullOrWhiteSpace(vm.Med.Code)
                        ? vm.Med.Code.Trim() : vm.Med.Id.ToString(),
                    Qty = LineVm.Count(vm.Packs), ExtraLoose = vm.Qty,
                    IsBox = true, FreeQty = LineVm.Count(vm.FreePacks), FreeLooseQty = vm.FreeQty,
                    UnitsPerPack = vm.PackSize,
                    CostRate = vm.CostDisplay,
                    DiscountPct = vm.DiscPct, DiscountPct2 = vm.DiscPct2,
                    GstPct = vm.GstPct,
                    // Har item ka apna Batch No / Exp Date (invoice).
                    BatchNo = vm.BatchBox != null &&
                        !string.IsNullOrWhiteSpace(vm.BatchBox.Text)
                        ? vm.BatchBox.Text.Trim() : null,
                    Expiry = expiry
                });
            }
            if (lines.Count == 0) { Ui.Err("Purchase khaali hai — dawai shamil karen."); return; }
            long paidQty = 0;
            decimal grossCheck = 0m, subCheck = 0m;
            foreach (var l in lines) { paidQty += l.PaidUnits; grossCheck += l.Gross; subCheck += l.Amount; }
            if (paidQty <= 0)
            { Ui.Err("Purchase mein sirf FREE hai — paid quantity bhi likhen."); return; }
            decimal wholePctCheck = Math.Max(0m, Math.Min(100m, Ui.ParseDec(_wholeDisc.Text)));
            decimal taxableCheck = subCheck - Money.Round(subCheck * wholePctCheck / 100m);
            decimal totalCheck = PurchaseCalculator.Compute(lines, wholePctCheck, 0m).Total;
            if (Ui.ParseDec(_paid.Text) > totalCheck &&
                !Ui.Confirm("Paid (" + Ui.Rs(Ui.ParseDec(_paid.Text)) + ") total (" +
                            Ui.Rs(totalCheck) + ") se zyada hai. Zyada raqam supplier advance ho jayegi. Phir bhi save karen?"))
                return;
            bool expiredLine = false;
            foreach (var l in lines)
                if (l.Expiry.HasValue && l.Expiry.Value.Date < DateTime.Today) expiredLine = true;
            if (expiredLine &&
                !Ui.Confirm("Expiry date guzri hui hai — ye stock expired dikhega. Phir bhi purchase save karen?"))
                return;
            if (_editPurchaseId == 0)
            {
                try
                {
                    long prior = App.Db.SimilarPurchase(supplierId.Value,lines,DateTime.Today);
                    if (prior>0 && !Ui.Confirm("Aaj purchase #"+prior+" mein isi supplier ki dawai, batch aur quantity milti hai. Dobara save karen?")) return;
                }
                catch(Exception ex) { Ui.Err(ex); return; }
            }
            _saving = true;
            try
            {
                decimal wholePct = Math.Max(0m, Math.Min(100m, Ui.ParseDec(_wholeDisc.Text)));
                string docNo = _docNo.Text.Trim();
                DateTime? docDate = _docDate.SelectedDate.HasValue
                    ? _docDate.SelectedDate.Value.Date : (DateTime?)null;
                if (_editPurchaseId != 0)
                {
                    App.Db.UpdatePurchase(_editPurchaseId, supplierId.Value, lines,
                        Ui.ParseDec(_paid.Text), wholePct, 0m, docNo, docDate);
                    Ui.Info("Purchase #" + _editPurchaseId + " modify ho gayi. Stock adjust ho gaya.");
                }
                else
                {
                    // Hold se khuli purchase: hold delete bhi
                    // purchase wali transaction mein (atomic).
                    if (_holdId > 0)
                        App.Db.RecordPurchaseFromHold(_holdId, supplierId.Value, lines,
                            Ui.ParseDec(_paid.Text), wholePct, 0m, RecoveryKey, docNo, docDate);
                    else
                        App.Db.RecordPurchase(supplierId.Value, lines,
                            Ui.ParseDec(_paid.Text), wholePct, 0m, RecoveryKey, docNo, docDate);
                    Ui.Info("Purchase save ho gayi. Stock barh gaya.");
                }
                ClearForm();
                LoadSuppliers(supplierId);
                SetStatus("Purchase save ho gayi — agli purchase ke liye dawai search karen.", false);
                _search.FocusSearch();
            }
            catch (Exception ex) { Ui.Err(ex); }
            finally { _saving = false; }
        }
    }

    // ---------------- Suppliers ----------------
    public class SuppliersView : UserControl, IView
    {
        private DataGrid _grid;
        private TextBox _search;
        private Grid _host;
        private List<SupplierVm> _all = new List<SupplierVm>();

        public SuppliersView()
        {
            var page = ViewKit.Page("Suppliers", "Supplier khata — kitna khareeda, kitna diya, kitna baqi.");
            var add = Ui.Btn("+  Naya Supplier");
            add.MinHeight = 42;
            add.Click += delegate { Edit(null); };
            var searchBox = Ui.SearchBox("Supplier ka naam ya phone likhen…", 360, out _search);
            var debouncedSearch = Ui.Debounce(100, ApplySearch);
            _search.TextChanged += delegate { debouncedSearch(); };
            var bar = ViewKit.ToolbarRow(searchBox, add);
            DockPanel.SetDock(bar, Dock.Top);
            page.Children.Add(bar);
            // Edit/Payment har supplier ki row ke right end par (FAISAL) —
            // upar wale buttons hata diye, sirf "+ Naya" upar raha.
            // 125% full-width grid ~1045: phone aur bare amounts poore,
            // naam ko ~325 (pehle phone/amount kat-te thay).
            _grid = Ui.Grid(
                Ui.Col("Supplier", "Name", 0),
                Ui.Col("Phone", "Phone", 118),
                Ui.Col("Total Khareeda", "PurchasedText", 134, null, true),
                Ui.Col("Total Diya", "PaidText", 124, null, true),
                Ui.Col("Baqi (Balance)", "BalanceText", 134, null, true),
                Ui.ActionsCol(210,
                    new Ui.RowAction("Edit", "GhostBtn",
                        delegate(object vm) { var v = vm as SupplierVm; if (v != null) Edit(v.S); }),
                    new Ui.RowAction("Payment", "PrimaryBtn",
                        delegate(object vm) { var v = vm as SupplierVm; if (v != null) Pay(v.S); }),
                    new Ui.RowAction("Delete", "DangerBtn",
                        delegate(object vm) { var v = vm as SupplierVm; if (v != null) Delete(v.S); })));
            _grid.PreviewKeyDown += delegate(object s2, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e))
                {
                    var v = _grid.SelectedItem as SupplierVm;
                    if (v != null) Edit(v.S);
                    e.Handled = true;
                }
            };
            Ui.SearchToGrid(_search, _grid);
            _host = ViewKit.ListHost(_grid,
                "Abhi koi supplier nahi hai",
                "Upar se \"+ Naya Supplier\" banayen.");
            page.Children.Add(_host);
            Content = page;
        }

        public void Refresh()
        {
            try
            {
                _all = new List<SupplierVm>();
                foreach (var s in App.Db.ListSuppliers()) _all.Add(new SupplierVm(s));
                ApplySearch();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void ApplySearch()
        {
            string q = (_search.Text ?? "").Trim().ToLowerInvariant();
            var rows = new List<SupplierVm>();
            foreach (var vm in _all)
                if (q.Length == 0 || vm.Name.ToLowerInvariant().Contains(q) ||
                    vm.Phone.ToLowerInvariant().Contains(q))
                    rows.Add(vm);
            _grid.ItemsSource = rows;
            if (rows.Count > 0) _grid.SelectedIndex = 0;
            ViewKit.SetListEmpty(_host, rows.Count == 0,
                q.Length > 0 ? "Search se koi supplier nahi mila" : "Abhi koi supplier nahi hai",
                q.Length > 0 ? "Naam ya phone dobara likhen."
                    : "Upar se \"+ Naya Supplier\" banayen.");
        }

        private void Edit(Supplier existing)
        {
            var values = Dialogs.AskMore(existing == null ? "Naya Supplier" : "Supplier Edit",
                "Save Karen", existing == null ? new Action<string[]>(v => {
                    App.Db.SaveSupplier(0, v[0], v[1]); Refresh();
                }) : null,
                new DialogField("Naam *", existing != null ? existing.Name : ""),
                new DialogField("Phone", existing != null ? existing.Phone ?? "" : ""));
            if (values == null) return;
            try
            {
                App.Db.SaveSupplier(existing != null ? existing.Id : 0, values[0], values[1]);
                Refresh();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void Pay(Supplier s)
        {
            if (s == null) { Ui.Err("Pehle supplier select karen."); return; }
            var values = Dialogs.Ask("Payment — " + s.Name + " (Baqi " + Ui.Rs(s.Balance) + ")",
                "Payment Save Karen",
                new DialogField("Amount (Rs) *", Ui.DecText(Math.Max(0m, s.Balance))),
                new DialogField("Note", ""));
            if (values == null) return;
            if (Ui.ParseDec(values[0]) <= 0m) { Ui.Err("Amount likhen (0 se zyada)."); return; }
            try
            {
                App.Db.PaySupplier(s.Id, Ui.ParseDec(values[0]), values[1]);
                Ui.Info("Payment save ho gayi.");
                Refresh();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void Delete(Supplier s)
        {
            if (s == null) return;
            if (!Ui.Confirm("Supplier '" + s.Name + "' delete karen?")) return;
            try { App.Db.DeleteSupplier(s.Id); Refresh(); }
            catch (Exception ex) { Ui.Err(ex); }
        }
    }

    // ---------------- Parties ----------------
    public class PartiesView : UserControl, IView
    {
        private DataGrid _grid;
        private TextBox _search;
        private Grid _host;
        private List<PartyVm> _all = new List<PartyVm>();

        public PartiesView()
        {
            var page = ViewKit.Page("Parties (Khata)", "Wholesale customer khata — balance, payment aur credit note.");
            var add = Ui.Btn("+  Nayi Party");
            add.MinHeight = 42;
            add.Click += delegate { Edit(null); };
            var searchBox = Ui.SearchBox("Party ka naam ya phone likhen…", 360, out _search);
            var debouncedSearch = Ui.Debounce(100, ApplySearch);
            _search.TextChanged += delegate { debouncedSearch(); };
            var bar = ViewKit.ToolbarRow(searchBox, add);
            DockPanel.SetDock(bar, Dock.Top);
            page.Children.Add(bar);
            // View/Edit/Payment/Credit Note/Delete har party ki row ke
            // right end par (FAISAL) — upar sirf "+ Nayi Party" hai.
            _grid = Ui.Grid(
                Ui.Col("Party", "Name", 0),
                Ui.Col("Phone", "Phone", 118),
                Ui.Col("Balance (Baqi)", "BalanceText", 140, null, true),
                Ui.ActionsCol(396,
                    new Ui.RowAction("View", "GhostBtn",
                        delegate(object vm) { var v = vm as PartyVm; if (v != null) ViewLedger(v.P); }),
                    new Ui.RowAction("Edit", "OutlineBtn",
                        delegate(object vm) { var v = vm as PartyVm; if (v != null) Edit(v.P); }),
                    new Ui.RowAction("Payment Mili", "PrimaryBtn",
                        delegate(object vm) { var v = vm as PartyVm; if (v != null) Payment(v.P, false); }),
                    new Ui.RowAction("Credit Note", "GhostBtn",
                        delegate(object vm) { var v = vm as PartyVm; if (v != null) Payment(v.P, true); }),
                    new Ui.RowAction("Delete", "DangerBtn",
                        delegate(object vm) { var v = vm as PartyVm; if (v != null) Delete(v.P); })));
            _grid.MouseDoubleClick += delegate
            {
                var vm = _grid.SelectedItem as PartyVm;
                if (vm != null) ViewLedger(vm.P);
            };
            _grid.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e))
                {
                    var vm = _grid.SelectedItem as PartyVm;
                    if (vm != null) ViewLedger(vm.P);
                    e.Handled = true;
                }
            };
            Ui.SearchToGrid(_search, _grid);
            _host = ViewKit.ListHost(_grid,
                "Abhi koi party nahi hai",
                "Upar se \"+ Nayi Party\" banayen — khata yahan chalega.");
            page.Children.Add(_host);
            Content = page;
        }

        // Khata view — opening balance se lekar har bill/payment/credit
        // note tartib se, har line par us waqt ka balance.
        private void ViewLedger(Party p)
        {
            if (p == null) return;
            List<PartyLedgerVm> vms;
            try
            {
                vms = new List<PartyLedgerVm>();
                foreach (var e in App.Db.PartyLedger(p.Id)) vms.Add(new PartyLedgerVm(e));
            }
            catch (Exception ex) { Ui.Err(ex); return; }

            var panel = new DockPanel { Margin = new Thickness(22) };
            var head = Ui.Col(
                Ui.T("Khata — " + p.Name, 20, true, Ui.Ink, true),
                Ui.T((string.IsNullOrEmpty(p.Phone) ? "" : p.Phone + "  ·  ") +
                     "Balance (Baqi): " + Ui.Rs(p.Balance), 14.5, true, Ui.Ink, true));
            head.Margin = new Thickness(2, 0, 0, 12);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);

            var close = Ui.Btn("Band Karen (Esc)", "GhostBtn");
            close.MinHeight = 44;
            var btnRow = Ui.Row(close);
            btnRow.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
            btnRow.Margin = new Thickness(0, 12, 0, 0);
            DockPanel.SetDock(btnRow, Dock.Bottom);
            panel.Children.Add(btnRow);

            if (vms.Count == 0)
            {
                panel.Children.Add(Ui.T("Khata khaali hai — abhi koi bill ya payment nahi hui.",
                    15, false, Ui.Muted, true));
            }
            else
            {
                var grid = Ui.Grid(
                    Ui.Col("Date", "DateText", 124),
                    Ui.Col("Tafseel", "DetailText", 0),
                    Ui.Col("Amount", "AmountText", 152, null, true),
                    Ui.Col("Balance", "BalanceText", 152, null, true));
                grid.ItemsSource = vms;
                var card = Ui.Card(grid, 8);
                card.Background = Ui.Mint50;
                card.VerticalAlignment = VerticalAlignment.Top;
                panel.Children.Add(card);
            }

            var dialog = Ui.MakeDialog("Khata — " + p.Name + " — MOOSApro", panel, 800, 560);
            dialog.MaxHeight = SystemParameters.WorkArea.Height - 16;
            dialog.ResizeMode = ResizeMode.NoResize;
            close.Click += delegate { dialog.DialogResult = false; };
            dialog.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Escape ||
                    (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e)))
                { dialog.DialogResult = false; e.Handled = true; }
            };
            dialog.Loaded += delegate { close.Focus(); };
            dialog.ShowDialog();
        }

        public void Refresh()
        {
            try
            {
                _all = new List<PartyVm>();
                foreach (var p in App.Db.ListParties()) _all.Add(new PartyVm(p));
                ApplySearch();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void ApplySearch()
        {
            string q = (_search.Text ?? "").Trim().ToLowerInvariant();
            var rows = new List<PartyVm>();
            foreach (var vm in _all)
                if (q.Length == 0 || vm.Name.ToLowerInvariant().Contains(q) ||
                    vm.Phone.ToLowerInvariant().Contains(q))
                    rows.Add(vm);
            _grid.ItemsSource = rows;
            if (rows.Count > 0) _grid.SelectedIndex = 0;
            ViewKit.SetListEmpty(_host, rows.Count == 0,
                q.Length > 0 ? "Search se koi party nahi mili" : "Abhi koi party nahi hai",
                q.Length > 0 ? "Naam ya phone dobara likhen."
                    : "Upar se \"+ Nayi Party\" banayen — khata yahan chalega.");
        }

        private static decimal OpeningAmount(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return 0m;
            decimal amount;
            if (!Money.TryParse(text, out amount)) throw new ArgumentException("Opening balance mein raqam likhen.");
            return amount;
        }

        private void Edit(Party existing)
        {
            var values = existing == null
                ? Dialogs.AskMore("Nayi Party", "Save Karen", v => {
                    App.Db.SaveParty(0, v[0], v[1], OpeningAmount(v[2])); Refresh();
                },
                    new DialogField("Naam *"), new DialogField("Phone"),
                    new DialogField("Opening balance (Rs)", "0"))
                : Dialogs.Ask("Party Edit", "Save Karen",
                    new DialogField("Naam *", existing.Name),
                    new DialogField("Phone", existing.Phone ?? ""));
            if (values == null) return;
            try
            {
                App.Db.SaveParty(existing != null ? existing.Id : 0, values[0], values[1],
                    existing == null ? OpeningAmount(values[2]) : 0m);
                Refresh();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void Payment(Party p, bool creditNote)
        {
            if (p == null) { Ui.Err("Pehle party select karen."); return; }
            var values = Dialogs.Ask(
                (creditNote ? "Credit Note — " : "Payment — ") + p.Name + " (Balance " + Ui.Rs(p.Balance) + ")",
                creditNote ? "Credit Note Banayen" : "Payment Save Karen",
                new DialogField("Amount (Rs) *", ""),
                new DialogField("Note", ""));
            if (values == null) return;
            decimal amount = Ui.ParseDec(values[0]);
            if (amount <= 0) { Ui.Err("Amount likhen."); return; }
            try
            {
                if (creditNote)
                {
                    long id = App.Db.CreditNote(p.Id, amount, values[1]);
                    Ui.Info("Credit Note CN-" + id + " ban gaya. Balance kam ho gaya.");
                }
                else
                {
                    App.Db.PartyPayment(p.Id, amount, values[1]);
                    Ui.Info("Payment save ho gayi.");
                }
                Refresh();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void Delete(Party p)
        {
            if (p == null) return;
            if (!Ui.Confirm("Party '" + p.Name + "' delete karen?")) return;
            try { App.Db.DeleteParty(p.Id); Refresh(); }
            catch (Exception ex) { Ui.Err(ex); }
        }
    }

    // ---------------- Reports ----------------
    // Saaf screen (FAISAL: "yahan to khach khana hai"): upar sirf filter
    // chips + search + ek Download button. Download dabane par period
    // (Today / This Week / This Month / Custom range) aur neeche PDF /
    // Excel / WhatsApp ka option khulta hai. Har din ki row par right side
    // View + PDF + Excel. Delete yahan nahi hai — sale ka data report se
    // delete nahi hota, wo Previous Bills se return hota hai.
    public class ReportsView : UserControl, IView
    {
        private DataGrid _grid;
        private TextBox _search;
        private DatePicker _from, _to;
        private StackPanel _rangeRow;
        private TextBlock _periodLabel;
        private Grid _host;
        private TextBlock _cardSales, _cardBills, _cardProfit, _cardReturns;
        private readonly Dictionary<string, Button> _filterBtns = new Dictionary<string, Button>();
        private string _period = "today";
        private List<ReportVm> _allRows = new List<ReportVm>();
        private ReportData _report;

        public ReportsView()
        {
            var page = ViewKit.Page("Reports",
                "Sale aur munafa — sirf Admin ke liye.");

            // Toolbar: filter chips + search (left), ek Download button (right).
            var toolbar = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var download = Ui.Btn("⬇  Download  (F8)");
            download.MinHeight = 42;
            download.FontSize = 15.5;
            download.Click += delegate { OpenDownloadDialog(); };
            DockPanel.SetDock(download, Dock.Right);
            toolbar.Children.Add(download);
            if (App.IsAdmin)
            {
                var cash = Ui.Btn("Cash In / Expense", "OutlineBtn");
                cash.MinHeight = 42;
                cash.FontSize = 15;
                cash.Margin = new Thickness(0, 0, 10, 0);
                cash.ToolTip = "Cash In, Cash Out aur Expense (kharcha) likhen — Net Profit mein shamil hoga.";
                cash.Click += delegate { OpenCashDialog(); };
                DockPanel.SetDock(cash, Dock.Right);
                toolbar.Children.Add(cash);
            }

            var left = new StackPanel { Orientation = Orientation.Horizontal };
            AddFilterBtn(left, "today", "Today");
            AddFilterBtn(left, "week", "This Week");
            AddFilterBtn(left, "month", "This Month");
            AddFilterBtn(left, "custom", "Custom");
            var searchBox = Ui.SearchBox("Date search karen…", 240, out _search);
            searchBox.Margin = new Thickness(6, 0, 0, 0);
            _search.ToolTip = "Date search karen — masalan: 11 Dec";
            var debouncedSearch = Ui.Debounce(100, ApplySearch);
            _search.TextChanged += delegate { debouncedSearch(); };
            left.Children.Add(searchBox);
            toolbar.Children.Add(left);
            DockPanel.SetDock(toolbar, Dock.Top);
            page.Children.Add(toolbar);

            // Custom range pickers — sirf Custom filter par nazar ate hain.
            _from = new DatePicker { SelectedDate = DateTime.Today.AddDays(-6), MinHeight = 38, Width = 160 };
            _to = new DatePicker { SelectedDate = DateTime.Today, MinHeight = 38, Width = 160 };
            _from.SelectedDateChanged += delegate { Show(); };
            _to.SelectedDateChanged += delegate { Show(); };
            _rangeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(2, 0, 0, 10) };
            _rangeRow.Children.Add(Ui.T("Kahan date se", 14, true, Ui.Muted));
            _from.Margin = new Thickness(8, 0, 14, 0);
            _rangeRow.Children.Add(_from);
            _rangeRow.Children.Add(Ui.T("kahan tak", 14, true, Ui.Muted));
            _to.Margin = new Thickness(8, 0, 0, 0);
            _rangeRow.Children.Add(_to);
            DockPanel.SetDock(_rangeRow, Dock.Top);
            page.Children.Add(_rangeRow);

            // Summary cards — compact, ek line mein.
            // Lambi line (period + Cash In/Out/Expense) NoWrap mein
            // right se kat jati thi — wrap + tooltip.
            _periodLabel = Ui.T("", 14, true, Ui.Ink, true);
            _periodLabel.Margin = new Thickness(2, 0, 0, 8);
            DockPanel.SetDock(_periodLabel, Dock.Top);
            page.Children.Add(_periodLabel);

            var cards = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            int cardCount = App.IsAdmin ? 4 : 3;
            for (int i = 0; i < cardCount; i++)
                cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            int ci = 0;
            cards.Children.Add(SummaryCard("Sales", out _cardSales, ci++, cardCount));
            cards.Children.Add(SummaryCard("Bills", out _cardBills, ci++, cardCount));
            if (App.IsAdmin) cards.Children.Add(SummaryCard("Net Profit (Munafa)", out _cardProfit, ci++, cardCount));
            cards.Children.Add(SummaryCard("Returns", out _cardReturns, ci++, cardCount));
            DockPanel.SetDock(cards, Dock.Top);
            page.Children.Add(cards);

            // Bare amounts (lakhon) bhi poore dikhen, header kata na ho.
            var cols = new List<DataGridColumn>
            {
                Ui.Col("Date", "Label", 0),
                Ui.Col("Bills", "Bills", 58, null, true),
                Ui.Col("Sales", "SalesText", 132, null, true),
                Ui.Col("Discount", "DiscountText", 108, null, true),
                Ui.Col("GST", "GstText", 100, null, true),
                Ui.Col("Returns", "ReturnsText", 104, null, true)
            };
            if (App.IsAdmin) cols.Add(Ui.Col("Profit (Munafa)", "ProfitText", 136, null, true));
            cols.Add(Ui.ActionsCol(176,
                new Ui.RowAction("View", "GhostBtn", delegate(object vm) { ViewDay(vm as ReportVm); }),
                new Ui.RowAction("PDF", "OutlineBtn", delegate(object vm) { DownloadDay(vm as ReportVm, false); }),
                new Ui.RowAction("Excel", "OutlineBtn", delegate(object vm) { DownloadDay(vm as ReportVm, true); })));
            _grid = Ui.Grid(cols.ToArray());
            _grid.MouseDoubleClick += delegate { ViewDay(_grid.SelectedItem as ReportVm); };
            _grid.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e))
                { ViewDay(_grid.SelectedItem as ReportVm); e.Handled = true; }
            };
            Ui.SearchToGrid(_search, _grid);
            _host = ViewKit.ListHost(_grid,
                "Is period mein koi sale nahi hui",
                "Period badal kar dekhen, ya Download se purani report nikaalen.");
            page.Children.Add(_host);

            Content = page;
            Ui.AttachArrowNav(page);
            UpdateFilterUi();
        }

        private Border SummaryCard(string label, out TextBlock value, int column, int count)
        {
            value = Ui.T("—", 21, true, Ui.Ink);
            value.TextWrapping = TextWrapping.Wrap;
            var inner = Ui.Col(Ui.T(label, 12.5, true, Ui.Muted), value);
            var card = Ui.Card(inner, 14);
            card.Margin = new Thickness(column == 0 ? 0 : 6, 0, column == count - 1 ? 0 : 6, 0);
            Grid.SetColumn(card, column);
            return card;
        }

        private void AddFilterBtn(StackPanel bar, string key, string label)
        {
            var b = Ui.Btn(label, key == _period ? "PrimaryBtn" : "GhostBtn");
            b.MinHeight = 42;
            b.Margin = new Thickness(0, 0, 8, 0);
            b.Click += delegate { _period = key; UpdateFilterUi(); Show(); };
            _filterBtns[key] = b;
            bar.Children.Add(b);
        }

        private void UpdateFilterUi()
        {
            foreach (var kv in _filterBtns)
                kv.Value.SetResourceReference(StyleProperty,
                    kv.Key == _period ? "PrimaryBtn" : "GhostBtn");
            _rangeRow.Visibility = _period == "custom"
                ? Visibility.Visible : Visibility.Collapsed;
        }

        // Period -> date range + report title. Screen filter aur Download
        // dialog dono yehi istemal karte hain, taake numbers hamesha milen.
        private static bool RangeFor(string period, DateTime customFrom, DateTime customTo,
            out DateTime from, out DateTime to, out string title)
        {
            from = to = DateTime.Today;
            title = "Sales Report";
            if (period == "today")
            {
                title = "Daily Sales Report";
            }
            else if (period == "week")
            {
                from = to.AddDays(-6);
                title = "Weekly Sales Report";
            }
            else if (period == "month")
            {
                from = new DateTime(to.Year, to.Month, 1);
                title = "Monthly Sales Report";
            }
            else
            {
                from = customFrom.Date;
                to = customTo.Date;
                title = "Sales Report (Custom Days)";
                if (to < from) return false;
            }
            return true;
        }

        private ReportData BuildFor(string period, DateTime customFrom, DateTime customTo)
        {
            DateTime from, to; string title;
            if (!RangeFor(period, customFrom, customTo, out from, out to, out title)) return null;
            var r = App.Db.BuildReport(from, to);
            r.Title = title;
            r.IncludeProfit = App.IsAdmin;
            if (period == "month")
                r.PeriodLabel = from.ToString("MMMM yyyy",
                    System.Globalization.CultureInfo.InvariantCulture);
            return r;
        }

        public void Refresh() { Show(); }

        // Voice: "poore hafte ki reports dikhao" — period
        // wahi lage jo bola gaya (today/week/month).
        public void SetPeriod(string period)
        {
            if (period != "today" && period != "week" &&
                period != "month" && period != "custom") return;
            _period = period;
            UpdateFilterUi();
            Show();
        }

        private void Show()
        {
            try
            {
                _report = BuildFor(_period,
                    _from.SelectedDate ?? DateTime.Today,
                    _to.SelectedDate ?? DateTime.Today);
                if (_report == null)
                {
                    _periodLabel.Text = "To date, From date se pehle nahi ho sakti.";
                    _allRows = new List<ReportVm>();
                    _grid.ItemsSource = null;
                    SetCards(null);
                    ViewKit.SetListEmpty(_host, true,
                        "Date theek karen", "To date, From date se pehle nahi ho sakti.");
                    return;
                }
                _allRows = new List<ReportVm>();
                foreach (var d in _report.Days) _allRows.Add(new ReportVm(d));
                _periodLabel.Text = _report.PeriodLabel +
                    (App.IsAdmin
                        ? "    ·    Cash In " + Ui.Rs(_report.CashIn) +
                          "    ·    Cash Out " + Ui.Rs(_report.CashOut) +
                          "    ·    Expense " + Ui.Rs(_report.Expense)
                        : "");
                _periodLabel.ToolTip = _periodLabel.Text;
                SetCards(_report);
                ApplySearch();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void SetCards(ReportData r)
        {
            _cardSales.Text = r == null ? "—" : Ui.Rs(r.Sales);
            _cardBills.Text = r == null ? "—" : r.Bills.ToString();
            if (_cardProfit != null) _cardProfit.Text = r == null ? "—" : Ui.Rs(r.NetProfit);
            _cardReturns.Text = r == null ? "—" : Ui.Rs(r.ReturnsAmount);
        }

        private void ApplySearch()
        {
            string q = (_search.Text ?? "").Trim().ToLowerInvariant();
            var rows = new List<ReportVm>();
            foreach (var vm in _allRows)
            {
                if (q.Length == 0 || vm.Label.ToLowerInvariant().Contains(q) ||
                    vm.R.Date.ToString("yyyy-MM-dd").Contains(q) ||
                    vm.R.Date.ToString("dd/MM/yyyy").Contains(q))
                    rows.Add(vm);
            }
            _grid.ItemsSource = rows;
            if (rows.Count > 0) _grid.SelectedIndex = 0;
            ViewKit.SetListEmpty(_host, rows.Count == 0,
                q.Length > 0 ? "Search se koi din nahi mila" : "Is period mein koi sale nahi hui",
                q.Length > 0 ? "Date dobara likhen."
                    : "Period badal kar dekhen, ya Download se purani report nikaalen.");
        }


        // ---- Cash book: Cash In / Cash Out / Expense (SeaSoft Accounts) ----
        private void OpenCashDialog()
        {
            var panel = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };
            var head = Ui.Col(
                Ui.T("Cash In / Cash Out / Expense", 20, true, Ui.Ink),
                Ui.T("Doosri aamdani, cash payment aur kharcha yahan likhen. Net Profit = sale profit + Cash In − Cash Out − Expense.",
                    13.5, false, Ui.Muted, true));
            head.Margin = new Thickness(0, 0, 0, 12);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);

            DataGrid grid = null;
            Action load = delegate
            {
                try
                {
                    var vms = new List<CashEntryVm>();
                    foreach (var e in App.Db.ListCashEntries(200)) vms.Add(new CashEntryVm(e));
                    grid.ItemsSource = vms;
                    if (vms.Count > 0) grid.SelectedIndex = 0;
                }
                catch (Exception ex) { Ui.Err(ex); }
            };
            Action<CashEntryVm> deleteEntry = delegate(CashEntryVm vm)
            {
                if (vm == null) return;
                if (!Ui.Confirm(vm.KindText + " " + Ui.Rs(vm.E.Amount) +
                        " (" + vm.DateText + ") delete karen?")) return;
                try { App.Db.DeleteCashEntry(vm.E.Id); load(); Show(); }
                catch (Exception ex) { Ui.Err(ex); }
            };
            grid = Ui.Grid(
                Ui.Col("Date", "DateText", 126),
                Ui.Col("Qisam", "KindText", 110),
                Ui.Col("Tafseel (Note)", "NoteText", 0),
                Ui.Col("Amount", "AmountText", 140, null, true),
                Ui.ActionsCol(96,
                    new Ui.RowAction("Delete", "DangerBtn",
                        delegate(object vm) { deleteEntry(vm as CashEntryVm); })));
            var card = Ui.Card(grid, 6);
            card.Background = Ui.Mint50;

            var btnRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 14, 0, 0)
            };
            foreach (var opt in new[]
            {
                new[] { "CashIn", "+ Cash In" },
                new[] { "CashOut", "− Cash Out" },
                new[] { "Expense", "− Expense" }
            })
            {
                string kind = opt[0];
                var b = Ui.Btn(opt[1], kind == "CashIn" ? "PrimaryBtn" : "OutlineBtn");
                b.MinHeight = 44;
                b.Margin = new Thickness(0, 0, 10, 0);
                b.Click += delegate
                {
                    string title = kind == "CashIn" ? "Cash In"
                        : kind == "CashOut" ? "Cash Out" : "Expense";
                    var values = Dialogs.Ask(title, title + " Save Karen",
                        new DialogField("Amount (Rs) *", ""),
                        new DialogField("Tafseel (Note)", ""),
                        new DialogField("Date (dd/MM/yyyy)",
                            DateTime.Today.ToString("dd/MM/yyyy")));
                    if (values == null) return;
                    decimal amount = Ui.ParseDec(values[0]);
                    if (amount <= 0m) { Ui.Err("Amount likhen (0 se zyada)."); return; }
                    DateTime date;
                    if (!DateTime.TryParseExact(values[2].Trim(),
                            new[] { "dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd" },
                            System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.None, out date))
                    { Ui.Err("Date dd/MM/yyyy ki tarah likhen — masalan 15/12/2026."); return; }
                    try
                    {
                        App.Db.AddCashEntry(kind, amount, values[1], App.UserName, date);
                        load();
                        Show();
                    }
                    catch (Exception ex) { Ui.Err(ex); }
                };
                btnRow.Children.Add(b);
            }
            var close = Ui.Btn("Band Karen (Esc)", "GhostBtn");
            close.MinHeight = 44;
            btnRow.Children.Add(close);
            DockPanel.SetDock(btnRow, Dock.Bottom);
            panel.Children.Add(btnRow);
            panel.Children.Add(card);

            var dialog = Ui.MakeDialog("Cash In / Expense — MOOSApro", panel, 860, 560);
            dialog.MaxHeight = SystemParameters.WorkArea.Height - 16;
            dialog.ResizeMode = ResizeMode.NoResize;
            close.Click += delegate { dialog.DialogResult = false; };
            dialog.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) { dialog.DialogResult = false; e.Handled = true; }
                // Delete sirf jab grid par focus ho — button par honay
                // par peeche wali row delete na ho jaye.
                else if (e.Key == Key.Delete && grid.IsKeyboardFocusWithin)
                {
                    deleteEntry(grid.SelectedItem as CashEntryVm);
                    e.Handled = true;
                }
            };
            // Double-click = delete nahi (baqi screens par double-click
            // kholta hai; yahan edit nahi hai, is liye kuch nahi —
            // delete sirf Delete button / Delete key se, confirm ke sath).
            dialog.Loaded += delegate { load(); grid.Focus(); };
            dialog.ShowDialog();
            Show();
        }

        // ---- Ek Download button: period chunen, neeche format ----
        public void OpenDownloadDialog()
        {
            string chosen = _period;
            var panel = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };

            var head = Ui.Col(
                Ui.T("Report Download", 20, true, Ui.Ink),
                Ui.T("Period chunen, phir neeche se PDF ya Excel dabayen.",
                    13.5, false, Ui.Muted, true));
            head.Margin = new Thickness(0, 0, 0, 14);
            DockPanel.SetDock(head, Dock.Top);
            panel.Children.Add(head);

            var chips = new WrapPanel { Margin = new Thickness(0, 0, 0, 12) };
            var chipBtns = new Dictionary<string, Button>();
            var from = new DatePicker
            {
                SelectedDate = _from.SelectedDate ?? DateTime.Today.AddDays(-6),
                MinHeight = 38, Width = 160
            };
            var to = new DatePicker
            {
                SelectedDate = _to.SelectedDate ?? DateTime.Today,
                MinHeight = 38, Width = 160
            };
            var rangeRow = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(2, 0, 0, 14)
            };
            rangeRow.Children.Add(Ui.T("Kahan date se", 14, true, Ui.Muted));
            from.Margin = new Thickness(8, 0, 14, 0);
            rangeRow.Children.Add(from);
            rangeRow.Children.Add(Ui.T("kahan tak", 14, true, Ui.Muted));
            to.Margin = new Thickness(8, 0, 0, 0);
            rangeRow.Children.Add(to);

            Action refreshChips = delegate
            {
                foreach (var kv in chipBtns)
                    kv.Value.SetResourceReference(StyleProperty,
                        kv.Key == chosen ? "PrimaryBtn" : "GhostBtn");
                rangeRow.Visibility = chosen == "custom"
                    ? Visibility.Visible : Visibility.Collapsed;
            };
            foreach (var opt in new[]
            {
                new[] { "today", "Today" }, new[] { "week", "This Week" },
                new[] { "month", "This Month" }, new[] { "custom", "Custom Range" }
            })
            {
                string key = opt[0];
                var b = Ui.Btn(opt[1], "GhostBtn");
                b.MinHeight = 40;
                b.Margin = new Thickness(0, 0, 8, 0);
                b.Click += delegate { chosen = key; refreshChips(); };
                chipBtns[key] = b;
                chips.Children.Add(b);
            }
            DockPanel.SetDock(chips, Dock.Top);
            panel.Children.Add(chips);
            DockPanel.SetDock(rangeRow, Dock.Top);
            panel.Children.Add(rangeRow);

            var note = Ui.T("PDF/Excel mein day-by-day sale, top medicines aur " +
                "party udhaar bhi hoga, ek din ki report mein bills ki list ke sath.",
                13, false, Ui.Muted, true);
            note.Margin = new Thickness(2, 0, 0, 16);
            DockPanel.SetDock(note, Dock.Top);
            panel.Children.Add(note);

            var dialog = Ui.MakeDialog("Report Download — MOOSApro", panel, 580, 380);
            dialog.SizeToContent = SizeToContent.Height;
            dialog.MaxHeight = SystemParameters.WorkArea.Height - 16;
            dialog.ResizeMode = ResizeMode.NoResize;

            Func<ReportData> build = delegate
            {
                var r = BuildFor(chosen,
                    from.SelectedDate ?? DateTime.Today,
                    to.SelectedDate ?? DateTime.Today);
                if (r == null) Ui.Err("To date, From date se pehle nahi ho sakti.");
                return r;
            };

            var formats = new WrapPanel();
            var pdf = Ui.Btn("⬇ PDF");
            pdf.MinHeight = 44; pdf.FontSize = 16;
            pdf.Margin = new Thickness(0, 0, 10, 0);
            pdf.Click += delegate
            {
                var r = build(); if (r == null) return;
                dialog.DialogResult = true;
                SavePdf(r);
            };
            formats.Children.Add(pdf);

            var excel = Ui.Btn("⬇ Excel", "OutlineBtn");
            excel.MinHeight = 44; excel.FontSize = 16;
            excel.Margin = new Thickness(0, 0, 10, 0);
            excel.Click += delegate
            {
                var r = build(); if (r == null) return;
                dialog.DialogResult = true;
                SaveExcel(r);
            };
            formats.Children.Add(excel);

            // WhatsApp share sirf Windows 10/11 par (button wahan hi dikhta hai).
            if (OsDetect.ShareAvailable)
            {
                var share = Ui.Btn("WhatsApp par bhejen", "OutlineBtn");
                share.MinHeight = 44; share.FontSize = 16;
                share.ToolTip = "Report PDF banegi aur Windows Share khulega — " +
                    "WhatsApp chunen, contact chunen, PDF attached hogi, Send dabayen.";
                share.Click += delegate
                {
                    var r = build(); if (r == null) return;
                    dialog.DialogResult = true;
                    // Share sheet tab kholo jab dialog band ho jaye aur main
                    // window wapis active ho — band hotay dialog ke sath
                    // ShowShareUIForWindow khamoshi se fail ho sakta hai.
                    Application.Current.Dispatcher.BeginInvoke(
                        new Action(delegate { ShareOnWhatsApp(r); }),
                        System.Windows.Threading.DispatcherPriority.Background);
                };
                formats.Children.Add(share);
            }
            var closeBtn = Ui.Btn("Band Karen (Esc)", "GhostBtn");
            closeBtn.MinHeight = 44; closeBtn.FontSize = 15;
            closeBtn.Click += delegate { dialog.DialogResult = false; };
            formats.Children.Add(closeBtn);
            panel.Children.Add(formats);
            if (OsDetect.ShareAvailable)
            {
                var hint = Ui.T("WhatsApp share list mein nazar na aye to PDF " +
                    "Documents\\PharmaPro Reports mein save hai — WhatsApp Web se attach kar dein.",
                    12.5, false, Ui.Muted, true);
                hint.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(hint);
            }

            Ui.AttachArrowNav(panel, delegate
            {
                var r = build(); if (r == null) return;
                dialog.DialogResult = true;
                SavePdf(r);
            });
            dialog.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                // Date dropdown khula ho to Esc pehle wahi band kare.
                if (e.Key == Key.Escape && Ui.CloseOpenDropDown(e)) { e.Handled = true; }
                else if (e.Key == Key.Escape) { dialog.DialogResult = false; e.Handled = true; }
            };
            refreshChips();
            dialog.ShowDialog();
        }

        // ---- Har din ki row: View / PDF / Excel ----
        private ReportData DayReport(ReportVm vm)
        {
            if (vm == null) return null;
            var r = App.Db.BuildReport(vm.R.Date, vm.R.Date);
            r.Title = "Daily Sales Report";
            r.IncludeProfit = App.IsAdmin;
            return r;
        }

        private void DownloadDay(ReportVm vm, bool excel)
        {
            try
            {
                var r = DayReport(vm); if (r == null) return;
                if (excel) SaveExcel(r); else SavePdf(r);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void ViewDay(ReportVm vm)
        {
            if (vm == null) return;
            try
            {
                var r = DayReport(vm);
                var panel = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };

                var head = Ui.Col(
                    Ui.T(r.PeriodLabel, 20, true, Ui.Ink),
                    Ui.T("Bills: " + r.Bills + "     Sales: " + Ui.Rs(r.Sales) +
                         (App.IsAdmin ? "     Net Profit: " + Ui.Rs(r.NetProfit) +
                             "  (Cash In " + Ui.Rs(r.CashIn) + " · Cash Out " + Ui.Rs(r.CashOut) +
                             " · Expense " + Ui.Rs(r.Expense) + ")" : "") +
                         "     Returns: " + Ui.Rs(r.ReturnsAmount),
                        14.5, true, Ui.Ink, true));
                head.Margin = new Thickness(0, 0, 0, 12);
                DockPanel.SetDock(head, Dock.Top);
                panel.Children.Add(head);

                var close = Ui.Btn("Band Karen (Esc)", "GhostBtn");
                close.MinHeight = 42;
                var pdf = Ui.Btn("⬇ PDF", "OutlineBtn");
                pdf.MinHeight = 42;
                pdf.Margin = new Thickness(0, 0, 10, 0);
                var excel = Ui.Btn("⬇ Excel", "OutlineBtn");
                excel.MinHeight = 42;
                excel.Margin = new Thickness(0, 0, 10, 0);
                var btnRow = Ui.Row(pdf, excel, close);
                btnRow.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
                btnRow.Margin = new Thickness(0, 12, 0, 0);
                DockPanel.SetDock(btnRow, Dock.Bottom);
                panel.Children.Add(btnRow);

                var body = new StackPanel();
                if (r.BillList.Count == 0)
                {
                    body.Children.Add(Ui.T("Is din koi bill nahi bana.",
                        15, false, Ui.Muted, true));
                }
                else
                {
                    body.Children.Add(Ui.T("Bills", 15.5, true, Ui.Ink));
                    var bills = Ui.Grid(
                        Ui.Col("Bill", "BillNoText", 68),
                        Ui.Col("Time", "TimeText", 88),
                        Ui.Col("Type", "TypeText", 102),
                        Ui.Col("Customer", "Customer", 0),
                        Ui.Col("Total", "TotalText", 128, null, true),
                        Ui.Col("Discount", "DiscountText", 118, null, true),
                        Ui.Col("Status", "Status", 100));
                    var bvms = new List<ReportBillVm>();
                    foreach (var b in r.BillList) bvms.Add(new ReportBillVm(b));
                    bills.ItemsSource = bvms;
                    bills.MaxHeight = 300;
                    var bcard = Ui.Card(bills, 8);
                    bcard.Background = Ui.Mint50;
                    bcard.Margin = new Thickness(0, 6, 0, 14);
                    body.Children.Add(bcard);
                }

                if (r.TopMedicines.Count > 0)
                {
                    body.Children.Add(Ui.T("Sab se zyada bikne wali dawaiyan",
                        15.5, true, Ui.Ink));
                    var top = Ui.Grid(
                        Ui.Col("Medicine", "Name", 0),
                        Ui.Col("Units", "Units", 90, null, true),
                        Ui.Col("Amount", "AmountText", 140, null, true));
                    var tvms = new List<ReportTopVm>();
                    foreach (var t in r.TopMedicines) tvms.Add(new ReportTopVm(t));
                    top.ItemsSource = tvms;
                    top.MaxHeight = 220;
                    var tcard = Ui.Card(top, 8);
                    tcard.Background = Ui.Mint50;
                    tcard.Margin = new Thickness(0, 6, 0, 0);
                    body.Children.Add(tcard);
                }

                panel.Children.Add(new ScrollViewer
                {
                    Content = body,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Hidden
                });

                var dialog = Ui.MakeDialog("Report — " + r.PeriodLabel, panel, 860, 600);
                dialog.MaxHeight = SystemParameters.WorkArea.Height - 16;
                dialog.ResizeMode = ResizeMode.NoResize;
                close.Click += delegate { dialog.DialogResult = false; };
                pdf.Click += delegate { dialog.DialogResult = true; SavePdf(r); };
                excel.Click += delegate { dialog.DialogResult = true; SaveExcel(r); };
                dialog.PreviewKeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape) { dialog.DialogResult = false; e.Handled = true; }
                };
                dialog.Loaded += delegate { close.Focus(); };
                dialog.ShowDialog();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // ---- Save / share (report generation ReportExport mein hai, unchanged) ----
        private void SavePdf(ReportData r)
        {
            try
            {
                var dlg = new SaveFileDialog
                {
                    Title = "Report PDF save karen",
                    Filter = "PDF file (*.pdf)|*.pdf",
                    FileName = r.FileBaseName + ".pdf",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                };
                if (dlg.ShowDialog() != true) return;
                File.WriteAllBytes(dlg.FileName, ReportExport.ToPdf(r));
                Ui.Info("PDF report save ho gayi hai:\n" + dlg.FileName);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void SaveExcel(ReportData r)
        {
            try
            {
                var dlg = new SaveFileDialog
                {
                    Title = "Report Excel save karen",
                    Filter = "Excel file (*.xlsx)|*.xlsx|CSV file (*.csv)|*.csv",
                    FileName = r.FileBaseName + ".xlsx",
                    InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
                };
                if (dlg.ShowDialog() != true) return;
                if (dlg.FileName.EndsWith(".csv", StringComparison.OrdinalIgnoreCase))
                    File.WriteAllText(dlg.FileName, ReportExport.ToCsv(r), new UTF8Encoding(true));
                else
                    File.WriteAllBytes(dlg.FileName, ReportExport.ToXlsx(r));
                Ui.Info("Report save ho gayi hai:\n" + dlg.FileName);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // Windows 10/11 only: PDF banao, Share sheet kholo — user WhatsApp +
        // contact chunta hai, PDF attached hoti hai, Send wohi dabata hai.
        // Share fail ho to khamoshi nahi: folder khul jata hai (PDF select
        // ki hui) aur WhatsApp Web bhi, taake ek step mein attach ho jaye.
        private void ShareOnWhatsApp(ReportData r)
        {
            string path = null;
            try
            {
                string folder = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                    "PharmaPro Reports");
                Directory.CreateDirectory(folder);
                path = Path.Combine(folder, r.FileBaseName + ".pdf");
                File.WriteAllBytes(path, ReportExport.ToPdf(r));
                var win = Window.GetWindow(this) ?? Application.Current.MainWindow;
                if (win != null) { win.Activate(); win.Focus(); }
                IntPtr hwnd = win == null ? IntPtr.Zero
                    : new System.Windows.Interop.WindowInteropHelper(win).Handle;
                WinRtShare.ShareFile(hwnd, path,
                    (string.IsNullOrWhiteSpace(r.PharmacyName)
                        ? r.Title : r.PharmacyName + " — " + r.Title) +
                    " (" + r.PeriodLabel + ")");
            }
            catch (Exception ex)
            {
                Ui.LogError(ex);
                Ui.LogError("Share: fallback khul raha hai, PDF=" + (path ?? "(nahi bani)"));
                if (path != null && File.Exists(path))
                {
                    try
                    {
                        System.Diagnostics.Process.Start("explorer.exe",
                            "/select,\"" + path + "\"");
                    }
                    catch (Exception e2) { Ui.LogError(e2); }
                    try
                    {
                        System.Diagnostics.Process.Start("https://web.whatsapp.com");
                    }
                    catch (Exception e2) { Ui.LogError(e2); }
                    Ui.Err("Share nahi khul saka, is liye WhatsApp Web khol diya hai " +
                           "aur PDF wala folder bhi.\n\n" +
                           "Chat kholen, attach (paperclip) dabayen aur ye PDF chunen:\n" +
                           Path.GetFileName(path));
                }
                else
                {
                    Ui.Err("Report PDF nahi ban saki. PDF Download karke dobara koshish karen.");
                }
            }
        }
    }

    // ---------------- Admin: Import / Backup / Users / Settings ----------------
    // Saaf screen (FAISAL: "ye kya hai, UI kharab, clean karo" + "main
    // maqsad clean UI hai"): upar slim segmented tabs, har section apne
    // cards mein, koi mega scroll page nahi, slider kahin nazar nahi ata.
    // Import deewaar-bhar dropdowns ki jagah 3 steps mein hai:
    //   1 File chunen  2 Columns milayen  3 Preview + Import
    public class AdminView : UserControl, IView
    {
        private readonly MainWindow _main;
        private readonly StackPanel _content = new StackPanel();
        private readonly List<Button> _tabs = new List<Button>();
        private string _tab = "import";

        public AdminView(MainWindow main)
        {
            _main = main;
            var page = ViewKit.Page("Admin / Settings",
                "Medicines import, backup, users aur pharmacy settings — sirf Admin.");

            // Segmented control: ek mint pill ke andar chaar tabs.
            var seg = new Border
            {
                Background = Ui.Mint100,
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(4),
                HorizontalAlignment = System.Windows.HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 12)
            };
            var tabBar = new StackPanel { Orientation = Orientation.Horizontal };
            AddTab(tabBar, "import", "Import Medicines");
            AddTab(tabBar, "backup", "Backup");
            AddTab(tabBar, "users", "Users");
            AddTab(tabBar, "settings", "Settings");
            seg.Child = tabBar;
            // Opening Stock Admin se bhi khule (pehle din ka stock).
            var openingBtn = Ui.Btn("Opening Stock", "OutlineBtn");
            openingBtn.MinHeight = 42;
            openingBtn.Click += delegate { OpeningStockUi.Show(null); };
            var segRow = ViewKit.ToolbarRow(seg, openingBtn);
            DockPanel.SetDock(segRow, Dock.Top);
            page.Children.Add(segRow);

            page.Children.Add(new ScrollViewer
            {
                Content = _content,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            });
            Content = page;
            // Import mapping / settings fields mein Enter = agla khaana.
            Ui.AttachArrowNav(page);
        }

        private void AddTab(StackPanel bar, string key, string label)
        {
            var b = Ui.Btn(label, key == _tab ? "PrimaryBtn" : "GhostBtn");
            b.MinHeight = 38;
            b.FontSize = 15;
            b.Padding = new Thickness(18, 7, 18, 8);
            b.Margin = new Thickness(0, 0, 4, 0);
            b.Tag = key;
            b.Click += delegate { _tab = key; Refresh(); };
            _tabs.Add(b);
            bar.Children.Add(b);
        }

        public void Refresh()
        {
            foreach (var b in _tabs)
                b.SetResourceReference(StyleProperty,
                    (string)b.Tag == _tab ? "PrimaryBtn" : "GhostBtn");
            _content.Children.Clear();
            if (_tab == "import") _content.Children.Add(BuildImport());
            else if (_tab == "backup") _content.Children.Add(BuildBackup());
            else if (_tab == "users") _content.Children.Add(BuildUsers());
            else _content.Children.Add(BuildSettings());
        }

        // Section card: title + chhoti si wazahat + content, ek saaf dabba.
        private static Border SectionCard(string title, string subtitle, UIElement content)
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.T(title, 17, true, Ui.Ink, true));
            if (!string.IsNullOrEmpty(subtitle))
            {
                var sub = Ui.T(subtitle, 13.5, false, Ui.Muted, true);
                sub.Margin = new Thickness(0, 3, 0, 0);
                panel.Children.Add(sub);
            }
            var body = content as FrameworkElement;
            if (body != null) body.Margin = new Thickness(0, 12, 0, 0);
            panel.Children.Add(content);
            return Ui.Card(panel, 18);
        }

        // ================= Import (3 steps) =================
        private List<string[]> _importRows;
        private string _importFileName;
        private bool _importSeaSoft;
        private int _importStep = 1;
        private bool _mazeedOpen;
        private bool _buildingMap;
        private bool _importing;
        private string _importDone;
        private Dictionary<string, int> _autoMap = new Dictionary<string, int>();
        private readonly Dictionary<string, int> _mapSelection = new Dictionary<string, int>();
        private readonly Dictionary<string, ComboBox> _mapBoxes = new Dictionary<string, ComboBox>();
        private List<Medicine> _previewMeds;
        private ImportResult _previewProblems;
        private ImportResult _previewResult;
        private TextBlock _importStatus;
        private ProgressBar _importProgress;
        private Button _importBtn, _backBtn;

        // Main fields pehle, saaf bare cards mein. Baqi "Mazeed fields"
        // ke andar band — deewaar nahi banti (FAISAL ki screenshot wala masla).
        private static readonly string[][] MainImportFields =
        {
            new[] { "name", "Medicine Naam *", "Dawai ka naam — ye lazmi hai" },
            new[] { "retail", "Retail Rate", "Customer ko bechne wala rate" },
            new[] { "wholesale", "TP Rate (Wholesale)", "Party / dukaan wala rate" },
            new[] { "pack", "Pack", "Masalan Strip x10, Dabba x30" }
        };

        private static readonly string[][] MazeedImportFields =
        {
            new[] { "code", "Code" },
            new[] { "generic", "Formula (Generic)" },
            new[] { "company", "Company" },
            new[] { "units", "Units / Pack" },
            new[] { "cost", "Cost Rate" },
            new[] { "barcode", "Barcode" },
            new[] { "generic_code", "Generic Code" },
            new[] { "company_code", "Company Code" },
            new[] { "group", "Group" },
            new[] { "salestax", "Sales Tax / unit" },
            new[] { "discount", "Discount % (default)" },
            new[] { "discount2", "Discount 2 % (default)" },
            new[] { "gst", "GST % (default)" }
        };

        private UIElement BuildImport()
        {
            var panel = new StackPanel();
            panel.Children.Add(StepHeader());
            if (_importStep == 1) panel.Children.Add(BuildImportStep1());
            else if (_importStep == 2) panel.Children.Add(BuildImportStep2());
            else panel.Children.Add(BuildImportStep3());
            return panel;
        }

        private UIElement StepHeader()
        {
            var row = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
            if (!string.IsNullOrEmpty(_importFileName))
            {
                var file = Ui.T("File: " + _importFileName, 13.5, true, Ui.Muted);
                file.MaxWidth = 360;
                file.TextTrimming = TextTrimming.CharacterEllipsis;
                file.ToolTip = _importFileName;
                file.HorizontalAlignment = System.Windows.HorizontalAlignment.Right;
                DockPanel.SetDock(file, Dock.Right);
                row.Children.Add(file);
            }
            var chips = new StackPanel { Orientation = Orientation.Horizontal };
            chips.Children.Add(StepChip(1, "File Chunen"));
            chips.Children.Add(StepArrow());
            chips.Children.Add(StepChip(2, "Columns Milayen"));
            chips.Children.Add(StepArrow());
            chips.Children.Add(StepChip(3, "Preview + Import"));
            row.Children.Add(chips);
            return row;
        }

        private Border StepChip(int step, string label)
        {
            bool current = _importStep == step;
            bool done = _importStep > step;
            return new Border
            {
                Background = current ? Ui.Teal700 : Ui.Mint100,
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(14, 6, 14, 7),
                Child = Ui.T((done ? "✓ " : step + ". ") + label, 14, true,
                    current ? Ui.White : Ui.Teal800)
            };
        }

        private static TextBlock StepArrow()
        {
            var t = Ui.T("›", 18, true, Ui.Muted);
            t.Margin = new Thickness(8, 0, 8, 0);
            return t;
        }

        // ---- Step 1: file ----
        private UIElement BuildImportStep1()
        {
            var panel = new StackPanel();
            if (_importRows == null)
            {
                panel.Children.Add(Ui.T("Excel (.xlsx) ya CSV file se medicines import karen.",
                    16, true, Ui.Ink, true));
                panel.Children.Add(Ui.T("File ki pehli row mein column ke naam (headers) hon. " +
                    "SeaSoft ki export ho to columns khud pehchan liye jayenge.",
                    14, false, Ui.Muted, true));
                var choose = Ui.Btn("File Chunen  (.xlsx / .csv)");
                choose.MinHeight = 50; choose.FontSize = 17;
                choose.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                choose.Margin = new Thickness(0, 18, 0, 0);
                choose.Click += delegate { ChooseImportFile(); };
                panel.Children.Add(choose);
            }
            else
            {
                panel.Children.Add(FileInfoCard());
                var change = Ui.Btn("File Badlen", "GhostBtn");
                change.MinHeight = 44;
                change.Click += delegate { ChooseImportFile(); };
                var next = Ui.Btn("Aage Barhen  ›");
                next.MinHeight = 46; next.FontSize = 16;
                next.Margin = new Thickness(10, 0, 0, 0);
                next.Click += delegate { _importStep = 2; Refresh(); };
                var row = Ui.Row(change, next);
                row.Margin = new Thickness(0, 16, 0, 0);
                panel.Children.Add(row);
            }
            return Ui.Card(panel, 22);
        }

        private Border FileInfoCard()
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.T(_importFileName, 17, true, Ui.Ink, true));
            panel.Children.Add(Ui.T("Rows: " + (_importRows.Count - 1).ToString("#,##0") +
                "   ·   Columns: " + _importRows[0].Length, 14, false, Ui.Muted, true));
            var banner = new Border
            {
                Background = _importSeaSoft ? Ui.Mint100 : Ui.AmberBg,
                BorderBrush = _importSeaSoft ? Ui.MintBorder : Ui.AmberLine,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(14, 10, 14, 11),
                Margin = new Thickness(0, 12, 0, 0),
                Child = Ui.T(_importSeaSoft
                    ? "✓ SeaSoft file pehchan li gayi hai — columns khud mil gaye hain, bas confirm karen."
                    : "Columns khud milane ki koshish ki hai — agle step mein ek nazar check kar len.",
                    14.5, true, _importSeaSoft ? Ui.B("#0B3D91") : Ui.B("#8A5A08"), true)
            };
            panel.Children.Add(banner);
            return new Border
            {
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 14, 16, 14),
                Child = panel
            };
        }

        private void ChooseImportFile()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Medicines file chunen",
                Filter = "Excel / CSV|*.xlsx;*.csv|Excel (*.xlsx)|*.xlsx|CSV (*.csv)|*.csv"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                var rows = ReadRows(dlg.FileName);
                if (rows.Count < 2)
                {
                    Ui.Err("File mein data nahi mila (headers + kam az kam 1 row chahiye).");
                    return;
                }
                _importRows = rows;
                _importFileName = Path.GetFileName(dlg.FileName);
                _importSeaSoft = CsvImport.IsSeaSoft(rows[0]);
                _autoMap = CsvImport.AutoMap(rows[0]);
                _mapSelection.Clear();
                foreach (var f in AllImportFields())
                {
                    int idx;
                    _mapSelection[f[0]] = _autoMap.TryGetValue(f[0], out idx) ? idx + 1 : 0;
                }
                _previewMeds = null;
                _previewResult = null;
                _importDone = null;
                _mazeedOpen = false;
                _importStep = 2; // file milte hi columns wale step par
                Refresh();
            }
            catch (Exception ex)
            {
                Ui.LogError(ex);
                Ui.Err("File parhi nahi gayi. Sahi Excel/CSV file chunen aur dobara koshish karen.");
            }
        }

        private static List<string[]> AllImportFields()
        {
            var all = new List<string[]>();
            all.AddRange(MainImportFields);
            all.AddRange(MazeedImportFields);
            return all;
        }

        private static List<string[]> ReadRows(string path)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".csv")
            {
                using (var reader = new StreamReader(path))
                    return CsvImport.ReadCsv(reader);
            }
            var rows = new List<string[]>();
            using (var stream = File.Open(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var reader = ExcelReaderFactory.CreateReader(stream))
            {
                var ds = reader.AsDataSet();
                if (ds.Tables.Count == 0) return rows;
                DataTable table = ds.Tables[0];
                foreach (DataRow row in table.Rows)
                {
                    var cells = new string[table.Columns.Count];
                    for (int i = 0; i < cells.Length; i++)
                        cells[i] = CellText(row[i]);
                    rows.Add(cells);
                }
            }
            return rows;
        }

        private static string CellText(object value)
        {
            if (value == null || value == DBNull.Value) return "";
            if (value is double)
            {
                double d = (double)value;
                if (d == Math.Floor(d) && Math.Abs(d) < 1e15)
                    return ((long)d).ToString(System.Globalization.CultureInfo.InvariantCulture);
                return d.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            if (value is DateTime) return ((DateTime)value).ToString("yyyy-MM-dd");
            return Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture) ?? "";
        }

        // ---- Step 2: columns milayen ----
        private UIElement BuildImportStep2()
        {
            var panel = new StackPanel();
            if (_importSeaSoft)
            {
                var banner = new Border
                {
                    Background = Ui.Mint100,
                    BorderBrush = Ui.MintBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(14, 9, 14, 10),
                    Margin = new Thickness(0, 0, 0, 12),
                    Child = Ui.T("✓ SeaSoft file pehchan li gayi hai — columns khud mil gaye hain, bas confirm karen.",
                        14.5, true, Ui.B("#0B3D91"), true)
                };
                panel.Children.Add(banner);
            }
            else
            {
                var hint = Ui.T("Har cheez ke saamne file ka woh column chunen jismein woh hai. " +
                    "✓ wale khud mil gaye hain.", 14, false, Ui.Muted, true);
                hint.Margin = new Thickness(2, 0, 0, 10);
                panel.Children.Add(hint);
            }

            _mapBoxes.Clear();
            foreach (var f in MainImportFields)
                panel.Children.Add(MappingRow(f[0], f[1], f[2]));

            // Mazeed fields band rakhen — zaroorat ho to khol len.
            var toggle = Ui.Btn((_mazeedOpen ? "▴  Mazeed fields band karen"
                                             : "▾  Mazeed fields (code, formula, company, barcode…)"),
                "GhostBtn");
            toggle.MinHeight = 40;
            toggle.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            toggle.Margin = new Thickness(0, 8, 0, 0);
            toggle.Click += delegate { _mazeedOpen = !_mazeedOpen; Refresh(); };
            panel.Children.Add(toggle);

            if (_mazeedOpen)
            {
                var grid = new Grid { Margin = new Thickness(0, 10, 0, 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                for (int i = 0; i < MazeedImportFields.Length; i++)
                {
                    if (i % 2 == 0) grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                    var cell = MappingRow(MazeedImportFields[i][0], MazeedImportFields[i][1], null, true);
                    cell.Margin = new Thickness(i % 2 == 0 ? 0 : 6, 2, i % 2 == 0 ? 6 : 0, 2);
                    Grid.SetRow(cell, i / 2);
                    Grid.SetColumn(cell, i % 2);
                    grid.Children.Add(cell);
                }
                panel.Children.Add(new ScrollViewer
                {
                    Content = grid,
                    MaxHeight = 252,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                });
            }

            var back = Ui.Btn("‹  Peeche", "GhostBtn");
            back.MinHeight = 46;
            back.Click += delegate { _importStep = 1; Refresh(); };
            var next = Ui.Btn("Preview Dekhen  ›");
            next.MinHeight = 48; next.FontSize = 16;
            next.Margin = new Thickness(10, 0, 0, 0);
            next.Click += delegate { GoToPreview(); };
            var row = Ui.Row(back, next);
            row.Margin = new Thickness(0, 16, 0, 0);
            panel.Children.Add(row);

            return Ui.Card(panel, 20);
        }

        // Ek mapping row = ek saaf card: halat (✓/!) · field ← file column · note.
        private Border MappingRow(string key, string label, string sub, bool compact = false)
        {
            var combo = new ComboBox { MinHeight = compact ? 38 : 42, FontSize = compact ? 14.5 : 15.5 };
            combo.Items.Add("(koi column nahi)");
            foreach (var h in _importRows[0]) combo.Items.Add(h);
            int sel;
            _buildingMap = true;
            combo.SelectedIndex = _mapSelection.TryGetValue(key, out sel) ? sel : 0;
            _buildingMap = false;
            _mapBoxes[key] = combo;

            var icon = Ui.T("", compact ? 15 : 17, true, Ui.B("#146B50"));
            icon.Width = 26;
            icon.TextAlignment = TextAlignment.Center;
            var note = Ui.T("", 13, true, Ui.Muted, true);

            Action updateState = delegate
            {
                int autoIdx;
                bool hasAuto = _autoMap.TryGetValue(key, out autoIdx);
                int cur = combo.SelectedIndex;
                if (cur > 0 && hasAuto && cur == autoIdx + 1)
                {
                    icon.Text = "✓"; icon.Foreground = Ui.B("#146B50");
                    note.Text = "khud mil gaya"; note.Foreground = Ui.Ink;
                }
                else if (cur > 0)
                {
                    icon.Text = "✓"; icon.Foreground = Ui.B("#146B50");
                    note.Text = "aap ne chuna"; note.Foreground = Ui.Muted;
                }
                else if (key == "name")
                {
                    icon.Text = "!"; icon.Foreground = Ui.Red;
                    note.Text = "ye column lazmi hai"; note.Foreground = Ui.Red;
                }
                else
                {
                    icon.Text = "—"; icon.Foreground = Ui.Muted;
                    note.Text = "khaali chhor sakte hain"; note.Foreground = Ui.Muted;
                }
            };
            combo.SelectionChanged += delegate
            {
                if (_buildingMap) return;
                _mapSelection[key] = combo.SelectedIndex;
                updateState();
            };
            updateState();

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(compact ? 150 : 230) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(34) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(compact ? 1 : 340, compact ? GridUnitType.Star : GridUnitType.Pixel) });
            if (!compact)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            grid.Children.Add(icon);
            var labelCol = sub == null
                ? (UIElement)Ui.T(label, 15, true, Ui.Ink, true)
                : Ui.Col(Ui.T(label, 15.5, true, Ui.Ink, true),
                         Ui.T(sub, 12.5, false, Ui.Muted, true));
            Grid.SetColumn(labelCol, 1);
            grid.Children.Add(labelCol);
            var arrow = Ui.T("←", 17, true, Ui.Muted);
            arrow.TextAlignment = TextAlignment.Center;
            Grid.SetColumn(arrow, 2);
            grid.Children.Add(arrow);
            Grid.SetColumn(combo, 3);
            grid.Children.Add(combo);
            if (!compact)
            {
                note.Margin = new Thickness(14, 0, 0, 0);
                Grid.SetColumn(note, 4);
                grid.Children.Add(note);
            }

            return new Border
            {
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, compact ? 7 : 9, 12, compact ? 7 : 9),
                Margin = new Thickness(0, 2, 0, 2),
                Child = grid
            };
        }

        private Dictionary<string, int> CurrentMap()
        {
            var map = new Dictionary<string, int>();
            foreach (var kv in _mapSelection)
                if (kv.Value > 0) map[kv.Key] = kv.Value - 1;
            return map;
        }

        private void GoToPreview()
        {
            try
            {
                var map = CurrentMap();
                if (!map.ContainsKey("name"))
                {
                    Ui.Err("Medicine Naam ka column lazmi chunen — us ke baghair import nahi hoga.");
                    return;
                }
                _previewProblems = new ImportResult();
                _previewMeds = CsvImport.RowsToMedicines(_importRows, map, true, _previewProblems);
                if (_previewMeds.Count == 0)
                {
                    Ui.Err("Is mapping se koi dawai tayyar nahi hui — Naam wala column check karen.");
                    return;
                }
                _previewResult = App.Db.PreviewImport(_previewMeds);
                _importDone = null;
                _importStep = 3;
                Refresh();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // ---- Step 3: preview + import ----
        private UIElement BuildImportStep3()
        {
            var panel = new StackPanel();
            if (_importDone != null)
            {
                var done = new Border
                {
                    Background = Ui.Mint100,
                    BorderBrush = Ui.MintBorder,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(14),
                    Padding = new Thickness(18, 16, 18, 16),
                    Child = Ui.Col(
                        Ui.T("✓ Import mukammal", 19, true, Ui.B("#0B3D91")),
                        Ui.T(_importDone, 15, false, Ui.DarkInk, true))
                };
                panel.Children.Add(done);
                var again = Ui.Btn("Ek Aur File Import Karen", "OutlineBtn");
                again.MinHeight = 46;
                again.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
                again.Margin = new Thickness(0, 16, 0, 0);
                again.Click += delegate
                {
                    _importRows = null; _importFileName = null; _importDone = null;
                    _previewMeds = null; _previewResult = null; _importStep = 1;
                    Refresh();
                };
                panel.Children.Add(again);
                return Ui.Card(panel, 22);
            }

            int skipped = _previewResult.SkippedCount + _previewProblems.SkippedCount;
            int duplicates = _previewResult.DuplicateCount;
            var cards = new Grid();
            for (int i = 0; i < 4; i++)
                cards.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            cards.Children.Add(StatCard("Tayyar Medicines", _previewMeds.Count, 0));
            cards.Children.Add(StatCard("Nayi", _previewResult.NewCount, 1));
            cards.Children.Add(StatCard("Update (rate badlega)", _previewResult.UpdatedCount, 2));
            cards.Children.Add(StatCard("Skip", skipped, 3));
            panel.Children.Add(cards);

            panel.Children.Add(Ui.T("Mojooda dawaiyan code, barcode ya naam se pehchan kar update ho jayengi — " +
                "stock aur khata mehfooz rahega." +
                (duplicates > 0
                    ? "\nFile mein " + duplicates.ToString("#,##0") +
                      " duplicate rows hain (ek hi dawai do dafa) — aakhri row ka rate lagega."
                    : ""), 13.5, false, Ui.Muted, true));

            if (_previewProblems.Problems.Count > 0)
            {
                var lines = new List<string>();
                for (int i = 0; i < Math.Min(5, _previewProblems.Problems.Count); i++)
                    lines.Add("• " + _previewProblems.Problems[i]);
                if (_previewProblems.Problems.Count > 5)
                    lines.Add("… aur " + (_previewProblems.Problems.Count - 5) + " masle");
                var warn = new Border
                {
                    Background = Ui.AmberBg,
                    BorderBrush = Ui.AmberLine,
                    BorderThickness = new Thickness(1),
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(14, 10, 14, 11),
                    Margin = new Thickness(0, 12, 0, 0),
                    Child = Ui.T(string.Join("\n", lines), 13.5, false, Ui.B("#8A5A08"), true)
                };
                panel.Children.Add(warn);
            }

            _importStatus = Ui.T("", 15, true, Ui.Ink, true);
            _importStatus.Margin = new Thickness(0, 14, 0, 0);
            panel.Children.Add(_importStatus);
            _importProgress = new ProgressBar
            {
                Minimum = 0, Maximum = 100, Value = 0, Height = 10,
                Margin = new Thickness(0, 10, 0, 0),
                Visibility = Visibility.Collapsed
            };
            panel.Children.Add(_importProgress);

            _backBtn = Ui.Btn("‹  Columns Badlen", "GhostBtn");
            _backBtn.MinHeight = 48;
            _backBtn.Click += delegate { _importStep = 2; Refresh(); };
            _importBtn = Ui.Btn("Import Shuru Karen");
            _importBtn.MinHeight = 50; _importBtn.FontSize = 17;
            _importBtn.Margin = new Thickness(10, 0, 0, 0);
            _importBtn.Click += delegate { RunImport(); };
            var row = Ui.Row(_backBtn, _importBtn);
            row.Margin = new Thickness(0, 16, 0, 0);
            panel.Children.Add(row);

            return Ui.Card(panel, 22);
        }

        private Border StatCard(string label, int value, int column)
        {
            var inner = Ui.Col(
                Ui.T(value.ToString("#,##0"), 26, true, Ui.Ink),
                Ui.T(label, 13, true, Ui.Muted, true));
            var card = new Border
            {
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 12, 16, 12),
                Margin = new Thickness(column == 0 ? 0 : 6, 0, 6, 12),
                Child = inner
            };
            Grid.SetColumn(card, column);
            return card;
        }

        private void RunImport()
        {
            if (_previewMeds == null || _importing) return;
            if (!Ui.Confirm(_previewMeds.Count.ToString("#,##0") +
                    " medicines import karen? Mojooda medicines update ho jayengi."))
                return;
            var meds = _previewMeds;
            var problems = _previewProblems;
            _importing = true;
            _importBtn.IsEnabled = false;
            _backBtn.IsEnabled = false;
            _main.IsEnabled = false; // shared DB connection: no concurrent use during import
            _importProgress.Visibility = Visibility.Visible;
            _importProgress.Value = 0;
            _importStatus.Text = "Import ho raha hai… ruken, program band na karen.";
            var dispatcher = Dispatcher;
            Task.Run(delegate
            {
                ImportResult result = null;
                Exception error = null;
                try
                {
                    result = App.Db.ImportMedicines(meds, delegate(int done, int total)
                    {
                        dispatcher.BeginInvoke(new Action(delegate
                        {
                            if (_importProgress != null)
                                _importProgress.Value = total > 0 ? done * 100.0 / total : 0;
                            if (_importStatus != null)
                                _importStatus.Text = "Import: " + done.ToString("#,##0") +
                                    " / " + total.ToString("#,##0");
                        }));
                    });
                }
                catch (Exception ex) { error = ex; }
                dispatcher.BeginInvoke(new Action(delegate
                {
                    _importing = false;
                    _main.IsEnabled = true;
                    if (error != null)
                    {
                        Refresh();
                        Ui.Err(error);
                        return;
                    }
                    int skipped = result.SkippedCount + problems.SkippedCount;
                    _importDone = "Nayi: " + result.NewCount.ToString("#,##0") +
                        "   ·   Update: " + result.UpdatedCount.ToString("#,##0") +
                        "   ·   Skip: " + skipped.ToString("#,##0") +
                        "\nTotal medicines ab: " + App.Db.CountMedicines().ToString("#,##0");
                    var allProblems = new List<string>();
                    allProblems.AddRange(problems.Problems);
                    allProblems.AddRange(result.Problems);
                    if (allProblems.Count > 0)
                    {
                        var lines = new List<string>();
                        for (int i = 0; i < Math.Min(5, allProblems.Count); i++)
                            lines.Add("• " + allProblems[i]);
                        if (allProblems.Count > 5)
                            lines.Add("… aur " + (allProblems.Count - 5) + " masle");
                        _importDone += "\n\n" + string.Join("\n", lines);
                    }
                    Refresh();
                }));
            });
        }

        // ================= Backup =================
        private UIElement BuildBackup()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var exportPanel = new StackPanel();
            exportPanel.Children.Add(Ui.T(
                "Poora data — medicines, bills, khata, stock — ek file mein mehfooz karen. " +
                "Backup USB ya Google Drive par rakhen.", 14.5, false, Ui.Muted, true));
            var export = Ui.Btn("⬇  Backup Export Karen");
            export.MinHeight = 50; export.FontSize = 16.5;
            export.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            export.Margin = new Thickness(0, 16, 0, 0);
            export.Click += delegate { ExportBackup(); };
            exportPanel.Children.Add(export);
            var exportCard = SectionCard("Backup Banayen",
                "Roz ke aakhir mein backup lena achi aadat hai.", exportPanel);
            exportCard.Margin = new Thickness(0, 0, 6, 0);
            grid.Children.Add(exportCard);

            var restorePanel = new StackPanel();
            restorePanel.Children.Add(Ui.T(
                "Naye computer par MOOSApro install karke yehi file restore kar len — sab wapis aa jayega.",
                14.5, false, Ui.Muted, true));
            var warn = new Border
            {
                Background = Ui.AmberBg,
                BorderBrush = Ui.AmberLine,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(12),
                Padding = new Thickness(12, 9, 12, 10),
                Margin = new Thickness(0, 12, 0, 0),
                Child = Ui.T("Restore se pehle mojooda data ki safety copy khud ban jayegi. " +
                             "Restore ke baad dobara login karna hoga.",
                    13.5, true, Ui.B("#8A5A08"), true)
            };
            restorePanel.Children.Add(warn);
            var import = Ui.Btn("⬆  Backup Restore Karen", "OutlineBtn");
            import.MinHeight = 50; import.FontSize = 16.5;
            import.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            import.Margin = new Thickness(0, 16, 0, 0);
            import.Click += delegate { RestoreBackup(); };
            restorePanel.Children.Add(import);
            var restoreCard = SectionCard("Backup Wapis Lagayen",
                "Purana data naye computer par le ayen.", restorePanel);
            restoreCard.Margin = new Thickness(6, 0, 0, 0);
            Grid.SetColumn(restoreCard, 1);
            grid.Children.Add(restoreCard);

            var panel = new StackPanel();
            panel.Children.Add(grid);
            string lastAuto = null;
            try { lastAuto = AutoBackup.LastBackup(App.AutoBackupFolder); } catch { }
            var auto = Ui.T("Roz ka auto-backup khud banta hai (aakhri 7 din) — " +
                App.AutoBackupFolder +
                (lastAuto != null
                    ? "\nAakhri auto-backup: " + System.IO.Path.GetFileName(lastAuto)
                    : "\nAaj ka auto-backup software khulne par banega."),
                13, false, Ui.Ink, true);
            auto.Margin = new Thickness(4, 12, 0, 0);
            panel.Children.Add(auto);
            var path = Ui.T("Data file: " + App.DbPath, 12.5, false, Ui.Muted, true);
            path.Margin = new Thickness(4, 12, 0, 0);
            panel.Children.Add(path);
            return panel;
        }

        private void ExportBackup()
        {
            var dlg = new SaveFileDialog
            {
                Title = "Backup kahan save karen?",
                Filter = "MOOSApro Backup (*.db)|*.db",
                FileName = "pharmapro-backup-" + DateTime.Now.ToString("yyyy-MM-dd-HHmm") + ".db"
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                App.Db.FlushBackup();
                File.Copy(App.DbPath, dlg.FileName, true);
                Ui.Info("Backup save ho gaya:\n" + dlg.FileName);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void RestoreBackup()
        {
            var dlg = new OpenFileDialog
            {
                Title = "Backup file chunen",
                Filter = "MOOSApro Backup (*.db)|*.db|Sab files|*.*"
            };
            if (dlg.ShowDialog() != true) return;
            if (!Ui.Confirm("Restore karne se mojooda data backup wale data se badal jayega.\n" +
                            "Mojooda data ki safety copy pehle ban jayegi.\n\nAage barhen?"))
                return;
            try
            {
                string safety = App.Db.RestoreChecked(dlg.FileName, path =>
                    new System.Data.SQLite.SQLiteConnection(new System.Data.SQLite.SQLiteConnectionStringBuilder {
                        DataSource=path, Pooling=false, FailIfMissing=true }.ConnectionString));
                Ui.Info("Restore mukammal \nSafety copy: " + safety +
                        "\n\nAb dobara login karen.");
                _main.Logout(false);
            }
            catch (Exception ex)
            {
                try { App.Db.Reopen(); } catch { }
                Ui.LogError(ex); Ui.Err("Restore nahi ho saka. Backup file check karke dobara koshish karen.");
            }
        }

        // ================= Users =================
        private DataGrid _userGrid;
        private TextBlock _usersEmpty;

        private class UserRowVm : Vm
        {
            public UserAccount U;
            public string Name { get { return U.Name; } }
            public string PasswordText { get { return U.HasPassword ? "Laga hai ✓" : "Nahi laga"; } }
        }

        private UIElement BuildUsers()
        {
            var panel = new StackPanel();
            var head = new DockPanel();
            var add = Ui.Btn("+  Naya User");
            add.MinHeight = 42;
            add.Click += delegate { EditUser(null); };
            DockPanel.SetDock(add, Dock.Right);
            head.Children.Add(add);
            head.Children.Add(Ui.T("Counter users — sirf Billing, Drafts, Previous Bills, " +
                "Medicines aur Stock dekh sakte hain. Admin sab kuch kar sakta hai.",
                14, false, Ui.Muted, true));
            panel.Children.Add(head);

            // Edit/Delete har user ki row ke right end par (FAISAL).
            _userGrid = Ui.Grid(
                Ui.Col("User Naam", "Name", 0),
                Ui.Col("Password", "PasswordText", 150),
                Ui.ActionsCol(205,
                    new Ui.RowAction("Edit / Password", "GhostBtn",
                        delegate(object vm) { var v = vm as UserRowVm; if (v != null) EditUser(v.U); }),
                    new Ui.RowAction("Delete", "DangerBtn",
                        delegate(object vm) { var v = vm as UserRowVm; if (v != null) DeleteUser(v.U); })));
            var card = ViewKit.HugCard(_userGrid);
            _userGrid.MaxHeight = 430;
            card.Margin = new Thickness(0, 12, 0, 0);
            panel.Children.Add(card);

            _usersEmpty = Ui.T("Abhi koi user nahi hai — upar se \"+ Naya User\" banayen.",
                14.5, false, Ui.Muted, true);
            _usersEmpty.Margin = new Thickness(4, 12, 0, 0);
            _usersEmpty.Visibility = Visibility.Collapsed;
            panel.Children.Add(_usersEmpty);

            LoadUsers();
            return panel;
        }

        private void LoadUsers()
        {
            try
            {
                var vms = new List<UserRowVm>();
                foreach (var u in App.Db.ListUsers()) vms.Add(new UserRowVm { U = u });
                _userGrid.ItemsSource = vms;
                if (vms.Count > 0) _userGrid.SelectedIndex = 0;
                if (_usersEmpty != null)
                    _usersEmpty.Visibility = vms.Count == 0
                        ? Visibility.Visible : Visibility.Collapsed;
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void EditUser(UserAccount existing)
        {
            var values = Dialogs.Ask(existing == null ? "Naya User" : "User Edit — " + existing.Name,
                "Save Karen",
                new DialogField("Naam *", existing != null ? existing.Name : ""),
                new DialogField(existing == null
                    ? "Password (khaali = password nahi)"
                    : "Naya Password (khaali = purana rahega)", "", true));
            if (values == null) return;
            try
            {
                string password = values[1].Length == 0 ? null : values[1];
                App.Db.SaveUser(existing != null ? existing.Id : 0, values[0], password);
                Ui.Info("User save ho gaya: " + values[0]);
                LoadUsers();
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void DeleteUser(UserAccount user)
        {
            if (user == null) { Ui.Err("Pehle user select karen."); return; }
            if (!Ui.Confirm("User '" + user.Name + "' delete karen?")) return;
            try { App.Db.DeleteUser(user.Id); LoadUsers(); }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // ================= Settings =================
        private UIElement BuildSettings()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            // Left: pharmacy identity + print.
            var left = new StackPanel { Margin = new Thickness(0, 0, 6, 0) };
            var identity = new StackPanel();
            var name = Ui.Input(App.PharmacyName, 16);
            var address = Ui.Input(App.PharmacyAddress, 15.5);
            var phone = Ui.Input(App.PharmacyPhone, 15.5);
            identity.Children.Add(Ui.Field("Pharmacy ka naam (optional)", name));
            identity.Children.Add(Ui.Field("Address", address));
            identity.Children.Add(Ui.Field("Phone", phone));
            var saveIdentity = Ui.Btn("Identity Save Karen");
            saveIdentity.MinHeight = 44;
            saveIdentity.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            saveIdentity.Margin = new Thickness(0, 6, 0, 0);
            saveIdentity.Click += delegate
            {
                try
                {
                    // Naam optional hai: khaali karne par bill/top bar saaf rehte hain.
                    App.Db.SetSetting("pharmacy_name", name.Text.Trim());
                    App.Db.SetSetting("pharmacy_address", address.Text.Trim());
                    App.Db.SetSetting("pharmacy_phone", phone.Text.Trim());
                    App.Db.SetSetting("pharmacy_setup_done", "1");
                    _main.RefreshShopName();
                    Ui.Info("Pharmacy identity save ho gayi.");
                }
                catch (Exception ex) { Ui.Err(ex); }
            };
            identity.Children.Add(saveIdentity);
            left.Children.Add(SectionCard("Pharmacy Identity",
                "Ye naam aur address har bill par print hota hai. Naam optional hai — khaali chhoren to bill par naam nahi ayega.", identity));

            var printPanel = new StackPanel();

            // Ek hi saaf choice (pehle do dropdown thay aur label bhi
            // ulta tha: "Thermal 80mm (chhoti parchi)" — 80mm bari
            // parchi hai, 58mm chhoti). Andar wahi do settings
            // (print_format + printer_size) save hoti hain.
            var sizeCombo = new ComboBox { MinHeight = 42, FontSize = 15.5 };
            sizeCombo.Items.Add("58mm — chhoti parchi (thermal)");
            sizeCombo.Items.Add("80mm — bari parchi (thermal)");
            sizeCombo.Items.Add("A4 — bara page (invoice)");
            sizeCombo.SelectedIndex =
                App.Db.GetSetting("print_format", "thermal") == "a4" ? 2
                : App.Db.GetSetting("printer_size", "80") == "58" ? 0 : 1;
            sizeCombo.SelectionChanged += delegate
            {
                try
                {
                    int idx = sizeCombo.SelectedIndex;
                    App.Db.SetSetting("print_format", idx == 2 ? "a4" : "thermal");
                    if (idx == 0) App.Db.SetSetting("printer_size", "58");
                    else if (idx == 1) App.Db.SetSetting("printer_size", "80");
                }
                catch (Exception ex) { Ui.Err(ex); }
            };
            // Printer chunna: Auto par software khud asal printer
            // dhoondhta hai. PDF/virtual wala chunen to parchi nahi
            // niklegi, is liye wo saaf nishan ke sath dikhta hai aur
            // chunne par warning aa kar Auto par wapis ho jata hai.
            var printerNames = PrintService.InstalledPrinterNames();
            string savedPrinter = App.Db.GetSetting("printer_name", "");
            var printerCombo = new ComboBox { MinHeight = 42, FontSize = 15.5 };
            printerCombo.Items.Add("Auto — software khud chune (sifarish)");
            foreach (var pn in printerNames)
                printerCombo.Items.Add(pn + (PrinterPick.IsVirtual(pn)
                    ? "  (PDF/virtual — parchi nahi niklegi)"
                    : PrinterPick.LooksThermal(pn) ? "  (thermal)" : ""));
            int selPrinter = 0;
            for (int i = 0; i < printerNames.Count; i++)
                if (string.Equals(printerNames[i], savedPrinter,
                        StringComparison.OrdinalIgnoreCase) &&
                    !PrinterPick.IsVirtual(printerNames[i]))
                    selPrinter = i + 1;
            printerCombo.SelectedIndex = selPrinter;
            bool printerComboReady = false;
            printerCombo.SelectionChanged += delegate
            {
                if (!printerComboReady) return;
                try
                {
                    int idx = printerCombo.SelectedIndex;
                    if (idx <= 0)
                    {
                        App.Db.SetSetting("printer_name", "");
                        return;
                    }
                    string chosen = printerNames[idx - 1];
                    if (PrinterPick.IsVirtual(chosen))
                    {
                        Ui.Info("Ye PDF/virtual printer hai — is se parchi nahi niklegi, " +
                            "PDF save ka option ayega.\n\nAsal printer chunen, ya Auto rehne den: " +
                            "software khud asal printer dhoondh lega.");
                        printerComboReady = false;
                        printerCombo.SelectedIndex = 0;
                        printerComboReady = true;
                        App.Db.SetSetting("printer_name", "");
                        return;
                    }
                    App.Db.SetSetting("printer_name", chosen);
                }
                catch (Exception ex) { Ui.Err(ex); }
            };
            printerComboReady = true;
            printPanel.Children.Add(Ui.Field("Printer", printerCombo));
            printPanel.Children.Add(Ui.Field("Parchi size", sizeCombo));

            bool anyRealPrinter = false;
            foreach (var pn in printerNames)
                if (!PrinterPick.IsVirtual(pn)) anyRealPrinter = true;
            string defaultPrinter = PrintService.DefaultPrinterName();
            if (!anyRealPrinter)
                printPanel.Children.Add(Ui.T("Is PC par asal printer set nahi hai — sirf PDF wala hai. " +
                    "Printer ki USB cable laga kar on karen, phir yahan nazar ayega.",
                    13, true, Ui.Red, true));
            else if (defaultPrinter != null && PrinterPick.IsVirtual(defaultPrinter))
                printPanel.Children.Add(Ui.T("Windows ka default printer PDF wala hai, lekin fikar na karen — " +
                    "MOOSApro bill ke liye khud asal printer chune ga, PDF save nahi ayega.",
                    13, false, Ui.AmberInk, true));

            printPanel.Children.Add(Ui.T("Badalte hi save ho jata hai. Print side se kat raha ho to " +
                "parchi size check karen — chhote printer par 58mm, bare par 80mm chunen.",
                13, false, Ui.Muted, true));
            var printCard = SectionCard("Print Setting", null, printPanel);
            printCard.Margin = new Thickness(0, 12, 0, 0);
            left.Children.Add(printCard);
            grid.Children.Add(left);

            // Right: admin password + license.
            var right = new StackPanel { Margin = new Thickness(6, 0, 0, 0) };
            var passPanel = new StackPanel();
            Button change = null;
            // Password on/off par sirf ye card dobara banta hai —
            // Settings ke baqi khaanon mein likha hua na uray.
            Action buildPassPanel = null;
            buildPassPanel = delegate
            {
                passPanel.Children.Clear();
                bool passwordOn = App.Db.AdminPasswordEnabled;
                var status = Ui.T(passwordOn
                    ? "Admin password laga hai — login par manga jayega."
                    : "Admin password khatam hai — Admin login par password nahi manga jayega.",
                    14.5, true, passwordOn ? Ui.Ink : Ui.Red, true);
                status.Margin = new Thickness(0, 0, 0, 10);
                passPanel.Children.Add(status);

                var current = new PasswordBox { MinHeight = 38 };
                var next = new PasswordBox { MinHeight = 38 };
                var confirm = new PasswordBox { MinHeight = 38 };
                if (passwordOn)
                    passPanel.Children.Add(Ui.Field("Mojooda password", current));
                passPanel.Children.Add(Ui.Field("Naya password", next));
                passPanel.Children.Add(Ui.Field("Naya password dobara", confirm));

                change = Ui.Btn(passwordOn ? "Password Badlen" : "Password Lagayen",
                    "OutlineBtn");
                change.MinHeight = 44;
                change.Click += delegate
                {
                    try
                    {
                        if (passwordOn && !App.Db.CheckAdminPassword(current.Password))
                        { Ui.Err("Mojooda password ghalat hai."); return; }
                        if (next.Password.Length < 4)
                        { Ui.Err("Naya password kam az kam 4 harf ka rakhen."); return; }
                        if (next.Password != confirm.Password)
                        { Ui.Err("Dono naye password aik jaise nahi hain."); return; }
                        App.Db.SetAdminPassword(next.Password);
                        if (passwordOn)
                        {
                            current.Password = ""; next.Password = ""; confirm.Password = "";
                            Ui.Info("Admin password badal gaya ✓");
                        }
                        else
                        {
                            buildPassPanel();
                            Ui.Info("Admin password lag gaya ✓\nAb Admin login par password manga jayega.");
                        }
                    }
                    catch (Exception ex) { Ui.Err(ex); }
                };

                var buttonRow = new StackPanel
                {
                    Orientation = Orientation.Horizontal,
                    Margin = new Thickness(0, 6, 0, 0)
                };
                buttonRow.Children.Add(change);
                if (passwordOn)
                {
                    var remove = Ui.Btn("Password Khatam Karen", "GhostBtn");
                    remove.MinHeight = 44;
                    remove.Margin = new Thickness(8, 0, 0, 0);
                    remove.Click += delegate
                    {
                        try
                        {
                            if (!App.Db.CheckAdminPassword(current.Password))
                            { Ui.Err("Password khatam karne ke liye pehle mojooda password likhen."); return; }
                            if (!Ui.Confirm("Admin password khatam karen?\n\n" +
                                "Is ke baad Admin login par password nahi manga jayega. " +
                                "Dobara lagana ho to yahin Settings se naya password laga sakte hain."))
                                return;
                            App.Db.DisableAdminPassword(current.Password);
                            buildPassPanel();
                            Ui.Info("Admin password khatam ho gaya ✓\nAb Admin login par password nahi manga jayega.");
                        }
                        catch (Exception ex) { Ui.Err(ex); }
                    };
                    buttonRow.Children.Add(remove);
                }
                passPanel.Children.Add(buttonRow);
            };
            buildPassPanel();
            right.Children.Add(SectionCard("Admin Password", null, passPanel));

            var licPanel = new StackPanel();
            licPanel.Children.Add(Ui.T(LicenseGate.StatusText(LicenseGate.Current),
                15, true, Ui.Ink, true));
            var pcRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0) };
            var copy = Ui.Btn("Copy", "GhostBtn");
            copy.MinHeight = 38;
            copy.Click += delegate
            {
                try
                {
                    Clipboard.SetText(MachineId.PcCode);
                    Ui.Info("PC Code copy ho gaya:\n" + MachineId.PcCode);
                }
                catch (Exception ex) { Ui.Err(ex); }
            };
            DockPanel.SetDock(copy, Dock.Right);
            pcRow.Children.Add(copy);
            pcRow.Children.Add(Ui.Col(
                Ui.T("Is computer ka PC Code", 12.5, true, Ui.Muted),
                Ui.T(MachineId.PcCode, 19, true, Ui.Ink)));
            licPanel.Children.Add(pcRow);
            var licBtn = Ui.Btn("Activation Code Dalen / Renew Karen", "OutlineBtn");
            licBtn.MinHeight = 44;
            licBtn.HorizontalAlignment = System.Windows.HorizontalAlignment.Left;
            licBtn.Margin = new Thickness(0, 14, 0, 0);
            licBtn.Click += delegate
            {
                var w = new ActivationWindow(true);
                w.ShowDialog();
                Refresh();
            };
            licPanel.Children.Add(licBtn);
            var licCard = SectionCard("License / Activation", null, licPanel);
            licCard.Margin = new Thickness(0, 12, 0, 0);
            right.Children.Add(licCard);

            // Koi masla ho to rabta yahin se milega; Copy se number
            // seedha WhatsApp/call mein lagaya ja sakta hai.
            var contactPanel = new StackPanel();
            var contactRow = new DockPanel();
            var copyContact = Ui.Btn("Copy", "GhostBtn");
            copyContact.MinHeight = 38;
            copyContact.Click += delegate
            {
                try
                {
                    Clipboard.SetText(App.SupportPhone);
                    Ui.Info("Contact number copy ho gaya:\n" + App.SupportPhone);
                }
                catch (Exception ex) { Ui.Err(ex); }
            };
            DockPanel.SetDock(copyContact, Dock.Right);
            contactRow.Children.Add(copyContact);
            contactRow.Children.Add(Ui.Col(
                Ui.T("Koi masla ho to is number par rabta karen", 12.5, true, Ui.Muted),
                Ui.T(App.SupportPhone, 19, true, Ui.Ink)));
            contactPanel.Children.Add(contactRow);
            var contactCard = SectionCard("Contact Us", null, contactPanel);
            contactCard.Margin = new Thickness(0, 12, 0, 0);
            right.Children.Add(contactCard);

            Grid.SetColumn(right, 1);
            grid.Children.Add(right);

            var panel = new StackPanel();
            panel.Children.Add(grid);
            // Enter field se field; aakhri (confirm password) par Enter
            // dabane se password badal jayega — pehle fields check hote hain.
            Ui.AttachArrowNav(panel, delegate
            {
                change.RaiseEvent(new RoutedEventArgs(
                    System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            });
            return panel;
        }
    }
}
