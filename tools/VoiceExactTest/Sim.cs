using System;
using System.Collections.Generic;
using System.Globalization;
using Pharmacy.Core;

namespace VoiceExactTest
{
    // VoiceAssistant.Execute/ExecuteOne/AddMedicineByVoice aur
    // BillingView ke Voice* tareeqon ki hu-ba-hu naqal, WPF
    // screen ke baghair. Parser/Matcher/Calculator/DB asal
    // Pharmacy.Core ka hai. Message panel walay wohi hain.
    // Jo cheez screen par hoti hai (reports khulna, F8/F9,
    // undo, draft) yahan sirf message hai, bill nahi badalta —
    // app mein bhi bill nahi badalta.
    class Sim
    {
        private readonly PharmacyDb _db;
        public bool Wholesale;                 // default Retail (WalkIn)
        public readonly List<BillLine> Lines = new List<BillLine>();
        private int _selected = -1;
        private Party _party;
        private string _customer = "";
        private decimal _cash, _paid, _billDisc;
        private bool _useAmount;
        public bool Printed, Saved;

        private VoiceCommand _pendingCmd;
        private List<VoiceMatch> _pendingChoices;
        private List<VoiceCommand> _pendingQueue;
        private double _pendingConfidence;
        private bool _expectParty;
        private int _resumeAfterParty;
        private bool _askPrintAfterMedicine;

        public Sim(PharmacyDb db) { _db = db; }

        public string StateText()
        {
            return (Wholesale ? "Wholesale" : "Retail") +
                " bill, khaali, party koi nahi, Admin login";
        }

        public string BillText()
        {
            var t = Totals();
            string s = (Wholesale ? "Wholesale" : "Retail") +
                (_party != null ? " party=" + _party.Name : "") +
                (_customer.Length > 0 ? " customer=" + _customer : "") +
                " | " + Lines.Count + " row | Total " + Rs(t.Total);
            if (_pendingChoices != null)
            {
                s += " | CHOICE pending";
                if (_pendingQueue != null && _pendingQueue.Count > 0)
                {
                    var q = new List<string>();
                    foreach (var c in _pendingQueue)
                        q.Add(c.Action + (string.IsNullOrEmpty(c.Text)
                            ? "" : " \"" + c.Text + "\""));
                    s += " | baqi queue: " + string.Join(", ", q.ToArray());
                }
            }
            if (_expectParty) s += " | PARTY naam pending";
            return s;
        }

        private BillTotals Totals()
        {
            var cur = new List<BillLine>();
            foreach (var l in Lines)
                if (l.PackQty + l.LooseQty + l.FreeLooseQty + l.FreeQty > 0)
                    cur.Add(l);
            return Calculator.Compute(cur,
                _useAmount ? 0m : _billDisc,
                _useAmount ? _billDisc : 0m, _useAmount, _cash);
        }

        private static string Rs(decimal v)
        {
            return "Rs " + v.ToString("#,##0.##",
                CultureInfo.InvariantCulture);
        }

        private string TotalText { get { return Rs(Totals().Total); } }

