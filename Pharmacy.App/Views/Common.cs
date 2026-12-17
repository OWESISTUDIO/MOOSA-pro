using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using Pharmacy.Core;

namespace Pharmacy.App.Views
{
    // Core models use public fields; WPF binding needs properties -> thin wrappers.
    public class MedicineVm : Vm
    {
        public Medicine M;
        public MedicineVm(Medicine m) { M = m; }
        // Seed data ke junk naam/generic display mein saaf; stored data
        // waisa hi rehta hai (edit dialog mein asal value hi khulti hai).
        public string Name { get { return Ui.CleanDisplay(M.Name, "(naam nahi)"); } }
        public string Generic { get { return Ui.CleanDisplay(M.Generic); } }
        public string Company { get { return Ui.CleanDisplay(M.Company); } }
        public string Pack { get { return M.Pack ?? ""; } }
        // Medicines & Stock redesign (FAISAL 21:22): Formula ka alag
        // khaana aksar khaali tha aur Pack "Pack x1…" kat jata tha —
        // ab dono naam ke neeche ek chhoti line mein, poore.
        public string SubText
        {
            get
            {
                string g = Generic, p = (M.Pack ?? "").Trim();
                string s = g.Length > 0 && p.Length > 0 ? g + "  ·  " + p
                    : (g.Length > 0 ? g : p);
                // Set kiya hua default Discount/GST naam ke neeche
                // dikhe taake list se hi pata chal jaye.
                string d = Discounts.Text(M.DiscountPct, M.DiscountPct2);
                if (d.Length > 0) s += (s.Length > 0 ? "  ·  " : "") + "Disc " + d;
                if (M.GstPct > 0) s += (s.Length > 0 ? "  ·  " : "") + "GST " + Gst.Text(M.GstPct);
                if (M.LockForSale) s += (s.Length > 0 ? "  ·  " : "") + "LOCK FOR SALE";
                return s;
            }
        }
        public Visibility SubVisibility
        {
            get { return SubText.Length > 0 ? Visibility.Visible : Visibility.Collapsed; }
        }
        public string Barcode { get { return M.Barcode ?? ""; } }
        public string Group { get { return M.ItemGroup ?? ""; } }
        public int Stock { get { return M.StockUnits; } }
        // Merged Medicines & Stock list: stock record hi na ho to
        // "Nahi" saaf dikhe, 0 ka matlab hai record tha, khatam ho gaya.
        public string StockText
        {
            get
            {
                if (!M.HasBatch) return "Nahi";
                // Minus wala stock saaf minus nishan ke sath (FAISAL
                // photo mein "-281—" expiry ke dash se chipka lagta tha).
                return M.StockUnits < 0
                    ? "−" + Math.Abs(M.StockUnits).ToString("#,##0")
                    : M.StockUnits.ToString("#,##0");
            }
        }
        // Stock pill ka rang haalat se: minus = laal, khatam/kam =
        // amber, theek = mint/teal, record nahi = halka grey.
        public System.Windows.Media.Brush StockBg
        {
            get
            {
                if (!M.HasBatch) return Ui.B("#E8EEF7");
                if (M.StockUnits < 0) return Ui.DangerBg;
                if (M.StockUnits <= Math.Max(0, M.LowStockThreshold)) return Ui.AmberBg;
                return Ui.Mint100;
            }
        }
        public System.Windows.Media.Brush StockFg
        {
            get
            {
                if (!M.HasBatch) return Ui.B("#42597A");
                if (M.StockUnits < 0) return Ui.B("#B42318");
                if (M.StockUnits <= Math.Max(0, M.LowStockThreshold)) return Ui.B("#8A5A08");
                return Ui.B("#0B3D91");
            }
        }
        public string StockTip
        {
            get
            {
                if (!M.HasBatch) return "Stock record nahi — Opening Stock ya Purchase se chadhayen";
                if (M.StockUnits < 0) return "Stock minus mein hai — bikri stock se zyada hui";
                if (M.StockUnits == 0) return "Stock khatam ho gaya";
                if (M.StockUnits <= Math.Max(0, M.LowStockThreshold)) return "Stock kam hai";
                return "Stock theek hai";
            }
        }
        public System.Windows.Media.Brush ExpiryBrush
        {
            get
            {
                if (!M.NearestExpiry.HasValue) return Ui.LabelInk;
                int days = (M.NearestExpiry.Value.Date - DateTime.Today).Days;
                if (days < 0) return Ui.Red;
                if (days <= 60) return Ui.AmberInk;
                return Ui.LabelInk;
            }
        }
        public string RetailText { get { return Ui.Num(M.RetailRate); } }
        public string RetailPerItemText { get { return Ui.PerItemText(M.RetailRate, M.UnitsPerPack); } }
        public string TpPerItemText { get { return Ui.PerItemText(Tp.TpPackRate(M), M.UnitsPerPack); } }
        public string WholesaleText { get { return Ui.Num(Tp.TpPackRate(M)); } }
        public string TpPctText { get { return Tp.TpPct(M).ToString("0.#") + "%"; } }
        public string CostText { get { return Ui.Num(M.CostRate); } }
        public string ExpiryText
        {
            get
            {
                if (!M.NearestExpiry.HasValue) return "—";
                int days = (M.NearestExpiry.Value.Date - DateTime.Today).Days;
                string d = M.NearestExpiry.Value.ToString("dd MMM yyyy");
                if (days < 0) return d + " (expire)";
                if (days <= 60) return d + " (" + days + " din)";
                return d;
            }
        }
    }

