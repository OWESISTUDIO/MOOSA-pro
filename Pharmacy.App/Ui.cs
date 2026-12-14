using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Pharmacy.Core;

namespace Pharmacy.App
{
    // Small shared UI helpers. Views are built in code (design = pharmacy-design-v1)
    // so layout/colour stay exact and there is no fragile XAML binding to Core fields.
    public static class Ui
    {
        public static SolidColorBrush B(string hex)
        {
            return new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        }

        public static readonly SolidColorBrush Teal900 = B("#04070F");
        public static readonly SolidColorBrush Teal800 = B("#0B1220");
        public static readonly SolidColorBrush Teal700 = B("#101B30");
        public static readonly SolidColorBrush Teal600 = B("#1D4ED8");
        public static readonly SolidColorBrush Teal500 = B("#2563EB");
        public static readonly SolidColorBrush Mint100 = B("#DBEAFE");
        public static readonly SolidColorBrush Mint50 = B("#2568C9");
        public static readonly SolidColorBrush Bg = B("#174EA6");
        // Design 1 (FAISAL): bara main area blue, text safed, black combination.
        public static readonly SolidColorBrush CardBg = B("#1E63D0");
        public static readonly SolidColorBrush DarkInk = B("#0A1628");
        public static readonly SolidColorBrush Ink = B("#FFFFFF");
        public static readonly SolidColorBrush Muted = B("#E6F0FF");
        public static readonly SolidColorBrush Line = B("#6FA0E8");
        public static readonly SolidColorBrush AmberBg = B("#FDF0D3");
        public static readonly SolidColorBrush AmberInk = B("#FFE08A");
        public static readonly SolidColorBrush AmberLine = B("#F0D48A");
        public static readonly SolidColorBrush Red = B("#FFB8A6");
        public static readonly SolidColorBrush White = B("#FFFFFF");
        // Ek hi palette (App.xaml ke sath mili hui) — code mein alag hex nahi.
        public static readonly SolidColorBrush MintBorder = B("#8FB6F2");
        public static readonly SolidColorBrush Hint = B("#64748B");
        public static readonly SolidColorBrush Faint = B("#D6E6FF");
        public static readonly SolidColorBrush DangerBg = B("#FDECEA");
        public static readonly SolidColorBrush OnTealMuted = B("#A9C6F5");
        public static readonly SolidColorBrush LabelInk = B("#EAF2FF");
        public static readonly SolidColorBrush RowSelected = B("#0B1220");
        public static readonly SolidColorBrush RowSelectedLine = B("#FFFFFF");

        public static DropShadowEffect Shadow()
        {
            return new DropShadowEffect
            {
                Color = (Color)ColorConverter.ConvertFromString("#0B1220"),
                Opacity = 0.16, BlurRadius = 24, ShadowDepth = 4, Direction = 270
            };
        }

        public static Border Card(UIElement content, double padding = 20)
        {
            return new Border
            {
                Background = CardBg,
                CornerRadius = new CornerRadius(18),
                Padding = new Thickness(padding),
                Effect = Shadow(),
                Child = content
            };
        }

