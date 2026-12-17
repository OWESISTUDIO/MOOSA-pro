# PharmaPro — Pharmacy Software (Phase 1)

POS + stock + expiry + wholesale khata software for pharmacies. Windows 7 SP1 → Windows 11.
Offline-first: saara data ek hi SQLite file mein rehta hai.

## Pehli dafa chalana (Windows par)

1. **Visual Studio 2022** (Community, free) install karen — ".NET desktop development" workload ke sath.
   Sirf build karna hai to .NET SDK bhi chalega: https://dotnet.microsoft.com/download
2. `Pharmacy.sln` kholen, ya command line par:
   ```
   dotnet build Pharmacy.App\Pharmacy.App.csproj -c Release
   ```
3. Chalayen: `Pharmacy.App\bin\Release\net48\Pharmacy.App.exe`
   (Visual Studio mein F5 bhi chalega.)

## Login

- **Admin:** sirf password — default **`admin123`** (pehli dafa ke baad Admin → Settings se badal len!)
  Settings → **Admin Password → Password Khatam Karen** se password khatam bhi ho
  sakta hai (mojooda password + tasdeeq ke baad); phir Admin login par password
  nahi manga jayega. Dobara lagana ho to wahin naya password set karen.
- **User:** naam chunen, password agar Admin ne rakha ho to wo likhen.
  User sirf billing/stock dekh sakta hai; rates, reports (munafa), import, backup sirf Admin ke paas hain.
- **Contact Us:** login screen aur Admin → Settings dono par support number
  **+923214929041** dikhta hai; Settings se number Copy bhi ho jata hai.

## Reports download / WhatsApp

Admin → Reports: **Daily** (date chunen), **Weekly** (last 7 din), **Monthly**
(mahina chunen) ya **Custom Days** (From–To). Phir:

- **PDF Download (F8)** — khoobsurat A4 report: summary, day-by-day sale,
  daily report mein bills ki list, top medicines, party udhaar.
- **Excel Download** — .xlsx (accountant ke liye; CSV bhi save dialog se milta hai).
- **WhatsApp par bhejen** — sirf **Windows 10/11** par nazar ata hai (software khud
  detect karta hai; Windows 7/8 par button hi nahi ata). PDF banti hai aur Windows
  Share khulta hai: WhatsApp chunen → contact chunen → PDF attached hogi → Send dabayen.

## Data kahan hai

- Database: `%AppData%\PharmaPro\pharmacy.db`
- Pehli dafa software `pharmacy-seed.db` (23,012 medicines + rates, SeaSoft export 09-Dec-2026 se)
  ko copy karke shuru hota hai — customer ko medicines/rates tayyar milte hain.
- **Auto-backup:** roz ek copy khud `Documents\MOOSApro Backup` mein banti hai (aakhri 7 din).
- **Backup:** Admin → Backup Export se file save karen. Naye PC par software install karke
  Backup Import se wahi file daal den — saara data wapis aa jayega.

## Medicines / rates update (roz ka kaam)

Admin → Import Medicines:
- SeaSoft wala CSV export seedha chalta hai (headers khud pehchan leta hai).
- Excel (.xlsx) bhi chalta hai — columns map karke preview dekh kar import karen.
- Import se purani medicines ke rates update ho jate hain, nayi shamil ho jati hain.
  Stock/bills ko kuch nahi hota.

Sab se saaf import ke liye Excel ke pehle row mein ye headers rakhen:
`Code, Name, Generic, Company, Pack, Units, Retail Rate, Wholesale Rate, Cost Rate, Barcode`

## Medicines & Stock (ek hi screen)

Upar wale tabs mein **Medicines & Stock** ek hi screen hai — dawaiyan, rates,
stock aur nearest expiry sab yahin. Filter chips: **Sab Dawaiyan / Low Stock /
Expiry Qareeb / Expired / Stock Nahi**. Har row par View / Edit / **Stock**
/ Delete hai. **Stock** dabane par poori detail khulti hai: mojooda stock
(pack + loose), kul kitna aya, kul kitna gaya, **Stock History** (kab aya,
kahan gaya — opening/purchase/sale/return/modify, har line par balance) aur
batches expiry ke hisaab se.

