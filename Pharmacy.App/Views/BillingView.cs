using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Pharmacy.Core;

namespace Pharmacy.App.Views
{
    // The approved billing screen (pharmacy-design-v1) wired to Pharmacy.Core.
    public class BillingView : UserControl, IView
    {
        private readonly MainWindow _main;
        private readonly List<LineVm> _lines = new List<LineVm>();
        private int _selected = -1;
        private BillType _type = BillType.WalkIn;
        private long _draftId;
        // Bill modify mode (FAISAL: har bill modify ho sake):
        // Previous Bills se Modify dabane par wahi bill yahan
        // khulta hai, Save/Print par naya bill nahi banta — wahi
        // bill number update hota hai, stock/khata adjust.
        private long _editBillId;
        private long _editBillNo;
        private readonly Dictionary<long, int> _editOldOut = new Dictionary<long, int>();
        private bool _useAmount;          // bill discount as Rs amount instead of %
        private bool _paidTouched;
        private string _lastPartyName = "";
        private bool _suppressRecalc;
        private bool _busy; // double-click / F12 dabaye rakhne se double bill na bane

        // Responsive tiers (FAISAL laptop 125% scaling): effective width
        // ~1093 logical, nav 196 ke baad billing ko ~897 milta hai. Purana
        // fixed budget (summary 372 + row fixed 468) is par naam wala
        // column 0 kar deta tha — MEDICINE/AMOUNT ghayab. Ab width ke
        // hisaab se 3 tiers: 0 wide (100%), 1 medium (125%), 2 narrow
        // (window MinWidth). Har tier mein naam ko pakki jagah milti hai.
        private int _tier = -1;
        private Grid _root;
        private ColumnDefinition _summaryCol;
        private DockPanel _left;
        private Grid _colHead;
        private Button _draftBtn, _printBtn, _saveBtn;

        private SearchPicker _search;
        private CheckBox _barcodeMode;
        private WrapPanel _chips;
        private StackPanel _rowsPanel;
        private TextBlock _billTitle, _itemsChip, _status;
        private Button _walkBtn, _wholeBtn;
        private TextBox _customer;
        private StackPanel _partyPanel;
        private ComboBox _partyCombo;
        private TextBlock _partyHint;
        private TextBlock _partyBalance;
        private TextBlock _subtotal, _itemDisc, _salesTax, _discValue, _gstValue, _total, _changeLabel, _changeValue;
        private TextBox _discInput, _cash, _paid;
        private Button _discPctBtn, _discRsBtn;
        private Border _changeBox;
        private StackPanel _paidPanel;
        private StackPanel _custField;
        private StackPanel _cashField;
        private TextBlock _dueLabel;
        private Border _summaryCard;
        private double _totalBaseFont = 44;

        private class LineVm
        {
            public BillLine Line;
            public Medicine Med;          // may be null for draft/last-bill lines until looked up
            public Border Row;
            public Border Accent;
            public TextBox PackQtyBox, LooseQtyBox, RateBox, DiscBox, Disc2Box, FreeBox, FreeLooseBox, GstBox;
            public TextBlock AmountLabel, IndexLabel;
        }

        public BillingView(MainWindow main)
        {
            _main = main;
            Build();
            RebuildRows();
            Refresh();
            Recalc();
        }