        // WhisperPrompt() ki naqal — VoiceAssistant.cs se sync rakhen.
        // App mein snapshot UI thread par banta hai (background
        // DB nahi parhta); yahan ek hi thread hai, natija wohi.
        private static string PromptSafe(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            return name.Replace('"', ' ').Replace('\\', ' ')
                       .Replace('\r', ' ').Replace('\n', ' ').Trim();
        }
        public string WhisperPrompt()
        {
            try
            {
                if (_pendingChoices != null && _pendingChoices.Count > 0)
                {
                    var names = new List<string>();
                    foreach (var c in _pendingChoices)
                    {
                        string n = PromptSafe(c.Medicine.Name);
                        if (n.Length > 0) names.Add(n);
                    }
                    return string.Join(" ", names.ToArray()) +
                           " ایک دو تین چار پانچ";
                }
                if (_expectParty)
                {
                    var names = new List<string>();
                    int chars = 0;
                    foreach (var party in _db.ListParties())
                    {
                        string n = PromptSafe(party.Name);
                        if (n.Length == 0) continue;
                        names.Add(n);
                        chars += n.Length + 1;
                        if (names.Count >= 25 || chars > 400) break;
                    }
                    return "پارٹی کا نام لکھ دو نئی پارٹی بناؤ " +
                           string.Join(" ", names.ToArray());
                }
            }
            catch { }
            // Hukm shaklen (print kar/karo/kar do/karen/
            // isko print karo, parchi nikalo, chhaap do)
            // parser samajhta hai — prompt mein daalna
            // exact test mein nuqsan nikla (2026-12-17:
            // lambi prompt par syrup چھرپ suna, bill
            // 0 row, waqt bhi barha; sirf 2 lafz barhane
            // par bhi transcript bigra). Prompt wohi
            // tested wali rakhi hai.
            return "کالپول بروفین آگمنٹن پیناڈول " +
                   "سیرپ ڈبہ ڈسکاؤنٹ پرسنٹ فری میں سب کے اوپر " +
                   "ہول سیل بل بناؤ پرچیز ریٹ پرنٹ کرو رپورٹ دکھاؤ " +
                   "پورے ہفتے مہینے واپس بل ایک دو تین چار " +
                   "پانچ دس بارہ بیس تیس";
        }

        private void ClearContext()
        {
            _expectParty = false;
            _resumeAfterParty = 0;
            _askPrintAfterMedicine = false;
            _pendingCmd = null;
            _pendingChoices = null;
            _pendingQueue = null;
        }

        private string MaybeAskPrint(string msg)
        {
            if (!_askPrintAfterMedicine) return msg;
            _askPrintAfterMedicine = false;
            return msg + "\nAb 'print karo' bolen to print ho jayega.";
        }

        public string Execute(string heard, double confidence)
        {
            string result;
            if (_pendingChoices != null && _pendingCmd != null)
            {
                if (VoiceParser.IsCancel(heard))
                {
                    ClearChoices(); _pendingQueue = null;
                    return "Dawai choice cancel ho gayi — jo chahiye dobara bolen.";
                }
                int pick = PickNumber(heard);
                if (pick < 1 || pick > _pendingChoices.Count)
                {
                    double best = 0.6; int bestIdx = -1;
                    for (int i = 0; i < _pendingChoices.Count; i++)
                    {
                        double sc = VoiceMatcher.Score(heard,
                            _pendingChoices[i].Medicine.Name);
                        if (sc > best) { best = sc; bestIdx = i; }
                    }
                    if (bestIdx >= 0) pick = bestIdx + 1;
                }
                if (pick >= 1 && pick <= _pendingChoices.Count)
                {
                    var cmd = _pendingCmd;
                    var med = _pendingChoices[pick - 1].Medicine;
                    RememberVoicePick(_pendingCmd.Text, med);
                    ClearChoices();
                    result = MaybeAskPrint(VoiceAddMedicine(med, cmd));
                    string rest = ResumeQueue();
                    return rest == null ? result : result + "\n" + rest;
                }
                var probe = VoiceParser.Parse(heard);
                bool explicitCmd = false;
                foreach (var pc in probe)
                    if (pc.Action != VoiceAction.Unknown) explicitCmd = true;
                if (!explicitCmd)
                    return "Konsi dawai? Number ya naam bolen, ya 'cancel' bolen.";
                if (VoiceParser.IsLookAway(probe))
                    return RunCommands(probe, confidence) +
                        "\nDawai choice abhi baqi hai — number ya naam bolen.";
                ClearChoices(); _pendingQueue = null;
            }

            if (_expectParty)
            {
                if (VoiceParser.IsCancel(heard))
                {
                    ClearContext();
                    return "Theek hai, print/save rok diya. Party ka naam jab chahen bol den.";
                }
                var answer = VoiceParser.ExtractPartyAnswer(heard);
                if (answer != null) return ApplyPartyAnswer(answer);
                var probe2 = VoiceParser.Parse(heard);
                if (VoiceParser.IsLookAway(probe2))
                    return RunCommands(probe2, confidence) +
                        "\nParty ka naam abhi baqi hai — naam bolen to " +
                        (_resumeAfterParty == 1 ? "print" :
                         _resumeAfterParty == 2 ? "save" : "bill") +
                        " khud ho jayega.";
                ClearContext();
            }

            return RunCommands(VoiceParser.Parse(heard), confidence);
        }

