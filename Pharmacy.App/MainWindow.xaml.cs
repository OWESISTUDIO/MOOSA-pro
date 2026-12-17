using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Pharmacy.App.Views;
using Pharmacy.Core;

namespace Pharmacy.App
{
    public partial class MainWindow : Window
    {
        private ContentControl _host;
        private TextBlock _shopName, _brandSuffix, _clockTime, _clockDate;
        private readonly Dictionary<string, UserControl> _views = new Dictionary<string, UserControl>();
        private readonly Dictionary<string, Button> _navBtns = new Dictionary<string, Button>();
        private string _current = "";
        private BillingView _billing;
        private bool _todaySaleOpen;
        private Button _undoBtn, _redoBtn;
        private VoiceAssistant _voice;
        private Button _voiceBtn;
        private Border _toast;
        private TextBlock _toastText;
        private DispatcherTimer _toastTimer;
        private bool _undoCloseScheduled;
        private static MainWindow _instance;
        private static bool _undoKeysRegistered;

        public MainWindow()
        {
            InitializeComponent();
            Title = App.WindowTitle;
#if NORDIC_PREVIEW
            Title += "   •   PREVIEW";
#endif
            _instance = this;
            RegisterUndoKeys();
            Build();
            ShowView("Billing");
            RefreshUndoButtons();
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(20) };
            timer.Tick += delegate { TickClock(); };
            timer.Start();
            TickClock();
            Closing += delegate(object s, System.ComponentModel.CancelEventArgs e)
            {
                // Adhoora bill ho to band karne se pehle poochh len.
                if (!_loggingOut && _billing != null && _billing.HasUnsavedBill &&
                    !Ui.Confirm("Billing mein adhoora bill hai jo save nahi hua.\n" +
                                "Software band karen? (bill khatam ho jayega — Draft F4 se save kar sakte hain)"))
                    e.Cancel = true;
            };
            Closed += delegate
            {
                // Voice ka sunne wala thread peeche na chalta
                // rahe — band hoti window par wohi crash ki
                // wajah ban sakta tha.
                try { if (_voice != null) _voice.TurnOff(); } catch { }
                // Logout path reopens login itself; plain close = exit app.
                if (!_loggingOut) Application.Current.Shutdown();
            };
        }

        private bool _loggingOut;

        public void RefreshShopName()
        {
            // Naam optional: khaali ho to top bar mein sirf MOOSApro.
            _shopName.Text = App.PharmacyDisplayName;
            _shopName.ToolTip = App.PharmacyDisplayName;
            if (_brandSuffix != null)
                _brandSuffix.Text = string.IsNullOrWhiteSpace(App.PharmacyName)
                    ? "   Billing Counter" : "   MOOSApro · Billing Counter";
            Title = App.WindowTitle;
#if NORDIC_PREVIEW
            Title += "   •   PREVIEW";
#endif
        }

        private void TickClock()
        {
            _clockTime.Text = DateTime.Now.ToString("h:mm tt");
            _clockDate.Text = DateTime.Now.ToString("ddd, d MMM yyyy");
        }

        private void Build()
        {
            var root = new DockPanel { Background=Ui.Bg };
            Root.Children.Add(root);

            // ---------- Top bar: patli si patti, sirf zaroori cheezen ----------
            // FAISAL: green patti zyada jagah leti thi; Admin/Logout/About
            // yahan na dikhao; activation banner bhi nahi — chhota chip bas.
            var top = new Border
            {
                Background = new LinearGradientBrush(Ui.Teal800.Color, Ui.Teal800.Color, 0),
                Padding = new Thickness(14, 3, 14, 3)
            };
            var topGrid = new Grid();
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            topGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            var mark = new Border
            {
                Width = 28, Height = 28,
                Background = Ui.White,
                CornerRadius = new CornerRadius(8),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.T("+", 17, true, Ui.Teal700)
            };
            ((TextBlock)mark.Child).HorizontalAlignment = HorizontalAlignment.Center;
            _shopName = Ui.T(App.PharmacyDisplayName, 16.5, true, Ui.White);
            // Lamba naam + trial chip mil kar clock/user ko right se
            // kaat dete thay (1093 logical width) — naam sikure,
            // poora naam tooltip mein hai.
            _shopName.MaxWidth = 220;
            _shopName.TextTrimming = TextTrimming.CharacterEllipsis;
            _shopName.ToolTip = App.PharmacyDisplayName;
            _brandSuffix = Ui.T(string.IsNullOrWhiteSpace(App.PharmacyName)
                ? "   Billing Counter" : "   MOOSApro · Billing Counter",
                11.5, false, Ui.OnTealMuted);
            _brandSuffix.MaxWidth = 150;
            _brandSuffix.TextTrimming = TextTrimming.CharacterEllipsis;
            var brandText = Ui.Row(_shopName, _brandSuffix);
            brandText.Margin = new Thickness(9, 0, 0, 0);
            brandText.VerticalAlignment = VerticalAlignment.Center;
            var brand = Ui.Row(mark, brandText);
            brand.VerticalAlignment = VerticalAlignment.Center;
            topGrid.Children.Add(brand);

            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };

