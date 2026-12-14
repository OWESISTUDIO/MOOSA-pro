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
- **User:** naam chunen, password agar Admin ne rakha ho to wo likhen.
  User sirf billing/stock dekh sakta hai; rates, reports (munafa), import, backup sirf Admin ke paas hain.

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

## Bill / Purchase modify

- **Har bill modify:** Previous Bills mein har bill ki row par **Modify** —
  bill Billing screen par khulta hai, tabdeeli karke Save/Print karen. Wahi
  bill number rehta hai, purana stock wapis aur naya kat jata hai, party
  khata naye total ke hisaab se adjust ho jata hai. Return shuda bill
  modify nahi hota.
- **Purchase modify:** Purchases screen par **Purani Purchases** tab — har
  purchase par **Modify**. Save par stock aur supplier khata adjust.
- **Purchase mein FREE + discount:** har item par **FREE** (bonus — stock
  mein ata hai, amount mein nahi) aur **DISC %** khaana hai, aur side par
  **Poori Purchase Discount %** bhi — donon ek sath lag sakte hain.

## Keyboard shortcuts

| Key | Kaam |
|---|---|
| F2 | Naya bill |
| F3 | Dawai search |
| F4 | Draft save |
| F9 | Party ki rate history (selected item; F6 bhi chalta hai) |
| F7 | Aakhri bill ki copy (repeat bill) |
| F12 | Bill save + print |
| Ctrl+S | Bill save (baghair print) |
| Ctrl+F | Search |
| ↑ ↓ | Row / field aage peeche |
| Enter | Agla field / item shamil |
| Del | Bill se item hatayen |
| F5 | Screen refresh |
| Ctrl+Tab | Agli screen |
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
