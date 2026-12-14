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

        public MainWindow()
        {
            InitializeComponent();
            Title = App.WindowTitle;
#if NORDIC_PREVIEW
            Title += "   •   PREVIEW";
#endif
            Build();
            ShowView("Billing");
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
            _shopName.MaxWidth = 340;
            _shopName.TextTrimming = TextTrimming.CharacterEllipsis;
            _shopName.ToolTip = App.PharmacyDisplayName;
            _brandSuffix = Ui.T(string.IsNullOrWhiteSpace(App.PharmacyName)
                ? "   Billing Counter" : "   MOOSApro · Billing Counter",
                11.5, false, Ui.OnTealMuted);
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
                    "GhostBtn");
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
            userLabel.MaxWidth = 150;
            userLabel.TextTrimming = TextTrimming.CharacterEllipsis;
            userLabel.Margin = new Thickness(8, 0, 0, 0);
            var userBtn = new Border
            {
                Background = Brushes.Transparent,
                CornerRadius = new CornerRadius(8),
                Padding = new Thickness(6, 3, 6, 3),
                Cursor = Cursors.Hand,
                VerticalAlignment = VerticalAlignment.Center,
                ToolTip = App.UserName + " (" + (App.IsAdmin ? "Admin" : "User") + ")",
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
            userBtn.MouseEnter += delegate { userBtn.Background = Ui.Teal700; };
            userBtn.MouseLeave += delegate { userBtn.Background = Brushes.Transparent; };
            userBtn.MouseLeftButtonUp += delegate
            {
                menu.PlacementTarget = userBtn;
                menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
                menu.IsOpen = true;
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

            PreviewKeyDown += OnGlobalKey;
        }

        // Shortcuts are hidden by default (FAISAL: neeche wala bar always na
        // dikhao) — F1 ya top-bar button se ye panel khulta hai, Esc se band.
        private void ShowShortcuts()
        {
            var panel = new StackPanel();
            panel.Children.Add(Ui.T("Keyboard Shortcuts", 20, true, Ui.Ink));
            panel.Children.Add(Ui.T("Shortcuts active screen ke hisaab se badalte hain.",
                13.5, false, Ui.Muted, true));

            AddShortcutGroup(panel, "Purchases", new[] { new[]{"F3 / F4 / F6","Search / Supplier / Paid"}, new[]{"F8 / F12","TP History / Save Purchase"}, new[]{"Ctrl+Del","Remove row"}, new[]{"Expiry","0827 = 08/2027"} });
            AddShortcutGroup(panel, "Billing", new[]
            {
                new[] { "F2", "Naya Bill" },
                new[] { "F3 / Ctrl+F", "Dawai Search" },
                new[] { "F4", "Draft Save" },
                new[] { "F7", "Aakhri bill ki copy (repeat bill)" },
                new[] { "F8", "Purchase Rate History (select dawai, latest oopar)" },
                new[] { "F9", "Rate History (party ke purane rates)" },
                new[] { "F12", "Print Bill" },
                new[] { "Ctrl+S", "Save Bill (bina print)" },
                new[] { "↑ ↓", "Bill ki row select" },
                new[] { "+ / −", "Select row ki qty barhayen / ghatayen" },
                new[] { "Del", "Select row hatayen" },
                new[] { "Enter", "Bill row: Qty → Rate → Discounts → Free (Loose, Dabba) → GST → Search" },
                new[] { "↓", "Agla khaana (field)" },
                new[] { "↑", "Pichla khaana (field)" },
            });
            AddShortcutGroup(panel, "Reports", new[]
            {
                new[] { "F8", "Report Download — period + PDF/Excel (Admin; Billing/Medicines par purchase rate)" },
            });
            AddShortcutGroup(panel, "General", new[]
            {
                new[] { "F1", "Ye Shortcuts panel" },
                new[] { "F5", "Screen taaza (refresh) karen" },
                new[] { "Ctrl+Tab", "Agli screen (tab) par jayen" },
                new[] { "Enter", "Har form mein agla khaana; aakhri par Save" },
                new[] { "Esc", "Wapis Billing par / panel band" },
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
                kv.Value.Background = active ? Ui.Teal600 : Brushes.Transparent;
                kv.Value.Foreground = Ui.White;
                // Active tab ke neeche teal lakeer — sirf halka rang
                // kabhi kabhi nazar nahi ata tha.
                kv.Value.BorderBrush = active ? Ui.Teal500 : Brushes.Transparent;
            }
            var iv = view as IView;
            if (iv != null) iv.Refresh();
            if (key == "Billing" && _billing != null) _billing.FocusSearch();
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
            _loggingOut = true;
            App.UserName = "";
            App.UserRole = Role.User;
            App.ShowLogin();
            Close();
        }

        private void OnGlobalKey(object sender, KeyEventArgs e)
        {
            bool ctrl = (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control;
            var purchase = _host.Content as PurchasesView;
            if (purchase != null && purchase.HandleShortcut(e.Key, ctrl)) { e.Handled = true; return; }
            if (e.Key == Key.F1) { ShowShortcuts(); e.Handled = true; }
            else if (e.Key == Key.F2) { ShowView("Billing"); _billing.NewBill(true); e.Handled = true; }
            else if (e.Key == Key.F3 || (ctrl && e.Key == Key.F))
            { ShowView("Billing"); _billing.FocusSearch(); e.Handled = true; }
            // Bill action keys sirf Billing screen par kaam karen —
            // Purchases/Reports par F12 dab jaye to peeche para bill
            // print/save na ho jaye; pehle Billing khule, phir key.
            else if (e.Key == Key.F4)
            { if (_current == "Billing") _billing.SaveDraft(); else ShowView("Billing"); e.Handled = true; }
            // F9 = rate history (FAISAL 2026-12-11); F6 bhi wahi kaam karta hai.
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
            // F8 contextual hai (FAISAL 2026-12-14): Billing aur
            // Medicines par select dawai ki purchase rate history
            // (latest oopar); baqi screens par purana kaam —
            // Admin ke liye Report Download.
            else if (e.Key == Key.F8)
            {
                if (_current == "Billing") { _billing.PurchaseRateHistory(); e.Handled = true; }
                else if (_current == "Medicines")
                {
                    var mv = _views["Medicines"] as MedicinesStockView;
                    if (mv != null) mv.PurchaseRateHistory();
                    e.Handled = true;
                }
                else if (App.IsAdmin)
                {
                    ShowView("Reports");
                    var rv = _views["Reports"] as ReportsView;
                    if (rv != null) rv.OpenDownloadDialog();
                    e.Handled = true;
                }
            }
            else if (e.Key == Key.F12)
            { if (_current == "Billing") _billing.PrintBill(); else ShowView("Billing"); e.Handled = true; }
            else if (ctrl && e.Key == Key.S)
            { if (_current == "Billing") _billing.SaveBillOnly(); else ShowView("Billing"); e.Handled = true; }
            else if (e.Key == Key.Escape && _current != "Billing")
            { ShowView("Billing"); e.Handled = true; }
        }
    }
}