        public static TextBlock T(string text, double size = 15, bool bold = false,
            SolidColorBrush color = null, bool wrap = false)
        {
            return new TextBlock
            {
                Text = text ?? "",
                FontSize = size,
                FontWeight = bold ? FontWeights.Bold : FontWeights.Normal,
                Foreground = color ?? Ink,
                TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        public static Button Btn(string text, string style = "PrimaryBtn")
        {
            var b = new Button { Content = text };
            b.SetResourceReference(FrameworkElement.StyleProperty, style);
            return b;
        }

        public static TextBox Input(string text = "", double fontSize = 15.5)
        {
            var box = new TextBox { Text = text ?? "", FontSize = fontSize, MinHeight = 36 };
            // Har input par click = focus + value selected (numeric
            // khaanon mein type = replace; FAISAL audit).
            FocusSelectOnClick(box);
            return box;
        }

        // Chhote number boxes (QTY/FREE) par click = focus + poori
        // value selected, taake type karte hi purani value badal jaye
        // (FAISAL: free/quantity mein kuch likha nahi ja raha tha).
        // Pehle se focused ho to click caret waisay hi rakhta hai.
        public static void FocusSelectOnClick(TextBox box)
        {
            if (box == null) return;
            box.Focusable = true;
            box.IsReadOnly = false;
            box.PreviewMouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
            {
                if (box.IsKeyboardFocusWithin) return;
                e.Handled = true;
                box.Focus();
                box.SelectAll();
            };
            box.GotKeyboardFocus += delegate { box.SelectAll(); };
        }

        // Search har list mein ek jesa (FAISAL clean-UI round): gol khaana,
        // ⌕ nishan, halka placeholder. Pehle har screen apna alag search
        // banati thi — kahin hint upar chipka, kahin rang alag.
        public static Border SearchBox(string placeholder, double width, out TextBox box)
        {
            box = new TextBox
            {
                Tag = "search",
                FontSize = 15.5,
                BorderThickness = new Thickness(0),
                Background = Brushes.Transparent,
                MinHeight = 40,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(2, 2, 6, 2)
            };
            var hint = T(placeholder, 15, false, Hint);
            hint.TextTrimming = TextTrimming.CharacterEllipsis;
            hint.Margin = new Thickness(4, 0, 0, 0);
            hint.IsHitTestVisible = false;
            var textGrid = new System.Windows.Controls.Grid();
            textGrid.Children.Add(hint);
            textGrid.Children.Add(box);
            var grid = new System.Windows.Controls.Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var icon = T("⌕", 18, false, Teal600);
            icon.Margin = new Thickness(12, 0, 2, 0);
            grid.Children.Add(icon);
            System.Windows.Controls.Grid.SetColumn(textGrid, 1);
            grid.Children.Add(textGrid);
            var border = new Border
            {
                Background = White,
                CornerRadius = new CornerRadius(12),
                BorderBrush = Line,
                BorderThickness = new Thickness(1.5),
                Width = width,
                Padding = new Thickness(2, 1, 6, 1),
                Child = grid
            };
            var captured = box;
            box.TextChanged += delegate
            {
                hint.Visibility = captured.Text.Length == 0
                    ? Visibility.Visible : Visibility.Collapsed;
            };
            box.GotKeyboardFocus += delegate { border.BorderBrush = Teal500; };
            box.LostKeyboardFocus += delegate { border.BorderBrush = Line; };
            return border;
        }

        // Khaali haalat: saaf saada message, khaali mega-card nahi.
        public static Border EmptyState(string title, string sub = null)
        {
            var panel = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(20, 26, 20, 26)
            };
            var t = T(title, 16.5, true, White, true);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.TextAlignment = TextAlignment.Center;
            panel.Children.Add(t);
            if (!string.IsNullOrEmpty(sub))
            {
                var s = T(sub, 14, false, Muted, true);
                s.HorizontalAlignment = HorizontalAlignment.Center;
                s.TextAlignment = TextAlignment.Center;
                s.Margin = new Thickness(0, 4, 0, 0);
                panel.Children.Add(s);
            }
            var card = Card(panel, 6);
            card.Background = Mint50;
            card.VerticalAlignment = VerticalAlignment.Top;
            return card;
        }

        // Label above a control, form-style.
        public static StackPanel Field(string label, UIElement control, double width = 0)
        {
            // Right margin nahi: single-column form mein field button/card
            // ke right kinare se aligned rahe. Do-column rows apna gutter
            // khud dete hain (Ask / medicine dialog).
            var p = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            if (width > 0) p.Width = width;
            p.Children.Add(T(label, 13, true, White, true));
            var c = control as FrameworkElement;
            if (c != null) c.Margin = new Thickness(0, 3, 0, 0);
            p.Children.Add(control);
            return p;
        }

        public static StackPanel Row(params UIElement[] children)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            foreach (var c in children) p.Children.Add(c);
            return p;
        }

        public static StackPanel Col(params UIElement[] children)
        {
            var p = new StackPanel { Orientation = Orientation.Vertical };
            foreach (var c in children) p.Children.Add(c);
            return p;
        }

