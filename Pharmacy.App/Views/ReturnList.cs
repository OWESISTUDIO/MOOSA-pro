using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Pharmacy.Core;

namespace Pharmacy.App.Views
{
    internal static class ReturnList
    {
        public static void Show()
        {
            if (!App.IsAdmin) return;
            try
            {
                var root=new DockPanel();
                var search=Ui.Input();
                var summary=Ui.T("",16,true,Ui.Teal800,true);
                var top=Ui.Col(Ui.T("Expiry • Supplier return list",20,true),
                    Ui.T("Expired + next 60 days   ·   Batch cost estimate   ·   Stock mein koi tabdeeli nahi hogi",13,false,Ui.Muted,true),
                    Ui.Field("Supplier, medicine ya batch",search),summary);
                top.Margin=new Thickness(0,0,0,10);
                DockPanel.SetDock(top,Dock.Top);
                root.Children.Add(top);
                Window w=null;
                var close=Ui.Btn("Band Karen (Esc)","GhostBtn");
                close.MinHeight=44;
                close.HorizontalAlignment=HorizontalAlignment.Right;
                close.Margin=new Thickness(0,12,0,0);
                close.Click+=delegate { if (w!=null) w.Close(); };
                DockPanel.SetDock(close,Dock.Bottom);
                root.Children.Add(close);
                var table=Ui.Grid(Ui.Col("Supplier","Supplier",180),Ui.Col("Medicine","Medicine",0),
                    Ui.Col("Batch","Batch",110),Ui.Col("Expiry","Expiry",112,"dd/MM/yyyy"),
                    Ui.Col("Units","Units",72,null,true),Ui.Col("Cost (Rs)","Cost",120,"N2",true));
                root.Children.Add(table);
                var all=App.Db.ReturnList(DateTime.Today.AddDays(60));
                Action filter=delegate {
                    var rows=new List<ReturnCandidate>();
                    decimal total=0;
                    int expired=0;
                    foreach(var line in all)
                    {
                        if ((line.Supplier+" "+line.Medicine+" "+line.Batch).IndexOf(search.Text.Trim(),StringComparison.OrdinalIgnoreCase)<0) continue;
                        total+=line.Cost;
                        rows.Add(line);
                        if (line.Expiry<DateTime.Today) expired++;
                    }
                    summary.Text=rows.Count+" batches    ·    "+expired+" expired    ·    Cost "+Ui.Rs(total);
                    table.ItemsSource=rows;
                };
                var refresh=Ui.Debounce(130,filter);
                search.TextChanged+=delegate { refresh(); };
                filter();
                Ui.SearchToGrid(search,table);
                w=Ui.MakeDialog("Expiry return list",Ui.Card(root,16),970,550);
                w.Loaded+=delegate { search.Focus(); };
                w.PreviewKeyDown+=delegate(object s,KeyEventArgs e) { if (e.Key==Key.Escape) { w.Close(); e.Handled=true; } };
                w.ShowDialog();
            }
            catch(Exception ex) { Ui.Err(ex); }
        }
    }
}
