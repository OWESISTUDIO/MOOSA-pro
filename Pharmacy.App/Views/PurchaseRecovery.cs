using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Xml.Linq;

namespace Pharmacy.App.Views
{
    public partial class PurchasesView
    {
        private readonly DispatcherTimer _recoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        private readonly string RecoveryKey = "purchase.pending.v1." + App.UserName;
        private bool _recoveryReady;
        private bool _attempted;

        private void EnableRecovery()
        {
            _recoveryTimer.Tick += delegate { SaveRecovery(); };
            _newPanel.AddHandler(TextBox.TextChangedEvent, new TextChangedEventHandler(delegate { ScheduleRecovery(); }),true);
            _supplierCombo.SelectionChanged += delegate { ScheduleRecovery(); };
            _docDate.SelectedDateChanged += delegate { ScheduleRecovery(); };
            Loaded += delegate { if (!_attempted) Recover(); };
            Unloaded += delegate { if (_recoveryTimer.IsEnabled) SaveRecovery(); };
        }
        private void ScheduleRecovery()
        {
            if (!_recoveryReady || _loadingEdit || _saving || _editPurchaseId!=0 || _holdId!=0 || _lines.Count==0) return;
            _recoveryTimer.Stop();
            _recoveryTimer.Start();
        }
        private void SaveRecovery()
        {
            _recoveryTimer.Stop();
            if (!_recoveryReady || _loadingEdit || _saving || _editPurchaseId!=0 || _holdId!=0) return;
            try
            {
                var doc=new XElement("purchase",new XAttribute("supplier",SelectedSupplierId()??0),
                    new XAttribute("discount",_wholeDisc.Text),new XAttribute("paid",_paid.Text),
                    new XAttribute("batch",_batch.Text),new XAttribute("expiry",_expiry.Text),
                    new XAttribute("docNo",_docNo.Text),
                    new XAttribute("docDate",_docDate.SelectedDate.HasValue
                        ? _docDate.SelectedDate.Value.ToString("yyyy-MM-dd") : ""));
                foreach (var v in _lines)
                {
                    var row=new XElement("item",new XAttribute("id",v.Med.Id),new XAttribute("pack",v.PackSize));
                    foreach (var field in v.Fields) row.Add(new XElement("f",field.Text));
                    doc.Add(row);
                }
                App.Db.SetSetting(RecoveryKey,_lines.Count==0?"":doc.ToString(SaveOptions.DisableFormatting));
            }
            catch (Exception ex) { Ui.LogError(ex); SetStatus("Auto-save nahi hua. Purchase save karen.",true); }
        }
        private void Recover()
        {
            _attempted=true;
            try
            {
                var xml=App.Db.GetSetting(RecoveryKey,"");
                if (xml=="") return;
                if (!Ui.Confirm("Adhoori purchase mili hai. Wapas kholen?"))
                {
                    if (Ui.Confirm("Adhoori purchase ko hamesha ke liye hata dein?"))
                    { App.Db.SetSetting(RecoveryKey,""); return; }
                }
                var doc=XElement.Parse(xml);
                var recovered=new List<LineVm>();
                foreach (var item in doc.Elements("item"))
                {
                    var m=App.Db.GetMedicine((long)item.Attribute("id"));
                    if (m==null || (int)item.Attribute("pack")!=Math.Max(1,m.UnitsPerPack))
                        throw new InvalidOperationException("Medicine ya pack size badal gaya hai.");
                    var v=new LineVm { Med=m,PackSize=Math.Max(1,m.UnitsPerPack) };
                    BuildRow(v);
                    int i=0;
                    foreach (var f in item.Elements("f")) v.Fields[i++].Text=f.Value;
                    if (i!=v.Fields.Length) throw new InvalidOperationException("Incomplete purchase.");
                    recovered.Add(v);
                }
                LoadSuppliers((long)doc.Attribute("supplier"));
                _batch.Text=(string)doc.Attribute("batch");
                _expiry.Text=(string)doc.Attribute("expiry");
                _docNo.Text=(string)doc.Attribute("docNo") ?? "";
                DateTime docDate;
                _docDate.SelectedDate=DateTime.TryParse((string)doc.Attribute("docDate"),out docDate)
                    ? docDate : (DateTime?)null;
                _wholeDisc.Text=(string)doc.Attribute("discount");
                _paid.Text=(string)doc.Attribute("paid");
                _rowsPanel.Children.Clear();
                foreach (var v in recovered) { _lines.Add(v); _rowsPanel.Children.Add(v.Row); }
                Recalc(); SetStatus("Purchase recover ho gayi. Save se pehle details check karen.",false);
            }
            catch (Exception ex)
            {
                Ui.LogError(ex);
                App.Db.SetSetting(RecoveryKey+".failed."+DateTime.UtcNow.Ticks,App.Db.GetSetting(RecoveryKey,""));
                SetStatus("Purani entry recover nahi hui. Safety copy rakh li hai.",true);
            }
            finally { _recoveryReady=true; }
        }
    }
}