        public static Border Chip(string text, bool amber = true)
        {
            var label = T(text, 13.5, true, amber ? B("#8A5A08") : Teal800);
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.MaxWidth = 420;
            return new Border
            {
                Background = amber ? AmberBg : Mint100,
                BorderBrush = amber ? AmberLine : B("#8FB6F2"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(999),
                Padding = new Thickness(12, 5, 12, 6),
                Margin = new Thickness(0, 0, 10, 6),
                ToolTip = text,
                Child = label
            };
        }

        public static Border Kbd(string text)
        {
            return new Border
            {
                Background = B("#0B1220"),
                BorderBrush = B("#6FA0E8"),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(7),
                Padding = new Thickness(6, 1, 6, 2),
                Margin = new Thickness(0, 0, 5, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = T(text, 12, true, White)
            };
        }

        // ---- DataGrid helpers (Core models use fields, so grids bind to VM properties) ----
        public static DataGridTextColumn Col(string header, string path, double width,
            string format = null, bool right = false)
        {
            var col = new DataGridTextColumn
            {
                Header = header,
                Width = width > 0 ? new DataGridLength(width) : new DataGridLength(1, DataGridLengthUnitType.Star),
                // Star (naam) column kabhi "A..." jitna sikur na jaye —
                // 125% scaling par asal jagah kam hoti hai (FAISAL photo).
                MinWidth = width > 0 ? 0 : 150,
                Binding = new System.Windows.Data.Binding(path)
                {
                    StringFormat = format,
                    Mode = System.Windows.Data.BindingMode.OneWay
                }
            };
            // Lambi value ellipsis se kate, padosi column se takraye nahi;
            // poori value tooltip mein.
            var style = new Style(typeof(TextBlock));
            style.Setters.Add(new Setter(TextBlock.TextTrimmingProperty,
                TextTrimming.CharacterEllipsis));
            style.Setters.Add(new Setter(FrameworkElement.ToolTipProperty,
                new System.Windows.Data.Binding(path)));
            if (right)
                style.Setters.Add(new Setter(TextBlock.TextAlignmentProperty, TextAlignment.Right));
            col.ElementStyle = style;
            // Header kabhi kata na dikhe (FAISAL): jagah kam ho to header
            // doosri line par wrap ho jaye, adhoora lafz na aye. Widths
            // hisaab se rakhi hain, ye sirf hifazat hai.
            var headText = new FrameworkElementFactory(typeof(TextBlock));
            headText.SetBinding(TextBlock.TextProperty,
                new System.Windows.Data.Binding("."));
            headText.SetValue(TextBlock.TextWrappingProperty, TextWrapping.Wrap);
            headText.SetValue(TextBlock.ForegroundProperty, White);
            headText.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            headText.SetValue(TextBlock.FontSizeProperty, 13.0);
            if (right)
                headText.SetValue(TextBlock.TextAlignmentProperty, TextAlignment.Right);
            var hs = new Style(typeof(DataGridColumnHeader));
            hs.BasedOn = (Style)Application.Current.FindResource("GridHeader");
            hs.Setters.Add(new Setter(ContentControl.ContentTemplateProperty,
                new DataTemplate { VisualTree = headText }));
            if (right)
                // Header bhi right aligned, warna value padosi column se
                // takrati lagti hai (Stock "0—" wala masla).
                hs.Setters.Add(new Setter(Control.HorizontalContentAlignmentProperty,
                    HorizontalAlignment.Right));
            col.HeaderStyle = hs;
            return col;
        }

        public static DataGrid Grid(params DataGridColumn[] cols)
        {
            var g = new DataGrid { IsReadOnly = true };
            foreach (var c in cols) g.Columns.Add(c);
            return g;
        }

        // Per-row action button (FAISAL: Open/Delete har bill ke right side mein).
        // Handler ko row ka VM (button ka DataContext) milta hai.
        public class RowAction
        {
            public string Text;
            public string Style;
            public Action<object> Handler;
            public RowAction(string text, string style, Action<object> handler)
            {
                Text = text; Style = style; Handler = handler;
            }
        }

        public static DataGridTemplateColumn ActionsCol(double width, params RowAction[] actions)
        {
            var panel = new FrameworkElementFactory(typeof(StackPanel));
            panel.SetValue(StackPanel.OrientationProperty, Orientation.Horizontal);
            panel.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Right);
            panel.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
            foreach (var a in actions)
            {
                var act = a;
                var btn = new FrameworkElementFactory(typeof(Button));
                btn.SetValue(ContentControl.ContentProperty, act.Text);
                btn.SetResourceReference(FrameworkElement.StyleProperty, act.Style);
                btn.SetValue(Control.FontSizeProperty, 13.5);
                btn.SetValue(Control.PaddingProperty, new Thickness(10, 4, 10, 5));
                btn.SetValue(FrameworkElement.MinHeightProperty, 30.0);
                btn.SetValue(FrameworkElement.MarginProperty, new Thickness(5, 0, 0, 0));
                btn.SetValue(FrameworkElement.CursorProperty, Cursors.Hand);
                btn.AddHandler(Button.ClickEvent, new RoutedEventHandler(delegate(object s, RoutedEventArgs e)
                {
                    var b = s as Button;
                    if (b != null && act.Handler != null) act.Handler(b.DataContext);
                    e.Handled = true;
                }));
                panel.AppendChild(btn);
            }
            return new DataGridTemplateColumn
            {
                // Header khaali — buttons khud saaf hain, safai zyada (FAISAL).
                Header = "",
                Width = new DataGridLength(width),
                CellTemplate = new DataTemplate { VisualTree = panel }
            };
        }

        // Seed data ke junk naam/generic (",KI", ".", "0", ",KDJB...20s")
        // display mein saaf dikhen; stored data kabhi nahi badalta.
        public static string CleanDisplay(string s, string fallback = "")
        {
            s = (s ?? "").Trim().TrimStart(',', '.', '-', '\'', ' ');
            if (s.Length < 3) return fallback;
            bool hasLetter = false;
            foreach (char c in s) if (char.IsLetter(c)) { hasLetter = true; break; }
            return hasLetter ? s : fallback;
        }

        // ---- Numbers / messages ----
        public static string Num(decimal v) { return Money.Round(v).ToString("#,##0.##", CultureInfo.InvariantCulture); }
        public static string Rs(decimal v) { return "Rs " + Num(v); }

        // Per item price (FAISAL): 100 ki price 12,370 ho to
        // 1 item ki price 123.7 bhi sath dikhao — har jagah.
        public static string PriceText(decimal packRate, int unitsPerPack)
        {
            int u = Math.Max(1, unitsPerPack);
            if (u <= 1) return Rs(packRate);
            return Rs(packRate) + "  ·  " + Num(packRate / u) + "/item";
        }
        public static string PerItemText(decimal packRate, int unitsPerPack)
        {
            int u = Math.Max(1, unitsPerPack);
            return u <= 1 ? "" : Num(packRate / u) + "/item";
        }

        // TP line (FAISAL): "Retail Rs 12,370 · 123.7/item ·
        // TP Rs 10,514 · 105.14/item · TP 15%" — pack price aur
        // 1 item price dono, purchase/F8/edit har jagah yahi.
        public static string TpText(Medicine m)
        {
            if (m == null) return "";
            return TpText(m.RetailRate, Tp.TpPackRate(m), m.UnitsPerPack);
        }
        public static string TpText(decimal retailPack, decimal tpPack, int unitsPerPack)
        {
            return "Retail " + PriceText(retailPack, unitsPerPack) +
                   "  ·  TP " + PriceText(tpPack, unitsPerPack) +
                   "  ·  TP " + Tp.TpPct(retailPack, tpPack).ToString("0.#") + "%";
        }

        public static decimal ParseDec(string s)
        {
            decimal v;
            return Money.TryParse(s, out v) ? v : 0m;
        }

        public static int ParseInt(string s)
        {
            int v;
            if (int.TryParse((s ?? "").Trim(), out v)) return v;
            decimal d;
            return Money.TryParse(s, out d) ? (int)Math.Round(d) : 0;
        }

        public static string DecText(decimal v)
        {
            return v == 0m ? "" : v.ToString("0.##", CultureInfo.InvariantCulture);
        }

        // Per-unit cost jesi chhoti qeemat 2 decimal par kat jati
        // thi (4.545 -> 4.55) aur purchase amount badal jata tha.
        public static string DecText4(decimal v)
        {
            return v == 0m ? "" : v.ToString("0.####", CultureInfo.InvariantCulture);
        }

        // ---- Messages: app-styled dialog, hamesha saada Roman Urdu ----
        // Raw exception text user ko kabhi nahi dikhta (FAISAL ko Nayi Party
        // par "FocusNavigationDirection" wala technical error aya tha).
        // Asal tafseel error.log mein likhi jati hai.
        private static string ErrorLogPath()
        {
            string folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "PharmaPro");
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, "error.log");
            try
            {
                // Log be-hisaab bara na ho: 1MB par purani copy rakh kar naya shuru.
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 1024 * 1024)
                {
                    string old = Path.Combine(folder, "error-old.log");
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch { }
            return path;
        }

