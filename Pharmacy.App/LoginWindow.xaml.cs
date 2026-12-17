using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Pharmacy.Core;

namespace Pharmacy.App
{
    public partial class LoginWindow : Window
    {
        private bool _adminMode = true;
        private bool _adminPasswordEnabled = true;
        private Button _adminTab, _userTab, _loginBtn;
        private StackPanel _adminPanel, _userPanel;
        private PasswordBox _adminPass, _userPass;
        private ComboBox _userCombo;
        private TextBlock _error, _userHint;
        private List<UserAccount> _users = new List<UserAccount>();

        private class UserVm : Vm
        {
            public UserAccount User;
            public string Name { get { return User.Name; } }
            public override string ToString() { return Name ?? ""; }
        }

        public LoginWindow()
        {
            InitializeComponent();
            _adminPasswordEnabled = App.Db.AdminPasswordEnabled;
            Build();
            LoadUsers();
            SetMode(true);
            Loaded += delegate
            {
                if (_adminPasswordEnabled) _adminPass.Focus();
                else _loginBtn.Focus();
            };
        }

        private void Build()
        {
            var bg = new Border
            {
                Background = new LinearGradientBrush(Ui.Bg.Color, Ui.Mint100.Color, 45)
            };
            Root.Children.Add(bg);

            var panel = new StackPanel { Margin = new Thickness(26, 12, 26, 12) };

            // Brand mark: white rounded square with teal cross (design v1)
            var mark = new Border
            {
                Width = 44, Height = 44,
                Background = Ui.White,
                CornerRadius = new CornerRadius(16),
                HorizontalAlignment = HorizontalAlignment.Center,
                Child = Ui.T("+", 26, true, Ui.Teal700)
            };
            ((TextBlock)mark.Child).HorizontalAlignment = HorizontalAlignment.Center;
            panel.Children.Add(mark);

            var title = Ui.T("MOOSApro", 29, true, Ui.Ink);
            title.HorizontalAlignment = HorizontalAlignment.Center;
            title.Margin = new Thickness(0, 14, 0, 0);
            panel.Children.Add(title);
            if (!string.IsNullOrWhiteSpace(App.PharmacyName))
            {
                var shop = Ui.T(App.PharmacyName, 17, true, Ui.Teal800, true);
                shop.HorizontalAlignment = HorizontalAlignment.Center;
                shop.TextAlignment = TextAlignment.Center;
                panel.Children.Add(shop);
            }
            var sub = Ui.T("Login karen", 14.5, false, Ui.Muted);
            sub.HorizontalAlignment = HorizontalAlignment.Center;
            sub.Margin = new Thickness(0, 2, 0, 18);
            panel.Children.Add(sub);

            // Admin / User toggle
            var toggleGrid = new Grid();
            toggleGrid.ColumnDefinitions.Add(new ColumnDefinition());
            toggleGrid.ColumnDefinitions.Add(new ColumnDefinition());
            _adminTab = Ui.Btn("Admin", "PrimaryBtn");
            _adminTab.MinHeight = 50; _adminTab.FontSize = 16.5;
            _adminTab.Margin = new Thickness(0, 0, 3, 0);
            _userTab = Ui.Btn("User", "GhostBtn");
            _userTab.MinHeight = 50; _userTab.FontSize = 16.5;
            _userTab.Margin = new Thickness(3, 0, 0, 0);
            Grid.SetColumn(_userTab, 1);
            toggleGrid.Children.Add(_adminTab);
            toggleGrid.Children.Add(_userTab);
            var toggleWrap = new Border
            {
                Background = Ui.Mint50,
                BorderBrush = Ui.Line,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(14),
                Padding = new Thickness(5),
                Child = toggleGrid
            };
            panel.Children.Add(toggleWrap);
            _adminTab.Click += delegate { SetMode(true); };
            _userTab.Click += delegate { SetMode(false); };

            // Admin panel: password only — Settings se password
            // khatam ho to khaana hi nahi ata, seedha Login.
            _adminPanel = new StackPanel { Margin = new Thickness(0, 18, 0, 0) };
            _adminPass = new PasswordBox { MinHeight = 52, FontSize = 18 };
            if (_adminPasswordEnabled)
            {
                _adminPanel.Children.Add(Ui.Field("Admin Password", _adminPass));
                var hint = Ui.T("Pehli dafa password: admin123 — Settings se badal ya khatam kar len.", 13, false, Ui.Muted, true);
                _adminPanel.Children.Add(hint);
            }
            else
            {
                var noPass = Ui.T("Admin password khatam hai — seedha Login dabayen.",
                    14.5, true, Ui.Teal800, true);
                noPass.HorizontalAlignment = HorizontalAlignment.Center;
                noPass.TextAlignment = TextAlignment.Center;
                _adminPanel.Children.Add(noPass);
            }
            panel.Children.Add(_adminPanel);

            // User panel: pick name + password if set
            _userPanel = new StackPanel { Margin = new Thickness(0, 18, 0, 0), Visibility = Visibility.Collapsed };
            _userCombo = new ComboBox { MinHeight = 50, FontSize = 17, DisplayMemberPath = "Name" };
            _userPanel.Children.Add(Ui.Field("Apna naam chunen", _userCombo));
            _userPass = new PasswordBox { MinHeight = 52, FontSize = 18 };
            _userPanel.Children.Add(Ui.Field("Password (agar laga hai)", _userPass));
            _userHint = Ui.T("", 13, false, Ui.Muted, true);
            _userPanel.Children.Add(_userHint);
            panel.Children.Add(_userPanel);
            _userCombo.SelectionChanged += delegate { UpdateUserHint(); };
            // List khulne par taza load — naya user bana ho to aye.
            TextSearch.SetTextPath(_userCombo, "Name");
            _userCombo.DropDownOpened += delegate { LoadUsers(); };

            _error = Ui.T("", 14.5, true, Ui.Red, true);
            _error.MinHeight = 22;
            _error.Margin = new Thickness(0, 10, 0, 0);
            _error.HorizontalAlignment = HorizontalAlignment.Center;
            _error.TextAlignment = TextAlignment.Center;
            panel.Children.Add(_error);

            _loginBtn = Ui.Btn("Login  →", "PrimaryBtn");
            _loginBtn.MinHeight = 58;
            _loginBtn.FontSize = 19;
            _loginBtn.Margin = new Thickness(0, 8, 0, 0);
            _loginBtn.Click += delegate { TryLogin(); };
            panel.Children.Add(_loginBtn);

            // Koi masla ho to user seedha rabta kar sake — number
            // login par hi saaf nazar ata hai.
            var contact = Ui.T("Contact Us: " + App.SupportPhone,
                14.5, true, Ui.Teal800, true);
            contact.HorizontalAlignment = HorizontalAlignment.Center;
            contact.TextAlignment = TextAlignment.Center;
            contact.Margin = new Thickness(0, 14, 0, 0);
            panel.Children.Add(contact);

            var card = Ui.Card(panel, 6);
            card.Width = 440;
            card.VerticalAlignment = VerticalAlignment.Center;
            card.HorizontalAlignment = HorizontalAlignment.Center;
            Root.Children.Add(new Viewbox { StretchDirection = System.Windows.Controls.StretchDirection.DownOnly, Child = card });

            PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key == Key.Enter && !_userCombo.IsDropDownOpen &&
                    !Ui.EnterOnFocusedButton(e))
                { TryLogin(); e.Handled = true; }
            };
        }

        private void LoadUsers()
        {
            var selected = _userCombo.SelectedItem as UserVm;
            long keepId = selected != null ? selected.User.Id : 0;
            try { _users = App.Db.ListUsers(); }
            catch (Exception ex) { Ui.Err(ex); _users = new List<UserAccount>(); }
            var vms = new List<UserVm>();
            foreach (var u in _users) vms.Add(new UserVm { User = u });
            // List wahi hai to dobara na lagayen — dropdown khulte
            // hi selection na uray.
            var current = _userCombo.ItemsSource as List<UserVm>;
            bool same = current != null && current.Count == vms.Count;
            if (same)
                for (int i = 0; i < vms.Count; i++)
                    if (current[i].User.Id != vms[i].User.Id ||
                        current[i].User.Name != vms[i].User.Name) { same = false; break; }
            if (!same) _userCombo.ItemsSource = vms;
            if (_userCombo.SelectedItem == null && vms.Count > 0)
            {
                _userCombo.SelectedIndex = 0;
                foreach (var vm in vms)
                    if (vm.User.Id == keepId) { _userCombo.SelectedItem = vm; break; }
            }
            UpdateUserHint();
        }

        private void UpdateUserHint()
        {
            var vm = _userCombo.SelectedItem as UserVm;
            if (_users.Count == 0)
            {
                _userHint.Text = "Abhi koi user nahi bana — Admin se login karke Admin screen me user banayen.";
                _userPass.IsEnabled = false;
            }
            else if (vm != null && !vm.User.HasPassword)
            {
                _userHint.Text = "Is user ka password nahi laga — seedha Login dabayen.";
                _userPass.IsEnabled = false;
            }
            else
            {
                _userHint.Text = "";
                _userPass.IsEnabled = true;
            }
        }

        private void SetMode(bool admin)
        {
            _adminMode = admin;
            _adminPanel.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;
            _userPanel.Visibility = admin ? Visibility.Collapsed : Visibility.Visible;
            _adminTab.SetResourceReference(StyleProperty, admin ? "PrimaryBtn" : "GhostBtn");
            _userTab.SetResourceReference(StyleProperty, admin ? "GhostBtn" : "PrimaryBtn");
            _error.Text = "";
            if (admin && _adminPasswordEnabled) _adminPass.Focus();
            else if (admin && _loginBtn != null) _loginBtn.Focus();
            else _userCombo.Focus();
        }

        private void TryLogin()
        {
            try
            {
                if (_adminMode)
                {
                    if (!_adminPasswordEnabled ||
                        App.Db.CheckAdminPassword(_adminPass.Password))
                    {
                        App.UserName = "Admin";
                        App.UserRole = Role.Admin;
                        App.ShowMain();
                        Close();
                    }
                    else
                    {
                        _error.Text = "Password ghalat hai. Dobara likhen.";
                        _adminPass.SelectAll();
                        _adminPass.Focus();
                    }
                }
                else
                {
                    var vm = _userCombo.SelectedItem as UserVm;
                    if (vm == null)
                    {
                        _error.Text = "Pehle apna naam chunen.";
                        return;
                    }
                    if (App.Db.CheckUserPassword(vm.User.Id, _userPass.Password))
                    {
                        App.UserName = vm.User.Name;
                        App.UserRole = Role.User;
                        App.ShowMain();
                        Close();
                    }
                    else
                    {
                        _error.Text = "Password ghalat hai. Dobara likhen.";
                        _userPass.SelectAll();
                        _userPass.Focus();
                    }
                }
            }
            catch (Exception ex) { Ui.Err(ex); }
        }
    }
}