        // ---------------- Layout ----------------
        private void Build()
        {
            var root = new Grid { Margin = new Thickness(16, 12, 16, 10) };
            _root = root;
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            _summaryCol = new ColumnDefinition { Width = new GridLength(372) };
            root.ColumnDefinitions.Add(_summaryCol);

            // ----- Left: search + chips + bill -----
            var left = new DockPanel { Margin = new Thickness(0, 0, 14, 0) };
            _left = left;

            _search = new SearchPicker("Dawai ka naam likhen ya barcode scan karen…");
            _search.RateText = delegate(Medicine m)
            {
                // Pack price + 1 item price dono (FAISAL).
                return Ui.PriceText(_type == BillType.Wholesale
                    ? Tp.TpPackRate(m) : m.RetailRate, m.UnitsPerPack);
            };
            _search.Picked += AddMedicine;
            _search.Message += delegate(string msg) { SetStatus(msg, true); };
            DockPanel.SetDock(_search, Dock.Top);
            left.Children.Add(_search);

            _barcodeMode = new CheckBox
            {
                Content = "Barcode Mode (scanner)",
                Margin = new Thickness(6, 0, 0, 0),
                FontSize = 13.5,
                VerticalAlignment = VerticalAlignment.Center
            };
            _barcodeMode.Checked += delegate
            {
                _search.BarcodeMode = true;
                SetStatus("Barcode Mode ON — barcode scan karen, dawai khud shamil ho jayegi.", false);
                _search.FocusSearch();
            };
            _barcodeMode.Unchecked += delegate
            {
                _search.BarcodeMode = false;
                SetStatus("", false);
                _search.FocusSearch();
            };
            _chips = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var chipsRow = new Grid { Margin = new Thickness(0, 8, 0, 2) };
            chipsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            chipsRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            chipsRow.Children.Add(_chips);
            Grid.SetColumn(_barcodeMode, 1);
            chipsRow.Children.Add(_barcodeMode);
            DockPanel.SetDock(chipsRow, Dock.Top);
            left.Children.Add(chipsRow);

            // Status ke liye hamesha ek patli si jagah reserved hai: message
            // aye ya jaye, bill card upar-neeche nahi hota (layout shift nahi).
            _status = Ui.T("", 12.5, true, Ui.Ink);
            _status.Height = 20;
            _status.Margin = new Thickness(4, 0, 0, 4);
            _status.TextTrimming = TextTrimming.CharacterEllipsis;
            DockPanel.SetDock(_status, Dock.Top);
            left.Children.Add(_status);

            // Bill card
            var billPanel = new DockPanel();
            _billTitle = Ui.T("Naya Bill", 18, true);
            _itemsChip = Ui.T("0 items", 13.5, true, Ui.Teal800);
            var itemsChipBorder = new Border
            {
                Background = Ui.Mint100,
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(12, 3, 12, 4),
                Margin = new Thickness(12, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = _itemsChip
            };
            var headGrid = new Grid { Margin = new Thickness(12, 8, 12, 0) };
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            headGrid.Children.Add(_billTitle);
            Grid.SetColumn(itemsChipBorder, 1);
            headGrid.Children.Add(itemsChipBorder);
            DockPanel.SetDock(headGrid, Dock.Top);
            billPanel.Children.Add(headGrid);

            _colHead = new Grid { Background=Ui.B("#23597F") };
            DockPanel.SetDock(_colHead, Dock.Top);
            billPanel.Children.Add(_colHead);
            BuildColHead();

            _rowsPanel = new StackPanel { Margin = new Thickness(8, 0, 8, 8) };
            var scroll = new ScrollViewer
            {
                Content = _rowsPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            billPanel.Children.Add(scroll);

            var billCard = Ui.Card(billPanel, 0);
            billCard.Background = Ui.Mint50; // safed row-cards soft par alag lagen
            left.Children.Add(billCard);
            root.Children.Add(left);

            // ----- Right: summary -----
            var summary = BuildSummary();
            Grid.SetColumn(summary, 1);
            root.Children.Add(summary);

            Content = root;
            // Aakhri khaane (Cash/Paid) par Enter = Print button par
            // focus — dead-end nahi, aur print phir bhi jaan-boojh
            // kar Enter/F12 se hota hai (FAISAL: print F12).
            Ui.AttachArrowNav(root, delegate { if (_printBtn != null) _printBtn.Focus(); });
            PreviewKeyDown += OnKey;
            SizeChanged += delegate { ApplyTier(); };
        }

        // Width tiers. Side tabs upar janay ke baad billing ko poori
        // chaudai milti hai: 100% (1366) W~1350 tier0, 125% scaling
        // W~1093 tier1, window MinWidth (1024) W~1008 tier2.
        private int TierForWidth(double w)
        {
            if (w >= 1200) return 0;
            if (w >= 1040) return 1;
            return 2;
        }

        private void ApplyTier()
        {
            if (ActualWidth <= 0) return;
            int tier = TierForWidth(ActualWidth);
            if (tier == _tier) return;
            _tier = tier;

            // Summary patla ho to bill card ko jagah milti hai (125% par
            // 372 wala summary hi naam kha raha tha).
            _summaryCol.Width = new GridLength(tier == 0 ? 372 : tier == 1 ? 312 : 296);
            _root.Margin = tier == 0 ? new Thickness(16, 12, 16, 10)
                : tier == 1 ? new Thickness(10, 10, 10, 8)
                : new Thickness(8, 8, 8, 8);
            _left.Margin = new Thickness(0, 0, tier == 0 ? 14 : tier == 1 ? 10 : 8, 0);
            _rowsPanel.Margin = tier == 2
                ? new Thickness(6, 0, 6, 6) : new Thickness(8, 0, 8, 8);
            _barcodeMode.Content = tier == 0 ? "Barcode Mode (scanner)" : "Barcode Mode";

            // Summary ke andar ke controls bhi tier ke hisaab se slim,
            // warna Discount row / action buttons clip hote hain.
            if (_discInput != null)
            {
                _discInput.Width = tier == 0 ? 70 : tier == 1 ? 46 : 44;
                _discPctBtn.MinWidth = tier == 0 ? 42 : tier == 1 ? 34 : 32;
                _discPctBtn.Margin = new Thickness(tier == 0 ? 8 : tier == 1 ? 5 : 4, 0, 0, 0);
                _discRsBtn.MinWidth = tier == 0 ? 46 : tier == 1 ? 38 : 36;
                _discRsBtn.Margin = new Thickness(tier == 0 ? 6 : 4, 0, 0, 0);
                _discValue.Margin = new Thickness(tier == 0 ? 10 : tier == 1 ? 6 : 4, 0, 0, 0);
            }
            if (_summaryCard != null)
            {
                // Height compact (125%): summary ke neeche wale buttons
                // screen se bahar na katen.
                _summaryCard.Padding = new Thickness(tier == 0 ? 16 : 12);
                _walkBtn.MinHeight = _wholeBtn.MinHeight = tier == 0 ? 42 : 38;
                _customer.MinHeight = tier == 0 ? 40 : 36;
                _partyCombo.MinHeight = tier == 0 ? 42 : 38;
                _cash.MinHeight = tier == 0 ? 46 : 40;
                _paid.MinHeight = tier == 0 ? 44 : 40;
                _totalBaseFont = tier == 0 ? 44 : 38;
                if (_total != null) Recalc();
            }
            if (_draftBtn != null)
            {
                _draftBtn.MinHeight = _printBtn.MinHeight = _saveBtn.MinHeight =
                    tier == 0 ? 52 : 46;
                // Button text kabhi kata na ho (FAISAL): tang tier par
                // label chhota, font/padding bhi hisaab se.
                _draftBtn.FontSize = tier == 0 ? 15 : 13.5;
                _draftBtn.Padding = new Thickness(4, 8, 4, 8);
                _printBtn.Content = tier == 0 ? "Print Bill" : "Print";
                _printBtn.FontSize = tier == 0 ? 16 : tier == 1 ? 15 : 14.5;
                _printBtn.Padding = new Thickness(4, 8, 4, 8);
                _saveBtn.FontSize = tier == 0 ? 14.5 : 13.5;
                _saveBtn.Content = "Save";
                _saveBtn.Padding = new Thickness(tier == 0 ? 6 : 4, 8, tier == 0 ? 6 : 4, 8);
            }

            BuildColHead();
            RebuildRows();
        }

        private void BuildColHead()
        {
            // Row-cards ke andar wale columns se aligned (rowsPanel margin +
            // border 1 + row grid margin).
            double side = _tier == 2 ? 13 : 17;
            _colHead.Children.Clear();
            _colHead.ColumnDefinitions.Clear();
            foreach (var cd in RowColumns()) _colHead.ColumnDefinitions.Add(cd);
            _colHead.Margin = new Thickness(side, 2, side, 4);
            AddHead(_colHead, 0, "#", true);
            AddHead(_colHead, 1, "MEDICINE", false);
            AddHead(_colHead, 2, "Dabba", true);
            AddHead(_colHead, 3, "Loose", true);
            AddHead(_colHead, 4, "RATE", false);
            AddHead(_colHead, 5, "DISC % + %", true);
            AddHead(_colHead, 6, "Free\nLoose   Dabba", true);
            AddHead(_colHead, 7, "GST %", true);
            AddHead(_colHead, 8, "AMOUNT", false);
        }

        // Column budget har tier par (top tabs ke baad poori chaudai;
        // grid width = bill card - margins):
        //  tier0 (100%):  card~932 grid~898 fixed470 naam~428
        //  tier1 (125%):  card~751 grid~717 fixed426 naam~291
        //  tier2 (MinW):  card~704 grid~662 fixed390 naam~272
        // QTY-P (pack), QTY-L (loose) aur FREE (bonus pack) SeaSoft ki
        // tarah sath sath hain (FAISAL); naam phir bhi sab se chaura
        // column hai, MinWidth ke sath kabhi ghayab nahi hoga. Pack ki
        // tafseel chip naam ke neeche usi ke sath ati hai.
        private ColumnDefinition[] RowColumns()
        {
            double[] fixedW = _tier == 0
                ? new double[] { 28, 56, 56, 84, 90, 108, 52, 96, 26 }
                : _tier == 1
                ? new double[] { 24, 50, 50, 76, 82, 94, 48, 88, 24 }
                : new double[] { 22, 46, 46, 68, 76, 86, 44, 80, 22 };
            return new[]
            {
                new ColumnDefinition { Width = new GridLength(fixedW[0]) },  // #
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = 140   // naam kabhi ghayab nahi hoga
                },                                                           // MEDICINE
                new ColumnDefinition { Width = new GridLength(fixedW[1]) }, // QTY-P
                new ColumnDefinition { Width = new GridLength(fixedW[2]) }, // QTY-L
                new ColumnDefinition { Width = new GridLength(fixedW[3]) }, // RATE
                new ColumnDefinition { Width = new GridLength(fixedW[4]) }, // DISC %
                new ColumnDefinition { Width = new GridLength(fixedW[5]) }, // FREE
                new ColumnDefinition { Width = new GridLength(fixedW[6]) }, // GST %
                new ColumnDefinition { Width = new GridLength(fixedW[7]) }, // AMOUNT
                new ColumnDefinition { Width = new GridLength(fixedW[8]) }  // x
            };
        }

        private Grid RowGrid()
        {
            var g = new Grid();
            foreach (var cd in RowColumns()) g.ColumnDefinitions.Add(cd);
            return g;
        }

        private static void AddHead(Grid g, int col, string text, bool center)
        {
            var t = Ui.T(text, 12, true, Ui.White,true);
            t.Margin=new Thickness(1,5,1,5);
            t.TextAlignment=TextAlignment.Center;
            if (center) t.HorizontalAlignment = HorizontalAlignment.Center;
            if (col == 4 || col == 8) t.HorizontalAlignment = HorizontalAlignment.Right;
            Grid.SetColumn(t, col);
            g.Children.Add(t);
        }

        private Border BuildSummary()
        {
            var panel = new StackPanel();

            // Walk-in / Wholesale toggle
            var toggle = new Grid();
            toggle.ColumnDefinitions.Add(new ColumnDefinition());
            toggle.ColumnDefinitions.Add(new ColumnDefinition());
            _walkBtn = Ui.Btn("Walk-in", "PrimaryBtn");
            _walkBtn.MinHeight = 42; _walkBtn.Margin = new Thickness(0, 0, 3, 0);
            _wholeBtn = Ui.Btn("Wholesale", "GhostBtn");
            _wholeBtn.MinHeight = 42; _wholeBtn.Margin = new Thickness(3, 0, 0, 0);
            Grid.SetColumn(_wholeBtn, 1);
            toggle.Children.Add(_walkBtn);
            toggle.Children.Add(_wholeBtn);
            panel.Children.Add(new Border
            {
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(5),
                Child = toggle
            });
            _walkBtn.Click += delegate { SetType(BillType.WalkIn); };
            _wholeBtn.Click += delegate { SetType(BillType.Wholesale); };

            _customer = Ui.Input("", 15.5);
            _customer.MinHeight = 40;
            _custField = Ui.Field("Customer ka naam (optional)", _customer);
            _custField.Margin = new Thickness(0, 10, 0, 0);
            panel.Children.Add(_custField);

            // Party picker (wholesale)
            _partyPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 10, 0, 0) };
            _partyCombo = new ComboBox
            {
                MinHeight = 42, FontSize = 15.5, DisplayMemberPath = "Name",
                IsEditable = true, IsTextSearchEnabled = true
            };
            var newParty = Ui.Btn("+ Nayi Party", "GhostBtn");
            newParty.Margin = new Thickness(0, 6, 0, 0); newParty.MinHeight = 36; newParty.Padding = new Thickness(12, 4, 12, 4);
            newParty.HorizontalAlignment = HorizontalAlignment.Left;
            newParty.Click += delegate { QuickAddParty(); };
            _partyBalance = Ui.T("", 15, true, Ui.AmberInk, true);
            _partyBalance.Margin = new Thickness(2, 6, 0, 0);
            _partyBalance.TextWrapping = TextWrapping.Wrap;
            // List har dafa khulne par taza load ho — Parties tab se
            // nayi party banayi ho to yahan foran aye (supplier wali
            // tarah khaali list chipki na rahe).
            TextSearch.SetTextPath(_partyCombo, "Name");
            _partyCombo.DropDownOpened += delegate
            {
                LoadParties(SelectedPartyId());
            };
            // Naam type karke chhor diya ho aur wahi party mojood ho
            // to khud select ho jaye, balance bhi aa jaye.
            _partyCombo.LostFocus += delegate { ResolvePartyText(); };
            var partyField = Ui.Field("Party (dukaan / khata)", _partyCombo);
            partyField.Margin = new Thickness(0, 0, 0, 0);
            _partyPanel.Children.Add(partyField);
            // Koi party hi na ho to khaali safed dabbe ke bajaye
            // saaf hint aye ke pehle banani hai.
            _partyHint = Ui.T(
                "Abhi koi party nahi bani — neeche + Nayi Party dabaa kar banayen, phir naam yahan list mein ayega.",
                13, true, Ui.AmberInk, true);
            _partyHint.Margin = new Thickness(2, 4, 0, 0);
            _partyHint.Visibility = Visibility.Collapsed;
            _partyPanel.Children.Add(_partyHint);
            _partyPanel.Children.Add(newParty);
            _partyPanel.Children.Add(_partyBalance);
            panel.Children.Add(_partyPanel);
            _partyCombo.SelectionChanged += delegate { OnPartyChanged(); };

            // Totals
            var totals = new StackPanel { Margin = new Thickness(0, 10, 0, 0) };
            _subtotal = Ui.T("Rs 0", 16, true);
            totals.Children.Add(SumRow("Subtotal", _subtotal));
            _itemDisc = Ui.T("−Rs 0", 16, true, Ui.B("#146B50"));
            totals.Children.Add(SumRow("Item Discount", _itemDisc));
            _salesTax = Ui.T("Rs 0", 16, true);
            totals.Children.Add(SumRow("Sales Tax (S.Tax)", _salesTax));

            // Bill discount % / Rs toggle
            _discInput = Ui.Input("", 17);
            _discInput.Width = 70;
            _discInput.MinHeight = 36;
            _discInput.TextAlignment = TextAlignment.Center;
            _discInput.FontWeight = FontWeights.Bold;
            _discPctBtn = Ui.Btn("%", "PrimaryBtn");
            _discPctBtn.MinWidth = 42; _discPctBtn.MinHeight = 36; _discPctBtn.Padding = new Thickness(6, 4, 6, 4);
            _discRsBtn = Ui.Btn("Rs", "GhostBtn");
            _discRsBtn.MinWidth = 46; _discRsBtn.MinHeight = 36; _discRsBtn.Padding = new Thickness(6, 4, 6, 4);
            _discRsBtn.Margin = new Thickness(6, 0, 0, 0);
            _discValue = Ui.T("−Rs 0", 16, true);
            _discValue.Margin = new Thickness(10, 0, 0, 0);
            var discControls = Ui.Row(_discInput, _discPctBtn, _discRsBtn, _discValue);
            _discPctBtn.Margin = new Thickness(8, 0, 0, 0);
            totals.Children.Add(SumRow("Discount", discControls));
            _discInput.TextChanged += delegate { Recalc(); };