        private string RunCommands(List<VoiceCommand> commands,
                                   double confidence)
        {
            var messages = new List<string>();
            var choiceBefore = _pendingChoices;
            for (int i = 0; i < commands.Count; i++)
            {
                string msg = ExecuteOne(commands[i], confidence);
                if (!string.IsNullOrEmpty(msg)) messages.Add(msg);
                if (_pendingChoices != null &&
                    _pendingChoices != choiceBefore)
                {
                    _pendingQueue = commands.GetRange(
                        i + 1, commands.Count - i - 1);
                    _pendingConfidence = confidence;
                    break;
                }
            }
            return string.Join("\n", messages.ToArray());
        }

        private string ResumeQueue()
        {
            var queue = _pendingQueue;
            _pendingQueue = null;
            if (queue != null && queue.Count > 0)
                return RunCommands(queue, _pendingConfidence);
            return null;
        }

        private static int PickNumber(string heard)
        {
            string norm = VoiceParser.Normalize(heard);
            foreach (var t in norm.Split(' '))
            {
                int n;
                if (int.TryParse(t, out n)) return n;
                if (t == "ek" || t == "aik" || t == "one" || t == "pehli") return 1;
                if (t == "do" || t == "two" || t == "doosri" || t == "dusri") return 2;
                if (t == "teen" || t == "three" || t == "teesri") return 3;
                if (t == "char" || t == "chaar" || t == "four") return 4;
                if (t == "paanch" || t == "panch" || t == "five") return 5;
            }
            return 0;
        }

        private void ClearChoices()
        {
            _pendingCmd = null;
            _pendingChoices = null;
        }

        private string ApplyPartyAnswer(VoiceCommand cmd)
        {
            string msg; bool ok;
            if (cmd.CreateParty) { msg = VoiceCreateParty(cmd.Text); ok = true; }
            else
            {
                List<string> near;
                msg = VoiceSetParty(cmd.Text, out near);
                ok = msg != null;
                if (!ok)
                    msg = near.Count > 0
                        ? "'" + cmd.Text + "' naam ki party pakki nahi mili. Qareebi: " +
                          string.Join(", ", near.ToArray()) +
                          " — poora naam dobara bolen."
                        : "'" + cmd.Text + "' naam ki party nahi hai. Naam dobara bolen, ya 'nayi party banao " +
                          cmd.Text + "' bolen, ya 'cancel' bolen.";
            }
            if (!ok) return msg;
            int resume = _resumeAfterParty;
            _expectParty = false; _resumeAfterParty = 0;
            if (resume == 1)
                return msg + "\n" + ExecuteOne(new VoiceCommand
                    { Action = VoiceAction.Print, Heard = cmd.Heard }, 1.0);
            if (resume == 2)
                return msg + "\n" + ExecuteOne(new VoiceCommand
                    { Action = VoiceAction.Save, Heard = cmd.Heard }, 1.0);
            return msg;
        }

        public string SetMode(string mode)
        {
            Wholesale = mode == "Wholesale";
            return Wholesale ? "Wholesale mode lag gaya."
                             : "Retail mode lag gaya.";
        }