            // Trial/license: banner nahi, sirf chhota sa chip (click = activation).
            var lic = LicenseGate.Current;
            if (lic != null && (lic.Status == LicenseStatus.Trial || lic.WarnExpiring))
            {
                var chip = Ui.Btn(
                    (lic.Status == LicenseStatus.Trial ? "Trial · " : "License · ") + lic.DaysLeft + " din",
                    // ChipBtn: hover/press sirf opacity hai, is liye
                    // amber text har halat mein parha jata hai
                    // (GhostBtn ka dark press local text ko ghayab
                    // kar deta tha).
                    "ChipBtn");
                chip.Background = Ui.AmberBg;
                chip.Foreground = Ui.B("#8A5A08");
                chip.FontSize = 12;
                chip.MinHeight = 24;
                chip.Padding = new Thickness(10, 2, 10, 3);
                chip.Margin = new Thickness(0, 0, 14, 0);
                chip.VerticalAlignment = VerticalAlignment.Center;
                chip.ToolTip = LicenseGate.StatusText(lic) + " Activation ke liye click karen.";
                chip.Click += delegate { new ActivationWindow(true).ShowDialog(); };
                right.Children.Add(chip);
            }

            // Undo / Redo (FAISAL: poore software mein) — chhote
            // chip button, tooltip mein likha ayega ke kya wapis
            // hoga. Ctrl+Z / Ctrl+Y bhi chalta hai.
            _undoBtn = Ui.Btn("↩ Undo", "ChipBtn");
            _redoBtn = Ui.Btn("↪ Redo", "ChipBtn");
            foreach (var b in new[] { _undoBtn, _redoBtn })
            {
                b.FontSize = 12;
                b.MinHeight = 24;
                b.Padding = new Thickness(10, 2, 10, 3);
                b.Margin = new Thickness(0, 0, 6, 0);
                b.VerticalAlignment = VerticalAlignment.Center;
                b.Focusable = false;
            }
            _redoBtn.Margin = new Thickness(0, 0, 14, 0);
            _undoBtn.Click += delegate { DoUndo(); };
            _redoBtn.Click += delegate { DoRedo(); };
            // Voice Assistant (FAISAL: Jarvis tarz) — bolen,
            // kaam screen par hota dikhe. Ctrl+M bhi.
            _voiceBtn = Ui.Btn("🎙 Voice", "ChipBtn");
            _voiceBtn.FontSize = 12;
            _voiceBtn.MinHeight = 24;
            _voiceBtn.Padding = new Thickness(10, 2, 10, 3);
            _voiceBtn.Margin = new Thickness(0, 0, 6, 0);
            _voiceBtn.VerticalAlignment = VerticalAlignment.Center;
            _voiceBtn.Focusable = false;
            _voiceBtn.ToolTip = "Voice Assistant — Urdu mein bolen, kaam screen par hoga (Ctrl+M)";
            _voiceBtn.Click += delegate { ToggleVoice(); };
            right.Children.Add(_voiceBtn);
            right.Children.Add(_undoBtn);
            right.Children.Add(_redoBtn);

            _clockTime = Ui.T("", 14, true, Ui.White);
            _clockDate = Ui.T("", 11.5, false, Ui.OnTealMuted);
            _clockDate.Margin = new Thickness(7, 0, 0, 0);
            var clock = Ui.Row(_clockTime, _clockDate);
            clock.Margin = new Thickness(0, 0, 14, 0);
            clock.VerticalAlignment = VerticalAlignment.Center;
            right.Children.Add(clock);