        public static void LogError(Exception ex)
        {
            try
            {
                File.AppendAllText(ErrorLogPath(),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " +
                    ex.GetType().FullName + ": " + ex.Message + Environment.NewLine +
                    ex.StackTrace + Environment.NewLine + "----" + Environment.NewLine);
            }
            catch { /* log na bane to bhi app na ruke */ }
        }

        // Diagnostic line (masalan share ke stages) — user ko nahi dikhti,
        // sirf error.log mein jati hai taake masla screenshot/log se pakra jaye.
        public static void LogError(string message)
        {
            try
            {
                File.AppendAllText(ErrorLogPath(),
                    DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "  " +
                    message + Environment.NewLine + "----" + Environment.NewLine);
            }
            catch { /* log na bane to bhi app na ruke */ }
        }

        // Sirf Core ki apni validation (exact Argument/InvalidOperation,
        // Roman Urdu message) user ko dikhti hai; baqi sab generic.
        public static string FriendlyMessage(Exception ex)
        {
            LogError(ex);
            var t = ex.GetType();
            if (t == typeof(ArgumentException) || t == typeof(InvalidOperationException))
                return ex.Message;
            return "Kuch ghalat ho gaya. Dobara koshish karen.\n\n" +
                   "Agar masla barqarar rahe to software band karke dobara kholen.";
        }