    public class PartyVm : Vm
    {
        public Party P;
        public PartyVm(Party p) { P = p; }
        public string Name { get { return P.Name; } }
        public string Phone { get { return P.Phone ?? ""; } }
        public string BalanceText { get { return Ui.Rs(P.Balance); } }
        // Dropdown mein naam hi aye, class ka naam kabhi nahi
        // (FAISAL photo: Pharmacy.App.Views.SupplierVm aa raha tha).
        public override string ToString() { return Name ?? ""; }
    }

    public class PartyLedgerVm : Vm
    {
        public PartyLedgerEntry E;
        public PartyLedgerVm(PartyLedgerEntry e) { E = e; }
        public string DateText
        {
            get { return E.Date.HasValue ? E.Date.Value.ToString("dd MMM yyyy") : "—"; }
        }
        public string DetailText
        {
            get
            {
                string kind;
                switch (E.Kind)
                {
                    case "Opening": kind = "Opening Balance"; break;
                    case "Bill": kind = "Bill"; break;
                    case "Payment": kind = "Payment Mili"; break;
                    case "CreditNote": kind = "Credit Note"; break;
                    case "SalesReturn": kind = "Sales Return"; break;
                    default: kind = E.Kind ?? ""; break;
                }
                string s = kind;
                if (!string.IsNullOrEmpty(E.Ref) && E.Kind != "Bill") s += " " + E.Ref;
                if (E.Kind == "Bill" && !string.IsNullOrEmpty(E.Ref)) s = E.Ref;
                if (!string.IsNullOrEmpty(E.Note)) s += " · " + E.Note;
                return s;
            }
        }
        public string AmountText
        {
            get { return (E.Amount > 0 ? "+ " : E.Amount < 0 ? "− " : "") + Ui.Rs(Math.Abs(E.Amount)); }
        }
        public string BalanceText { get { return Ui.Rs(E.RunningBalance); } }
    }

    public class SupplierVm : Vm
    {
        public Supplier S;
        public SupplierVm(Supplier s) { S = s; }
        public string Name { get { return S.Name; } }
        public override string ToString() { return Name ?? ""; }
        public string Phone { get { return S.Phone ?? ""; } }
        public string PurchasedText { get { return Ui.Rs(S.TotalPurchased); } }
        public string PaidText { get { return Ui.Rs(S.TotalPaid); } }
        public string BalanceText { get { return Ui.Rs(S.Balance); } }
    }

    public class BillVm : Vm
    {
        public BillRecord B;
        public BillVm(BillRecord b) { B = b; }
        public string BillNoText { get { return "#" + B.BillNo; } }
        public string DateText { get { return B.Date.ToString("dd MMM yyyy h:mm tt"); } }
        public string TypeText { get { return B.Type == BillType.Wholesale ? "Wholesale" : "Retail"; } }
        public string CustomerText
        {
            get { return !string.IsNullOrEmpty(B.PartyName) ? B.PartyName : (B.CustomerName ?? ""); }
        }
        public string TotalText { get { return Ui.Rs(B.Total); } }
        public string PaidText { get { return Ui.Rs(B.Paid); } }
        public string DueText { get { return Ui.Rs(B.Total - B.Paid); } }
        public string StatusText { get { return B.Status == "Returned" ? "Return" : "Mukammal"; } }
        public string UserText { get { return B.UserName ?? ""; } }
    }

