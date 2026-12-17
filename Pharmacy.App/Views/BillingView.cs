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
        // Hati hui row ka undo/redo (Ctrl+Z / Ctrl+Y): bill
        // abhi save nahi hua, is liye ye database undo se
        // alag yahin sambhalta hai.
        private readonly Stack<KeyValuePair<int, LineVm>> _removedUndo =
            new Stack<KeyValuePair<int, LineVm>>();
        private readonly Stack<KeyValuePair<int, LineVm>> _removedRedo =
            new Stack<KeyValuePair<int, LineVm>>();
        private int _selected = -1;
        private BillType _type = BillType.WalkIn;
        private long _draftId;
        // Bill modify mode (FAISAL: har bill modify ho sake):
        // Previous Bills se Modify dabane par wahi bill yahan
        // khulta hai, Save/Print par naya bill nahi banta — wahi
        // bill number update hota hai, stock/khata adjust.
        private long _editBillId;
        private long _editBillNo;
        private DateTime? _editBillDate;
        // Modify mein party ka Balance purana wala dikhe — is
        // bill ka baqi pehle se khate mein hai, wo minus karke
        // (warna Balance/Total Balance dohra gin lega).
        private long? _editPartyId;
        private decimal _editOldDue;
        // Selected party ka purana balance (bill save honay se
        // pehle wala). Bill bante waqt ye nahi badalta; save ke
        // baad agle bill par updated ata hai (FAISAL/SeaSoft).
        private decimal? _prevBalance;
        private readonly Dictionary<long, int> _editOldOut = new Dictionary<long, int>();
        private bool _useAmount;          // bill discount as Rs amount instead of %
        private bool _paidTouched;
        private string _lastPartyName = "";
        private bool _suppressRecalc;
        private bool _busy; // double-click / F12 dabaye rakhne se double bill na bane
        // Duplicate dawai (FAISAL): pehle se bill mein hai to
        // dobara add nahi hogi, qty bhi nahi barhegi. Message
        // ke baad Enter dabayen to usi row ki qty par chale
        // jayen (fast skip) — ya agli dawai likhna shuru kar
        // den, wo bhi foran chalega. Ye wohi purani row hai.
        private LineVm _duplicateSkip;

        // Responsive tiers (FAISAL laptop 125% scaling): effective width
        // ~1093 logical, nav 196 ke baad billing ko ~897 milta hai. Purana
        // fixed budget (summary 372 + row fixed 468) is par naam wala
        // column 0 kar deta tha — MEDICINE/AMOUNT ghayab. Ab width ke
        // hisaab se 3 tiers: 0 wide (100%), 1 medium (125%), 2 narrow
        // (window MinWidth). Har tier mein naam ko pakki jagah milti hai.
        private int _tier = -1;
        private Grid _root;
        private ColumnDefinition _toggleCol;
        private ColumnDefinition _actionsCol;
        private Grid _colHead;
        private Button _draftBtn, _printBtn, _saveBtn;

        private SearchPicker _search;
        private CheckBox _barcodeMode;
        private WrapPanel _chips;
        private StackPanel _rowsPanel;
        private ScrollViewer _rowsScroll;
        private TextBlock _billTitle, _itemsChip, _status;
        // FAISAL: invoice number/date chaho to badal lo, warna
        // default (sequence wala number, aaj ki date) chalega.
        private TextBox _invoiceNo;
        private DatePicker _billDate;
        private Button _walkBtn, _wholeBtn;
        private TextBox _customer;
        private StackPanel _partyPanel;
        private ComboBox _partyCombo;
        private TextBlock _partyHint;
        private Border _balanceBox;
        private TextBlock _balanceValue;
        private Border _totalBalanceBox;
        private TextBlock _totalBalanceValue;
        private TextBlock _subtotal, _itemDisc, _salesTax, _discValue, _gstValue, _total, _changeLabel, _changeValue;
        private TextBox _discInput, _cash, _paid;
        private Button _discPctBtn, _discRsBtn;
        private Border _changeBox;
        private Border _paidPanel;
        private Border _custPanel;
        private Border _cashPanel;
        private TextBlock _dueLabel;
        private double _totalBaseFont = 30;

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
        // Purchase wali tartib (FAISAL): sab se oopar Walk-in/
        // Wholesale + naam/party + Invoice/Date + Balance, phir
        // search, phir dawaiyon ki rows poori chaudai mein, aur
        // saari amounts neeche footer mein (Subtotal...TOTAL,
        // Paid/Cash, Total Balance/Wapsi, Draft/Print/Save).
        // Pehle summary right side par thi aur rows tang theen.
        private void Build()
        {
            var root = new Grid { Margin = new Thickness(16, 12, 16, 10) };
            _root = root;
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            root.RowDefinitions.Add(new RowDefinition
                { Height = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            var top = BuildTop();
            top.Margin = new Thickness(0, 0, 0, 8);
            root.Children.Add(top);

            var searchRow = BuildSearchRow();
            Grid.SetRow(searchRow, 1);
            root.Children.Add(searchRow);

            // Status ke liye hamesha ek patli si jagah reserved hai: message
            // aye ya jaye, bill card upar-neeche nahi hota (layout shift nahi).
            _status = Ui.T("", 12.5, true, Ui.Ink);
            _status.Height = 20;
            _status.Margin = new Thickness(4, 2, 0, 2);
            _status.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetRow(_status, 2);
            root.Children.Add(_status);

            // Bill card: title + items + chips oopar, phir columns + rows.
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
            _chips = new WrapPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center
            };
            var headGrid = new Grid { Margin = new Thickness(12, 6, 12, 4) };
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            headGrid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            headGrid.Children.Add(_billTitle);
            Grid.SetColumn(itemsChipBorder, 1);
            headGrid.Children.Add(itemsChipBorder);
            Grid.SetColumn(_chips, 2);
            headGrid.Children.Add(_chips);
            DockPanel.SetDock(headGrid, Dock.Top);
            billPanel.Children.Add(headGrid);

            _colHead = new Grid { Background = Ui.B("#23597F") };
            DockPanel.SetDock(_colHead, Dock.Top);
            billPanel.Children.Add(_colHead);
            BuildColHead();

            // Neeche 14 ki saans: aakhri row footer se chipki/
            // dabi hui na lage, thodi oopar rahe (FAISAL photo:
            // last row footer par charh gayi thi).
            _rowsPanel = new StackPanel { Margin = new Thickness(8, 0, 8, 14) };
            var scroll = new ScrollViewer
            {
                Content = _rowsPanel,
                VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                // Rows apne hisse se bahar paint hi na hon —
                // footer hamesha saaf, kabhi daba hua nahi.
                ClipToBounds = true,
                CanContentScroll = false
            };
            _rowsScroll = scroll;
            billPanel.Children.Add(scroll);

            var billCard = Ui.Card(billPanel, 0);
            billCard.Background = Ui.Mint50; // safed row-cards soft par alag lagen
            billCard.ClipToBounds = true;
            Grid.SetRow(billCard, 3);
            root.Children.Add(billCard);

            var footer = BuildFooter();
            footer.Margin = new Thickness(0, 8, 0, 0);
            Panel.SetZIndex(footer, 1);
            Grid.SetRow(footer, 4);
            root.Children.Add(footer);

            Content = root;
            // Aakhri khaane (Cash/Paid) par Enter = Print button par
            // focus — dead-end nahi, aur print phir bhi jaan-boojh
            // kar Enter/F12 se hota hai (FAISAL: print F12).
            Ui.AttachArrowNav(root, delegate { if (_printBtn != null) _printBtn.Focus(); });
            PreviewKeyDown += OnKey;
            SizeChanged += delegate { ApplyTier(); };
        }

        // Sab se oopar wali patti: Walk-in/Wholesale, naam/party,
        // Invoice #, Date aur party ka purana Balance.
        private Border BuildTop()
        {
            var grid = new Grid();
            _toggleCol = new ColumnDefinition { Width = new GridLength(248) };
            grid.ColumnDefinitions.Add(_toggleCol);
            grid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star), MinWidth = 220 });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var toggle = new Grid();
            toggle.ColumnDefinitions.Add(new ColumnDefinition());
            toggle.ColumnDefinitions.Add(new ColumnDefinition());
            _walkBtn = Ui.Btn("Retail", "PrimaryBtn");
            _walkBtn.MinHeight = 40; _walkBtn.Margin = new Thickness(0, 0, 3, 0);
            _wholeBtn = Ui.Btn("Wholesale", "GhostBtn");
            _wholeBtn.MinHeight = 40; _wholeBtn.Margin = new Thickness(3, 0, 0, 0);
            Grid.SetColumn(_wholeBtn, 1);
            toggle.Children.Add(_walkBtn);
            toggle.Children.Add(_wholeBtn);
            var toggleBox = new Border
            {
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(4),
                VerticalAlignment = VerticalAlignment.Center,
                Child = toggle
            };
            grid.Children.Add(toggleBox);
            _walkBtn.Click += delegate { SetType(BillType.WalkIn); };
            _wholeBtn.Click += delegate { SetType(BillType.Wholesale); };

            // Naam wala khaana: Walk-in mein customer naam,
            // Wholesale mein party — dono ek hi jagah, layout
            // mode badalne par hilta nahi.
            var nameHost = new Grid { Margin = new Thickness(10, 0, 0, 0) };
            _customer = Ui.Input("", 15.5);
            _customer.MinHeight = 38;
            _customer.ToolTip = "Customer ka naam (optional)";
            _custPanel = LabelledInput("Name", _customer);
            nameHost.Children.Add(_custPanel);

            _partyCombo = new ComboBox
            {
                MinHeight = 38, FontSize = 15.5, DisplayMemberPath = "Name",
                IsEditable = true, IsTextSearchEnabled = true,
                ToolTip = "Party (dukaan / khata) list se chunen"
            };
            var newParty = Ui.Btn("+ Nayi Party", "GhostBtn");
            newParty.MinHeight = 38;
            newParty.Padding = new Thickness(10, 4, 10, 4);
            newParty.Margin = new Thickness(6, 0, 0, 0);
            newParty.Click += delegate { QuickAddParty(); };
            // List har dafa khulne par taza load ho — Parties tab se
            // nayi party banayi ho to yahan foran aye.
            TextSearch.SetTextPath(_partyCombo, "Name");
            _partyCombo.DropDownOpened += delegate
            {
                LoadParties(SelectedPartyId());
            };
            // Naam type karke chhor diya ho aur wahi party mojood
            // ho to khud select ho jaye, balance bhi aa jaye.
            _partyCombo.LostFocus += delegate { ResolvePartyText(); };
            _partyCombo.SelectionChanged += delegate { OnPartyChanged(); };
            var partyRow = new Grid();
            partyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            partyRow.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            partyRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var partyLabel = Ui.T("Party", 13, true, Ui.LabelInk);
            partyLabel.VerticalAlignment = VerticalAlignment.Center;
            partyLabel.Margin = new Thickness(0, 0, 8, 0);
            partyRow.Children.Add(partyLabel);
            Grid.SetColumn(_partyCombo, 1);
            partyRow.Children.Add(_partyCombo);
            Grid.SetColumn(newParty, 2);
            partyRow.Children.Add(newParty);
            // Koi party hi na ho to khaali safed dabbe ke bajaye
            // saaf hint aye ke pehle banani hai.
            _partyHint = Ui.T(
                "Abhi koi party nahi bani — + Nayi Party dabaa kar banayen.",
                13, true, Ui.AmberInk, true);
            _partyHint.Margin = new Thickness(2, 4, 0, 0);
            _partyHint.Visibility = Visibility.Collapsed;
            _partyPanel = new StackPanel { Visibility = Visibility.Collapsed };
            _partyPanel.Children.Add(partyRow);
            _partyPanel.Children.Add(_partyHint);
            nameHost.Children.Add(_partyPanel);
            Grid.SetColumn(nameHost, 1);
            grid.Children.Add(nameHost);

            // Balance: selected party ka purana udhaar, bilkul
            // sahi rakam. Bill bante waqt is par is bill ka asar
            // nahi hota — save honay par khata update hota hai
            // aur agle bill par naya Balance ata hai (FAISAL).
            _balanceValue = Ui.T("—", 17, true, Ui.AmberInk);
            _balanceBox = AmountPill("Balance", _balanceValue, Ui.AmberBg);
            _balanceBox.Width = 190;
            _balanceBox.Margin = new Thickness(12, 0, 0, 0);
            _balanceBox.ToolTip =
                "Party ka purana balance. Is bill ka asar save honay par ayega — agle bill par updated Balance dikhega.";
            Grid.SetColumn(_balanceBox, 2);
            grid.Children.Add(_balanceBox);

            return Ui.Card(grid, 8);
        }

        private Grid BuildSearchRow()
        {
            _search = new SearchPicker("Dawai ka naam likhen ya barcode scan karen…");
            _search.RateText = delegate(Medicine m)
            {
                // Pack price + 1 item price dono (FAISAL).
                string price = Ui.PriceText(_type == BillType.Wholesale
                    ? Tp.TpPackRate(m) : m.RetailRate, m.UnitsPerPack);
                if (m.LockForSale) return "LOCK FOR SALE  ·  " + price;
                // Search list mein hi nazar aa jaye ke ye dawai
                // bill mein pehle se hai — dobara add nahi hogi.
                foreach (var vm in _lines)
                    if (vm.Line.MedicineId == m.Id)
                        return "BILL MEIN HAI  ·  " + price;
                return price;
            };
            _search.Picked += AddMedicine;
            _search.Message += delegate(string msg) { SetStatus(msg, true); };

            _barcodeMode = new CheckBox
            {
                Content = "Barcode Mode (scanner)",
                Margin = new Thickness(12, 0, 0, 0),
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

            // Invoice # + Date search wali line par right side —
            // oopar naam/party ko poori jagah milti hai, tang
            // screen par bhi party naam kata nahi hota.
            _invoiceNo = Ui.Input("", 15);
            _invoiceNo.Width = 112;
            _invoiceNo.Height = 34;
            _invoiceNo.MinHeight = 34;
            _invoiceNo.Padding = new Thickness(4, 0, 4, 0);
            _invoiceNo.VerticalAlignment = VerticalAlignment.Center;
            _invoiceNo.FontWeight = FontWeights.Bold;
            _invoiceNo.TextAlignment = TextAlignment.Center;
            _invoiceNo.ToolTip = "Invoice number — chaho to badal lo. Agla bill purani sequence se hi ayega.";
            _invoiceNo.GotKeyboardFocus += delegate { _invoiceNo.SelectAll(); };
            var invPanel = LabelledInput("Invoice #", _invoiceNo);
            invPanel.Margin = new Thickness(12, 0, 0, 0);

            _billDate = new DatePicker
            {
                SelectedDate = DateTime.Today,
                Width = 142,
                Height = 34,
                MinHeight = 34,
                Padding = new Thickness(4, 0, 2, 0),
                VerticalAlignment = VerticalAlignment.Center,
                VerticalContentAlignment = VerticalAlignment.Center,
                FontSize = 14.5,
                ToolTip = "Bill ki date — chaho to badal lo, warna aaj ki date chalegi."
            };
            var datePanel = LabelledInput("Date", _billDate);
            datePanel.Margin = new Thickness(12, 0, 0, 0);

            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star), MinWidth = 260 });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            row.Children.Add(_search);
            Grid.SetColumn(invPanel, 1);
            row.Children.Add(invPanel);
            Grid.SetColumn(datePanel, 2);
            row.Children.Add(datePanel);
            Grid.SetColumn(_barcodeMode, 3);
            row.Children.Add(_barcodeMode);
            return row;
        }

        // Label left, khaana right — oopar wali patti compact rahe.
        private static Border LabelledInput(string label, UIElement control)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            var lab = Ui.T(label, 13, true, Ui.LabelInk);
            lab.VerticalAlignment = VerticalAlignment.Center;
            lab.Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(lab);
            Grid.SetColumn(control, 1);
            g.Children.Add(control);
            return new Border
            {
                VerticalAlignment = VerticalAlignment.Center,
                Child = g
            };
        }

        // Amount wala dabba (purchase footer jesa): label left,
        // rakam right, lambi rakam Viewbox se khud chhoti ho
        // jati hai — text kabhi kata nahi hota.
        private static Border AmountPill(string label, TextBlock value,
            System.Windows.Media.Brush fill)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            var lab = Ui.T(label, 13, true, Ui.LabelInk);
            lab.VerticalAlignment = VerticalAlignment.Center;
            lab.Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(lab);
            var view = new Viewbox
            {
                Child = value,
                HorizontalAlignment = HorizontalAlignment.Right,
                StretchDirection = StretchDirection.DownOnly
            };
            Grid.SetColumn(view, 1);
            g.Children.Add(view);
            return new Border
            {
                Background = fill,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 4, 10, 4),
                MinHeight = 42,
                VerticalAlignment = VerticalAlignment.Center,
                Child = g
            };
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

            // 125% (tier1) aur MinWidth (tier2) par bhi sab kuch
            // screen ke andar: oopar wali patti, footer amounts
            // aur buttons tier ke hisaab se slim, text kata nahi.
            _root.Margin = tier == 0 ? new Thickness(16, 12, 16, 10)
                : tier == 1 ? new Thickness(10, 8, 10, 8)
                : new Thickness(8, 8, 8, 8);
            _toggleCol.Width = new GridLength(tier == 0 ? 248 : tier == 1 ? 232 : 214);
            _actionsCol.Width = new GridLength(tier == 0 ? 312 : tier == 1 ? 276 : 256);
            _rowsPanel.Margin = tier == 2
                ? new Thickness(6, 0, 6, 12) : new Thickness(8, 0, 8, 14);
            _barcodeMode.Content = tier == 0 ? "Barcode Mode (scanner)" : "Barcode Mode";
            if (_invoiceNo != null)
            {
                // Tang screen par bhi dabbe itne chaude rahen ke
                // number/date poora nazar aye (FAISAL).
                _invoiceNo.Width = tier == 0 ? 112 : tier == 1 ? 104 : 100;
                _billDate.Width = tier == 0 ? 142 : tier == 1 ? 134 : 130;
                _balanceBox.Width = tier == 0 ? 190 : tier == 1 ? 176 : 164;
            }
            if (_walkBtn != null)
            {
                _walkBtn.MinHeight = _wholeBtn.MinHeight = tier == 0 ? 40 : 38;
                _customer.MinHeight = 38;
                _partyCombo.MinHeight = 38;
            }
            if (_discInput != null)
            {
                _discInput.Width = tier == 0 ? 58 : tier == 1 ? 50 : 46;
                _discPctBtn.MinWidth = tier == 0 ? 38 : 34;
                _discRsBtn.MinWidth = tier == 0 ? 42 : 38;
                _totalBaseFont = tier == 0 ? 32 : tier == 1 ? 27 : 25;
                if (_total != null) Recalc();
            }
            if (_draftBtn != null)
            {
                _draftBtn.MinHeight = _printBtn.MinHeight = _saveBtn.MinHeight =
                    tier == 0 ? 44 : 42;
                // Button text kabhi kata na ho (FAISAL).
                _draftBtn.FontSize = tier == 0 ? 15 : 13.5;
                _draftBtn.Padding = new Thickness(4, 6, 4, 6);
                _printBtn.Content = tier == 0 ? "Print Bill" : "Print";
                _printBtn.FontSize = tier == 0 ? 16 : tier == 1 ? 15 : 14.5;
                _printBtn.Padding = new Thickness(4, 6, 4, 6);
                _saveBtn.FontSize = tier == 0 ? 14.5 : 13.5;
                _saveBtn.Content = "Save";
                _saveBtn.Padding = new Thickness(4, 6, 4, 6);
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
            AddHead(_colHead, 6, "Free\nDabba   Loose", true);
            AddHead(_colHead, 7, "GST %", true);
            AddHead(_colHead, 8, "AMOUNT", false);
        }

        // Column budget har tier par (rows ab poori chaudai mein
        // hain, purchase ki tarah; grid width = card - margins):
        //  tier0 (100%):  grid~1284 fixed782 naam~502
        //  tier1 (125%):  grid~1023 fixed692 naam~331
        //  tier2 (MinW):  grid~958  fixed640 naam~318
        // QTY-P (pack), QTY-L (loose) aur FREE (bonus) SeaSoft ki
        // tarah sath sath hain (FAISAL); naam sab se chaura column
        // hai, MinWidth ke sath kabhi ghayab nahi hoga.
        private ColumnDefinition[] RowColumns()
        {
            double[] fixedW = _tier == 1
                ? new double[] { 28, 64, 64, 96, 108, 124, 64, 116, 28 }
                : _tier == 2
                ? new double[] { 26, 58, 58, 88, 100, 114, 58, 110, 28 }
                : new double[] { 34, 72, 72, 110, 120, 140, 72, 130, 32 };
            return new[]
            {
                new ColumnDefinition { Width = new GridLength(fixedW[0]) },  // #
                new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star),
                    MinWidth = 180   // naam kabhi ghayab nahi hoga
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

        // Neeche wala footer (purchase jesa): pehli line mein
        // amounts, doosri mein Cash/Paid, Wapsi/Total Balance
        // aur Draft/Print/Save. Sab aaram se screen par — 125%
        // par bhi koi dabba kata nahi, rakam Viewbox se fit.
        private Border BuildFooter()
        {
            _subtotal = Ui.T("Rs 0", 16, true);
            _itemDisc = Ui.T("−Rs 0", 16, true, Ui.B("#146B50"));
            _salesTax = Ui.T("Rs 0", 16, true);
            // GST per item hai (FAISAL): yahan sirf kul GST rakam
            // dikhti hai, har dawai ki row mein apna GST % hai.
            _gstValue = Ui.T("Rs 0", 16, true);
            _total = Ui.T("Rs 0", 30, true, Ui.Ink);

            // Bill discount % / Rs toggle
            _discInput = Ui.Input("", 16);
            _discInput.Width = 58;
            _discInput.MinHeight = 34;
            _discInput.TextAlignment = TextAlignment.Center;
            _discInput.FontWeight = FontWeights.Bold;
            _discInput.ToolTip = "Poore bill par discount";
            _discPctBtn = Ui.Btn("%", "PrimaryBtn");
            _discPctBtn.MinWidth = 38; _discPctBtn.MinHeight = 34;
            _discPctBtn.Padding = new Thickness(4, 4, 4, 4);
            _discPctBtn.Margin = new Thickness(6, 0, 0, 0);
            _discRsBtn = Ui.Btn("Rs", "GhostBtn");
            _discRsBtn.MinWidth = 42; _discRsBtn.MinHeight = 34;
            _discRsBtn.Padding = new Thickness(4, 4, 4, 4);
            _discRsBtn.Margin = new Thickness(4, 0, 0, 0);
            _discValue = Ui.T("−Rs 0", 16, true);
            _discInput.TextChanged += delegate { Recalc(); };
            _discPctBtn.Click += delegate { SetDiscountMode(false); };
            _discRsBtn.Click += delegate { SetDiscountMode(true); };
            var discGrid = new Grid();
            discGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            discGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            discGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            discGrid.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            Grid.SetColumn(_discInput, 0);
            discGrid.Children.Add(_discInput);
            Grid.SetColumn(_discPctBtn, 1);
            discGrid.Children.Add(_discPctBtn);
            Grid.SetColumn(_discRsBtn, 2);
            discGrid.Children.Add(_discRsBtn);
            var discView = new Viewbox
            {
                Child = _discValue,
                HorizontalAlignment = HorizontalAlignment.Right,
                StretchDirection = StretchDirection.DownOnly
            };
            Grid.SetColumn(discView, 3);
            discGrid.Children.Add(discView);
            var discBox = new Border
            {
                Background = Ui.CardBg,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 2, 10, 2),
                Height = 40,
                Child = discGrid
            };
            var discPill = Ui.Col(Ui.T("Discount", 13, true, Ui.LabelInk), discBox);

            var amounts = new Grid();
            double[] weights = { 1.1, 1.2, 1.0, 2.3, 1.0, 1.7 };
            var amountBoxes = new FrameworkElement[]
            {
                AmountFieldPill("Subtotal", _subtotal, Ui.CardBg),
                AmountFieldPill("Item Discount", _itemDisc, Ui.CardBg),
                AmountFieldPill("S.Tax", _salesTax, Ui.CardBg),
                discPill,
                AmountFieldPill("GST", _gstValue, Ui.CardBg),
                AmountFieldPill("TOTAL", _total, Ui.Mint100)
            };
            for (int i = 0; i < amountBoxes.Length; i++)
            {
                amounts.ColumnDefinitions.Add(new ColumnDefinition
                    { Width = new GridLength(weights[i], GridUnitType.Star) });
                amountBoxes[i].Margin = new Thickness(i == 0 ? 0 : 4, 0,
                    i == amountBoxes.Length - 1 ? 0 : 4, 0);
                Grid.SetColumn(amountBoxes[i], i);
                amounts.Children.Add(amountBoxes[i]);
            }

            // Cash (walk-in) / Paid (wholesale) — ek hi jagah.
            _cash = Ui.Input("", 20);
            _cash.FontWeight = FontWeights.Bold;
            _cash.TextAlignment = TextAlignment.Right;
            _cash.BorderThickness = new Thickness(0);
            _cash.Background = System.Windows.Media.Brushes.Transparent;
            _cash.MinHeight = 34;
            _cash.TextChanged += delegate { Recalc(); };
            _cashPanel = InputPill("Cash mila", _cash);

            _paid = Ui.Input("", 20);
            _paid.FontWeight = FontWeights.Bold;
            _paid.TextAlignment = TextAlignment.Right;
            _paid.BorderThickness = new Thickness(0);
            _paid.Background = System.Windows.Media.Brushes.Transparent;
            _paid.MinHeight = 34;
            _paid.TextChanged += delegate
            {
                if (!_suppressRecalc) _paidTouched = true;
                Recalc();
            };
            _paidPanel = InputPill("Paid", _paid);
            _paidPanel.ToolTip = "Party ne kitna diya — baqi khate mein jayega";
            _paidPanel.Visibility = Visibility.Collapsed;

            var payHost = new Grid();
            payHost.Children.Add(_cashPanel);
            payHost.Children.Add(_paidPanel);

            // Wapsi (walk-in) / Total Balance (wholesale) — ek jagah.
            _changeLabel = Ui.T("Wapsi (Change)", 14, true, Ui.Ink);
            _changeValue = Ui.T("Rs 0", 22, true, Ui.Ink);
            _changeBox = AmountPillBox(_changeLabel, _changeValue, Ui.B("#D7F3E8"));

            // Total Balance = purana Balance + is bill ka baqi
            // (Total - Paid). Save se pehle ye sirf preview hai;
            // save honay par khata isi rakam par aa jata hai aur
            // agle bill par yehi naya Balance dikhta hai.
            _totalBalanceValue = Ui.T("—", 22, true, Ui.AmberInk);
            _totalBalanceBox = AmountPill("Total Balance", _totalBalanceValue, Ui.AmberBg);
            _totalBalanceBox.ToolTip =
                "Purana Balance + is bill ka baqi (Total - Paid). Save honay par khata isi par update ho jayega.";
            _totalBalanceBox.Visibility = Visibility.Collapsed;

            var resultHost = new Grid();
            resultHost.Children.Add(_changeBox);
            resultHost.Children.Add(_totalBalanceBox);

            _dueLabel = Ui.T("", 13.5, true, Ui.AmberInk, true);
            _dueLabel.Margin = new Thickness(10, 0, 10, 0);
            _dueLabel.VerticalAlignment = VerticalAlignment.Center;

            var draft = Ui.Btn("Draft", "OutlineBtn");
            _draftBtn = draft;
            draft.MinHeight = 44; draft.FontSize = 15;
            draft.Margin = new Thickness(0, 0, 4, 0);
            draft.Padding = new Thickness(4, 6, 4, 6);
            draft.ToolTip = "Draft save (F4)";
            draft.Click += delegate { SaveDraft(); };
            var print = Ui.Btn("Print Bill", "PrimaryBtn");
            _printBtn = print;
            print.MinHeight = 44; print.FontSize = 16;
            print.Margin = new Thickness(4, 0, 4, 0);
            print.Padding = new Thickness(4, 6, 4, 6);
            print.ToolTip = "Bill save + print (F12)";
            print.Click += delegate { PrintBill(); };
            var saveOnly = Ui.Btn("Save", "GhostBtn");
            _saveBtn = saveOnly;
            saveOnly.MinHeight = 44; saveOnly.FontSize = 14.5;
            saveOnly.Margin = new Thickness(4, 0, 0, 0);
            saveOnly.Padding = new Thickness(4, 6, 4, 6);
            saveOnly.ToolTip = "Save Bill (bina print)";
            saveOnly.Click += delegate { SaveBillOnly(); };
            var actions = new Grid();
            actions.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1.45, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1.05, GridUnitType.Star) });
            actions.Children.Add(draft);
            Grid.SetColumn(print, 1);
            actions.Children.Add(print);
            Grid.SetColumn(saveOnly, 2);
            actions.Children.Add(saveOnly);

            var second = new Grid { Margin = new Thickness(0, 6, 0, 0) };
            second.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1.35, GridUnitType.Star) });
            second.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1.55, GridUnitType.Star) });
            second.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            _actionsCol = new ColumnDefinition { Width = new GridLength(312) };
            second.ColumnDefinitions.Add(_actionsCol);
            payHost.Margin = new Thickness(0, 0, 4, 0);
            second.Children.Add(payHost);
            resultHost.Margin = new Thickness(4, 0, 4, 0);
            Grid.SetColumn(resultHost, 1);
            second.Children.Add(resultHost);
            Grid.SetColumn(_dueLabel, 2);
            second.Children.Add(_dueLabel);
            Grid.SetColumn(actions, 3);
            second.Children.Add(actions);

            var panel = new StackPanel();
            panel.Children.Add(amounts);
            panel.Children.Add(second);
            return Ui.Card(panel, 8);
        }

        // Amount dabba label oopar, rakam neeche poori chaudai
        // mein (purchase footer jesa) — tang screen par bhi
        // label aur rakam dono poore dikhte hain, kata nahi.
        private static StackPanel AmountFieldPill(string label, TextBlock value,
            System.Windows.Media.Brush fill)
        {
            var view = new Viewbox
            {
                Child = value,
                HorizontalAlignment = HorizontalAlignment.Left,
                StretchDirection = StretchDirection.DownOnly
            };
            var box = new Border
            {
                Background = fill,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 2, 10, 2),
                Height = 40,
                Child = view
            };
            return Ui.Col(Ui.T(label, 13, true, Ui.LabelInk), box);
        }

        // Label wala input dabba (Cash/Paid): safed, gol kinare.
        private static Border InputPill(string label, TextBox input)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            var lab = Ui.T(label, 13, true, Ui.LabelInk);
            lab.VerticalAlignment = VerticalAlignment.Center;
            lab.Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(lab);
            Grid.SetColumn(input, 1);
            g.Children.Add(input);
            var pill = new Border
            {
                Background = Ui.White,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1.5),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 2, 10, 2),
                MinHeight = 42,
                VerticalAlignment = VerticalAlignment.Center,
                Child = g
            };
            // Andar wala khaana transparent/bina border hai, is liye
            // focus pill ke kinare par dikhe — warna keyboard se
            // Cash/Paid par honay ka pata hi nahi chalta tha.
            input.GotKeyboardFocus += delegate { pill.BorderBrush = Ui.Teal500; };
            input.LostKeyboardFocus += delegate { pill.BorderBrush = Ui.Line; };
            return pill;
        }

        // AmountPill jesa, lekin label bhi badal sakta hai (Wapsi/Baqi).
        private static Border AmountPillBox(TextBlock label, TextBlock value,
            System.Windows.Media.Brush fill)
        {
            var g = new Grid();
            g.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            g.ColumnDefinitions.Add(new ColumnDefinition
                { Width = new GridLength(1, GridUnitType.Star) });
            label.VerticalAlignment = VerticalAlignment.Center;
            label.Margin = new Thickness(0, 0, 8, 0);
            g.Children.Add(label);
            var view = new Viewbox
            {
                Child = value,
                HorizontalAlignment = HorizontalAlignment.Right,
                StretchDirection = StretchDirection.DownOnly
            };
            Grid.SetColumn(view, 1);
            g.Children.Add(view);
            return new Border
            {
                Background = fill,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(10, 4, 10, 4),
                MinHeight = 42,
                VerticalAlignment = VerticalAlignment.Center,
                Child = g
            };
        }

        // ---------------- State / refresh ----------------
        public void Refresh()
        {
            LoadParties(SelectedPartyId());
            // Parties tab se payment/credit note hua ho to Balance
            // yahan bhi taza aa jaye.
            RefreshBalance();
            RefreshChips();
            _billTitle.Text = _editBillId != 0 ? "Bill Modify" : "Naya Bill";
            if (_invoiceNo != null && _invoiceNo.Text.Trim().Length == 0)
                ResetInvoiceFields(null, null);
            if (_total != null) Recalc();
        }

        // Invoice # / Date khaane default par: sequence wala
        // number aur aaj ki date (ya diya gaya number/date).
        private void ResetInvoiceFields(long? invoiceNo, DateTime? billDate)
        {
            if (_invoiceNo == null) return;
            long no = invoiceNo ?? 0;
            if (no <= 0)
            {
                try { no = App.Db.NextBillNo(); } catch { no = 1; }
            }
            _invoiceNo.Text = no.ToString();
            _billDate.SelectedDate = (billDate ?? DateTime.Today).Date;
        }

        private bool TryInvoiceNo(out long no)
        {
            string text = (_invoiceNo.Text ?? "").Trim().TrimStart('#').Trim();
            return long.TryParse(text, out no) && no > 0;
        }

        // Date badli ho to wahi date (waqt abhi ka / modify mein
        // purana waqt), warna null = default aaj / purani date.
        private DateTime? ChosenBillDate()
        {
            if (_billDate == null || !_billDate.SelectedDate.HasValue) return null;
            DateTime picked = _billDate.SelectedDate.Value.Date;
            DateTime baseDate = _editBillId != 0 && _editBillDate.HasValue
                ? _editBillDate.Value : DateTime.Now;
            if (picked == baseDate.Date) return null;
            return picked.Add(baseDate.TimeOfDay);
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
                _chips.Children.Add(ChipButton("Aaj ki sale (F10): " + Ui.Rs(today), false,
                    delegate { _main.ShowTodaySale(); }));
            }
            catch (Exception ex) { SetStatus(Ui.FriendlyMessage(ex), true); }
        }

        private Button ChipButton(string text, bool amber, Action onClick)
        {
            var b = Ui.Btn(text, "ChipBtn");
            b.Foreground = amber ? Ui.B("#8A5A08") : Ui.Teal800;
            b.Background = amber ? Ui.AmberBg : Ui.Mint100;
            b.BorderBrush = amber ? Ui.AmberLine : Ui.MintBorder;
            b.Margin = new Thickness(8, 0, 0, 0);
            b.MinHeight = 30;
            b.Padding = new Thickness(10, 3, 10, 3);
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
                ? "Wholesale mode — Dabba pehle, phir Loose, rate wholesale (pack rate)."
                : "Retail mode — Dabba pehle, phir Loose, rate retail (pack rate).", false);
            _search.FocusSearch();
        }

        private void UpdateTypeUi()
        {
            bool wholesale = _type == BillType.Wholesale;
            _walkBtn.SetResourceReference(StyleProperty, wholesale ? "GhostBtn" : "PrimaryBtn");
            _wholeBtn.SetResourceReference(StyleProperty, wholesale ? "PrimaryBtn" : "GhostBtn");
            _partyPanel.Visibility = wholesale ? Visibility.Visible : Visibility.Collapsed;
            _paidPanel.Visibility = wholesale ? Visibility.Visible : Visibility.Collapsed;
            _custPanel.Visibility = wholesale ? Visibility.Collapsed : Visibility.Visible;
            _cashPanel.Visibility = wholesale ? Visibility.Collapsed : Visibility.Visible;
            _changeBox.Visibility = wholesale ? Visibility.Collapsed : Visibility.Visible;
            _totalBalanceBox.Visibility = wholesale ? Visibility.Visible : Visibility.Collapsed;
            if (!wholesale) _dueLabel.Text = "";
            RefreshBalance();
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
            if (party != null)
            {
                // Customer naam sirf tab badle jab khaali ho ya
                // pichli party ka naam ho — F5 refresh / draft load
                // par likha hua naam ghayab na ho.
                if (string.IsNullOrWhiteSpace(_customer.Text) ||
                    _customer.Text.Trim() == _lastPartyName)
                    _customer.Text = party.Name;
                _lastPartyName = party.Name;
            }
            RefreshBalance();
            Recalc();
        }

        // Balance khaana: selected party ka purana balance,
        // bilkul sahi rakam. Bill bante waqt is bill ka asar
        // is par nahi hota; save honay par khata update hota
        // hai aur agle bill par naya Balance ata hai. Modify
        // mein is bill ka purana baqi minus karke dikhta hai,
        // warna wahi rakam do dafa gin jayegi.
        private void RefreshBalance()
        {
            if (_balanceValue == null) return;
            var party = _type == BillType.Wholesale ? SelectedParty() : null;
            if (party == null)
            {
                _prevBalance = null;
                _balanceValue.Text = "—";
                return;
            }
            try
            {
                decimal current = App.Db.PartyBalance(party.Id);
                _prevBalance = Calculator.PreviousBalance(current, _editOldDue,
                    _editPartyId.HasValue && _editPartyId.Value == party.Id);
                _balanceValue.Text = Ui.Rs(_prevBalance.Value);
            }
            catch (Exception ex)
            {
                _prevBalance = null;
                _balanceValue.Text = "—";
                SetStatus(Ui.FriendlyMessage(ex), true);
            }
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
                RefreshBalance();
                Recalc();
                SetStatus("Party ban gayi: " + values[0], false);
            }
            catch (Exception ex) { Ui.Err(ex); }
        }

        // ---------------- Lines ----------------
        private void AddMedicine(Medicine med)
        {
            // Lock for Sale (SeaSoft): locked dawai bill par
            // shamil hi nahi hogi — search ho ya barcode.
            if (med.LockForSale)
            {
                _duplicateSkip = null;
                SetStatus(med.Name + " Lock for Sale hai — ye dawai nahi bik sakti. Admin Medicine Edit (F3) se unlock kare to bikegi.", true);
                _search.FocusSearch();
                return;
            }
            bool wholesale = _type == BillType.Wholesale;
            // Duplicate (FAISAL): wahi dawai pehle se bill mein
            // hai to dobara add nahi hogi aur qty bhi khud nahi
            // barhegi. Purani row highlight karke bata den;
            // Enter dabayen to usi row ki qty par chale jayen
            // (fast skip), ya agli dawai likhen — search khaali
            // aur focus wahin hai, is liye rukna nahi parega.
            var billLines = new List<BillLine>();
            foreach (var existing in _lines) billLines.Add(existing.Line);
            int dupIndex = Calculator.IndexOfMedicine(billLines, med.Id);
            if (dupIndex >= 0)
            {
                var vm = _lines[dupIndex];
                _duplicateSkip = vm;
                _selected = dupIndex;
                HighlightSelection();
                if (vm.Row != null) vm.Row.BringIntoView();
                SetStatus("Pehle se bill mein hai — Enter dabayen, aage chalen. (" +
                    med.Name + ")", true);
                return;
            }
            _duplicateSkip = null;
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

            // FAISAL ka Enter flow: dawai add hotay hi focus hamesha
            // pehle Dabba (QTY-P) par — wholesale ho ya walk-in —
            // value selected, type karke badal saken. Phir Enter
            // tarteeb se aage: Dabba -> Loose -> RATE -> DISC ->
            // search, koi khaana skip nahi. Barcode Mode mein focus search par
            // hi rehta hai taake scanner se lagataar scan hota rahe —
            // warna agla barcode qty mein likha jayega.
            // Dispatcher par queue is liye ke SearchPicker.Pick handler ke
            // baad FocusSearch() chalata hai; ye us ke baad chal kar jeetega.
            if (_barcodeMode.IsChecked != true)
            {
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_lines.Contains(vm))
                        FocusLineBox(vm, vm.PackQtyBox);
                }), DispatcherPriority.Input);
            }
            else
            {
                // Barcode Mode mein focus search par rehta hai,
                // lekin nayi aakhri row phir bhi footer ke oopar
                // poori dikhni chahye.
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_rowsScroll != null)
                        _rowsScroll.ScrollToVerticalOffset(
                            _rowsScroll.ScrollableHeight);
                }), DispatcherPriority.Background);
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
            // Aakhri row par hon to poora neeche scroll kar den:
            // row footer ke oopar poori dikhe, aadhi kati ya
            // footer par charhi hui kabhi na lage (FAISAL).
            // Focus ke baad queue is liye ke WPF ka apna
            // bring-into-view is se pehle chal jaye.
            if (_lines.Count > 0 && vm == _lines[_lines.Count - 1])
                Dispatcher.BeginInvoke(new Action(delegate
                {
                    if (_rowsScroll != null)
                        _rowsScroll.ScrollToVerticalOffset(
                            _rowsScroll.ScrollableHeight);
                }), DispatcherPriority.Background);
        }

        private void RebuildRows()
        {
            _rowsPanel.Children.Clear();
            if (_lines.Count == 0)
            {
                var empty = Ui.Col(
                    Ui.T("Naya bill tayyar hai", 21, true),
                    Ui.T("Dawai ka naam likhen ya barcode scan karen — Ctrl+F dabayen", 15, false, Ui.Muted, true));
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
            // Free mein bhi tarteeb Dabba pehle, phir Loose
            // (Purchase ki tarah) — screen, Enter aur arrow
            // teeno isi tarteeb se chalen, koi skip nahi.
            vm.FreeBox = SmallBox(line.FreeQty.ToString(), 15, false);
            vm.FreeBox.Margin = new Thickness(_tier == 2 ? 3 : 4, 0, 0, 0);
            vm.FreeBox.ToolTip = "Free Dabba — bonus pack (muft), stock se katega";
            vm.FreeLooseBox = SmallBox(line.FreeLooseQty.ToString(), 15, false);
            vm.FreeLooseBox.Margin = new Thickness(4, 0, 0, 0);
            vm.FreeLooseBox.ToolTip = "Free Loose — muft loose units";
            var freePair = new Grid();
            freePair.ColumnDefinitions.Add(new ColumnDefinition());
            freePair.ColumnDefinitions.Add(new ColumnDefinition());
            Grid.SetColumn(vm.FreeBox, 0);
            Grid.SetColumn(vm.FreeLooseBox, 1);
            freePair.Children.Add(vm.FreeBox);
            freePair.Children.Add(vm.FreeLooseBox);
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
            // Delete (FAISAL): confirmation aye, ek Enter se
            // delete ho jaye (Haan pehle se select hota hai).
            if (!Ui.Confirm("'" + vm.Line.Name + "' ko bill se hatayen?")) return;
            if (_duplicateSkip == vm) _duplicateSkip = null;
            int idx = _lines.IndexOf(vm);
            _removedUndo.Push(new KeyValuePair<int, LineVm>(idx, vm));
            _removedRedo.Clear();
            _lines.Remove(vm);
            _selected = Math.Min(idx, _lines.Count - 1);
            RebuildRows();
            Recalc();
            SetStatus(vm.Line.Name + " bill se hata di. Ctrl+Z se wapis aa jayegi.", false);
            _search.FocusSearch();
        }

        public bool TryLocalUndo()
        {
            if (_removedUndo.Count == 0) return false;
            var item = _removedUndo.Pop();
            if (_lines.Contains(item.Value)) return true;
            _lines.Insert(Math.Min(item.Key, _lines.Count), item.Value);
            _removedRedo.Push(item);
            _selected = _lines.IndexOf(item.Value);
            RebuildRows();
            Recalc();
            SetStatus(item.Value.Line.Name + " bill mein wapis aa gayi.", false);
            return true;
        }

        public bool TryLocalRedo()
        {
            if (_removedRedo.Count == 0) return false;
            var item = _removedRedo.Pop();
            if (!_lines.Contains(item.Value)) return true;
            _lines.Remove(item.Value);
            _removedUndo.Push(item);
            _selected = Math.Min(item.Key, _lines.Count - 1);
            RebuildRows();
            Recalc();
            SetStatus(item.Value.Line.Name + " bill se phir hata di.", false);
            return true;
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

            _changeValue.FontSize = _changeValue.Text.Length <= 11 ? 22 : 18;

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
                    ? "Baqi " + Ui.Rs(due) + " khate me jayega."
                    : (due < 0 ? "Zyada paid: " + Ui.Rs(-due) + " khate me jama hoga." : "Poora paid — khata saaf.");
                // Total Balance preview: purana Balance + is bill
                // ka baqi. Party select na ho to khaana khaali.
                _totalBalanceValue.Text = _prevBalance.HasValue
                    ? Ui.Rs(Calculator.TotalBalance(_prevBalance.Value, t.Total, paid))
                    : "—";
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
            _removedUndo.Clear();
            _removedRedo.Clear();
            _duplicateSkip = null;
            _selected = -1;
            _draftId = 0;
            _editBillId = 0;
            _editBillNo = 0;
            _editBillDate = null;
            _editPartyId = null;
            _editOldDue = 0;
            _prevBalance = null;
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
            ResetInvoiceFields(null, null);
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
                long draftInvoiceNo;
                TryInvoiceNo(out draftInvoiceNo);
                _draftId = App.Db.SaveDraft(_draftId, _type,
                    party != null ? party.Name : _customer.Text.Trim(),
                    party != null ? (long?)party.Id : null,
                    _useAmount ? 0m : Ui.ParseDec(_discInput.Text),
                    _useAmount ? Ui.ParseDec(_discInput.Text) : 0m,
                    _useAmount, lines, 0m,
                    // Sirf custom number/date draft mein save ho —
                    // default ho to draft khulne par us waqt ka
                    // agla number / aaj ki date ayegi.
                    draftInvoiceNo != App.Db.NextBillNo()
                        ? (long?)draftInvoiceNo : null,
                    ChosenBillDate());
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
            long invoiceNo;
            if (!TryInvoiceNo(out invoiceNo))
            { BadInput(_invoiceNo, "Invoice number sahi likhen (maslan 10005)."); return false; }
            if (_billDate == null || !_billDate.SelectedDate.HasValue)
            {
                SetStatus("Bill ki date chunen.", true);
                if (_billDate != null) _billDate.Focus();
                return false;
            }
            try
            {
                if (App.Db.BillNoExists(invoiceNo, _editBillId))
                {
                    BadInput(_invoiceNo,
                        "Invoice #" + invoiceNo + " pehle se mojood hai — doosra number likhen.");
                    return false;
                }
            }
            catch { }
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
            long invoiceNo;
            TryInvoiceNo(out invoiceNo);
            // Draft se bill bana ho to draft delete bhi bill
            // wali transaction mein (atomic) — bill ke baad
            // draft reh jane se dobara bill ban sakta tha.
            var bill = _editBillId != 0
                ? (_draftId != 0
                    ? App.Db.UpdateBillFromDraft(_draftId, _editBillId, _type, customer,
                        party != null ? (long?)party.Id : null, App.UserName, lines,
                        _useAmount ? 0m : disc, _useAmount ? disc : 0m, _useAmount, cash, paid,
                        0m, invoiceNo, ChosenBillDate())
                    : App.Db.UpdateBill(_editBillId, _type, customer,
                        party != null ? (long?)party.Id : null, App.UserName, lines,
                        _useAmount ? 0m : disc, _useAmount ? disc : 0m, _useAmount, cash, paid,
                        0m, invoiceNo, ChosenBillDate()))
                : (_draftId != 0
                    ? App.Db.SaveBillFromDraft(_draftId, _type, customer,
                        party != null ? (long?)party.Id : null, App.UserName, lines,
                        _useAmount ? 0m : disc, _useAmount ? disc : 0m, _useAmount, cash, paid,
                        0m, invoiceNo, ChosenBillDate())
                    : App.Db.SaveBill(_type, customer,
                        party != null ? (long?)party.Id : null, App.UserName, lines,
                        _useAmount ? 0m : disc, _useAmount ? disc : 0m, _useAmount, cash, paid,
                        0m, invoiceNo, ChosenBillDate()));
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

        // F9 (F6 bhi, FAISAL 2026-12-15): select dawai sab
        // WHOLESALERS ko kis ko kitne rate par lagayi — party
        // select karna zaroori nahi, walk-in sale history mein
        // shamil nahi. Chuna rate is bill ki row par lag jata
        // hai.
        public void RateHistory()
        {
            if (_selected < 0 || _selected >= _lines.Count)
            {
                Ui.Err("Pehle bill ki koi row select karen (↑↓), phir F9 dabayen.");
                return;
            }
            var vm = _lines[_selected];
            var chosen = Dialogs.RateHistory(vm.Line.MedicineId, vm.Line.Name);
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
            SetStatus(vm.Line.Name + " par " + chosen.WhoText + " wala rate " + Ui.Rs(chosen.Rate) + " lag gaya.", false);
            _search.FocusSearch();
        }

        // F3 (FAISAL): sale mein select ki hui dawai ki direct
        // edit — rates waghaira yahin badal len, Medicines screen
        // par jana na pare. Save ho to is bill ki us dawai wali
        // har row par naya rate/discount/GST khud lag jata hai.
        public void EditSelectedMedicine()
        {
            // Search list mein highlight dawai pehle, warna bill row.
            Medicine med = _search.HighlightedMedicine;
            if (med == null)
            {
                if (_selected < 0 || _selected >= _lines.Count)
                {
                    Ui.Err("Pehle dawai select karen (search list ya bill ki row ↑↓), phir F3 dabayen.");
                    return;
                }
                med = _lines[_selected].Med;
                if (med == null) med = new Medicine { Id = _lines[_selected].Line.MedicineId };
            }
            if (med.Name == null)
            {
                try { med = App.Db.GetMedicine(med.Id); }
                catch (Exception ex) { Ui.Err(ex); return; }
            }
            if (med == null)
            {
                Ui.Err("Ye dawai ab list mein nahi hai — edit nahi ho sakti.");
                return;
            }
            if (!Dialogs.EditMedicine(med)) { _search.FocusSearch(); return; }
            Medicine fresh;
            try { fresh = App.Db.GetMedicine(med.Id); }
            catch (Exception ex) { Ui.Err(ex); return; }
            if (fresh == null) { _search.FocusSearch(); return; }
            bool wholesale = _type == BillType.Wholesale;
            decimal rate = wholesale ? fresh.WholesaleRate : fresh.RetailRate;
            if (rate <= 0) rate = wholesale ? fresh.RetailRate : fresh.WholesaleRate;
            foreach (var row in _lines)
            {
                if (row.Line.MedicineId != fresh.Id) continue;
                row.Med = fresh;
                row.Line.Name = fresh.Name;
                row.Line.Pack = fresh.Pack;
                row.Line.UnitsPerPack = Math.Max(1, fresh.UnitsPerPack);
                row.Line.Rate = rate;
                row.Line.DiscountPct = fresh.DiscountPct;
                row.Line.DiscountPct2 = fresh.DiscountPct2;
                row.Line.GstPct = fresh.GstPct;
                row.Line.SalesTaxPerUnit = fresh.SalesTaxPerUnit;
                row.Line.CostPerUnit = Calculator.PerUnitRate(
                    fresh.CostRate, Math.Max(1, fresh.UnitsPerPack));
            }
            RebuildRows();
            Recalc();
            SetStatus(fresh.Name + " edit ho gayi — naya rate bill par lag gaya.", false);
            _search.FocusSearch();
        }

        // F8 (FAISAL 2026-12-15): select dawai hamen kitne ki
        // aayi hui hai — sirf purchase cost history (TP,
        // discount, net rate). Walk-in/Wholesale dono mein
        // chalta hai, party ki zaroorat nahi.
        public void AllRateHistory()
        {
            Medicine med = _search.HighlightedMedicine;
            if (med != null)
            {
                Dialogs.MedicineRateHistory(med.Id, med.Name);
                _search.FocusSearch();
                return;
            }
            if (_selected < 0 || _selected >= _lines.Count)
            {
                Ui.Err("Pehle dawai select karen (search list ya bill ki row ↑↓), phir F8 dabayen.");
                return;
            }
            var vm = _lines[_selected];
            Dialogs.MedicineRateHistory(vm.Line.MedicineId, vm.Line.Name);
            _search.FocusSearch();
        }

        // Load draft / last-bill copy into the billing screen.
        public void LoadBill(BillType type, string customer, long? partyId, decimal discountPct,
            IList<BillLine> lines, long draftId, string note,
            decimal discountAmount = 0m, bool discountUseAmount = false,
            decimal gstPct = 0m, long? invoiceNo = null,
            DateTime? billDate = null)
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
            ResetInvoiceFields(invoiceNo, billDate);
            UpdateTypeUi();
            if (partyId.HasValue) LoadParties(partyId);
            RefreshBalance();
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
            _editBillDate = bill.Date;
            _editPartyId = bill.PartyId;
            _editOldDue = bill.Total - bill.Paid;
            ResetInvoiceFields(bill.BillNo, bill.Date);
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
            // Delete button (FAISAL): current select dawai ki
            // row ke kisi khaane mein hon to Delete dabane se
            // wahi dawai bill se hate — confirmation ayegi,
            // ek Enter se delete. Search/header khaanon mein
            // Delete likhai ka hi rahega.
            if (e.Key == Key.Delete && e.OriginalSource is TextBox)
            {
                var srcBox = (TextBox)e.OriginalSource;
                foreach (var vm in _lines)
                {
                    if (srcBox == vm.PackQtyBox || srcBox == vm.LooseQtyBox ||
                        srcBox == vm.RateBox || srcBox == vm.DiscBox ||
                        srcBox == vm.Disc2Box || srcBox == vm.FreeBox ||
                        srcBox == vm.FreeLooseBox || srcBox == vm.GstBox)
                    {
                        SelectLine(vm);
                        RemoveLine(vm);
                        e.Handled = true;
                        return;
                    }
                }
            }
            // Duplicate dawai ka fast skip (FAISAL): "pehle se
            // bill mein hai" ke baad search khaali hai; Enter
            // dabayen to usi purani row ki qty par chale jayen,
            // phir Enter flow wahan se aage (rate/discount/
            // search) waisa hi chalega. Agli dawai likhna shuru
            // kar den to ye pending khud khatam — search mein
            // text ho to ye Enter search ka hi hai. Barcode
            // Mode mein Enter sirf message saaf karta hai, focus
            // search par rehta hai taake scan na ruke.
            if (e.Key == Key.Enter && _duplicateSkip != null)
            {
                var searchBox = e.OriginalSource as TextBox;
                if (searchBox != null &&
                    (searchBox.Tag as string) == "search" &&
                    searchBox.Text.Trim().Length == 0)
                {
                    var vm = _duplicateSkip;
                    _duplicateSkip = null;
                    e.Handled = true;
                    if (_barcodeMode.IsChecked == true || !_lines.Contains(vm))
                    {
                        SetStatus("", false);
                        _search.FocusSearch();
                    }
                    else
                    {
                        SetStatus(vm.Line.Name +
                            " — qty yahin badal len, Enter se aage chalen.", false);
                        FocusLineBox(vm, vm.PackQtyBox);
                    }
                    return;
                }
            }
            // FAISAL ka Enter flow bill rows mein, dono modes mein
            // ek hi tarteeb: Dabba (QTY-P) par Enter = Loose
            // (QTY-L), Loose par Enter = RATE, RATE par Enter =
            // DISC, phir DISC2 -> Free Dabba -> Free Loose ->
            // GST -> search. Pehle walk-in mein focus Loose se
            // shuru hota tha, Enter left wale Dabba par le jata
            // tha aur phir sath wala Loose skip karke RATE par
            // nikal jata tha — FAISAL ne kaha pehle Dabba aye
            // aur tarteeb se jaye, koi khaana skip na ho.
            // Ye AttachArrowNav se pehle chalta hai (Preview tunnel), is
            // liye Handled karne par arrow-nav wala "agla field" nahi
            // chalega. Down/Up arrow aur Tab waisay hi hain.
            if (e.Key == Key.Enter && e.OriginalSource is TextBox)
            {
                var src = (TextBox)e.OriginalSource;
                foreach (var vm in _lines)
                {
                    if (src == vm.PackQtyBox)
                    {
                        FocusLineBox(vm, vm.LooseQtyBox);
                        e.Handled = true;
                        return;
                    }
                    if (src == vm.LooseQtyBox)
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
                    if (src == vm.Disc2Box || src == vm.FreeBox)
                    {
                        FocusLineBox(vm, src == vm.Disc2Box ? vm.FreeBox : vm.FreeLooseBox);
                        e.Handled = true;
                        return;
                    }
                    if (src == vm.FreeLooseBox)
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
            if (e.Key == Key.Delete && _selected >= 0 && _selected < _lines.Count &&
                !inText)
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
        // ---------------- Voice Assistant (FAISAL) ----------------
        // Boli hui baat yahan screen par hoti dikhti hai: mode
        // badle, dawai row bane, khaane bharen, total badle —
        // bilkul jese keyboard/mouse se ho raha ho. Jis field
        // ki baat na hui ho wo haath nahi lagta (skip / 0).
        public bool VoiceWholesale { get { return _type == BillType.Wholesale; } }
        public int VoiceLineCount { get { return _lines.Count; } }
        public string VoiceTotalText { get { return Ui.Rs(Totals().Total); } }

        public string VoiceSetMode(string mode)
        {
            SetType(mode == "Wholesale" ? BillType.Wholesale : BillType.WalkIn);
            return mode == "Wholesale" ? "Wholesale mode lag gaya."
                                       : "Retail mode lag gaya.";
        }

        private void VoiceApplyFields(LineVm vm, VoiceCommand cmd, bool isNew)
        {
            bool wholesale = _type == BillType.Wholesale;
            if (cmd.BareQty && cmd.Dabba.HasValue && !cmd.Loose.HasValue)
            {
                // "panadol 2" — wholesale mein 2 dabba, retail
                // mein 2 loose (aam bol chal).
                if (wholesale) { vm.Line.PackQty = cmd.Dabba.Value; vm.Line.LooseQty = 0; }
                else { vm.Line.LooseQty = cmd.Dabba.Value; vm.Line.PackQty = 0; }
            }
            else
            {
                if (cmd.Dabba.HasValue)
                {
                    vm.Line.PackQty = cmd.Dabba.Value;
                    if (isNew && !cmd.Loose.HasValue) vm.Line.LooseQty = 0;
                }
                if (cmd.Loose.HasValue)
                {
                    vm.Line.LooseQty = cmd.Loose.Value;
                    if (isNew && !cmd.Dabba.HasValue) vm.Line.PackQty = 0;
                }
            }
            if (cmd.Rate.HasValue) vm.Line.Rate = cmd.Rate.Value;
            if (cmd.Disc1.HasValue) vm.Line.DiscountPct = cmd.Disc1.Value;
            if (cmd.Disc2.HasValue) vm.Line.DiscountPct2 = cmd.Disc2.Value;
            if (cmd.FreeDabba.HasValue) vm.Line.FreeQty = cmd.FreeDabba.Value;
            if (cmd.FreeLoose.HasValue) vm.Line.FreeLooseQty = cmd.FreeLoose.Value;
            if (cmd.Gst.HasValue) vm.Line.GstPct = cmd.Gst.Value;
            // Khaane screen par bhi wahi dikhen jo bola gaya.
            _suppressRecalc = true;
            if (vm.PackQtyBox != null) vm.PackQtyBox.Text = vm.Line.PackQty.ToString();
            if (vm.LooseQtyBox != null) vm.LooseQtyBox.Text = vm.Line.LooseQty.ToString();
            if (vm.RateBox != null) vm.RateBox.Text = Ui.DecText(vm.Line.Rate);
            if (vm.DiscBox != null) vm.DiscBox.Text = Ui.DecText(vm.Line.DiscountPct);
            if (vm.Disc2Box != null) vm.Disc2Box.Text = Ui.DecText(vm.Line.DiscountPct2);
            if (vm.FreeBox != null) vm.FreeBox.Text = vm.Line.FreeQty.ToString();
            if (vm.FreeLooseBox != null) vm.FreeLooseBox.Text = vm.Line.FreeLooseQty.ToString();
            if (vm.GstBox != null)
                vm.GstBox.Text = vm.Line.GstPct > 0 ? Ui.DecText(vm.Line.GstPct) : "";
            _suppressRecalc = false;
            SelectLine(vm);
            if (vm.Row != null) vm.Row.BringIntoView();
            Recalc();
        }

        public string VoiceAddMedicine(Medicine med, VoiceCommand cmd)
        {
            if (cmd.Mode == "Wholesale" || cmd.Mode == "Retail")
                VoiceSetMode(cmd.Mode);
            foreach (var existing in _lines)
            {
                if (existing.Line.MedicineId == med.Id)
                {
                    // Duplicate rule waisa hi: dobara row nahi,
                    // lekin jo bola gaya wo usi row par lag jaye.
                    VoiceApplyFields(existing, cmd, false);
                    string msg = med.Name + " pehle se bill mein thi — " +
                        "boli hui tabdeeli usi row par lag gayi. Total " +
                        VoiceTotalText + ".";
                    SetStatus(msg, false);
                    return msg;
                }
            }
            int before = _lines.Count;
            AddMedicine(med);
            if (_lines.Count == before)
                return med.Name + " bill mein shamil nahi hui (Lock for Sale?).";
            var vm = _lines[_lines.Count - 1];
            VoiceApplyFields(vm, cmd, true);
            string done = med.Name + " bill mein shamil ho gayi. Total " +
                          VoiceTotalText + ".";
            SetStatus(done, false);
            return done;
        }

        public string VoiceSetLineFields(VoiceCommand cmd)
        {
            if (_lines.Count == 0)
                return "Bill khaali hai — pehle dawai bolen, phir ye tabdeeli hogi.";
            // "sab par discount" — har row par lagega.
            if (cmd.Text == "sab")
            {
                foreach (var line in _lines)
                    VoiceApplyFields(line, cmd, false);
                string allMsg = "Sab dawaiyon par tabdeeli lag gayi. Total " +
                                VoiceTotalText + ".";
                SetStatus(allMsg, false);
                return allMsg;
            }
            var vm = _selected >= 0 && _selected < _lines.Count
                ? _lines[_selected] : _lines[_lines.Count - 1];
            VoiceApplyFields(vm, cmd, false);
            string msg = vm.Line.Name + " par tabdeeli lag gayi. Total " +
                         VoiceTotalText + ".";
            SetStatus(msg, false);
            return msg;
        }

        public string VoiceDeleteLine(string name)
        {
            if (_lines.Count == 0) return "Bill khaali hai, hatane ko kuch nahi.";
            LineVm target = null;
            if (!string.IsNullOrWhiteSpace(name))
            {
                double best = 0.55;
                foreach (var vm in _lines)
                {
                    double score = VoiceMatcher.Score(name, vm.Line.Name);
                    if (score > best) { best = score; target = vm; }
                }
                if (target == null)
                    return "'" + name + "' bill mein nahi mili, kuch nahi hataya.";
            }
            else
                target = _selected >= 0 && _selected < _lines.Count
                    ? _lines[_selected] : _lines[_lines.Count - 1];
            string medName = target.Line.Name;
            RemoveLine(target); // confirmation ayegi, Enter = Haan
            return _lines.Contains(target)
                ? medName + " nahi hatayi gayi."
                : medName + " bill se hat gayi. Ctrl+Z ya 'undo' bolen to wapis.";
        }

        // Party naam se: mile to select, na mile to qareebi
        // naam wapis (App poochega). Khud nayi party nahi
        // banegi — ghalat khata khulna nuqsan hai.
        public string VoiceSetParty(string name, out List<string> near)
        {
            near = new List<string>();
            if (_type != BillType.Wholesale) VoiceSetMode("Wholesale");
            LoadParties(null);
            var parties = App.Db.ListParties();
            Party best = null; double bestScore = 0, second = 0;
            foreach (var party in parties)
            {
                double score = VoiceMatcher.Score(name, party.Name);
                if (score > bestScore)
                { second = bestScore; bestScore = score; best = party; }
                else if (score > second) second = score;
                if (score >= 0.5) near.Add(party.Name);
            }
            if (best != null && bestScore >= 0.72 && bestScore - second >= 0.08)
            {
                LoadParties(best.Id);
                OnPartyChanged();
                string msg = "Party lag gayi: " + best.Name +
                    " — purana Balance " + Ui.Rs(App.Db.PartyBalance(best.Id)) + ".";
                SetStatus(msg, false);
                return msg;
            }
            return null;
        }

        // Voice context: print/save se pehle rukawat kya hai?
        // "party" = wholesale hai magar party nahi chuni;
        // "empty" = bill khaali; null = koi rukawat nahi.
        // Voice pehle ye pooch kar agla jumla usi sawal ka
        // jawab samjhega, modal error nahi ayega.
        public string VoiceBillBlocker()
        {
            if (CurrentLines().Count == 0) return "empty";
            if (_type == BillType.Wholesale && SelectedParty() == null)
                return "party";
            return null;
        }

        public bool VoiceIsWholesale
        {
            get { return _type == BillType.Wholesale; }
        }

        // Retail mein "customer ka naam Ali likh do" — naam
        // wale khaane mein jayega, wholesale party nahi banegi.
        public string VoiceSetCustomerName(string name)
        {
            _customer.Text = name;
            Recalc();
            string msg = "Customer ka naam lag gaya: " + name + ".";
            SetStatus(msg, false);
            return msg;
        }

        // "nayi party banao X" wazeh hukm par hi nayi party
        // banegi; pehle se ho to wohi select ho jayegi.
        public string VoiceCreateParty(string name)
        {
            List<string> near;
            string existing = VoiceSetParty(name, out near);
            if (existing != null) return existing;
            long id = App.Db.SaveParty(0, name, "", 0m);
            if (_type != BillType.Wholesale) VoiceSetMode("Wholesale");
            LoadParties(id);
            OnPartyChanged();
            string msg = "Nayi party ban gayi: " + name +
                " — purana Balance " + Ui.Rs(App.Db.PartyBalance(id)) + ".";
            SetStatus(msg, false);
            return msg;
        }

        public string VoiceSetCash(decimal amount)
        {
            _cash.Text = Ui.DecText(amount);
            Recalc();
            return "Cash mila " + Ui.Rs(amount) + " lag gaya. Total " +
                   VoiceTotalText + ".";
        }

        public string VoiceSetPaid(decimal amount)
        {
            _paid.Text = Ui.DecText(amount);
            _paidTouched = true;
            Recalc();
            return "Paid " + Ui.Rs(amount) + " lag gaya. Total " +
                   VoiceTotalText + ".";
        }

        public string VoiceSetBillDiscount(decimal amount, bool percent)
        {
            _useAmount = !percent;
            _discPctBtn.SetResourceReference(StyleProperty,
                percent ? "PrimaryBtn" : "GhostBtn");
            _discRsBtn.SetResourceReference(StyleProperty,
                percent ? "GhostBtn" : "PrimaryBtn");
            _discInput.Text = Ui.DecText(amount);
            Recalc();
            return "Poore bill par discount " +
                   (percent ? Ui.DecText(amount) + "%" : Ui.Rs(amount)) +
                   " lag gaya. Total " + VoiceTotalText + ".";
        }

    }
}