        private static bool ShowMessage(string title, string msg, bool isError, bool confirm)
        {
            try
            {
                var panel = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
                panel.Children.Add(T(title, 19, true, isError ? Red : White, true));
                var body = T(msg, 15.5, false, Ink, true);
                body.Margin = new Thickness(0, 10, 0, 0);
                panel.Children.Add(body);
                var ok = Btn(confirm ? "Haan" : "Theek Hai");
                ok.MinWidth = 130; ok.MinHeight = 44;
                var row = Row();
                row.HorizontalAlignment = HorizontalAlignment.Right;
                row.Margin = new Thickness(0, 18, 0, 0);
                Button cancel = null;
                if (confirm)
                {
                    cancel = Btn("Nahi", "GhostBtn");
                    cancel.MinWidth = 110; cancel.MinHeight = 44;
                    cancel.Margin = new Thickness(0, 0, 10, 0);
                    row.Children.Add(cancel);
                }
                row.Children.Add(ok);
                panel.Children.Add(row);

                var w = new Window
                {
                    Title = App.WindowTitle,
                    Width = 460,
                    SizeToContent = SizeToContent.Height,
                    ResizeMode = ResizeMode.NoResize,
                    WindowStartupLocation = WindowStartupLocation.CenterOwner,
                    Background = Bg,
                    Content = Card(panel, 4)
                };
                if (Application.Current != null && Application.Current.MainWindow != null &&
                    Application.Current.MainWindow.IsVisible)
                    w.Owner = Application.Current.MainWindow;
                else
                    w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                bool result = false;
                ok.Click += delegate { result = true; w.DialogResult = true; };
                if (cancel != null) cancel.Click += delegate { w.DialogResult = false; };
                w.PreviewKeyDown += delegate(object s, KeyEventArgs e)
                {
                    if (e.Key == Key.Escape) { w.DialogResult = false; e.Handled = true; }
                    else if (e.Key == Key.Enter) { result = true; w.DialogResult = true; e.Handled = true; }
                };
                w.Loaded += delegate { ok.Focus(); };
                w.ShowDialog();
                return result;
            }
            catch
            {
                // Dialog khud fail ho jaye to bhi raw error nahi — saada box.
                if (confirm)
                    return MessageBox.Show(msg, "MOOSApro", MessageBoxButton.YesNo,
                        MessageBoxImage.Question) == MessageBoxResult.Yes;
                MessageBox.Show(msg, "MOOSApro", MessageBoxButton.OK,
                    isError ? MessageBoxImage.Warning : MessageBoxImage.Information);
                return true;
            }
        }