    public class DraftVm : Vm
    {
        public DraftRecord D;
        public DraftVm(DraftRecord d) { D = d; }
        public string DateText { get { return D.Updated.ToString("dd MMM yyyy h:mm tt"); } }
        public string TypeText { get { return D.Type == BillType.Wholesale ? "Wholesale" : "Retail"; } }
        public string CustomerText { get { return D.CustomerName ?? ""; } }
        public string ItemsText { get { return D.Lines.Count + (D.Lines.Count == 1 ? " item" : " items"); } }
        public string TotalText { get { return Ui.Rs(D.Total); } }
    }

    public class PurchaseVm : Vm
    {
        public PurchaseRecord P;
        public PurchaseVm(PurchaseRecord p) { P = p; }
        public string NoText { get { return "#" + P.Id; } }
        public string DateText { get { return P.Date.ToString("dd MMM yyyy h:mm tt"); } }
        public string SupplierText { get { return P.SupplierName ?? ""; } }
        public string TotalText { get { return Ui.Rs(P.Total); } }
        public string PaidText { get { return Ui.Rs(P.Paid); } }
        public string BaqiText { get { return Ui.Rs(P.Baqi); } }
        public string DocText
        {
            get
            {
                if (string.IsNullOrWhiteSpace(P.DocNo) && !P.DocDate.HasValue) return "—";
                string s = string.IsNullOrWhiteSpace(P.DocNo) ? "" : P.DocNo;
                if (P.DocDate.HasValue)
                    s += (s.Length > 0 ? " · " : "") + P.DocDate.Value.ToString("dd MMM yyyy");
                return s;
            }
        }
    }

    public class PurchaseHoldVm : Vm
    {
        public PurchaseHoldRecord H;
        public PurchaseHoldVm(PurchaseHoldRecord h) { H = h; }
        public string NoText { get { return "Hold #" + H.Id; } }
        public string DateText { get { return H.Updated.ToString("dd MMM yyyy h:mm tt"); } }
        public string SupplierText { get { return string.IsNullOrWhiteSpace(H.SupplierName) ? "—" : H.SupplierName; } }
        public string DocText
        {
            get
            {
                if (string.IsNullOrWhiteSpace(H.DocNo) && !H.DocDate.HasValue) return "—";
                string s = string.IsNullOrWhiteSpace(H.DocNo) ? "" : H.DocNo;
                if (H.DocDate.HasValue)
                    s += (s.Length > 0 ? " · " : "") + H.DocDate.Value.ToString("dd MMM yyyy");
                return s;
            }
        }
        public string TotalText { get { return Ui.Rs(H.Total); } }
        public string PaidText { get { return Ui.Rs(H.Paid); } }
    }

    public class CashEntryVm : Vm
    {
        public CashEntry E;
        public CashEntryVm(CashEntry e) { E = e; }
        public string DateText { get { return E.Date.ToString("dd MMM yyyy"); } }
        public string KindText { get { return E.KindText; } }
        public string NoteText { get { return string.IsNullOrWhiteSpace(E.Note) ? "—" : E.Note; } }
        public string AmountText
        {
            get { return (E.Kind == "CashIn" ? "+ " : "− ") + Ui.Rs(E.Amount); }
        }
    }

    public class MovementVm : Vm
    {
        public StockMovement M;
        public MovementVm(StockMovement m) { M = m; }
        public string DateText { get { return M.Date.ToString("dd MMM yy h:mm tt"); } }
        public string KindText
        {
            get
            {
                string k = M.Kind ?? "";
                if (k == "Opening") return "Opening Stock";
                if (k == "Purchase") return "Purchase (aya)";
                if (k == "Sale") return "Sale (gaya)";
                if (k == "Return") return "Return (wapis)";
                if (k == "Bill Modify") return "Bill Modify";
                if (k == "Purchase Modify") return "Purchase Modify";
                if (k == "Purchase Delete") return "Purchase Delete";
                if (k == "Stock Add") return "Stock Add";
                return k;
            }
        }
        public string RefText
        {
            get
            {
                string r = M.Ref ?? "";
                if (!string.IsNullOrEmpty(M.Note))
                    r = r.Length > 0 ? r + " · " + M.Note : M.Note;
                return r;
            }
        }
        public string InText { get { return M.QtyIn > 0 ? "+" + M.QtyIn : ""; } }
        public string OutText { get { return M.QtyOut > 0 ? "-" + M.QtyOut : ""; } }
        public string BalanceText { get { return M.Balance.ToString(); } }
    }