        private string ExecuteOne(VoiceCommand cmd, double confidence)
        {
            switch (cmd.Action)
            {
                case VoiceAction.StopVoice:
                    return "Voice band ho gaya.";
                case VoiceAction.Help:
                    return "Bol sakte hain: wholesale/retail bill banao, dawai ka naam + dabba/loose + discount + rate, party ka naam, cash/paid, print karo, save karo, draft, undo, redo, aaj ki sale, stock kam dikhao, poore hafte ki reports dikhao, wapis bill par jao, voice band karo.";
                case VoiceAction.Shortcuts:
                    return "Shortcuts khul gaye.";
                case VoiceAction.Navigate:
                    if (cmd.Text == "Reports")
                    {
                        string period = cmd.Mode == "week"
                            ? "Poore hafte ki reports"
                            : cmd.Mode == "month" ? "Is mahine ki reports"
                            : cmd.Mode == "today" ? "Aaj ki reports"
                            : "Reports";
                        return period + " khul gayi." +
                            (Lines.Count > 0
                                ? " Bill waisa hi hai — 'wapis bill par jao' bolen to wahin se aage chalega."
                                : "");
                    }
                    return cmd.Text + " screen khul gayi." +
                        (cmd.Text != "Billing" && Lines.Count > 0
                            ? " Bill waisa hi hai — 'wapis bill par jao' bolen."
                            : "");
                case VoiceAction.NewBill:
                    ClearContext();
                    Lines.Clear(); _selected = -1; _party = null;
                    _customer = ""; _cash = 0; _paid = 0; _billDisc = 0;
                    Printed = false; Saved = false;
                    if (cmd.Mode.Length > 0)
                        return "Naya bill tayyar hai. " + SetMode(cmd.Mode);
                    return "Naya bill tayyar hai — dawai bolen.";
                case VoiceAction.SetMode:
                    ClearContext();
                    return SetMode(cmd.Mode);
                case VoiceAction.AddMedicine:
                    return AddMedicineByVoice(cmd);
                case VoiceAction.SetLineField:
                    return VoiceSetLineFields(cmd);
                case VoiceAction.DeleteLine:
                    return VoiceDeleteLine(cmd.Text);
                case VoiceAction.Print:
                {
                    string blocker = VoiceBillBlocker();
                    if (blocker == "party")
                    {
                        _expectParty = true; _resumeAfterParty = 1;
                        return "Wholesale bill hai, party ka naam bolen — naam atay hi print kar dunga. (Rokna ho to 'cancel' bolen)";
                    }
                    if (blocker == "empty")
                    {
                        _askPrintAfterMedicine = true;
                        return "Bill khaali hai — pehle dawai bolen, phir print hoga.";
                    }
                    _askPrintAfterMedicine = false;
                    Printed = true;
                    return "Bill print ho raha hai.";
                }
                case VoiceAction.Save:
                {
                    string blocker = VoiceBillBlocker();
                    if (blocker == "party")
                    {
                        _expectParty = true; _resumeAfterParty = 2;
                        return "Wholesale bill hai, party ka naam bolen — naam atay hi save kar dunga. (Rokna ho to 'cancel' bolen)";
                    }
                    if (blocker == "empty")
                        return "Bill khaali hai — pehle dawai bolen, phir save hoga.";
                    Saved = true;
                    return "Bill save ho gaya.";
                }
                case VoiceAction.Draft:
                    return "Draft save ho gaya. [test: draft DB mein nahi likha]";
                case VoiceAction.LastBill:
                    return "Aakhri bill ki copy khul gayi. [test: copy nahi kholi]";
                case VoiceAction.Undo:
                    return "Undo ho gaya. [test: undo simulate nahi hua]";
                case VoiceAction.Redo:
                    return "Redo ho gaya. [test: redo simulate nahi hua]";
                case VoiceAction.TodaySale:
                    return "Aaj ki sale khul gayi.";
                case VoiceAction.Refresh:
                    return "Screen taaza ho gayi.";
                case VoiceAction.SetParty:
                {
                    if (cmd.CreateParty)
                    {
                        string created = VoiceCreateParty(cmd.Text);
                        int resume = _resumeAfterParty;
                        ClearContext();
                        if (resume == 1)
                            return created + "\n" + ExecuteOne(new VoiceCommand
                                { Action = VoiceAction.Print, Heard = cmd.Heard }, 1.0);
                        if (resume == 2)
                            return created + "\n" + ExecuteOne(new VoiceCommand
                                { Action = VoiceAction.Save, Heard = cmd.Heard }, 1.0);
                        return created;
                    }
                    if (cmd.Mode.Length == 0 && !Wholesale)
                    {
                        _customer = cmd.Text;
                        return "Customer ka naam lag gaya: " + cmd.Text + ".";
                    }
                    List<string> near;
                    string msg = VoiceSetParty(cmd.Text, out near);
                    if (msg != null)
                    {
                        int resume = _resumeAfterParty;
                        ClearContext();
                        if (resume == 1)
                            return msg + "\n" + ExecuteOne(new VoiceCommand
                                { Action = VoiceAction.Print, Heard = cmd.Heard }, 1.0);
                        if (resume == 2)
                            return msg + "\n" + ExecuteOne(new VoiceCommand
                                { Action = VoiceAction.Save, Heard = cmd.Heard }, 1.0);
                        return msg;
                    }
                    _expectParty = true;
                    return near.Count > 0
                        ? "'" + cmd.Text + "' naam ki party pakki nahi mili. Qareebi: " +
                          string.Join(", ", near.ToArray()) +
                          " — poora naam dobara bolen."
                        : "'" + cmd.Text + "' naam ki party nahi hai. Naam dobara bolen, ya 'nayi party banao " +
                          cmd.Text + "' bolen, ya 'cancel' bolen.";
                }
                case VoiceAction.SetCash:
                    _cash = cmd.Number ?? 0m;
                    return "Cash mila " + Rs(_cash) + " lag gaya. Total " + TotalText + ".";
                case VoiceAction.SetPaid:
                    _paid = cmd.Number ?? 0m;
                    return "Paid " + Rs(_paid) + " lag gaya. Total " + TotalText + ".";
                case VoiceAction.SetBillDiscount:
                    _useAmount = !cmd.Percent;
                    _billDisc = cmd.Number ?? 0m;
                    return "Poore bill par discount " +
                        (cmd.Percent ? _billDisc + "%" : Rs(_billDisc)) +
                        " lag gaya. Total " + TotalText + ".";
                case VoiceAction.SearchMedicine:
                    return "'" + cmd.Text + "' ki dawaiyan dikha di hain.";
                case VoiceAction.MedicineFilter:
                    return cmd.Text + " wali dawaiyan dikha di hain.";
                case VoiceAction.RateHistory:
                    return "Wholesale rate history khul gayi (F9).";
                case VoiceAction.PurchaseHistory:
                    return "Purchase history khul gayi (F8) — dawai kitne ki aayi.";
                case VoiceAction.EditMedicine:
                    return "Dawai ki edit khul gayi (F3).";
                case VoiceAction.Logout:
                    return "Logout ho raha hai.";
                default:
                    return "Samajh nahi aya: “" + cmd.Heard +
                        "”. Misal: “Panadol 2 dabba 12 percent discount” ya “madad” bolen.";
            }
        }