        public static void Info(string msg) { ShowMessage("MOOSApro", msg, false, false); }

        public static void Err(string msg) { ShowMessage("Dhyaan Den", msg, true, false); }

        public static void Err(Exception ex) { ShowMessage("Dhyaan Den", FriendlyMessage(ex), true, false); }

        public static bool Confirm(string msg) { return ShowMessage("Tasdeeq Karen", msg, false, true); }

        // Tez typing par har harf par search na chale: rukne ke
        // thodi dair baad ek dafa chalti hai (screen atakti nahi).
        public static Action Debounce(int milliseconds, Action action)
        {
            var timer = new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(milliseconds)
            };
            timer.Tick += delegate { timer.Stop(); action(); };
            return delegate { timer.Stop(); timer.Start(); };
        }

        // List search mein Enter/Down = seedha list par (phir up/down + Enter).
        public static void SearchToGrid(TextBox search, DataGrid grid)
        {
            search.PreviewKeyDown += delegate(object s, KeyEventArgs e)
            {
                if (e.Key != Key.Enter && e.Key != Key.Down) return;
                if (grid.Items.Count == 0) return;
                if (grid.SelectedIndex < 0) grid.SelectedIndex = 0;
                grid.Focus();
                var row = grid.ItemContainerGenerator.ContainerFromIndex(grid.SelectedIndex)
                    as DataGridRow;
                if (row != null) row.Focus();
                e.Handled = true;
            };
        }

        // Enter / Down = agla field, Up = pichla field (forms). Grids aur
        // apni keys sambhalne wale controls (search suggestions) skip hote hain.
        // NOTE: PredictFocus sirf Left/Right/Up/Down leta hai — Next/Previous
        // dene par ArgumentOutOfRangeException ata tha (Nayi Party wala bug).
        // Is liye editable fields khud dhoondh kar focus karte hain; button par
        // kabhi land nahi hota (Enter wahan Draft/Cancel daba deta).
        // onLastEnter: aakhri field par Enter = Save/confirm (jahan safe ho).
        // Enter har field se agle field par jata hai, bilkul arrow keys
        // ki tarah (FAISAL). Multiline text aur search suggestions is se
        // bahar hain — wahan Enter ka apna kaam hai.
        public static void AttachArrowNav(FrameworkElement root, Action onLastEnter = null)
        {
            root.PreviewKeyDown += delegate(object sender, KeyEventArgs e)
            {
                try
                {
                    if (e.Handled) return;
                    if (e.Key != Key.Enter && e.Key != Key.Down && e.Key != Key.Up) return;
                    var src = e.OriginalSource as DependencyObject;
                    if (src == null) return;
                    if (FindParent<DataGrid>(src) != null) return;
                    if (!IsEditable(src)) return;
                    var fe = src as FrameworkElement;
                    if (fe != null && (fe.Tag as string) == "search") return;
                    // Editable ComboBox / DatePicker ke andar wala
                    // TextBox asal control nahi hai — Down/Enter wahan
                    // dropdown ki selection hai, agla field nahi.
                    // Pehle party/supplier combo mein Down dabane se
                    // focus agle khaane par chala jata tha.
                    var combo = src as ComboBox ?? FindParent<ComboBox>(src);
                    if (combo != null)
                    {
                        if (combo.IsDropDownOpen) return;
                        src = combo;
                    }
                    else
                    {
                        var picker = src as DatePicker ?? FindParent<DatePicker>(src);
                        if (picker != null)
                        {
                            if (picker.IsDropDownOpen) return;
                            src = picker;
                        }
                    }
                    var tb = src as TextBox;
                    if (tb != null && tb.AcceptsReturn) return;

                    var found = new List<Control>();
                    CollectEditables(root, found);
                    // TabIndex diya ho to usi tartib mein, warna screen wali tartib.
                    var order = new List<KeyValuePair<int, Control>>();
                    for (int k = 0; k < found.Count; k++)
                        order.Add(new KeyValuePair<int, Control>(k, found[k]));
                    order.Sort(delegate(KeyValuePair<int, Control> a, KeyValuePair<int, Control> b)
                    {
                        int c = a.Value.TabIndex.CompareTo(b.Value.TabIndex);
                        return c != 0 ? c : a.Key.CompareTo(b.Key);
                    });
                    var fields = new List<Control>();
                    foreach (var kv in order) fields.Add(kv.Value);
                    int i = fields.IndexOf(src as Control);
                    if (i < 0) return;
                    int j = (e.Key == Key.Up) ? i - 1 : i + 1;
                    if (j < 0) return;
                    if (j >= fields.Count)
                    {
                        // Aakhri field: Enter = Save/confirm agar diya gaya ho.
                        if (e.Key == Key.Enter && onLastEnter != null)
                        {
                            onLastEnter();
                            e.Handled = true;
                        }
                        return;
                    }
                    var target = fields[j];
                    if (target.Focus())
                    {
                        var t = target as TextBox;
                        if (t != null) t.SelectAll();
                        e.Handled = true;
                    }
                }
                catch (Exception ex)
                {
                    // Focus navigation kabhi form ko crash/error na kare.
                    LogError(ex);
                }
            };
        }