    public class BatchVm : Vm
    {
        public BatchInfo B;
        public BatchVm(BatchInfo b) { B = b; }
        public string MedicineName { get { return B.MedicineName ?? ""; } }
        public string BatchNo { get { return B.BatchNo ?? ""; } }
        public string ExpiryText { get { return B.Expiry.HasValue ? B.Expiry.Value.ToString("dd MMM yyyy") : "—"; } }
        public string DaysText
        {
            get
            {
                if (!B.Expiry.HasValue) return "";
                int days = (B.Expiry.Value.Date - DateTime.Today).Days;
                return days < 0 ? (-days) + " din pehle expire" : days + " din baqi";
            }
        }
        public int Qty { get { return B.QtyUnits; } }
        public string CostText { get { return Ui.Num(B.CostRate); } }
    }

    public class ReportVm : Vm
    {
        public ReportDayRow R;
        public ReportVm(ReportDayRow r) { R = r; }
        public string Label { get { return R.Label; } }
        public int Bills { get { return R.Bills; } }
        public string SalesText { get { return Ui.Rs(R.Sales); } }
        public string DiscountText { get { return Ui.Rs(R.Discount); } }
        public string TaxText { get { return Ui.Rs(R.SalesTax); } }
        public string GstText { get { return R.Gst == 0m ? "—" : Ui.Rs(R.Gst); } }
        public string ReturnsText { get { return R.ReturnsAmount == 0m ? "—" : Ui.Rs(R.ReturnsAmount); } }
        public string ProfitText { get { return Ui.Rs(R.Profit); } }
    }

    public class ReportBillVm : Vm
    {
        public ReportBillRow B;
        public ReportBillVm(ReportBillRow b) { B = b; }
        public string BillNoText { get { return "#" + B.BillNo; } }
        public string TimeText { get { return B.Date.ToString("h:mm tt"); } }
        public string TypeText { get { return B.Type == BillType.Wholesale ? "Wholesale" : "Retail"; } }
        public string Customer { get { return B.Customer ?? ""; } }
        public string TotalText { get { return Ui.Rs(B.Total); } }
        public string DiscountText { get { return B.Discount == 0m ? "—" : Ui.Rs(B.Discount); } }
        public string Status { get { return B.Status == "Returned" ? "Return" : "Mukammal"; } }
    }

    public class ReportTopVm : Vm
    {
        public ReportTopMedicine T;
        public ReportTopVm(ReportTopMedicine t) { T = t; }
        public string Name { get { return Ui.CleanDisplay(T.Name, "(naam nahi)"); } }
        public int Units { get { return T.Units; } }
        public string AmountText { get { return Ui.Rs(T.Amount); } }
    }

    // Type-ahead medicine search with dropdown + barcode-on-Enter.
    // Used by Billing and Purchases.
    public class SearchPicker : UserControl
    {
        public event Action<Medicine> Picked;
        public event Action<string> Message;
        public Func<Medicine, string> RateText;
        public bool BarcodeMode;
        // Billing mein pick ke baad focus search par wapis ata hai;
        // Opening Stock mein qty par jana hai, wahan ye false hota hai.
        public bool RefocusAfterPick = true;

        private readonly TextBox _box;
        private readonly TextBlock _watermark;
        private readonly Popup _popup;
        private readonly ListBox _list;
        private List<Medicine> _results = new List<Medicine>();
        private bool _suppress;
        private string _lastQuery;
        private readonly Action _debouncedSearch;