        private void RememberVoicePick(string text, Medicine med)
        {
            try { _db.SetSetting("voice_pref:" +
                VoiceParser.Normalize(text ?? ""),
                med.Id.ToString()); } catch { }
        }

        private Medicine RecalledVoicePick(string text,
                                           List<VoiceMatch> ranked)
        {
            long id;
            if (!long.TryParse(_db.GetSetting("voice_pref:" +
                    VoiceParser.Normalize(text ?? ""), ""),
                    out id)) return null;
            foreach (var m in ranked)
                if (m.Medicine.Id == id) return m.Medicine;
            return null;
        }

        private string AddMedicineByVoice(VoiceCommand cmd)
        {
            var seen = new Dictionary<long, Medicine>();
            foreach (var m in _db.SearchMedicines(cmd.Text, 60))
                seen[m.Id] = m;
            string first = cmd.Text.Split(' ')[0];
            if (first.Length >= 3 && first != cmd.Text)
                foreach (var m in _db.SearchMedicines(first, 60))
                    seen[m.Id] = m;
            if (seen.Count == 0 && first.Length > 4)
                foreach (var m in _db.SearchMedicines(
                             first.Substring(0, 4), 60))
                    seen[m.Id] = m;

            var ranked = VoiceMatcher.Rank(cmd.Text, seen.Values, 5);
            if (ranked.Count == 0)
                return "'" + cmd.Text + "' naam ki dawai nahi mili. Naam dobara saaf bolen ya search mein likhen.";
            if (VoiceMatcher.Confident(ranked))
            {
                RememberVoicePick(cmd.Text, ranked[0].Medicine);
                return MaybeAskPrint(
                    VoiceAddMedicine(ranked[0].Medicine, cmd));
            }
            var pref = RecalledVoicePick(cmd.Text, ranked);
            if (pref != null)
                return MaybeAskPrint(VoiceAddMedicine(pref, cmd));
            _pendingCmd = cmd;
            _pendingChoices = ranked;
            var sb = new System.Text.StringBuilder();
            sb.Append("'" + cmd.Text +
                "' se milti julti dawaiyan hain — konsi wali?");
            for (int i = 0; i < ranked.Count; i++)
                sb.Append("\n   " + (i + 1) + ". " + ranked[i].Medicine.Name +
                    (string.IsNullOrEmpty(ranked[i].Medicine.Pack)
                        ? "" : "  (" + ranked[i].Medicine.Pack + ")") +
                    "  [score " + ranked[i].Score.ToString("0.00",
                        CultureInfo.InvariantCulture) + "]");
            return sb.ToString();
        }