            // GST per item hai (FAISAL): right side par total GST
            // ka khaana nahi — har dawai ki row mein apna GST %
            // khaana hai, yahan sirf kul GST rakam dikhti hai.
            _gstValue = Ui.T("Rs 0", 16, true);
            totals.Children.Add(SumRow("GST Tax (per item)", _gstValue));
            _discPctBtn.Click += delegate { SetDiscountMode(false); };
            _discRsBtn.Click += delegate { SetDiscountMode(true); };

            panel.Children.Add(totals);

            var divider = new Border
            {
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(0, 2, 0, 0),
                Margin = new Thickness(0, 10, 0, 2)
            };
            panel.Children.Add(divider);
            panel.Children.Add(Ui.T("TOTAL", 13, true, Ui.Muted));
            _total = Ui.T("Rs 0", 44, true, Ui.Ink);
            panel.Children.Add(new Border { Background = Ui.Mint100, Padding = new Thickness(8,2,8,2), CornerRadius = new CornerRadius(8), Child = new Viewbox { Child = _total, HorizontalAlignment = HorizontalAlignment.Left, StretchDirection = StretchDirection.DownOnly } });

            // Cash + change
            _cash = Ui.Input("", 24);
            _cash.FontWeight = FontWeights.Bold;
            _cash.TextAlignment = TextAlignment.Right;
            _cash.BorderThickness = new Thickness(0);
            _cash.MinHeight = 46;
            var cashGrid = new Grid();
            cashGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            cashGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var rsLabel = Ui.T("Rs", 19, true, Ui.Teal500);
            rsLabel.Margin = new Thickness(16, 0, 0, 0);
            cashGrid.Children.Add(rsLabel);
            Grid.SetColumn(_cash, 1);
            cashGrid.Children.Add(_cash);
            var cashBox = new Border
            {
                Background = Ui.White,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(2),
                CornerRadius = new CornerRadius(14),
                Child = cashGrid
            };
            _cash.GotKeyboardFocus += delegate { cashBox.BorderBrush = Ui.Teal500; };
            _cash.LostKeyboardFocus += delegate { cashBox.BorderBrush = Ui.Line; };
            _cash.TextChanged += delegate { Recalc(); };
            _cashField = Ui.Field("Cash mila", cashBox);
            _cashField.Margin = new Thickness(0, 8, 0, 0);
            panel.Children.Add(_cashField);

            _changeLabel = Ui.T("Wapsi (Change)", 15.5, true, Ui.Ink);
            _changeValue = Ui.T("Rs 0", 26, true, Ui.Ink);
            var changeGrid = new Grid();
            changeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            changeGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            changeGrid.Children.Add(_changeLabel);
            Grid.SetColumn(_changeValue, 1);
            changeGrid.Children.Add(_changeValue);
            _changeBox = new Border
            {
                // Safed text hai: background kala, halka Mint100 par ghayab tha.
                Background = Ui.B("#D7F3E8"),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(16, 8, 16, 8),
                Margin = new Thickness(0, 8, 0, 0),
                Child = changeGrid
            };
            panel.Children.Add(_changeBox);