            // Avatar/name par click = chhota menu (Shortcuts, About, Logout).
            var initials = App.UserName.Length >= 2 ? App.UserName.Substring(0, 2).ToUpperInvariant()
                : App.UserName.ToUpperInvariant();
            var avatar = new Border
            {
                Width = 28, Height = 28,
                Background = Ui.Mint100,
                CornerRadius = new CornerRadius(14),
                VerticalAlignment = VerticalAlignment.Center,
                Child = Ui.T(initials, 12, true, Ui.Teal800)
            };
            ((TextBlock)avatar.Child).HorizontalAlignment = HorizontalAlignment.Center;
            var userLabel = Ui.T(App.UserName + "  ▾", 13.5, true, Ui.White);
            userLabel.MaxWidth = 110;
            userLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            userLabel.Margin = new Thickness(8, 0, 0, 0);
            var userBtn = new Border
            {
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 3, 6, 3),
                Cursor = Cursors.Hand,
                // Keyboard se bhi Logout tak rasta: Tab se yahan ayen,
                // Enter/Space se menu khule (pehle sirf mouse tha).
                Focusable = true,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = App.UserName + " (" + (App.IsAdmin ? "Admin" : "User") +
                          ") — menu ke liye click ya Enter",
                Child = Ui.Row(avatar, userLabel)
            };
            var menu = new ContextMenu();
            var head = new MenuItem
            {
                Header = App.UserName + "  ·  " + (App.IsAdmin ? "Admin" : "User"),
                IsEnabled = false, FontSize = 13.5, FontWeight = FontWeights.Bold
            };
            menu.Items.Add(head);
            menu.Items.Add(new Separator());
            var mShortcuts = new MenuItem { Header = "⌨  Shortcuts  (F1)" };
            mShortcuts.Click += delegate { ShowShortcuts(); };
            menu.Items.Add(mShortcuts);
            var mAbout = new MenuItem { Header = "About MOOSApro" };
            mAbout.Click += delegate
            {
                Ui.Info("MOOSApro\nPharmacy billing, stock aur khata software." +
                        (string.IsNullOrWhiteSpace(App.PharmacyName)
                            ? "" : "\n\n" + App.PharmacyName) +
                        (string.IsNullOrEmpty(App.PharmacyAddress) ? "" : "\n" + App.PharmacyAddress) +
                        (string.IsNullOrEmpty(App.PharmacyPhone) ? "" : "\nPhone: " + App.PharmacyPhone) +
                        "\n\nOffline bhi chalega — data isi computer par mehfooz hai.");
            };
            menu.Items.Add(mAbout);
            menu.Items.Add(new Separator());
            var mLogout = new MenuItem { Header = "Logout" };
            mLogout.Click += delegate { Logout(true); };
            menu.Items.Add(mLogout);
            userBtn.ContextMenu = menu;
            Action openUserMenu = delegate
            {
                menu.PlacementTarget = userBtn;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
            };
            userBtn.MouseEnter += delegate { userBtn.Background = Ui.Teal700; };
            userBtn.MouseLeave += delegate
            {
                if (!userBtn.IsKeyboardFocused)
                    userBtn.Background = Brushes.Transparent;
            };
            userBtn.MouseLeftButtonUp += delegate { openUserMenu(); };
            userBtn.GotKeyboardFocus += delegate
            {
                userBtn.Background = Ui.Teal700;
                userBtn.BorderBrush = Ui.White;
            };
            userBtn.LostKeyboardFocus += delegate
            {
                userBtn.Background = Brushes.Transparent;
                userBtn.BorderBrush = Brushes.Transparent;
            };
            userBtn.KeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter || e.Key == Key.Space)
                { openUserMenu(); e.Handled = true; }
            };
            right.Children.Add(userBtn);

            Grid.SetColumn(right, 2);
            topGrid.Children.Add(right);
            top.Child = topGrid;
            DockPanel.SetDock(top, Dock.Top);
            root.Children.Add(top);

            // ---------- Top nav (FAISAL: side tabs upar laga do, screen badi
            // aur clean ho) — content ko ab poori chaudai milti hai ----------
            var nav = new Border
            {
                Background = Ui.Teal800,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(0, 0, 0, 1),
                Padding = new Thickness(10, 2, 10, 2)
            };
            var navPanel = new StackPanel { Orientation = Orientation.Horizontal };
            AddNav(navPanel, "Billing", "Billing");
            AddNav(navPanel, "Drafts", "Drafts");
            AddNav(navPanel, "Previous", "Previous Bills");
            AddNav(navPanel, "Medicines", "Medicines & Stock");
            if (App.IsAdmin)
            {
                // Admin tabs halki si lakeer se alag — clutter nahi
                navPanel.Children.Add(new Border
                {
                    Width = 1, Background = Ui.Line,
                    Margin = new Thickness(8, 5, 8, 5)
                });
                AddNav(navPanel, "Purchases", "Purchases");
                AddNav(navPanel, "Suppliers", "Suppliers");
                AddNav(navPanel, "Parties", "Parties (Khata)");
                AddNav(navPanel, "Reports", "Reports");
                AddNav(navPanel, "Admin", "Admin / Settings");
            }
            nav.Child = new Viewbox { HorizontalAlignment = HorizontalAlignment.Left, StretchDirection = StretchDirection.DownOnly, Child = navPanel };
            DockPanel.SetDock(nav, Dock.Top);
            root.Children.Add(nav);

            _host = new ContentControl { Background = Ui.Bg };
            root.Children.Add(_host);

            // Undo/Redo ka chhota sa message neeche — modal nahi,
            // kaam roke baghair khud ghayab ho jata hai.
            _toastText = Ui.T("", 13.5, true, Ui.White);
            _toast = new Border
            {
                Background = Ui.Teal800,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(16, 9, 16, 10),
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(0, 0, 0, 22),
                Visibility = Visibility.Collapsed,
                IsHitTestVisible = false,
                Child = _toastText
            };
            Root.Children.Add(_toast);
            _voice = new VoiceAssistant(this);
            Root.Children.Add(_voice.Panel);
            _toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
            _toastTimer.Tick += delegate { _toastTimer.Stop(); _toast.Visibility = Visibility.Collapsed; };

            PreviewKeyDown += OnGlobalKey;
        }

        // Shortcuts are hidden by default (FAISAL: neeche wala bar always na
        // dikhao) — F1 ya top-bar button se ye panel khulta hai, Esc se band.
        public void ToggleVoice()
        {
            if (_voice == null) return;
            _voice.Toggle();
            _voiceBtn.Content = _voice.IsOn ? "🎙 Voice ON" : "🎙 Voice";
        }

        public void VoiceShowShortcuts() { ShowShortcuts(); }

        public void VoiceSearchMedicines(string query)
        {
            UserControl view;
            var mv = _views.TryGetValue("Medicines", out view)
                ? view as MedicinesStockView : null;
            if (mv != null) mv.SetSearch(query);
        }

        private void ShowShortcuts()
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.T("Keyboard Shortcuts", 20, true, Ui.Ink));
            panel.Children.Add(Ui.T("Shortcuts active screen ke hisaab se badalte hain.",
                13.5, false, Ui.Muted, true));

            AddShortcutGroup(panel, "Purchases", new[]
            {
                new[]{"Ctrl+F / F4 / F6","Search / Supplier / Paid"},
                new[]{"F2","Purani Purchases / Hold mein select purchase kholen (Modify / Open); Nayi Purchase mein pehli row ki qty"},
                new[]{"F3","Select dawai ki Edit (rates waghaira) — sirf Nayi Purchase mein"},
                new[]{"F8","Purchase History (dawai kitne ki aayi, TP) — sirf Nayi Purchase mein"},
                new[]{"F12 / Ctrl+S","Save Purchase — sirf Nayi Purchase mein (Purani/Hold par message ayega)"},
                new[]{"Esc","Purani Purchases / Hold se wapis Nayi Purchase; khula dropdown pehle band"},
                new[]{"Del / Ctrl+Del","Select dawai hatayen — confirmation ayegi, Enter = Haan"},
                new[]{"Expiry","0827 = 08/2027"},
            });
            AddShortcutGroup(panel, "Billing", new[]
            {
                new[] { "F2", "Naya Bill" },
                new[] { "Ctrl+F", "Dawai Search" },
                new[] { "F3", "Select dawai ki Edit (rates waghaira)" },
                new[] { "F4", "Draft Save" },
                new[] { "F7", "Aakhri bill ki copy (repeat bill)" },
                new[] { "F8", "Purchase History — select dawai hamen kitne ki aayi (TP, discount, net rate)" },
                new[] { "F9", "Wholesale Rate History — sab wholesalers ko kitne rate par di (F6 bhi); Enter se rate lag jaye" },
                new[] { "F10", "Today Sale — aaj ke bill, Open / Modify / Print" },
                new[] { "F12", "Print Bill" },
                new[] { "Ctrl+S", "Save Bill (bina print)" },
                new[] { "← →", "Bill row ke khaanon mein aage/peeche" },
                new[] { "↑ ↓", "Oopar/neeche wali dawai ka wohi khaana (field mein hon to); warna row select" },
                new[] { "+ / −", "Select row ki qty barhayen / ghatayen" },
                new[] { "Del", "Select dawai bill se hatayen — confirmation ayegi, Enter = Haan" },
                new[] { "Enter", "Bill row: Dabba → Loose → Rate → Discounts → Free (Dabba, Loose) → GST → Search" },
            });
            AddShortcutGroup(panel, "Medicines & Stock", new[]
            {
                new[] { "F3", "Select dawai ki Edit (rates waghaira)" },
                new[] { "F8", "Purchase History — select dawai hamen kitne ki aayi (TP, discount, net rate)" },
            });
            AddShortcutGroup(panel, "Reports", new[]
            {
                new[] { "F8", "Report Download — period + PDF/Excel (Admin; Billing/Purchases/Medicines par purchase history)" },
            });
            AddShortcutGroup(panel, "General", new[]
            {
                new[] { "Ctrl+Z", "Undo — aakhri action wapis (bill modify, purchase, dawai delete, payment, sab). Saved bill undo se nahi hatega" },
                new[] { "Ctrl+Y", "Redo — undo kiya hua action dobara (Ctrl+Shift+Z bhi)" },
                new[] { "Ctrl+M", "Voice Assistant on/off — Urdu mein bolen (wholesale bill banao, dawai + discount, print karo), kaam screen par hoga" },
                new[] { "F1", "Ye Shortcuts panel" },
                new[] { "F5", "Screen taaza (refresh) karen" },
                new[] { "F10", "Today Sale report (har screen se)" },
                new[] { "Ctrl+Tab", "Agli screen (tab) par jayen" },
                new[] { "Enter / ← →", "Har form/row mein agla/pichla khaana; aakhri par Enter = Save. Button par Enter = wahi button" },
                new[] { "↑ ↓", "Oopar/neeche wali row ka wohi khaana; list mein row badlen, Right se Open/Modify/Print buttons par jayen" },
                new[] { "Tab / Shift+Tab", "Har button/khaane tak keyboard se; Ctrl+Tab / Ctrl+Shift+Tab = agli/pichli screen" },
                new[] { "Esc", "Khula dropdown / menu / panel pehle band; warna wapis Billing par" },
            });

            var close = Ui.Btn("Band Karen  (Esc)");
            close.MinHeight = 44;
            close.Margin = new Thickness(0, 18, 0, 0);
            panel.Children.Add(close);

            var w = Ui.MakeDialog("MOOSApro — Shortcuts", Ui.Card(new ScrollViewer { Content=panel, VerticalScrollBarVisibility=ScrollBarVisibility.Hidden }, 18), 620, 640);
            w.SizeToContent = SizeToContent.Height;
            w.MaxHeight = SystemParameters.WorkArea.Height - 20;
            close.Click += delegate { w.Close(); };
            w.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape || e.Key == Key.F1) { w.Close(); e.Handled = true; }
            };
            w.ShowDialog();
        }

        private static void AddShortcutGroup(StackPanel panel, string title, string[][] rows)
        {
            var head = Ui.T(title, 15, true, Ui.Ink);
            head.Margin = new Thickness(0, 16, 0, 8);
            panel.Children.Add(head);
            foreach (var r in rows)
            {
                var g = new Grid { Margin = new Thickness(0, 2, 0, 2) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(130) });
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                var kbd = Ui.Kbd(r[0]);
                kbd.HorizontalAlignment = HorizontalAlignment.Left;
                g.Children.Add(kbd);
                var label = Ui.T(r[1], 14.5, false, Ui.Ink, true);
                Grid.SetColumn(label, 1);
                g.Children.Add(label);
                panel.Children.Add(g);
            }
        }

        private void AddNav(StackPanel panel, string key, string label)
        {
            var b = Ui.Btn(label, "NavBtn");
            b.Margin = new Thickness(0, 0, 2, 0);
            b.Padding = new Thickness(9, 4, 9, 4);
            b.FontSize = 14;
            b.Click += delegate { ShowView(key); };
            _navBtns[key] = b;
            panel.Children.Add(b);
        }

        public void ShowView(string key)
        {
            UserControl view;
            if (!_views.TryGetValue(key, out view))
            {
                view = CreateView(key);
                if (view == null) return;
                _views[key] = view;
            }
            _current = key;
            _host.Content = view;
            foreach (var kv in _navBtns)
            {
                bool active = kv.Key == key;
                // Active halat sirf Tag se: Background/Foreground
                // local set karne se NavBtn ka hover trigger haar
                // jata tha aur halki hover background par safed
                // text nazar nahi ata tha (FAISAL). Rang/lakeer
                // App.xaml ke NavBtn template mein hain.
                kv.Value.Tag = active ? "active" : null;
            }
            var iv = view as IView;
            if (iv != null) iv.Refresh();
            RefreshUndoButtons();
            if (key == "Billing" && _billing != null) _billing.FocusSearch();
            // Har screen khulte hi keyboard us ke pehle khaane par
            // (search/supplier/date) — mouse ki zaroorat nahi.
            else Ui.FocusFirstInput(view);
        }

        // Voice reports: period sath khule (hafta/mahina/aaj).
        // Billing view cache mein rehta hai — adhoora bill
        // reports dekhne se khatam nahi hota.
        public void ShowReports(string period)
        {
            ShowView("Reports");
            var v = _views["Reports"] as ReportsView;
            if (v != null && !string.IsNullOrEmpty(period))
                v.SetPeriod(period);
        }

        public bool VoiceHasUnsavedBill
        {
            get { return _billing != null && _billing.HasUnsavedBill; }
        }

        // Billing chips se merged screen sahi filter ke sath khule.
        public void ShowMedicinesStock(string filter)
        {
            ShowView("Medicines");
            var v = _views["Medicines"] as MedicinesStockView;
            if (v != null) v.SetFilter(filter);
        }

        private UserControl CreateView(string key)
        {
            switch (key)
            {
                case "Billing":
                    _billing = new BillingView(this);
                    return _billing;
                case "Drafts": return new DraftsView(this);
                case "Previous": return new PreviousBillsView(this);
                case "Medicines": return new MedicinesStockView();
                case "Purchases": return new PurchasesView();
                case "Suppliers": return new SuppliersView();
                case "Parties": return new PartiesView();
                case "Reports": return new ReportsView();
                case "Admin": return new AdminView(this);
                default: return null;
            }
        }

        public BillingView Billing
        {
            get
            {
                if (_billing == null) ShowView("Billing");
                return _billing;
            }
        }

        public void Logout(bool confirm)
        {
            if (confirm && _billing != null && _billing.HasUnsavedBill &&
                !Ui.Confirm("Billing mein adhoora bill hai jo save nahi hua.\n" +
                            "Logout karen? (bill khatam ho jayega)"))
                return;
            if (confirm && !Ui.Confirm("Logout karen?")) return;
            try { if (_voice != null) _voice.TurnOff(); } catch { }
            _loggingOut = true;
            App.UserName = "";
            App.UserRole = Role.User;
            App.ShowLogin();
            Close();
        }


        // F10 Today Sale (FAISAL): aaj ki sale ki detail window.
        // Summary oopar, aaj ke tamam bill neeche (latest oopar),
        // har row par Open / Modify / Print. F5 ya F10 dobara
        // dabane se taaza (update) ho jati hai, Esc band.
        public void ShowTodaySale()
        {
            if (_todaySaleOpen) return;
            _todaySaleOpen = true;
            try
            {
                var panel = new DockPanel { Margin = new Thickness(22, 18, 22, 18) };
                var summary = Ui.T("", 15, true, Ui.Ink, true);
                var head = Ui.Col(
                    Ui.T("Today Sale — " + DateTime.Today.ToString("dd MMM yyyy"), 21, true, Ui.Ink),
                    summary);
                head.Margin = new Thickness(0, 0, 0, 12);
                DockPanel.SetDock(head, Dock.Top);
                panel.Children.Add(head);

                var close = Ui.Btn("Band Karen (Esc)", "GhostBtn");
                close.MinHeight = 44;
                var refreshBtn = Ui.Btn("Taaza Karen (F5)", "OutlineBtn");
                refreshBtn.MinHeight = 44;
                refreshBtn.Margin = new Thickness(0, 0, 10, 0);
                var btnRow = Ui.Row(refreshBtn, close);
                btnRow.HorizontalAlignment = HorizontalAlignment.Right;
                btnRow.Margin = new Thickness(0, 12, 0, 0);
                DockPanel.SetDock(btnRow, Dock.Bottom);
                panel.Children.Add(btnRow);

                Window dialog = null;
                DataGrid grid = null;
                Action load = delegate
                {
                    try
                    {
                        var bills = App.Db.BillsOnDate(DateTime.Today, 500);
                        var report = App.Db.BuildReport(DateTime.Today, DateTime.Today);
                        decimal baqi = 0m;
                        var vms = new List<BillVm>();
                        foreach (var b in bills)
                        {
                            vms.Add(new BillVm(b));
                            if (b.Status != "Returned") baqi += b.Total - b.Paid;
                        }
                        summary.Text = "Bills: " + report.Bills +
                            "    ·    Aaj ki Sale: " + Ui.Rs(report.Sales) +
                            "    ·    Baqi (udhaar): " + Ui.Rs(baqi) +
                            "    ·    Returns: " + Ui.Rs(report.ReturnsAmount) +
                            (App.IsAdmin
                                ? "    ·    Net Profit: " + Ui.Rs(report.NetProfit)
                                : "");
                        grid.ItemsSource = vms;
                        if (vms.Count > 0) grid.SelectedIndex = 0;
                    }
                    catch (Exception ex) { Ui.Err(ex); }
                };
                Func<BillVm, BillRecord> full = delegate(BillVm vm)
                {
                    if (vm == null) { Ui.Err("Pehle bill select karen."); return null; }
                    try { return App.Db.GetBill(vm.B.Id); }
                    catch (Exception ex) { Ui.Err(ex); return null; }
                };
                Action<BillVm> openBill = delegate(BillVm vm)
                {
                    var bill = full(vm);
                    if (bill != null) Dialogs.ViewBill(bill);
                    load();
                };
                Action<BillVm> printBill = delegate(BillVm vm)
                {
                    var bill = full(vm);
                    if (bill != null) PrintService.PreviewAndPrint(bill);
                    load();
                };
                Action<BillVm> modifyBill = delegate(BillVm vm)
                {
                    var bill = full(vm);
                    if (bill == null) return;
                    if (bill.Status == "Returned")
                    {
                        Ui.Err("Return shuda bill modify nahi ho sakta.");
                        return;
                    }
                    if (Billing.HasUnsavedBill &&
                        !Ui.Confirm("Billing mein adhoora bill hai jo save nahi hua. Bill modify kholen? (mojooda bill khatam ho jayega)"))
                        return;
                    if (dialog != null) dialog.DialogResult = true;
                    ShowView("Billing");
                    Billing.LoadBillForEdit(bill);
                };

                // Fixed 790 + Customer star (min 150) = 940 < dialog ke
                // andar ~988 — Print button right se kata na ho
                // (pehle 854+150=1004, ~16px clip tha).
                grid = Ui.Grid(
                    Ui.Col("Bill", "BillNoText", 58),
                    Ui.Col("Time", "DateText", 138),
                    Ui.Col("Customer / Party", "CustomerText", 0),
                    Ui.Col("Type", "TypeText", 84),
                    Ui.Col("Total", "TotalText", 106, null, true),
                    Ui.Col("Baqi", "DueText", 96, null, true),
                    Ui.Col("Status", "StatusText", 84),
                    Ui.ActionsCol(224,
                        new Ui.RowAction("Open", "GhostBtn",
                            delegate(object vm) { openBill(vm as BillVm); }),
                        new Ui.RowAction("Modify", "OutlineBtn",
                            delegate(object vm) { modifyBill(vm as BillVm); }),
                        new Ui.RowAction("Print", "PrimaryBtn",
                            delegate(object vm) { printBill(vm as BillVm); })));
                grid.MouseDoubleClick += delegate { openBill(grid.SelectedItem as BillVm); };
                var card = Ui.Card(grid, 6);
                card.Background = Ui.Mint50;
                panel.Children.Add(card);

                dialog = Ui.MakeDialog("Today Sale (F10) — MOOSApro", panel, 1060, 600);
                dialog.MaxHeight = SystemParameters.WorkArea.Height - 16;
                dialog.ResizeMode = ResizeMode.NoResize;
                close.Click += delegate { dialog.DialogResult = false; };
                refreshBtn.Click += delegate { load(); };
                dialog.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape) { dialog.DialogResult = false; e.Handled = true; }
                    else if (e.Key == Key.F5 || e.Key == Key.F10) { load(); e.Handled = true; }
                    // Tab se Print/Modify/Band Karen par Enter = wahi
                    // button, bill Open nahi.
                    else if (e.Key == Key.Enter && !Ui.EnterOnFocusedButton(e))
                    { openBill(grid.SelectedItem as BillVm); e.Handled = true; }
                };
                dialog.Loaded += delegate { load(); grid.Focus(); };
                dialog.ShowDialog();
                // Window band honay par peeche wali screen bhi taaza.
                UserControl cur;
                if (_views.TryGetValue(_current, out cur))
                {
                    var iv = cur as IView;
                    if (iv != null) iv.Refresh();
                }
            }
            finally { _todaySaleOpen = false; }
        }

        // ---------- Undo / Redo (poora software) ----------
        // Ctrl+Z / Ctrl+Y har window mein (dialogs samet), lekin
        // text khaane mein likhte waqt nahi — wahan likhai ka
        // apna undo chale. Har key/click ke baad mojooda action
        // ka group band ho jata hai, taake ek action = ek undo.
        private static void RegisterUndoKeys()
        {
            if (_undoKeysRegistered) return;
            _undoKeysRegistered = true;
            EventManager.RegisterClassHandler(typeof(Window),
                Keyboard.PreviewKeyDownEvent, new KeyEventHandler(delegate(object s, KeyEventArgs e)
                {
                    var main = _instance;
                    if (main == null) return;
                    bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
                    bool shift = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
                    bool inText = Keyboard.FocusedElement is TextBox ||
                                  Keyboard.FocusedElement is PasswordBox;
                    // Search khaana khaali ho to hati hui row ka
                    // undo wahan se bhi chale (row hat-te hi focus
                    // search par aata hai).
                    var focusedBox = Keyboard.FocusedElement as TextBox;
                    bool emptySearch = focusedBox != null &&
                        (focusedBox.Tag as string) == "search" &&
                        focusedBox.Text.Trim().Length == 0;
                    if (ctrl && e.Key == Key.Z && !shift && (!inText || emptySearch))
                    { main.DoUndo(); e.Handled = true; return; }
                    if (ctrl && (e.Key == Key.Y || (e.Key == Key.Z && shift)) &&
                        (!inText || emptySearch))
                    { main.DoRedo(); e.Handled = true; return; }
                    main.ScheduleCloseUndoGroup();
                }));
            EventManager.RegisterClassHandler(typeof(Window),
                Mouse.PreviewMouseDownEvent, new MouseButtonEventHandler(delegate
                {
                    if (_instance != null) _instance.ScheduleCloseUndoGroup();
                }));
        }

        private void ScheduleCloseUndoGroup()
        {
            if (_undoCloseScheduled) return;
            _undoCloseScheduled = true;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(delegate
            {
                _undoCloseScheduled = false;
                try { App.Db.CloseUndoGroup(); } catch { }
                RefreshUndoButtons();
            }));
        }

        private void RefreshUndoButtons()
        {
            if (_undoBtn == null) return;
            try
            {
                string undo = App.Db.NextUndoLabel;
                string redo = App.Db.NextRedoLabel;
                _undoBtn.IsEnabled = undo != null;
                _redoBtn.IsEnabled = redo != null;
                _undoBtn.Opacity = undo != null ? 1 : 0.45;
                _redoBtn.Opacity = redo != null ? 1 : 0.45;
                _undoBtn.ToolTip = undo == null
                    ? "Undo karne ke liye kuch nahi (Ctrl+Z)"
                    : App.Db.NextUndoIsSavedBill
                        ? "Saved bill undo se nahi hatega — Modify ya Sale Return use karen"
                        : undo + " undo karen (Ctrl+Z)";
                _redoBtn.ToolTip = redo == null
                    ? "Redo karne ke liye kuch nahi (Ctrl+Y)"
                    : redo + " redo karen (Ctrl+Y)";
            }
            catch { }
        }

        private void ShowToast(string msg)
        {
            if (_toast == null) return;
            _toastText.Text = msg;
            _toast.Visibility = Visibility.Visible;
            _toastTimer.Stop();
            _toastTimer.Start();
        }

        public void RefreshCurrentView()
        {
            UserControl cur;
            if (_views.TryGetValue(_current, out cur))
            {
                var iv = cur as IView;
                if (iv != null) iv.Refresh();
            }
        }

        // Bill/purchase ki hati hui row pehle wapis aye —
        // wahi sab se aakhri action tha.
        private bool TryLocalUndoRedo(bool redo)
        {
            if (_current == "Billing" && _billing != null)
                return redo ? _billing.TryLocalRedo() : _billing.TryLocalUndo();
            if (_current == "Purchases")
            {
                UserControl view;
                var purchases = _views.TryGetValue("Purchases", out view)
                    ? view as PurchasesView : null;
                if (purchases != null)
                    return redo ? purchases.TryLocalRedo() : purchases.TryLocalUndo();
            }
            return false;
        }

        public void DoUndo()
        {
            try
            {
                if (TryLocalUndoRedo(false)) { RefreshUndoButtons(); return; }
                if (App.Db.NextUndoIsSavedBill)
                {
                    ShowToast("Saved bill undo se nahi hatega — galti ho to Modify ya Sale Return use karen.");
                    RefreshUndoButtons();
                    return;
                }
                string label = App.Db.PerformUndo();
                if (label == null) { ShowToast("Undo karne ke liye kuch nahi hai."); }
                else
                {
                    RefreshCurrentView();
                    ShowToast("↩ " + label + " undo ho gaya — Ctrl+Y se wapis aa jayega.");
                }
            }
            catch (Exception ex) { Ui.Err(ex); }
            RefreshUndoButtons();
        }

        public void DoRedo()
        {
            try
            {
                if (TryLocalUndoRedo(true)) { RefreshUndoButtons(); return; }
                string label = App.Db.PerformRedo();
                if (label == null) { ShowToast("Redo karne ke liye kuch nahi hai."); }
                else
                {
                    RefreshCurrentView();
                    ShowToast("↪ " + label + " redo ho gaya — Ctrl+Z se wapis.");
                }
            }
            catch (Exception ex) { Ui.Err(ex); }
            RefreshUndoButtons();
        }

        private void OnGlobalKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            var purchase = _host.Content as PurchasesView;
            if (purchase != null && purchase.HandleShortcut(e.Key, ctrl)) { e.Handled = true; return; }
            if (ctrl && e.Key == Key.M) { ToggleVoice(); e.Handled = true; }
            else if (e.Key == Key.F1) { ShowShortcuts(); e.Handled = true; }
            else if (e.Key == Key.F2) { ShowView("Billing"); _billing.NewBill(true); e.Handled = true; }
            // F3 (FAISAL): select dawai ki direct edit — sale
            // (Billing) aur Medicines par yahan se, Purchases par
            // usi screen ka HandleShortcut sambhalta hai.
            // Search ab Ctrl+F hai.
            else if (e.Key == Key.F3)
            {
                if (_current == "Billing") _billing.EditSelectedMedicine();
                else if (_current == "Medicines")
                {
                    var mv = _views["Medicines"] as MedicinesStockView;
                    if (mv != null) mv.EditSelected();
                }
                else { ShowView("Billing"); _billing.FocusSearch(); }
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.F)
            { ShowView("Billing"); _billing.FocusSearch(); e.Handled = true; }
            // Bill action keys sirf Billing screen par kaam karen —
            // Purchases/Reports par F12 dab jaye to peeche para bill
            // print/save na ho jaye; pehle Billing khule, phir key.
            else if (e.Key == Key.F4)
            { if (_current == "Billing") _billing.SaveDraft(); else ShowView("Billing"); e.Handled = true; }
            // F9 = wholesale rate history, sab wholesalers (FAISAL
            // 2026-12-15); F6 bhi wahi kaam karta hai.
            else if (e.Key == Key.F9 || e.Key == Key.F6)
            { if (_current == "Billing") _billing.RateHistory(); else ShowView("Billing"); e.Handled = true; }
            else if (e.Key == Key.F7)
            { if (_current == "Billing") _billing.LoadLastBillCopy(); else ShowView("Billing"); e.Handled = true; }
            else if (e.Key == Key.F5)
            {
                UserControl cur;
                if (_views.TryGetValue(_current, out cur))
                {
                    var iv = cur as IView;
                    if (iv != null) iv.Refresh();
                }
                e.Handled = true;
            }
            else if (ctrl && e.Key == Key.Tab)
            {
                // Upar wale tabs mein keyboard se ghoomen.
                var keys = new List<string>();
                foreach (var k in new[] { "Billing", "Drafts", "Previous", "Medicines",
                                          "Purchases", "Suppliers", "Parties", "Reports", "Admin" })
                    if (_navBtns.ContainsKey(k)) keys.Add(k);
                int i = keys.IndexOf(_current);
                bool back = (Keyboard.Modifiers & ModifierKeys.Shift) == ModifierKeys.Shift;
                int j = (i + (back ? keys.Count - 1 : 1)) % keys.Count;
                ShowView(keys[j]);
                e.Handled = true;
            }
            // F8 contextual hai: Billing, Purchases aur Medicines
            // par select dawai ki purchase history — hamen kitne
            // ki aayi, TP/discount/net rate (FAISAL 2026-12-15);
            // baqi screens (Reports) par purana kaam — Admin ke
            // liye Report Download.
            else if (e.Key == Key.F8)
            {
                if (_current == "Billing") { _billing.AllRateHistory(); e.Handled = true; }
                else if (_current == "Medicines")
                {
                    var mv = _views["Medicines"] as MedicinesStockView;
                    if (mv != null) mv.AllRateHistory();
                    e.Handled = true;
                }
                else if (App.IsAdmin)
                {
                    ShowView("Reports");
                    var rv = _views["Reports"] as ReportsView;
                    if (rv != null) rv.OpenDownloadDialog();
                    e.Handled = true;
                }
                else
                {
                    // Non-admin par Drafts/Previous waghaira mein F8
                    // khamoshi se mar jata tha — wajah batayen.
                    Ui.Err("F8 yahan kaam nahi karta. Purchase History ke liye Billing ya Medicines & Stock par dawai select karke F8 dabayen. Report Download sirf Admin ke liye hai.");
                    e.Handled = true;
                }
            }
            // F10 (FAISAL): khaali shortcut par Today Sale —
            // aaj ke billon ki detail window, har bill par
            // Open / Modify / Print, har screen se khule.
            else if (e.Key == Key.F10)
            { ShowTodaySale(); e.Handled = true; }
            else if (e.Key == Key.F12)
            { if (_current == "Billing") _billing.PrintBill(); else ShowView("Billing"); e.Handled = true; }
            else if (ctrl && e.Key == Key.S)
            { if (_current == "Billing") _billing.SaveBillOnly(); else ShowView("Billing"); e.Handled = true; }
            else if (e.Key == Key.Escape && Ui.CloseOpenDropDown(e))
            { e.Handled = true; } // pehle dropdown/menu band, screen wahi
            else if (e.Key == Key.Escape && _current != "Billing")
            { ShowView("Billing"); e.Handled = true; }
        }
    }
}