        public SearchPicker(string placeholder, bool big = true)
        {
            _box = new TextBox
            {
                Tag = "search",
                FontSize = big ? 18 : 15.5,
                FontWeight = FontWeights.SemiBold,
                BorderThickness = new Thickness(0),
                Background = System.Windows.Media.Brushes.Transparent,
                MinHeight = big ? 44 : 38,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(4, 2, 4, 2)
            };
            _watermark = Ui.T(placeholder, big ? 17 : 15, false, Ui.Hint);
            _watermark.TextWrapping = TextWrapping.Wrap;
            _watermark.Margin = new Thickness(8, 0, 0, 0);
            _watermark.IsHitTestVisible = false;

            var kbd = new Border
            {
                Visibility = Visibility.Collapsed,
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(9, 3, 9, 4),
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(8, 0, 4, 0),
                Child = Ui.T("Ctrl+F", 13.5, true, Ui.Teal600)
            };

            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var icon = Ui.T("⌕", big ? 20 : 18, false, Ui.Teal600);
            icon.Margin = new Thickness(14, 0, 4, 0);
            grid.Children.Add(icon);
            var textGrid = new Grid();
            textGrid.Children.Add(_watermark);
            textGrid.Children.Add(_box);
            Grid.SetColumn(textGrid, 1);
            grid.Children.Add(textGrid);
            Grid.SetColumn(kbd, 2);
            grid.Children.Add(kbd);

            var border = new Border
            {
                Background = Ui.White,
                CornerRadius = new CornerRadius(14),
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(2),
                Padding = new Thickness(6, 3, 8, 3),
                Effect = Ui.Shadow(),
                Child = grid
            };
            _box.GotKeyboardFocus += delegate { border.BorderBrush = Ui.Teal500; };
            _box.LostKeyboardFocus += delegate { border.BorderBrush = Ui.Line; };

            _list = new ListBox
            {
                BorderThickness = new Thickness(0),
                Background = Ui.Mint50,
                MaxHeight = 420,
                HorizontalContentAlignment = HorizontalAlignment.Stretch
            };
            var popupBorder = new Border
            {
                Background = Ui.White,
                CornerRadius = new CornerRadius(16),
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                Effect = Ui.Shadow(),
                Padding = new Thickness(4),
                Child = _list
            };
            _popup = new Popup
            {
                PlacementTarget = border,
                Placement = PlacementMode.Bottom,
                StaysOpen = false,
                AllowsTransparency = true,
                Child = popupBorder
            };

            var root = new Grid();
            root.Children.Add(border);
            root.Children.Add(_popup);
            Content = root;

            // Har harf par nahi, rukne par search (90ms) — typing smooth.
            _debouncedSearch = Ui.Debounce(90, RunSearch);
            _box.TextChanged += OnTextChanged;
            _box.PreviewKeyDown += OnKey;
            _list.MouseLeftButtonUp += delegate
            {
                var item = _list.SelectedItem as ListBoxItem;
                var med = item != null ? item.Tag as Medicine : null;
                if (med != null) Pick(med);
            };
            _list.PreviewKeyDown += OnKey;
        }

        public void FocusSearch()
        {
            _box.Focus();
            _box.SelectAll();
        }

        // Search list mein highlight ki hui dawai (F3 edit /
        // F8 purchase history ke liye) — list band ho to null.
        public Medicine HighlightedMedicine
        {
            get
            {
                if (!_popup.IsOpen || _list.SelectedIndex < 0 ||
                    _list.SelectedIndex >= _results.Count) return null;
                return _results[_list.SelectedIndex];
            }
        }

        public void Clear()
        {
            _suppress = true;
            _box.Text = "";
            _suppress = false;
            _watermark.Visibility = Visibility.Visible;
            _popup.IsOpen = false;
        }

        private void OnTextChanged(object sender, TextChangedEventArgs e)
        {
            _watermark.Visibility = _box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            if (_suppress) return;
            string q = _box.Text.Trim();
            if (q.Length == 0 || BarcodeMode)
            {
                _popup.IsOpen = false;
                _lastQuery = null;
                return;
            }
            _debouncedSearch();
        }

        private void RunSearch()
        {
            string q = _box.Text.Trim();
            if (q.Length == 0 || BarcodeMode) { _popup.IsOpen = false; return; }
            try { _results = App.Db.SearchMedicines(q, 15); }
            catch (Exception ex) { Ui.Err(ex); return; }
            _lastQuery = q;
            ShowResults();
        }

        private void ShowResults()
        {
            _list.Items.Clear();
            if (_results.Count == 0)
            {
                var none = new ListBoxItem
                {
                    Content = Ui.T("Koi dawai nahi mili — naam dobara check karen", 15, false, Ui.Muted),
                    IsEnabled = false
                };
                _list.Items.Add(none);
            }
            else
            {
                foreach (var med in _results)
                {
                    var item = new ListBoxItem { Content = ResultRow(med), Tag = med, Padding = new Thickness(10, 8, 10, 8) };
                    _list.Items.Add(item);
                }
                _list.SelectedIndex = 0;
            }
            _popup.Width = Math.Max(420, ActualWidth);
            _popup.IsOpen = true;
        }