            // Paid (party bills)
            _paidPanel = new StackPanel { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
            _paid = Ui.Input("", 20);
            _paid.FontWeight = FontWeights.Bold;
            _paid.TextAlignment = TextAlignment.Right;
            _paid.MinHeight = 44;
            _paid.TextChanged += delegate
            {
                if (!_suppressRecalc) _paidTouched = true;
                Recalc();
            };
            _dueLabel = Ui.T("", 15, true, Ui.AmberInk, true);
            _dueLabel.Margin = new Thickness(2, 4, 0, 0);
            var paidField = Ui.Field("Paid (party ne kitna diya)", _paid);
            paidField.Margin = new Thickness(0, 0, 0, 0);
            _paidPanel.Children.Add(paidField);
            _paidPanel.Children.Add(_dueLabel);
            panel.Children.Add(_paidPanel);

            // Actions
            var draft = Ui.Btn("Draft", "OutlineBtn");
            _draftBtn = draft;
            draft.MinHeight = 52; draft.FontSize = 16.5;
            draft.Margin = new Thickness(0, 0, 4, 0);
            draft.Padding = new Thickness(8, 8, 8, 8);
            draft.Click += delegate { SaveDraft(); };
            var print = Ui.Btn("Print Bill", "PrimaryBtn");
            _printBtn = print;
            print.MinHeight = 52; print.FontSize = 18;
            print.Margin = new Thickness(4, 0, 4, 0);
            print.Padding = new Thickness(8, 8, 8, 8);
            print.Click += delegate { PrintBill(); };
            var saveOnly = Ui.Btn("Save", "GhostBtn");
            _saveBtn = saveOnly;
            saveOnly.MinHeight = 52; saveOnly.FontSize = 14.5;
            saveOnly.Margin = new Thickness(4, 0, 0, 0);
            saveOnly.Padding = new Thickness(6, 8, 6, 8);
            saveOnly.ToolTip = "Save Bill (bina print)";
            saveOnly.Click += delegate { SaveBillOnly(); };
            var actions = new Grid { Margin = new Thickness(0, 12, 0, 0) };
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.45, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1.05, GridUnitType.Star) });
            actions.Children.Add(draft);
            Grid.SetColumn(print, 1);
            actions.Children.Add(print);
            Grid.SetColumn(saveOnly, 2);
            actions.Children.Add(saveOnly);


            // 125% scaling par logical height sirf ~582 hai, top bar+tabs
            // ke baad summary ko ~506 milta hai — compact tier ke sath
            // sab fit hota hai, aur hifazat ke liye andar hidden-scrollbar
            // scroll hai taake Print/Save kabhi screen se bahar na katen.
            var scroll = new ScrollViewer
            {
                Content = panel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
            };
            var summary = new DockPanel();
            DockPanel.SetDock(actions, Dock.Bottom);
            summary.Children.Add(actions);
            summary.Children.Add(scroll);
            _summaryCard = Ui.Card(summary, 16);
            return _summaryCard;
        }

        private static Grid SumRow(string label, UIElement value)
        {
            var g = new Grid { Margin = new Thickness(0, 3, 0, 3) };
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var lab = Ui.T(label, 15.5, true, Ui.LabelInk);
            lab.TextTrimming = TextTrimming.CharacterEllipsis;
            g.Children.Add(lab);
            Grid.SetColumn(value, 1);
            g.Children.Add(value);
            return g;
        }

        // ---------------- State / refresh ----------------
        public void Refresh()
        {
            LoadParties(SelectedPartyId());
            RefreshChips();
            try
            {
                _billTitle.Text = _editBillId != 0
                    ? "Bill #" + _editBillNo + " — Modify"
                    : "Bill #" + App.Db.NextBillNo();
            }
            catch { _billTitle.Text = "Naya Bill"; }
        }

        private void RefreshChips()
        {
            _chips.Children.Clear();
            try
            {
                int expiry = App.Db.ExpirySoonCount(30);
                int low = App.Db.LowStockCount();
                decimal today = App.Db.TodaySales();
                if (expiry > 0)
                    _chips.Children.Add(ChipButton("! Expiry qareeb: " + expiry + " dawaiyan", true,
                        delegate { _main.ShowMedicinesStock("expiry"); }));
                if (low > 0)
                    _chips.Children.Add(ChipButton("! Stock kam: " + low + " items", true,
                        delegate { _main.ShowMedicinesStock("low"); }));
                _chips.Children.Add(ChipButton("Aaj ki sale: " + Ui.Rs(today), false,
                    delegate { if (App.IsAdmin) _main.ShowView("Reports"); }));
            }
            catch (Exception ex) { SetStatus(Ui.FriendlyMessage(ex), true); }
        }

        private Button ChipButton(string text, bool amber, Action onClick)
        {
            var b = Ui.Btn(text, "ChipBtn");
            b.Foreground = amber ? Ui.B("#8A5A08") : Ui.Teal800;
            b.Background = amber ? Ui.AmberBg : Ui.Mint100;
            b.BorderBrush = amber ? Ui.AmberLine : Ui.MintBorder;
            b.Margin = new Thickness(0, 0, 8, 6);
            b.Click += delegate { onClick(); };
            return b;
        }

        private void SetStatus(string msg, bool error)
        {
            _status.Text = msg ?? "";
            _status.Foreground = error ? Ui.Red : Ui.Ink;
            _status.ToolTip = string.IsNullOrEmpty(msg) ? null : msg;
        }

        public void FocusSearch() { _search.FocusSearch(); }

        // ---------------- Type / party ----------------
        private void SetType(BillType type)
        {
            if (_type == type) { UpdateTypeUi(); return; }
            _type = type;
            bool wholesale = type == BillType.Wholesale;
            // Mode badalne par QTY-P/QTY-L waisi hi rehti hain; sirf pack
            // rate mode ke hisaab se badalta hai (trade / retail).
            foreach (var vm in _lines)
            {
                var med = vm.Med ?? Lookup(vm.Line.MedicineId);
                vm.Med = med;
                if (med != null)
                {
                    vm.Line.UnitsPerPack = Math.Max(1, med.UnitsPerPack);
                    decimal rate = wholesale ? med.WholesaleRate : med.RetailRate;
                    if (rate <= 0) rate = wholesale ? med.RetailRate : med.WholesaleRate;
                    // Sirf default rate mode ke sath badle — haath se
                    // likha hua rate (ya modify bill ka purana rate)
                    // mode badalne par ghayab na ho.
                    decimal oldDefault = wholesale ? med.RetailRate : med.WholesaleRate;
                    if (oldDefault <= 0) oldDefault = wholesale ? med.WholesaleRate : med.RetailRate;
                    if (vm.Line.Rate == oldDefault || vm.Line.Rate <= 0)
                        vm.Line.Rate = rate;
                }
            }
            RebuildRows();
            UpdateTypeUi();
            Recalc();
            SetStatus(wholesale
                ? "Wholesale mode — QTY-P pack, QTY-L loose, rate wholesale (pack rate)."
                : "Walk-in mode — QTY-L loose, QTY-P pack, rate retail (pack rate).", false);
            _search.FocusSearch();
        }

        private void UpdateTypeUi()
        {
            bool wholesale = _type == BillType.Wholesale;
            _walkBtn.SetResourceReference(StyleProperty, wholesale ? "GhostBtn" : "PrimaryBtn");
            _wholeBtn.SetResourceReference(StyleProperty, wholesale ? "PrimaryBtn" : "GhostBtn");
            _partyPanel.Visibility = wholesale ? Visibility.Visible : Visibility.Collapsed;
            _paidPanel.Visibility = wholesale ? Visibility.Visible : Visibility.Collapsed;
            _custField.Visibility = wholesale ? Visibility.Collapsed : Visibility.Visible;
            _cashField.Visibility = wholesale ? Visibility.Collapsed : Visibility.Visible;
            _changeBox.Visibility = wholesale ? Visibility.Collapsed : Visibility.Visible;
            if (!wholesale) _partyBalance.Text = "";
        }

        private Medicine Lookup(long id)
        {
            try { return App.Db.GetMedicine(id); } catch { return null; }
        }

        private void LoadParties(long? keepId)
        {
            try
            {
                var vms = new List<PartyVm>();
                foreach (var p in App.Db.ListParties()) vms.Add(new PartyVm(p));
                if (_partyHint != null)
                    _partyHint.Visibility = vms.Count == 0
                        ? Visibility.Visible : Visibility.Collapsed;
                // List wahi hai to ItemsSource dobara na lagayen —
                // warna dropdown khulte hi type kiya naam/selection
                // ur jata hai. Sirf tab badlen jab party badli hon.
                var current = _partyCombo.ItemsSource as List<PartyVm>;
                bool same = current != null && current.Count == vms.Count;
                if (same)
                    for (int i = 0; i < vms.Count; i++)
                        if (current[i].P.Id != vms[i].P.Id ||
                            current[i].P.Name != vms[i].P.Name) { same = false; break; }
                if (!same) _partyCombo.ItemsSource = vms;
                if (keepId.HasValue)
                    foreach (var vm in vms)
                        if (vm.P.Id == keepId.Value) { _partyCombo.SelectedItem = vm; break; }
            }
            catch (Exception ex) { SetStatus(Ui.FriendlyMessage(ex), true); }
        }

        // Type kiya naam kisi mojood party se bilkul mile to wahi
        // select kar den (list se click karna lazmi na ho).
        private void ResolvePartyText()
        {
            if (_partyCombo.SelectedItem != null) return;
            string text = (_partyCombo.Text ?? "").Trim();
            if (text.Length == 0) return;
            var items = _partyCombo.ItemsSource as List<PartyVm>;
            if (items == null) return;
            foreach (var vm in items)
                if (string.Equals(vm.P.Name.Trim(), text,
                        StringComparison.OrdinalIgnoreCase))
                { _partyCombo.SelectedItem = vm; return; }
        }

        private Party SelectedParty()
        {
            var vm = _partyCombo.SelectedItem as PartyVm;
            if (vm != null) return vm.P;
            // Selection na ho lekin type kiya naam mojood party ka
            // ho to wahi party hai.
            string text = (_partyCombo.Text ?? "").Trim();
            var items = _partyCombo.ItemsSource as List<PartyVm>;
            if (text.Length > 0 && items != null)
                foreach (var item in items)
                    if (string.Equals(item.P.Name.Trim(), text,
                            StringComparison.OrdinalIgnoreCase))
                        return item.P;
            return null;
        }

        private long? SelectedPartyId()
        {
            var p = SelectedParty();
            return p != null ? (long?)p.Id : null;
        }

        private void OnPartyChanged()
        {
            var party = SelectedParty();
            if (party == null) { _partyBalance.Text = ""; return; }
            try
            {
                decimal bal = App.Db.PartyBalance(party.Id);
                _partyBalance.Text = "  Balance: " + Ui.Rs(bal);
                // Customer naam sirf tab badle jab khaali ho ya
                // pichli party ka naam ho — F5 refresh / draft load
                // par likha hua naam ghayab na ho.
                if (string.IsNullOrWhiteSpace(_customer.Text) ||
                    _customer.Text.Trim() == _lastPartyName)
                    _customer.Text = party.Name;
                _lastPartyName = party.Name;
            }
            catch (Exception ex) { SetStatus(Ui.FriendlyMessage(ex), true); }
            Recalc();
        }

        private void QuickAddParty()
        {
            var values = Dialogs.Ask("Nayi Party", "Party Banayen",
                new DialogField("Party / dukaan ka naam *"),
                new DialogField("Phone"),
                new DialogField("Opening balance (Rs)", "0"));
            if (values == null) return;
            try
            {
                long id = App.Db.SaveParty(0, values[0], values[1], Ui.ParseDec(values[2]));
                LoadParties(id);
                SetStatus("Party ban gayi: " + values[0], false);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // ---------------- Lines ----------------
        private void AddMedicine(Medicine med)
        {
            bool wholesale = _type == BillType.Wholesale;
            foreach (var vm in _lines)
            {
                if (vm.Line.MedicineId == med.Id)
                {
                    if (wholesale) vm.Line.PackQty += 1; else vm.Line.LooseQty += 1;
                    _selected = _lines.IndexOf(vm);
                    RebuildRows();
                    Recalc();
                    AfterAdd(med, vm);
                    return;
                }
            }
            decimal rate = wholesale ? med.WholesaleRate : med.RetailRate;
            if (rate <= 0) rate = wholesale ? med.RetailRate : med.WholesaleRate;
            var line = new BillLine
            {
                MedicineId = med.Id,
                Name = med.Name,
                Pack = med.Pack,
                PackQty = wholesale ? 1 : 0,
                LooseQty = wholesale ? 0 : 1,
                UnitsPerPack = Math.Max(1, med.UnitsPerPack),
                Rate = rate,
                // Medicine par set default Discount/GST khud aa
                // jaye (FAISAL 23:19), line par badal sakte hain.
                DiscountPct = med.DiscountPct,
                DiscountPct2 = med.DiscountPct2,
                GstPct = med.GstPct,
                SalesTaxPerUnit = med.SalesTaxPerUnit,
                CostPerUnit = Calculator.PerUnitRate(med.CostRate, Math.Max(1, med.UnitsPerPack))
            };
            var newVm = new LineVm { Line = line, Med = med };
            _lines.Add(newVm);
            _selected = _lines.Count - 1;
            RebuildRows();
            Recalc();
            AfterAdd(med, newVm);
        }

        private void AfterAdd(Medicine med, LineVm vm)
        {
            string msg = med.Name + " bill me shamil ho gayi.";
            bool warn = false;
            if (vm.Line.UnitsOut > med.StockUnits)
            {
                // Seed medicines ka stock record hi nahi hota (0 units, koi
                // batch/expiry nahi) — un par laal warning bekaar alarm hai.
                // Asal stock ho aur kam pare to hi warning dikhao.
                if (med.HasBatch)
                {
                    msg += "  ! Stock sirf " + med.StockUnits + " units hai!";
                    warn = true;
                }
                else
                {
                    msg += "  (stock record nahi hai)";
                }
            }
            var party = SelectedParty();
            if (party != null && _type == BillType.Wholesale)
            {
                try
                {
                    var history = App.Db.RateHistory(party.Id, med.Id, 1);
                    if (history.Count > 0)
                        msg += "  Last rate is party ko: " + Ui.Rs(history[0].Rate) +
                               " (" + history[0].Date.ToString("dd MMM") + ") — F9 dabayen.";
                }
                catch { }
            }
            SetStatus(msg, warn);

            // FAISAL ka Enter flow: dawai add hotay hi focus seedha qty par
            // (wholesale mein QTY-P, walk-in mein QTY-L — value selected,
            // type karke badal saken), phir Enter aage: QTY-P -> QTY-L ->
            // RATE -> DISC -> search (F3 jesa). Barcode Mode mein focus search par
            // hi rehta hai taake scanner se lagataar scan hota rahe —
            // warna agla barcode qty mein likha jayega.
            // Dispatcher par queue is liye ke SearchPicker.Pick handler ke
            // baad FocusSearch() chalata hai; ye us ke baad chal kar jeetega.
            if (_barcodeMode.IsChecked != true)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_lines.Contains(vm))
                        FocusLineBox(vm, _type == BillType.Wholesale
                            ? vm.PackQtyBox : vm.LooseQtyBox);
                }), DispatcherPriority.Input);
            }
        }

        // Row ke field par focus + poori value selected (type = replace).
        private void FocusLineBox(LineVm vm, TextBox box)
        {
            if (box == null) return;
            SelectLine(vm);
            if (vm.Row != null) vm.Row.BringIntoView();
            box.Focus();
            box.SelectAll();
        }

        private void RebuildRows()
        {
            _rowsPanel.Children.Clear();
            if (_lines.Count == 0)
            {
                var empty = Ui.Col(
                    Ui.T("Naya bill tayyar hai", 21, true),
                    Ui.T("Dawai ka naam likhen ya barcode scan karen — F3 dabayen", 15, false, Ui.Muted, true));
                ((TextBlock)empty.Children[0]).HorizontalAlignment = HorizontalAlignment.Center;
                ((TextBlock)empty.Children[1]).HorizontalAlignment = HorizontalAlignment.Center;
                empty.Margin = new Thickness(24, 30, 24, 30);
                _rowsPanel.Children.Add(empty);
                _itemsChip.Text = "0 items";
                return;
            }
            for (int i = 0; i < _lines.Count; i++)
                _rowsPanel.Children.Add(BuildRow(_lines[i], i));
            _itemsChip.Text = _lines.Count + (_lines.Count == 1 ? " item" : " items");
            HighlightSelection();
        }

        private Border BuildRow(LineVm vm, int index)
        {
            var line = vm.Line;
            // Compact single-line row-card: 38 grid + 2 border + 4 spacing
            // = 44px pitch, pehle wali 43 ke qareeb hi — compactness barqarar,
            // lekin har dawai apna alag card (FAISAL). Naam kabhi wrap nahi
            // hota — lamba naam ellipsis se kat-ta hai.
            var g = RowGrid();
            g.MinHeight = 44;
            double gridSide = _tier == 2 ? 6 : 8;
            g.Margin = new Thickness(gridSide, 0, gridSide, 0);

            vm.IndexLabel = Ui.T((index + 1).ToString(), 13.5, true, Ui.Muted);
            vm.IndexLabel.HorizontalAlignment = HorizontalAlignment.Center;
            g.Children.Add(vm.IndexLabel);

            string generic = vm.Med != null ? (vm.Med.Generic ?? "") : "";
            string expiryNote = "";
            if (vm.Med != null && vm.Med.NearestExpiry.HasValue)
            {
                int days = (vm.Med.NearestExpiry.Value.Date - DateTime.Today).Days;
                if (days < 90) expiryNote = days < 0 ? "EXPIRED stock!" : "Expiry " + days + " din";
            }
            var nameText = Ui.T(line.Name, _tier == 2 ? 15 : 15.5, true);
            nameText.TextWrapping = TextWrapping.Wrap;
            nameText.ToolTip = line.Name;
            var medCol = Ui.Col(nameText);
            medCol.VerticalAlignment = VerticalAlignment.Center;

            // Unit/Dabba chip naam ke neeche usi ke sath (FAISAL: "name isi
            // ke upar aana chahye, jo unit text hai uske sath") — alag PACK
            // column naam ki jagah kha raha tha, 125% par naam ghayab ho
            // jata tha. Generic/expiry bhi isi line mein chip ke baad.
            string packText = line.UnitsPerPack > 1
                ? (string.IsNullOrEmpty(line.Pack) ? "" : line.Pack + " · ")
                  + "1 pack = " + line.UnitsPerPack + " loose"
                  + "  ·  " + Ui.PerItemText(line.Rate, line.UnitsPerPack)
                : (string.IsNullOrEmpty(line.Pack) ? "Unit" : line.Pack);
            var packTextBlock = Ui.T(packText, 11, true, Ui.Ink);
            packTextBlock.TextWrapping = TextWrapping.Wrap;
            packTextBlock.ToolTip = packText;
            var packChip = new Border
            {
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(6, 0, 6, 1),
                Margin = new Thickness(0, 1, 6, 0),
                HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center,
                Child = packTextBlock
            };
            var subRow = new StackPanel();
            DockPanel.SetDock(packChip, Dock.Left);
            subRow.Children.Add(packChip);
            if (!string.IsNullOrEmpty(generic) || expiryNote.Length > 0)
            {
                string sub = generic + (expiryNote.Length > 0
                    ? (generic.Length > 0 ? "  ·  " : "") + "! " + expiryNote : "");
                var subText = Ui.T(sub, 11.5, expiryNote.Length > 0,
                    expiryNote.Length > 0 ? Ui.AmberInk : Ui.Muted);
                subText.TextWrapping = TextWrapping.Wrap;
                subRow.Children.Add(subText);
            }
            medCol.Children.Add(subRow);
            medCol.Margin = new Thickness(2, 0, 8, 0);
            Grid.SetColumn(medCol, 1);
            g.Children.Add(medCol);

            // QTY-P / QTY-L: SeaSoft ki tarah do saaf boxes sath sath.
            // Dono bhar sakte hain (2 pack + 5 loose); 0 = wo hissa nahi.
            vm.PackQtyBox = SmallBox(line.PackQty.ToString(), 16, true);
            vm.PackQtyBox.Margin = new Thickness(3, 0, 3, 0);
            vm.PackQtyBox.ToolTip = "QTY-P — pack / dabba qty";
            Grid.SetColumn(vm.PackQtyBox, 2);
            g.Children.Add(vm.PackQtyBox);
            vm.LooseQtyBox = SmallBox(line.LooseQty.ToString(), 16, true);
            vm.LooseQtyBox.Margin = new Thickness(3, 0, 3, 0);
            vm.LooseQtyBox.ToolTip = "QTY-L — loose / unit qty";
            Grid.SetColumn(vm.LooseQtyBox, 3);
            g.Children.Add(vm.LooseQtyBox);

            vm.RateBox = SmallBox(Ui.DecText(line.Rate), 15, false);
            vm.RateBox.TextAlignment = TextAlignment.Right;
            vm.RateBox.ToolTip = "Pack rate — " +
                Ui.PriceText(line.Rate, line.UnitsPerPack);
            vm.RateBox.Margin = new Thickness(_tier == 2 ? 4 : 6, 0, 0, 0);
            Grid.SetColumn(vm.RateBox, 4);
            g.Children.Add(vm.RateBox);

            // Do discount fields sath sath (FAISAL: 15% aur 2%) —
            // pehla, phir doosra bachi raqam par lagta hai.
            vm.DiscBox = SmallBox(Ui.DecText(line.DiscountPct), 14.5, false);
            vm.DiscBox.TextAlignment = TextAlignment.Center;
            vm.DiscBox.ToolTip = "Discount 1 % — jese 15";
            vm.Disc2Box = SmallBox(Ui.DecText(line.DiscountPct2), 14.5, false);
            vm.Disc2Box.TextAlignment = TextAlignment.Center;
            vm.Disc2Box.ToolTip = "Discount 2 % — jese 2 (pehle discount ke baad lagta hai)";
            var discPair = new Grid { Margin = new Thickness(_tier == 2 ? 4 : 6, 0, 0, 0) };
            discPair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            discPair.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            vm.Disc2Box.Margin = new Thickness(4, 0, 0, 0);
            Grid.SetColumn(vm.DiscBox, 0); Grid.SetColumn(vm.Disc2Box, 1);
            discPair.Children.Add(vm.DiscBox); discPair.Children.Add(vm.Disc2Box);
            Grid.SetColumn(discPair, 5);
            g.Children.Add(discPair);

            // FREE: bonus pack, amount 0, stock kat-ta hai (SeaSoft).
            // Enter flow mein nahi — Tab/click se, main flow tez rehta hai.
            vm.FreeBox = SmallBox(line.FreeQty.ToString(), 15, false);
            vm.FreeBox.Margin = new Thickness(_tier == 2 ? 3 : 4, 0, 0, 0);
            vm.FreeBox.ToolTip = "FREE — bonus pack (muft), stock se katega";
            vm.FreeLooseBox = SmallBox(line.FreeLooseQty.ToString(), 15, false);
            vm.FreeLooseBox.ToolTip = "Free loose units";
            var freePair = new Grid();
            freePair.ColumnDefinitions.Add(new ColumnDefinition());
            freePair.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(vm.FreeBox, 1);
            freePair.Children.Add(vm.FreeLooseBox);
            freePair.Children.Add(vm.FreeBox);
            Grid.SetColumn(freePair, 6);
            g.Children.Add(freePair);
            vm.FreeLooseBox.TextChanged += delegate { ReadRow(vm); };
            vm.FreeLooseBox.GotKeyboardFocus += delegate { SelectLine(vm); };

            // GST per item (FAISAL): FREE ki tarah har row mein
            // apna GST % khaana — jiska likhna hai likho (jese 18),
            // jiska nahi khaali chhor do, GST nahi lagega.
            vm.GstBox = SmallBox(line.GstPct > 0 ? Ui.DecText(line.GstPct) : "", 15, false);
            vm.GstBox.Margin = new Thickness(_tier == 2 ? 3 : 4, 0, 0, 0);
            vm.GstBox.ToolTip = "GST % is item par — jese 18, khaali = GST nahi";
            Grid.SetColumn(vm.GstBox, 7);
            g.Children.Add(vm.GstBox);

            vm.AmountLabel = Ui.T(Ui.Rs(line.Amount), _tier == 2 ? 15.5 : 16, true);
            vm.AmountLabel.HorizontalAlignment = HorizontalAlignment.Right;
            vm.AmountLabel.TextWrapping = TextWrapping.Wrap;
            vm.AmountLabel.ToolTip = Ui.Rs(line.Amount);
            Grid.SetColumn(vm.AmountLabel, 8);
            g.Children.Add(vm.AmountLabel);

            var remove = Ui.Btn("×", "IconBtn");
            remove.FontSize = 18;
            remove.ToolTip = "Ye dawai bill se hatayen";
            remove.VerticalAlignment = VerticalAlignment.Center;
            remove.Click += delegate { RemoveLine(vm); };
            Grid.SetColumn(remove, 9);
            g.Children.Add(remove);

            vm.PackQtyBox.TextChanged += delegate { ReadRow(vm); };
            vm.LooseQtyBox.TextChanged += delegate { ReadRow(vm); };
            vm.RateBox.TextChanged += delegate { ReadRow(vm); };
            vm.DiscBox.TextChanged += delegate { ReadRow(vm); };
            vm.Disc2Box.TextChanged += delegate { ReadRow(vm); };
            vm.FreeBox.TextChanged += delegate { ReadRow(vm); };
            vm.GstBox.TextChanged += delegate { ReadRow(vm); };
            vm.PackQtyBox.GotKeyboardFocus += delegate { SelectLine(vm); };
            vm.LooseQtyBox.GotKeyboardFocus += delegate { SelectLine(vm); };
            vm.RateBox.GotKeyboardFocus += delegate { SelectLine(vm); };
            vm.DiscBox.GotKeyboardFocus += delegate { SelectLine(vm); };
            vm.Disc2Box.GotKeyboardFocus += delegate { SelectLine(vm); };
            vm.FreeBox.GotKeyboardFocus += delegate { SelectLine(vm); };
            vm.GstBox.GotKeyboardFocus += delegate { SelectLine(vm); };

            // Har dawai apna card: safed, halki border, gol kinare, upar/
            // neeche chhoti si spacing. Selected par halki mint + left teal
            // kinara (accent overlay, content shift nahi hota) — solid teal
            // button se alag pehchan (FAISAL).
            vm.Accent = new Border
            {
                Width = 4,
                HorizontalAlignment = HorizontalAlignment.Left,
                Background = System.Windows.Media.Brushes.Transparent,
                CornerRadius = new CornerRadius(10, 0, 0, 10)
            };
            var wrap = new Grid();
            wrap.Children.Add(g);
            wrap.Children.Add(vm.Accent);
            var border = new Border
            {
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Margin = new Thickness(0, 2, 0, 2),
                Child = wrap
            };
            border.MouseLeftButtonDown += delegate { SelectLine(vm); };
            border.MouseEnter += delegate
            {
                if (_lines.IndexOf(vm) != _selected)
                { border.Background = Ui.Mint50; border.BorderBrush = Ui.MintBorder; }
            };
            border.MouseLeave += delegate { HighlightSelection(); };
            vm.Row = border;
            return border;
        }

        private static TextBox SmallBox(string text, double size, bool bold)
        {
            var box = new TextBox
            {
                Text = text,
                FontSize = size,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                Height = 30,
                MinHeight = 30,
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                TextAlignment = TextAlignment.Center,
                Padding = new Thickness(4, 2, 4, 2)
            };
            // QTY-P/QTY-L/FREE par click karte hi focus + value
            // selected — type = replace (FAISAL).
            Ui.FocusSelectOnClick(box);
            return box;
        }

        private void ReadRow(LineVm vm)
        {
            if (_suppressRecalc) return;
            vm.Line.PackQty = Math.Max(0, Ui.ParseInt(vm.PackQtyBox.Text));
            vm.Line.LooseQty = Math.Max(0, Ui.ParseInt(vm.LooseQtyBox.Text));
            vm.Line.Rate = Math.Max(0m, Ui.ParseDec(vm.RateBox.Text));
            vm.Line.DiscountPct = Math.Max(0m, Math.Min(100m, Ui.ParseDec(vm.DiscBox.Text)));
            vm.Line.DiscountPct2 = Math.Max(0m, Math.Min(100m, Ui.ParseDec(vm.Disc2Box.Text)));
            vm.Line.FreeLooseQty = Math.Max(0, Ui.ParseInt(vm.FreeLooseBox.Text));
            vm.Line.FreeQty = Math.Max(0, Ui.ParseInt(vm.FreeBox.Text));
            vm.Line.GstPct = Math.Max(0m, Math.Min(100m, Ui.ParseDec(vm.GstBox.Text)));
            Recalc();
        }

        // +/- keys mode wali qty badalti hain (wholesale pack, walk-in loose).
        private void ChangeQty(LineVm vm, int delta)
        {
            if (_type == BillType.Wholesale)
                vm.Line.PackQty = Math.Max(vm.Line.LooseQty > 0 ? 0 : 1, vm.Line.PackQty + delta);
            else
                vm.Line.LooseQty = Math.Max(vm.Line.PackQty > 0 ? 0 : 1, vm.Line.LooseQty + delta);
            _suppressRecalc = true;
            vm.PackQtyBox.Text = vm.Line.PackQty.ToString();
            vm.LooseQtyBox.Text = vm.Line.LooseQty.ToString();
            _suppressRecalc = false;
            SelectLine(vm);
            Recalc();
        }

        private void RemoveLine(LineVm vm)
        {
            int idx = _lines.IndexOf(vm);
            _lines.Remove(vm);
            _selected = Math.Min(idx, _lines.Count - 1);
            RebuildRows();
            Recalc();
            SetStatus(vm.Line.Name + " bill se hata di.", false);
            _search.FocusSearch();
        }

        private void SelectLine(LineVm vm)
        {
            _selected = _lines.IndexOf(vm);
            HighlightSelection();
        }

        private void HighlightSelection()
        {
            for (int i = 0; i < _lines.Count; i++)
            {
                if (_lines[i].Row == null) continue;
                bool sel = i == _selected;
                _lines[i].Row.Background = sel ? Ui.RowSelected : Ui.Mint50;
                _lines[i].Row.BorderBrush = sel ? Ui.RowSelectedLine : Ui.Line;
                if (_lines[i].Accent != null)
                    _lines[i].Accent.Background = sel
                        ? (System.Windows.Media.Brush)Ui.Teal500
                        : System.Windows.Media.Brushes.Transparent;
            }
        }

        // ---------------- Totals ----------------
        private void SetDiscountMode(bool useAmount)
        {
            _useAmount = useAmount;
            _discPctBtn.SetResourceReference(StyleProperty, useAmount ? "GhostBtn" : "PrimaryBtn");
            _discRsBtn.SetResourceReference(StyleProperty, useAmount ? "PrimaryBtn" : "GhostBtn");
            Recalc();
            _discInput.Focus();
            _discInput.SelectAll();
        }

        private List<BillLine> CurrentLines()
        {
            var list = new List<BillLine>();
            foreach (var vm in _lines)
                if (vm.Line.PackQty + vm.Line.LooseQty + vm.Line.FreeLooseQty + vm.Line.FreeQty > 0) list.Add(vm.Line);
            return list;
        }

        private BillTotals Totals()
        {
            decimal disc = Ui.ParseDec(_discInput.Text);
            decimal cash = Ui.ParseDec(_cash.Text);
            return Calculator.Compute(CurrentLines(),
                _useAmount ? 0m : disc, _useAmount ? disc : 0m, _useAmount, cash);
        }

        private void Recalc()
        {
            if (_suppressRecalc) return;
            foreach (var vm in _lines)
            {
                // Qty 0 wali row halki (dim) — bill mein shamil nahi hogi,
                // Del se hat jayegi. Save par khud nikal jati hai.
                if (vm.Row != null)
                    vm.Row.Opacity = vm.Line.PackQty + vm.Line.LooseQty + vm.Line.FreeLooseQty + vm.Line.FreeQty > 0
                        ? 1.0 : 0.5;
                if (vm.AmountLabel != null)
                {
                    // Row amount GST samait — GST likha ho to rakam
                    // mein jud kar dikhe, tooltip mein tafseel.
                    vm.AmountLabel.Text = Ui.Rs(vm.Line.Amount + vm.Line.GstAmount);
                    vm.AmountLabel.ToolTip = vm.Line.GstPct > 0
                        ? Ui.Rs(vm.Line.Amount) + " + GST " + Gst.Text(vm.Line.GstPct) +
                          " " + Ui.Rs(vm.Line.GstAmount)
                        : Ui.Rs(vm.Line.Amount);
                    vm.AmountLabel.FontSize = vm.AmountLabel.Text.Length <= 10
                        ? (_tier == 2 ? 15.5 : 16) : vm.AmountLabel.Text.Length <= 12 ? 14.5 : 13;
                }
            }

            var t = Totals();
            _subtotal.Text = Ui.Rs(t.Gross);
            _itemDisc.Text = "−" + Ui.Rs(t.ItemDiscount);
            _salesTax.Text = Ui.Rs(t.SalesTax);
            _discValue.Text = "−" + Ui.Rs(t.BillDiscount);
            _gstValue.Text = Ui.Rs(t.Gst);
            _total.Text = Ui.Rs(t.Total);
            // Bara total summary se bahar na nikle — font khud chhota.
            _total.FontSize = _total.Text.Length <= 11 ? _totalBaseFont
                : _total.Text.Length <= 13 ? _totalBaseFont - 6 : _totalBaseFont - 12;

            bool cashEntered = _cash.Text.Trim().Length > 0;
            if (!cashEntered)
            {
                _changeLabel.Text = "Wapsi (Change)";
                _changeValue.Text = "Rs 0";
                _changeBox.Background = Ui.B("#D7F3E8");
                _changeLabel.Foreground = Ui.Ink;
                _changeValue.Foreground = Ui.Ink;
            }
            else if (t.Change >= 0)
            {
                _changeLabel.Text = "Wapsi (Change)";
                _changeValue.Text = Ui.Rs(t.Change);
                _changeBox.Background = Ui.B("#D7F3E8");
                _changeLabel.Foreground = Ui.Ink;
                _changeValue.Foreground = Ui.Ink;
            }
            else
            {
                _changeLabel.Text = "Baqi (cash kam hai)";
                _changeValue.Text = Ui.Rs(-t.Change);
                _changeBox.Background = Ui.DangerBg;
                _changeLabel.Foreground = Ui.B("#B42318");
                _changeValue.Foreground = Ui.B("#B42318");
            }

            _changeValue.FontSize = _changeValue.Text.Length <= 11 ? 26 : 21;

            if (_type == BillType.Wholesale)
            {
                if (!_paidTouched)
                {
                    _suppressRecalc = true;
                    _paid.Text = Ui.DecText(t.Total);
                    _suppressRecalc = false;
                }
                decimal paid = Ui.ParseDec(_paid.Text);
                decimal due = t.Total - paid;
                _dueLabel.Text = due > 0
                    ? "Baqi " + Ui.Rs(due) + " party ke khate me jayega."
                    : (due < 0 ? "Zyada paid: " + Ui.Rs(-due) + " khate me jama hoga." : "Poora paid — khata saaf.");
            }
        }

        // ---------------- Actions ----------------
        public void NewBill(bool confirm)
        {
            if (confirm && _lines.Count > 0 &&
                !Ui.Confirm("Bill me items hain. Naya bill shuru karen? (purana bill khatam ho jayega — Draft F4 se save kar sakte hain)"))
                return;
            ClearBill();
            SetStatus("Naya bill — dawai search karen.", false);
            _search.FocusSearch();
        }

        private void ClearBill()
        {
            _lines.Clear();
            _selected = -1;
            _draftId = 0;
            _editBillId = 0;
            _editBillNo = 0;
            _editOldOut.Clear();
            _paidTouched = false;
            _lastPartyName = "";
            _suppressRecalc = true;
            _customer.Text = "";
            _cash.Text = "";
            _discInput.Text = "";
            _paid.Text = "";
            _partyCombo.SelectedItem = null;
            _partyCombo.Text = "";
            _suppressRecalc = false;
            // Agla bill hamesha % discount se shuru ho — Rs mode
            // pichle bill se chipka na rahe.
            _useAmount = false;
            if (_discPctBtn != null)
            {
                _discPctBtn.SetResourceReference(StyleProperty, "PrimaryBtn");
                _discRsBtn.SetResourceReference(StyleProperty, "GhostBtn");
            }
            if (_type != BillType.WalkIn)
            {
                _type = BillType.WalkIn;
                UpdateTypeUi();
            }
            RebuildRows();
            Recalc();
            Refresh();
        }

        public void SaveDraft()
        {
            if (_busy) return;
            if (_editBillId != 0)
            {
                SetStatus("Bill modify ho raha hai — Draft nahi banega. Save/Print se modify mukammal karen, ya Naya Bill se cancel karen.", true);
                return;
            }
            var lines = CurrentLines();
            if (lines.Count == 0)
            {
                SetStatus("Bill khaali hai — pehle dawai shamil karen.", true);
                _search.FocusSearch();
                return;
            }
            if (!ValidateInputs()) return;
            _busy = true;
            try
            {
                // Discount jis mode mein hai (% ya Rs) waisa hi save
                // ho; party sirf wholesale draft ke sath jaye.
                var party = _type == BillType.Wholesale ? SelectedParty() : null;
                _draftId = App.Db.SaveDraft(_draftId, _type,
                    party != null ? party.Name : _customer.Text.Trim(),
                    party != null ? (long?)party.Id : null,
                    _useAmount ? 0m : Ui.ParseDec(_discInput.Text),
                    _useAmount ? Ui.ParseDec(_discInput.Text) : 0m,
                    _useAmount, lines);
                ClearBill();
                SetStatus("Draft save ho gaya — Drafts screen se baad me aage barha sakte hain.", false);
                _search.FocusSearch();
            }
            catch (Exception ex) { Ui.Err(ex); }
            finally { _busy = false; }
        }

        // Ghalat likhai (abc, negative, discount >100) chup chaap 0
        // ban kar save na ho — saaf message + usi khaane par focus.
        private bool ValidateInputs()
        {
            foreach (var vm in _lines)
            {
                int q;
                if (vm.PackQtyBox.Text.Trim().Length > 0 &&
                    (!int.TryParse(vm.PackQtyBox.Text.Trim(), out q) || q < 0))
                { BadInput(vm.PackQtyBox, vm.Line.Name + ": QTY-P sahi number likhen."); return false; }
                if (vm.LooseQtyBox.Text.Trim().Length > 0 &&
                    (!int.TryParse(vm.LooseQtyBox.Text.Trim(), out q) || q < 0))
                { BadInput(vm.LooseQtyBox, vm.Line.Name + ": QTY-L sahi number likhen."); return false; }
                if (vm.FreeLooseBox.Text.Trim().Length > 0 &&
                    (!int.TryParse(vm.FreeLooseBox.Text.Trim(), out q) || q < 0))
                { BadInput(vm.FreeLooseBox, vm.Line.Name + ": Free loose sahi likhen."); return false; }
                if (vm.FreeBox.Text.Trim().Length > 0 &&
                    (!int.TryParse(vm.FreeBox.Text.Trim(), out q) || q < 0))
                { BadInput(vm.FreeBox, vm.Line.Name + ": FREE sahi number likhen."); return false; }
                decimal d;
                if (vm.RateBox.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.RateBox.Text, out d) || d < 0m))
                { BadInput(vm.RateBox, vm.Line.Name + ": RATE sahi likhen."); return false; }
                if (vm.DiscBox.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.DiscBox.Text, out d) || d < 0m || d > 100m))
                { BadInput(vm.DiscBox, vm.Line.Name + ": DISC 0 se 100% ke andar likhen."); return false; }
                if (vm.Disc2Box.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.Disc2Box.Text, out d) || d < 0m || d > 100m))
                { BadInput(vm.Disc2Box, vm.Line.Name + ": doosra DISC 0 se 100% ke andar likhen."); return false; }
                if (vm.GstBox.Text.Trim().Length > 0 &&
                    (!Money.TryParse(vm.GstBox.Text, out d) || d < 0m || d > 100m))
                { BadInput(vm.GstBox, vm.Line.Name + ": GST 0 se 100% ke andar likhen."); return false; }
            }
            decimal v;
            if (_discInput.Text.Trim().Length > 0 &&
                (!Money.TryParse(_discInput.Text, out v) || v < 0m ||
                 (!_useAmount && v > 100m)))
            { BadInput(_discInput, _useAmount
                ? "Discount Rs sahi likhen." : "Discount 0 se 100% ke andar likhen."); return false; }
            if (_type == BillType.WalkIn && _cash.Text.Trim().Length > 0 &&
                (!Money.TryParse(_cash.Text, out v) || v < 0m))
            { BadInput(_cash, "Cash sahi amount likhen."); return false; }
            if (_type == BillType.Wholesale && _paid.Text.Trim().Length > 0 &&
                (!Money.TryParse(_paid.Text, out v) || v < 0m))
            { BadInput(_paid, "Paid sahi amount likhen."); return false; }
            int paidQty = 0;
            foreach (var l in CurrentLines()) paidQty += l.PackQty + l.LooseQty;
            if (CurrentLines().Count > 0 && paidQty <= 0)
            {
                SetStatus("Bill mein sirf FREE hai — paid quantity bhi likhen.", true);
                _search.FocusSearch();
                return false;
            }
            return true;
        }

        private void BadInput(TextBox box, string msg)
        {
            SetStatus(msg, true);
            if (box != null) { box.Focus(); box.SelectAll(); }
        }

        private BillRecord SaveCurrentBill()
        {
            var lines = CurrentLines();
            if (lines.Count == 0)
            {
                SetStatus("Bill khaali hai — pehle dawai shamil karen.", true);
                _search.FocusSearch();
                return null;
            }
            if (!ValidateInputs()) return null;
            var t = Totals();
            decimal cash = _type == BillType.Wholesale ? t.Total
                : (_cash.Text.Trim().Length == 0 ? t.Total : Ui.ParseDec(_cash.Text));
            // Party sirf wholesale ki hai — walk-in par purani
            // selection chipki ho to bhi khata na lage.
            var party = _type == BillType.Wholesale ? SelectedParty() : null;
            if (_type == BillType.Wholesale && party == null)
            {
                Ui.Err("Wholesale bill ke liye party list se chunen — sirf naam likhne se nayi party nahi banti. Nayi ho to + Nayi Party dabaa kar banayen.");
                _partyCombo.Focus();
                return null;
            }
            if (_type == BillType.WalkIn && cash < t.Total &&
                !Ui.Confirm("Cash kam hai (" + Ui.Rs(cash) + " / " + Ui.Rs(t.Total) + "). Phir bhi bill save karen?"))
                return null;
            // Stock kam ho (aur record mojood ho) to saaf warning —
            // chup chaap negative stock na bane.
            try
            {
                var shortages = App.Db.CheckStockShortages(lines);
                if (_editBillId != 0)
                    // Modify mein purane bill ka stock pehle wapis
                    // ata hai — utni kami asal kami nahi hai.
                    shortages.RemoveAll(x =>
                    {
                        int oldOut;
                        return _editOldOut.TryGetValue(x.MedicineId, out oldOut) &&
                               x.WantedUnits <= x.StockUnits + oldOut;
                    });
                if (shortages.Count > 0)
                {
                    var sb = new System.Text.StringBuilder();
                    sb.AppendLine("Stock kam hai:");
                    for (int i = 0; i < shortages.Count && i < 4; i++)
                        sb.AppendLine("• " + shortages[i].Name + " — stock " +
                            shortages[i].StockUnits + " units, bill mein " +
                            shortages[i].WantedUnits + " units");
                    if (shortages.Count > 4)
                        sb.AppendLine("• … aur " + (shortages.Count - 4) + " dawaiyan");
                    sb.AppendLine();
                    sb.Append("Phir bhi bill save karen? (stock negative ho jayega)");
                    if (!Ui.Confirm(sb.ToString())) return null;
                }
                var expired = App.Db.CheckExpiredStock(lines);
                if (expired.Count > 0 &&
                    !Ui.Confirm("Expired stock wali dawai bill mein hai:\n• " +
                                string.Join("\n• ", expired.ToArray()) +
                                "\n\nPhir bhi bill save karen?"))
                    return null;
            }
            catch (Exception ex) { Ui.LogError(ex); }
            // Paid khaali = 0 paid (poora baqi khate mein) — screen
            // par Baqi label bhi yehi kehta hai; pehle save par
            // khaali paid poora paid ban jata tha.
            decimal paid = party != null ? Ui.ParseDec(_paid.Text) : t.Total;
            decimal disc = Ui.ParseDec(_discInput.Text);
            string customer = party != null ? party.Name : _customer.Text.Trim();
            var bill = _editBillId != 0
                ? App.Db.UpdateBill(_editBillId, _type, customer,
                    party != null ? (long?)party.Id : null, App.UserName, lines,
                    _useAmount ? 0m : disc, _useAmount ? disc : 0m, _useAmount, cash, paid)
                : App.Db.SaveBill(_type, customer,
                    party != null ? (long?)party.Id : null, App.UserName, lines,
                    _useAmount ? 0m : disc, _useAmount ? disc : 0m, _useAmount, cash, paid);
            if (_draftId != 0)
            {
                try { App.Db.DeleteDraft(_draftId); } catch { }
            }
            return bill;
        }

        public void SaveBillOnly()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                bool wasEdit = _editBillId != 0;
                var bill = SaveCurrentBill();
                if (bill == null) return;
                ClearBill();
                SetStatus("Bill #" + bill.BillNo + (wasEdit ? " modify ho gaya — " : " save ho gaya — ") + Ui.Rs(bill.Total) + ".", false);
                _search.FocusSearch();
            }
            catch (Exception ex) { Ui.Err(ex); }
            finally { _busy = false; }
        }

        public void PrintBill()
        {
            if (_busy) return;
            _busy = true;
            try
            {
                bool wasEdit = _editBillId != 0;
                var bill = SaveCurrentBill();
                if (bill == null) return;
                ClearBill();
                SetStatus("Bill #" + bill.BillNo + (wasEdit ? " modify ho gaya — " : " save ho gaya — ") + Ui.Rs(bill.Total) + ".", false);
                PrintService.PreviewAndPrint(bill);
                _search.FocusSearch();
            }
            catch (Exception ex) { Ui.Err(ex); }
            finally { _busy = false; }
        }

        // Adhoora bill hai? (band karne / logout par warning ke liye)
        public bool HasUnsavedBill { get { return CurrentLines().Count > 0; } }

        // F7: aakhri bill ki copy naya bill bana kar khol de
        // (wahi customer dobara aye to ek key mein bill tayyar).
        public void LoadLastBillCopy()
        {
            if (_lines.Count > 0 &&
                !Ui.Confirm("Bill mein items hain. Aakhri bill ki copy kholen? (mojooda bill khatam ho jayega)"))
                return;
            try
            {
                var last = App.Db.LastBill();
                if (last == null)
                {
                    SetStatus("Abhi koi purana bill nahi hai.", true);
                    return;
                }
                LoadBill(last.Type, last.CustomerName, last.PartyId, last.DiscountPct, last.Lines, 0,
                    "Bill #" + last.BillNo + " ki copy khul gayi — qty/rate check karke Print/Save karen.",
                    last.BillDiscountAmount, last.DiscountUseAmount, last.GstPct);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        public void RateHistory()
        {
            var party = _type == BillType.Wholesale ? SelectedParty() : null;
            if (party == null)
            {
                Ui.Err("Rate history ke liye pehle Wholesale me party chunen.");
                return;
            }
            if (_selected < 0 || _selected >= _lines.Count)
            {
                Ui.Err("Pehle bill ki koi row select karen (↑↓).");
                return;
            }
            var vm = _lines[_selected];
            var chosen = Dialogs.RateHistory(party.Id, party.Name, vm.Line.MedicineId, vm.Line.Name);
            if (chosen == null) return;
            vm.Line.Rate = chosen.Rate;
            vm.Line.DiscountPct = chosen.DiscountPct;
            vm.Line.DiscountPct2 = chosen.DiscountPct2;
            _suppressRecalc = true;
            vm.RateBox.Text = Ui.DecText(chosen.Rate);
            vm.DiscBox.Text = Ui.DecText(chosen.DiscountPct);
            vm.Disc2Box.Text = Ui.DecText(chosen.DiscountPct2);
            _suppressRecalc = false;
            Recalc();
            SetStatus(vm.Line.Name + " par purana rate " + Ui.Rs(chosen.Rate) + " lag gaya.", false);
            _search.FocusSearch();
        }

        // F8: select ki hui dawai ka purchase rate — har purchase
        // ki history, latest sab se oopar. Walk-in/Wholesale dono
        // mein chalta hai, party ki zaroorat nahi.
        public void PurchaseRateHistory()
        {
            if (_selected < 0 || _selected >= _lines.Count)
            {
                Ui.Err("Pehle bill ki koi row select karen (↑↓), phir F8 dabayen.");
                return;
            }
            var vm = _lines[_selected];
            Dialogs.PurchaseRateHistory(vm.Line.MedicineId, vm.Line.Name);
            _search.FocusSearch();
        }

        // Load draft / last-bill copy into the billing screen.
        public void LoadBill(BillType type, string customer, long? partyId, decimal discountPct,
            IList<BillLine> lines, long draftId, string note,
            decimal discountAmount = 0m, bool discountUseAmount = false,
            decimal gstPct = 0m)
        {
            ClearBill();
            _type = type;
            _draftId = draftId;
            _customer.Text = customer ?? "";
            _useAmount = discountUseAmount;
            _discPctBtn.SetResourceReference(StyleProperty,
                discountUseAmount ? "GhostBtn" : "PrimaryBtn");
            _discRsBtn.SetResourceReference(StyleProperty,
                discountUseAmount ? "PrimaryBtn" : "GhostBtn");
            _suppressRecalc = true;
            _discInput.Text = Ui.DecText(discountUseAmount ? discountAmount : discountPct);
            _suppressRecalc = false;
            foreach (var l in lines)
            {
                var copy = new BillLine
                {
                    MedicineId = l.MedicineId, Name = l.Name, Pack = l.Pack,
                    PackQty = l.PackQty, LooseQty = l.LooseQty, FreeQty = l.FreeQty, FreeLooseQty = l.FreeLooseQty,
                    UnitsPerPack = Math.Max(1, l.UnitsPerPack), Rate = l.Rate,
                    DiscountPct = l.DiscountPct, DiscountPct2 = l.DiscountPct2,
                    // Purana bill-level GST har item par aa jaye taake
                    // modify/copy par total waisa hi rahe.
                    GstPct = l.GstPct > 0 ? l.GstPct : gstPct,
                    SalesTaxPerUnit = l.SalesTaxPerUnit,
                    CostPerUnit = l.CostPerUnit
                };
                _lines.Add(new LineVm { Line = copy, Med = Lookup(l.MedicineId) });
            }
            _selected = _lines.Count > 0 ? 0 : -1;
            UpdateTypeUi();
            if (partyId.HasValue) LoadParties(partyId);
            RebuildRows();
            Recalc();
            SetStatus(note, false);
            _search.FocusSearch();
        }

        // Previous Bills -> Modify: wahi bill billing screen par
        // khulta hai (paid/cash/discount samait). Save/Print dabane
        // par bill update hota hai, stock aur khata adjust.
        public void LoadBillForEdit(BillRecord bill)
        {
            LoadBill(bill.Type, bill.CustomerName, bill.PartyId, bill.DiscountPct,
                bill.Lines, 0,
                "Bill #" + bill.BillNo + " MODIFY ho raha hai — tabdeeli karke Save/Print karen. Stock aur khata khud adjust ho jayega.",
                bill.BillDiscountAmount, bill.DiscountUseAmount, bill.GstPct);
            _editBillId = bill.Id;
            _editBillNo = bill.BillNo;
            _editOldOut.Clear();
            foreach (var l in bill.Lines)
            {
                int cur;
                _editOldOut.TryGetValue(l.MedicineId, out cur);
                _editOldOut[l.MedicineId] = cur + l.UnitsOut;
            }
            _suppressRecalc = true;
            _paid.Text = Ui.DecText(bill.Paid);
            _cash.Text = bill.Cash > 0 ? Ui.DecText(bill.Cash) : "";
            _suppressRecalc = false;
            _paidTouched = true;
            Refresh();
            Recalc();
            _search.FocusSearch();
        }

        private void OnKey(object sender, KeyEventArgs e)
        {
            // FAISAL ka Enter flow bill rows mein: QTY-P par Enter = QTY-L,
            // QTY-L par Enter = RATE, RATE par Enter = DISC, DISC par
            // Enter = search (bilkul F3 jesa, agli dawai likhne ke liye
            // tayyar). Pehle RATE skip ho jata tha (flow tez rakhne ke
            // liye) — FAISAL ne 2026-12-14 ko kaha RATE bhi aye, is liye
            // ab dono modes mein RATE flow mein hai. Walk-in mein focus
            // QTY-L se shuru hota hai, wahan se RATE -> DISC -> search.
            // Ye AttachArrowNav se pehle chalta hai (Preview tunnel), is
            // liye Handled karne par arrow-nav wala "agla field" nahi
            // chalega. Down/Up arrow aur Tab waisay hi hain.
            if (e.Key == Key.Enter && e.OriginalSource is TextBox)
            {
                var src = (TextBox)e.OriginalSource;
                foreach (var vm in _lines)
                {
                    if (src == vm.PackQtyBox && _type == BillType.Wholesale || src == vm.LooseQtyBox && _type != BillType.Wholesale)
                    {
                        FocusLineBox(vm, _type == BillType.Wholesale ? vm.LooseQtyBox : vm.PackQtyBox);
                        e.Handled = true;
                        return;
                    }
                    if (src == vm.LooseQtyBox || src == vm.PackQtyBox)
                    {
                        FocusLineBox(vm, vm.RateBox);
                        e.Handled = true;
                        return;
                    }
                    if (src == vm.RateBox)
                    {
                        FocusLineBox(vm, vm.DiscBox);
                        e.Handled = true;
                        return;
                    }
                    if (src == vm.DiscBox)
                    {
                        FocusLineBox(vm, vm.Disc2Box);
                        e.Handled = true;
                        return;
                    }
                    if (src == vm.Disc2Box || src == vm.FreeLooseBox)
                    {
                        FocusLineBox(vm, src == vm.Disc2Box ? vm.FreeLooseBox : vm.FreeBox);
                        e.Handled = true;
                        return;
                    }
                    if (src == vm.FreeBox)
                    {
                        FocusLineBox(vm, vm.GstBox);
                        e.Handled = true;
                        return;
                    }
                    if (src == vm.GstBox)
                    {
                        _search.FocusSearch();
                        e.Handled = true;
                        return;
                    }
                }
            }
            bool inText = e.OriginalSource is TextBox;
            if (e.Key == Key.Delete && !inText && _selected >= 0 && _selected < _lines.Count)
            {
                RemoveLine(_lines[_selected]);
                e.Handled = true;
            }
            else if ((e.Key == Key.Add || e.Key == Key.OemPlus) && !inText &&
                     _selected >= 0 && _selected < _lines.Count)
            {
                ChangeQty(_lines[_selected], 1);
                e.Handled = true;
            }
            else if ((e.Key == Key.Subtract || e.Key == Key.OemMinus) && !inText &&
                     _selected >= 0 && _selected < _lines.Count)
            {
                ChangeQty(_lines[_selected], -1);
                e.Handled = true;
            }
            else if (e.Key == Key.Down && !inText && _lines.Count > 0)
            {
                _selected = Math.Min(_selected + 1, _lines.Count - 1);
                HighlightSelection();
                e.Handled = true;
            }
            else if (e.Key == Key.Up && !inText && _lines.Count > 0)
            {
                _selected = Math.Max(_selected - 1, 0);
                HighlightSelection();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                // Search khaane mein Esc pehle suggestion popup band
                // karta hai (SearchPicker khud sambhalta hai) — poori
                // search ek hi Esc par saaf na ho.
                var srcBox = e.OriginalSource as TextBox;
                if (srcBox != null && (srcBox.Tag as string) == "search") return;
                _search.Clear();
                _search.FocusSearch();
                e.Handled = true;
            }
        }
    }
}