**Opening Stock** (pehle din ka stock): Medicines & Stock screen ya Admin se
"Opening Stock" button — dawai search karen, Pack Qty + Loose Qty, expiry aur
cost (optional) likhen, Enter dabate jayen; aakhri khaane par Enter se save
ho kar agli dawai ke liye tayar. Sirf keyboard se poora stock chadh jata hai.
Baad ka stock Purchases se ata hai. ("Stock Set" wala purana option khatam
kar diya gaya hai.)

## Billing screen (purchase wali tartib)

Sab se oopar **Retail / Wholesale** select, sath naam/party aur party ka
**Balance**; search wali line par **Invoice #** aur **Date**; dawaiyon ki
rows poori chaudai mein; saari amounts neeche footer mein — Subtotal,
Item Discount, S.Tax, Discount (%/Rs), GST, **TOTAL**, phir Cash/Wapsi
(retail) ya Paid/**Total Balance** (wholesale) aur Draft/Print/Save.

- **Balance** selected party ka purana udhaar hai, bilkul sahi rakam.
  Bill bante waqt is par is bill ka asar nahi hota — maslan Balance
  20,000 hai aur 5,000 ka bill ban raha hai to Balance 20,000 hi
  rahega. Save honay par khata update ho jata hai aur agle bill par
  naya Balance ata hai.
- **Duplicate dawai:** jo dawai bill mein pehle se hai, wahi dobara
  search/barcode se add nahi hogi aur qty bhi khud nahi barhegi —
  search list mein "BILL MEIN HAI" likha ayega, add karne ki koshish
  par purani row highlight ho kar message ayega "Pehle se bill mein
  hai — Enter dabayen, aage chalen." Enter dabane se usi row ki qty
  par chale jayenge (qty wahan badal len), ya agli dawai likhna shuru
  kar den — rukna nahi parega. Barcode Mode mein Enter sirf message
  saaf karta hai, scan chalta rehta hai.
- **Total Balance** = purana Balance + is bill ka baqi (Total − Paid),
  save se pehle preview ke tor par. Bill modify karte waqt purana
  Balance is bill ka purana baqi minus karke dikhta hai, taake wahi
  rakam do dafa na gini jaye.

## Bill / Purchase modify

- **Har bill modify:** Previous Bills mein har bill ki row par **Modify** —
  bill Billing screen par khulta hai, tabdeeli karke Save/Print karen. Wahi
  bill number rehta hai, purana stock wapis aur naya kat jata hai, party
  khata naye total ke hisaab se adjust ho jata hai. Return shuda bill
  modify nahi hota.
- **TP auto (medicine edit):** "TP Rate (Wholesale)" label ke sath chhota % khaana (default 15) — retail badalte hi TP realtime khud banta hai (400 par 15% = 340), % badlen to usi hisaab se. Dialog khulte hi purana TP nahi badalta.
- **Purchase tarteeb:** Qty Dabba pehle, phir Qty Loose; Free Dabba pehle, phir Free Loose.
- **Billing tarteeb:** dawai add hotay hi focus pehle Dabba par (retail/
  wholesale dono), Enter tarteeb se Dabba → Loose → Rate → Discounts →
  Free Dabba → Free Loose → GST → Search; koi khaana skip nahi hota.
- **Purchase modify:** Purchases screen par **Purani Purchases** tab — har
  purchase par **Modify**. Save par stock aur supplier khata adjust.
- **Purchase mein FREE + discount:** har item par **FREE** (bonus — stock
  mein ata hai, amount mein nahi) aur **DISC %** khaana hai, aur side par
  **Poori Purchase Discount %** bhi — donon ek sath lag sakte hain.

## Keyboard shortcuts

| Key | Kaam |
|---|---|
| F2 | Naya bill |
| F3 | Select dawai ki edit — Billing (sale), Purchases aur Medicines par direct rates waghaira badlen |
| F8 | Purchase history — select dawai hamen kitne ki aayi (TP rate, discount, net rate; sirf purchase); Reports par download |
| F4 | Draft save |
| F9 | Wholesale rate history — select dawai sab wholesalers ko kitne rate par di (retail shamil nahi; F6 bhi chalta hai; Enter se chuna rate bill par lag jata hai) |
| F10 | Today Sale — aaj ke tamam bill, Open / Modify / Print |
| F7 | Aakhri bill ki copy (repeat bill) |
| F12 | Bill save + print |
| Ctrl+S | Bill save (baghair print) |
| Ctrl+F | Search |
| ← → | Khaanon mein aage/peeche (Billing/Purchase rows samait; text ke beech mein pehle caret chalta hai) |
| ↑ ↓ | Oopar/neeche wali row ka wohi khaana; list mein row badlen |
| Enter | Agla field / item shamil (purana flow waisa hi) |
| Tab / Shift+Tab | Har button/khaane tak; list mein Right se Open/Modify/Print buttons par, Enter = wohi button |
| Del | Select dawai bill/purchase se hatayen — confirmation ayegi, ek Enter se delete |
| Ctrl+Z | Undo — aakhri action wapis (dawai delete/edit, bill modify, purchase, payment, khata, draft, hold, cash, import — sab; hati hui bill/purchase row bhi). Saved bill undo se nahi hatega, us ke liye Modify/Sale Return hai. License/password/printer settings undo se kabhi nahi badlenge |
| Ctrl+Y | Redo — undo kiya hua action dobara (Ctrl+Shift+Z bhi). Upar wale Undo/Redo buttons bhi yahi karte hain, tooltip mein likha ata hai ke kya wapis hoga. Aakhri 200 action yaad rehte hain, software band karke kholen to bhi |
| F5 | Screen refresh |
| Ctrl+Tab / Ctrl+Shift+Tab | Agli / pichli screen |
| Esc | Wapis / band |

## Print

Parchi size ek hi choice hai: 80mm bari parchi (default), 58mm chhoti parchi, ya A4 invoice —
bill printer ke **printable hisse ke andar** center hota hai (80mm par content
63.5mm, 58mm par 41.3mm, donon taraf mehfooz margin), is liye daayan kinara
kat-ta nahi. Printer apna printable area bataye to bill usi ke hisaab se
banta hai.
Settings → Print Setting se chunen, print preview par bhi badal sakte hain, software yaad rakh leta hai.
Printer bhi wahi chuna jata hai: "Auto" par software khud asal printer dhoondhta hai (thermal
parchi ke liye thermal/POS printer pehle). Windows ka default "Microsoft Print to PDF" ho to
bhi PDF save nahi ayega — PDF/XPS/Fax/OneNote jese virtual printer kabhi nahi chune jate.
Koi asal printer na mile to saaf message ata hai, bill save mehfooz rehta hai.

## Project structure

- `Pharmacy.Core` — calculations, database, import (netstandard2.0). Saara hisaab yahin hai, unit-tested.
- `Pharmacy.App` — WPF screenen (.NET Framework 4.8, Windows 7+).
- `Pharmacy.Tests` — Core ke tests (Linux/Windows dono par chalte hain):
  `dotnet run --project Pharmacy.Tests -- <SeaSoft.csv ka path>`
- `tools/SeedGen` — SeaSoft CSV se `pharmacy-seed.db` dobara banane ke liye.

## License / Activation (Phase 2)

- Pehli dafa **14 din ka trial** milta hai; upar banner mein din nazar ate hain.
- Trial/license khatam ho to activation screen ati hai — data bilkul mehfooz rehta hai.
- Customer screen par likha **PC Code** (XXXX-XXXX-XXXX-XXXX) WhatsApp karta hai;
  FAISAL KeyGen se us PC ke liye code banata hai (1 mahina / 1 saal / lifetime).
  Code sirf usi computer par chalta hai; database doosre PC par copy karne se
  activation sath nahi jati. Computer ki date peeche karne par bhi software ruk jata hai.
- Renew: Admin → Settings → License / Activation, ya banner wala button.
- **KeyGen + private key FAISAL ke paas rehti hai — customer ko kabhi na den.**
  Key file ka backup Drive/email par lazmi rakhen; gum ho gayi to purane codes bekaar.

## Installer

`installer\PharmaPro.iss` (Inno Setup) — banane ka tareeqa `installer\README.md` mein hai.


## Voice Assistant (Ctrl+M ya top bar 🎙 Voice)
Voice mode on karen, Urdu/Roman Urdu mein bolen, kaam screen par hota dikhega:
"wholesale bill banao", "panadol 2 dabba 12 percent aur 2 percent discount",
"rate 250 kar do", "party dr hashim", "cash 5000", "print karo", "undo",
"aaj ki sale dikhao", "stock kam dikhao", "reports kholo", "voice band karo".
Jis cheez ki baat na ho wo skip/0 rahegi. Dawai ka naam qareebi naamoon se
takraye to panel par choice ayegi (ghalat dawai bill par kabhi nahi).
Form boli jaye to plain variant khud chunti hai ("calpol syrup" ->
Calpol Syp, Calpol 6+ nahi; syrup=Syp, tablet=Tab, goli=Tab). Do
strengths barabar hon ("augmentin syrup" 156 vs 312.5) to choice
poochhegi. Ek dafa choice chun len to wohi pasand yaad ho jati hai —
agli dafa wohi naam bolne par wohi variant khud lagegi, choice dobara
nahi poochhegi (doosri variant chunne se pasand badal jati hai).
**Context yaad rehta hai:** wholesale bill par party na ho aur "print karo"
kahen to software party ka naam poochhega — agla jumla sirf naam bhi ho to
wo party hai (dawai nahi), naam miltay hi print khud ho jayega. Naam na mile
to dobara poochhega; "nayi party banao <naam>" se nayi party ban jayegi,
"cancel" se ruk jayega, aur beech mein wazeh doosra hukm (retail kar do,
dawai add, undo) de den to wohi chalega. "party ka name X likhdo",
"customer ka naam X likh do" (retail mein customer naam) bhi chalta hai.
Choice pending ho to number, dawai ka naam, cancel ya doosra hukm — sab
chalte hain. Party/choice ke sawal par Whisper ko unhi naamoon ka context
diya jata hai taake jawab saaf suna jaye.
Awaaz se text offline banta hai: **Whisper Urdu model
(`ggml-base-q5_1.bin`, ~57MB) ek hi installer ke andar bundle hai**
(`voice` folder, 64-bit Windows) — fully automatic: Voice on karke bas
bolen, chup honay par khud samajh kar kaam karega. v1.42 se model
chhota (base) hai taake poora installer ek hi file (~56MB) mein aye;
speed tez hai, Urdu pehchan small model se kuch kamzor ho sakti hai —
dawai naam fuzzy match + choice panel hifazat hai.
Whisper ko Visual C++ runtime chahiye hota hai jo har PC par nahi hota
("MSVCP140.dll missing" error) — is liye `msvcp140.dll`,
`vcruntime140.dll`, `vcruntime140_1.dll` aur `vcomp140.dll` bhi
`voice` folder mein bundle hain, alag kuch install nahi karna.
Windows ki apni speech recognition sirf backup hai (wo Urdu sahi nahi
samajhti). Panel mein likh kar Enter bhi wohhi commands chalata hai.
Internet/kharcha kabhi nahi. "print kro" sirf print hai, dawai nahi.
- **Urdu combinations:** har hukm har aam shakl mein chalta hai —
  "print kar/karo/kar do/karen/karein/kijiye/karlo", "isko print karo",
  "parchi nikalo", "chhaap do", "save/mehfooz karo", "ye hatao/mitao",
  "reports dikhao/kholo", "panadol talash karo", Urdu script bhi
  ("پرنٹ کریں", "پرچی نکالو"). "print mat karo / print nahi karna"
  hukm nahi hai — print kabhi nahi chalega. Ye combinations parser
  mein hain (response par farq ~0.03ms); Whisper prompt mein saari
  shaklen daalne ka exact test 2026-12-17 ko ulta nikla tha (transcript
  bigra, waqt barha), is liye prompt tested wali hi hai.
- Beech kaam mein dekhna: bill banate banate "poore hafte ki reports dikhao" (mahine/aaj bhi) — reports usi period par khulti hai, adhoora bill aur pending party-naam/dawai-choice mehfooz rehte hain; "wapis bill par jao" se wahin se aage chalta hai.
**Voice log:** har qadam `%AppData%\PharmaPro\voice.log` mein likha jata
hai — engine, voice folder ki files, mic error, Whisper ka poora
error/exit code, suna hua jumla, natija, aur crash bhi. Voice ka
masla aye to panel par **"Log kholen"** dabayen aur wohi file bhej
den, wajah wahi se pakri jayegi. Voice on honay par pehle saari
files check hoti hain; koi file kam ho to Whisper chala kar system
error/crash nahi hota, wajah panel par saaf aati hai aur Windows
speech backup chal jata hai.
- **Mic header fix (2026-12-17, FAISAL ke log par):** WAVEHDR managed
  array mein thay; GC array move kare to driver purani jagah likhta
  tha — buffer kabhi DONE nahi ("mic se awaaz nahi aa rahi" baar
  baar) aur aakhir System Error 0xc0000005. Ab headers unmanaged
  memory mein hain. Voice OFF/ON jaldi karne par purana thread
  generation se band ho jata hai aur naya purane ke khatam honay ke
  baad hi mic kholta hai — do capture ek sath kabhi nahi.
- **Voice audit, isi tarah ka dobara na aye (2026-12-17, v1.46):**
  mic wala masla sirf header ka nahi tha, usi khaandan ki baqi jagahen
  bhi band ki hain — format bhi unmanaged memory mein hai; adhoora
  prepare hua buffer safai mein leak/mic-busy nahi karega; sunne wala
  thread DB ko kabhi nahi chhoota (Whisper prompt ka snapshot UI
  thread par banta hai, pehle party naam background se parhe jate
  thay jabke screen bhi wohi ek SQLite connection istemal karti
  hai); import ke doran voice command DB ko nahi chhooyega; purani
  session ka error/natija nayi session ki screen par nahi ayega aur
  Voice OFF ke baad record hui baat Whisper par nahi chalegi;
  command khatam honay ke baad hi dobara sunna shuru hota hai
  (context taaza, modal ke peeche boli baat achanak nahi chalti);
  Windows recognizer ka purana event nayi session mein command nahi
  chalata; Whisper timeout par process asal band honay ka intezaar,
  temp txt/wav safai, aur prompt mein quote/backslash wala naam
  argument nahi todega. Chaaron asal voice files par exact test
  dobara chalaya — natija pehle jaisa sahi.
- **Sust/ghalat voice fix (2026-12-17, v1.46 log par, installer
  abhi nahi):** log mein mic khulte hi 30.1s record hua, Whisper
  34.1s laga, suna bhi ghalat, feedback koi nahi — jawab minute
  se zyada mein aya. Wajah: purani VAD shor (pankha/mic gain) ko
  pehle buffer par bolna samajh leti thi aur khamoshi ki had
  shor se neeche thi, is liye recording sirf 30s had par rukti
  thi. Ab VAD Core mein hai (`VoiceVad`): pehle 0.5s shor naapa
  jata hai, bolna shor se wazeh zyada awaaz par shuru hota hai,
  khamoshi shor+awaaz satah dono se pehchani jati hai. Whisper ko
  sirf boli gayi awaaz jati hai (khamoshi kati/chhoti), `-nf`
  (fallback decode band — shor par wohi 34s lagata tha) aur `-ac`
  lambai ke hisaab se (chhota jumla tez). Feedback: bolte waqt
  panel par waqt+awaaz satah, baat khatam par beep, samajhne ke
  doran second ginna, kaam honay par beep. "purchase karo /
  purchase bill banao" (bigra suna "برچیز کنو" bhi) Purchases
  screen kholta hai, dawai nahi dhoondta; har tab/screen
  (Billing/Drafts/Previous/Medicines/Purchases/Suppliers/
  Parties/Reports/Settings) kisi bhi tab se awaaz se khulta hai.
  Exact test (`tools/VoiceExactTest`) ab yehi VAD/trim/settings
  istemal karta hai; FAISAL ki 5 voice files par natija pehle
  jaisa ya behtar (Brufen syrup wali dono files ab khud bill
  mein). PC/mic proof agle installer mein hoga.
- **??? encoding fix (2026-12-17, v1.47 log par, installer
  abhi nahi):** v1.47 mein chhoti baat par transcript
  "??? ??? ???" ata tha. Wajah: Urdu prompt command-line par
  jata tha aur Windows par whisper-cli ke arguments system
  code page (ANSI) mein badal kar Urdu ke har harf ko "?"
  bana dete thay — model ko prompt hi "????? ?????" milta
  tha aur woh wohi dohrata tha (lambe jumle par awaaz jeet
  jati thi, is liye kabhi sahi bhi aya). Yahan ??? wala
  prompt de kar wohi transcript reproduce hua. Ab arguments
  UTF-8 file se jate hain (whisper-cli ka `@file` tareeqa,
  har argument apni line par) taake Urdu prompt salamat
  pahunche; stdout/stderr bhi UTF-8 parhe jate hain (log
  mojibake khatam). Sath typed "discount 12 our 2" fix:
  "our"/"or" = aur, aur doosra discount bina percent ke
  bhi Disc2 banta hai, "our" dawai nahi. Exact test harness
  bhi ab yehi arguments-file wala rasta chalata hai.