        private Grid ResultRow(Medicine med)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            string generic = Ui.CleanDisplay(med.Generic);
            string sub = (generic.Length > 0 ? generic + "  ·  " : "") +
                (string.IsNullOrEmpty(med.Pack) ? "" : med.Pack + "  ·  ") +
                "Stock: " + (med.HasBatch ? med.StockUnits.ToString() : "Nahi (record nahi)");
            // Expiry bhi suggestion mein — expire/qareeb wali dawai
            // bill mein daalne se pehle hi nazar aa jaye.
            bool expiryWarn = false;
            if (med.NearestExpiry.HasValue)
            {
                int days = (med.NearestExpiry.Value.Date - DateTime.Today).Days;
                if (days < 0) { sub += "  ·  EXPIRE ho gayi (" + med.NearestExpiry.Value.ToString("MMM yyyy") + ")"; expiryWarn = true; }
                else if (days <= 90) { sub += "  ·  Expiry qareeb: " + med.NearestExpiry.Value.ToString("dd MMM yyyy"); expiryWarn = true; }
                else sub += "  ·  Expiry: " + med.NearestExpiry.Value.ToString("MMM yyyy");
            }
            var nameText = Ui.T(Ui.CleanDisplay(med.Name, med.Name), 16.5, true);
            nameText.TextWrapping = TextWrapping.Wrap;
            nameText.ToolTip = med.Name;
            var subText = Ui.T(sub, 13, expiryWarn, expiryWarn ? Ui.AmberInk : Ui.Muted);
            subText.TextWrapping = TextWrapping.Wrap;
            var left = Ui.Col(nameText, subText);
            left.Margin = new Thickness(0, 0, 12, 0);
            g.Children.Add(left);
            string rate = RateText != null ? RateText(med) : Ui.PriceText(med.RetailRate, med.UnitsPerPack);
            var r = Ui.T(rate, 16.5, true, Ui.Ink);
            Grid.SetColumn(r, 1);
            g.Children.Add(r);
            return g;
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Down && _popup.IsOpen && _results.Count > 0)
            {
                _list.SelectedIndex = Math.Min(_list.SelectedIndex + 1, _results.Count - 1);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Up && _popup.IsOpen && _results.Count > 0)
            {
                _list.SelectedIndex = Math.Max(_list.SelectedIndex - 1, 0);
                _list.ScrollIntoView(_list.SelectedItem);
                e.Handled = true;
            }
            else if (e.Key == Key.Enter)
            {
                e.Handled = true;
                EnterPick();
            }
            else if (e.Key == Key.Escape)
            {
                if (_popup.IsOpen) _popup.IsOpen = false;
                else Clear();
                e.Handled = true;
            }
        }

        private void EnterPick()
        {
            string q = _box.Text.Trim();
            if (q.Length == 0) return;
            try
            {
                if (BarcodeMode)
                {
                    var byCode = App.Db.GetByBarcode(q);
                    if (byCode != null) { Pick(byCode); return; }
                    Notify("Barcode '" + q + "' wali dawai nahi mili.");
                    _box.SelectAll();
                    return;
                }
                // Tez type karke foran Enter: purani list na chune,
                // pehle taaza search kar le.
                if (_lastQuery != q) RunSearch();
                // Exact barcode/code typed or scanned wins instantly.
                var exact = App.Db.GetByBarcode(q);
                if (exact != null && (q.Length >= 4)) { Pick(exact); return; }
                if (_popup.IsOpen && _list.SelectedIndex >= 0 && _list.SelectedIndex < _results.Count)
                {
                    Pick(_results[_list.SelectedIndex]);
                    return;
                }
                if (_results.Count > 0) { Pick(_results[0]); return; }
                Notify("Koi dawai nahi mili — naam dobara check karen.");
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        private void Pick(Medicine med)
        {
            Clear();
            var h = Picked;
            if (h != null) h(med);
            if (RefocusAfterPick) FocusSearch();
        }

        private void Notify(string msg)
        {
            var h = Message;
            if (h != null) h(msg);
            else Ui.Err(msg);
        }
    }
}