        private static bool IsEditable(DependencyObject o)
        {
            return o is TextBox || o is PasswordBox || o is ComboBox ||
                   o is DatePicker || o is CheckBox;
        }

        private static void CollectEditables(DependencyObject parent, List<Control> into)
        {
            int n = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < n; i++)
            {
                var child = VisualTreeHelper.GetChild(parent, i);
                var c = child as Control;
                if (c != null && IsEditable(child) && c.IsVisible && c.IsEnabled &&
                    c.Focusable && (c.Tag as string) != "search")
                {
                    var t = child as TextBox;
                    if (t == null || !t.IsReadOnly) into.Add(c);
                }
                // ComboBox/DatePicker ke andar ke hisse alag field
                // nahi hain — un mein na ghusen.
                if (child is ComboBox || child is DatePicker) continue;
                CollectEditables(child, into);
            }
        }

        public static T FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            var p = child;
            while (p != null)
            {
                if (p is T) return (T)p;
                p = VisualTreeHelper.GetParent(p);
            }
            return null;
        }

        public static Window MakeDialog(string title, UIElement content, double width, double height)
        {
            // Dialog screen se bara na ho (125% scaling par logical size
            // chhota hai) — warna upar/neeche ke buttons kat jate hain.
            var w = new Window
            {
                Title = title.Contains("MOOSApro") ? title : title + " — MOOSApro",
                Width = Math.Min(width, SystemParameters.WorkArea.Width - 16),
                Height = Math.Min(height, SystemParameters.WorkArea.Height - 16),
                MaxWidth = SystemParameters.WorkArea.Width - 8,
                MaxHeight = SystemParameters.WorkArea.Height - 8,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Background = Bg,
                Content = content
            };
            if (Application.Current != null && Application.Current.MainWindow != null &&
                Application.Current.MainWindow.IsVisible)
                w.Owner = Application.Current.MainWindow;
            else
                w.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            return w;
        }
    }

    public abstract class Vm : INotifyPropertyChanged
    {
        public event PropertyChangedEventHandler PropertyChanged;
        protected void Raise(string name)
        {
            var h = PropertyChanged;
            if (h != null) h(this, new PropertyChangedEventArgs(name));
        }
        protected bool Set<T>(ref T field, T value, string name)
        {
            if (Equals(field, value)) return false;
            field = value;
            Raise(name);
            return true;
        }
    }

    public interface IView
    {
        void Refresh();
    }
}