        private void VoiceApplyFields(BillLine line, VoiceCommand cmd,
                                      bool isNew)
        {
            if (cmd.BareQty && cmd.Dabba.HasValue && !cmd.Loose.HasValue)
            {
                if (Wholesale) { line.PackQty = cmd.Dabba.Value; line.LooseQty = 0; }
                else { line.LooseQty = cmd.Dabba.Value; line.PackQty = 0; }
            }
            else
            {
                if (cmd.Dabba.HasValue)
                {
                    line.PackQty = cmd.Dabba.Value;
                    if (isNew && !cmd.Loose.HasValue) line.LooseQty = 0;
                }
                if (cmd.Loose.HasValue)
                {
                    line.LooseQty = cmd.Loose.Value;
                    if (isNew && !cmd.Dabba.HasValue) line.PackQty = 0;
                }
            }
            if (cmd.Rate.HasValue) line.Rate = cmd.Rate.Value;
            if (cmd.Disc1.HasValue) line.DiscountPct = cmd.Disc1.Value;
            if (cmd.Disc2.HasValue) line.DiscountPct2 = cmd.Disc2.Value;
            if (cmd.FreeDabba.HasValue) line.FreeQty = cmd.FreeDabba.Value;
            if (cmd.FreeLoose.HasValue) line.FreeLooseQty = cmd.FreeLoose.Value;
            if (cmd.Gst.HasValue) line.GstPct = cmd.Gst.Value;
        }

        private string VoiceAddMedicine(Medicine med, VoiceCommand cmd)
        {
            if (cmd.Mode == "Wholesale" || cmd.Mode == "Retail")
                SetMode(cmd.Mode);
            foreach (var existing in Lines)
            {
                if (existing.MedicineId == med.Id)
                {
                    VoiceApplyFields(existing, cmd, false);
                    _selected = Lines.IndexOf(existing);
                    return med.Name + " pehle se bill mein thi — boli hui tabdeeli usi row par lag gayi. Total " +
                        TotalText + ".";
                }
            }
            if (med.LockForSale)
                return med.Name + " bill mein shamil nahi hui (Lock for Sale?).";
            decimal rate = Wholesale ? med.WholesaleRate : med.RetailRate;
            if (rate <= 0) rate = Wholesale ? med.RetailRate : med.WholesaleRate;
            var line = new BillLine
            {
                MedicineId = med.Id,
                Name = med.Name,
                Pack = med.Pack,
                PackQty = Wholesale ? 1 : 0,
                LooseQty = Wholesale ? 0 : 1,
                UnitsPerPack = Math.Max(1, med.UnitsPerPack),
                Rate = rate,
                DiscountPct = med.DiscountPct,
                DiscountPct2 = med.DiscountPct2,
                GstPct = med.GstPct,
                SalesTaxPerUnit = med.SalesTaxPerUnit,
                CostPerUnit = Calculator.PerUnitRate(med.CostRate,
                    Math.Max(1, med.UnitsPerPack))
            };
            Lines.Add(line);
            _selected = Lines.Count - 1;
            VoiceApplyFields(line, cmd, true);
            return med.Name + " bill mein shamil ho gayi. Total " +
                   TotalText + ".";
        }

        private string VoiceSetLineFields(VoiceCommand cmd)
        {
            if (Lines.Count == 0)
                return "Bill khaali hai — pehle dawai bolen, phir ye tabdeeli hogi.";
            if (cmd.Text == "sab")
            {
                foreach (var line in Lines)
                    VoiceApplyFields(line, cmd, false);
                return "Sab dawaiyon par tabdeeli lag gayi. Total " +
                       TotalText + ".";
            }
            var vm = _selected >= 0 && _selected < Lines.Count
                ? Lines[_selected] : Lines[Lines.Count - 1];
            VoiceApplyFields(vm, cmd, false);
            return vm.Name + " par tabdeeli lag gayi. Total " +
                   TotalText + ".";
        }

        private string VoiceDeleteLine(string name)
        {
            if (Lines.Count == 0)
                return "Bill khaali hai, hatane ko kuch nahi.";
            BillLine target = null;
            if (!string.IsNullOrWhiteSpace(name))
            {
                double best = 0.55;
                foreach (var vm in Lines)
                {
                    double score = VoiceMatcher.Score(name, vm.Name);
                    if (score > best) { best = score; target = vm; }
                }
                if (target == null)
                    return "'" + name + "' bill mein nahi mili, kuch nahi hataya.";
            }
            else
                target = _selected >= 0 && _selected < Lines.Count
                    ? Lines[_selected] : Lines[Lines.Count - 1];
            // App mein confirmation dialog ata hai (Enter = Haan);
            // test mein row abhi nahi hatayi — Enter farz nahi kiya.
            return target.Name + " hatane ki confirmation ayegi — Enter dabayen to hat jayegi. [test: row abhi bill mein hai]";
        }

        private string VoiceSetParty(string name, out List<string> near)
        {
            near = new List<string>();
            if (!Wholesale) SetMode("Wholesale");
            var parties = _db.ListParties();
            Party best = null; double bestScore = 0, second = 0;
            foreach (var party in parties)
            {
                double score = VoiceMatcher.Score(name, party.Name);
                if (score > bestScore)
                { second = bestScore; bestScore = score; best = party; }
                else if (score > second) second = score;
                if (score >= 0.5) near.Add(party.Name);
            }
            if (best != null && bestScore >= 0.72 &&
                bestScore - second >= 0.08)
            {
                _party = best;
                return "Party lag gayi: " + best.Name +
                    " — purana Balance " + Rs(_db.PartyBalance(best.Id)) + ".";
            }
            return null;
        }

        private string VoiceCreateParty(string name)
        {
            List<string> near;
            string existing = VoiceSetParty(name, out near);
            if (existing != null) return existing;
            long id = _db.SaveParty(0, name, "", 0m);
            if (!Wholesale) SetMode("Wholesale");
            foreach (var p in _db.ListParties())
                if (p.Id == id) _party = p;
            return "Nayi party ban gayi: " + name +
                " — purana Balance " + Rs(_db.PartyBalance(id)) + ".";
        }

        private string VoiceBillBlocker()
        {
            int cur = 0;
            foreach (var l in Lines)
                if (l.PackQty + l.LooseQty + l.FreeLooseQty + l.FreeQty > 0)
                    cur++;
            if (cur == 0) return "empty";
            if (Wholesale && _party == null) return "party";
            return null;
        }
    }
}
