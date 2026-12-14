# PharmaPro Installer banana (Windows par)

Inno Setup compiler sirf Windows par chalta hai, is liye installer yahan
(Linux) compile nahi hua — script tayyar hai, Windows par ek command lagegi.

## Steps

1. **Inno Setup 6** install karen (muft): https://jrsoftware.org/isdl.php
2. Pehle app ka fresh Release build karke `dist\PharmaPro\` refresh karen:
   ```
   dotnet build Pharmacy.App\Pharmacy.App.csproj -c Release
   ```
   phir `Pharmacy.App\bin\Release\net48\` ka saara samaan (exe, dlls,
   `x64\`, `x86\`, `pharmacy-seed.db`) `dist\PharmaPro\` mein copy karen.
3. Installer banayen:
   ```
   "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" installer\PharmaPro.iss
   ```
4. Tayyar file: `installer\Output\PharmaPro-Setup.exe` — yehi customer ko deni hai.

## Installer kya karta hai

- `Program Files\PharmaPro` mein install, desktop + start-menu shortcut, uninstaller.
- **.NET Framework 4.8 check:** na ho to (Windows 7/8) download page khol kar ruk jata hai.
  Windows 10/11 mein pehle se hota hai.
- **Data mehfooz:** asal database `%AppData%\PharmaPro\pharmacy.db` mein rehta hai.
  Upgrade/reinstall par customer ka data kabhi overwrite nahi hota; seed DB
  (23k medicines) sirf pehli dafa copy hota hai. Uninstall par bhi data folder
  delete nahi hota.

## NSIS installer (tayyar hai)

`PharmaPro.nsi` NSIS script hai aur is se asal Windows installer
`PharmaPro-Setup.exe` (2.8 MB) Linux par makensis se compile ho chuka hai.
Dobara banana ho to:

```
makensis installer/PharmaPro.nsi
```

Ye bhi wahi karta hai: Program Files\PharmaPro mein install, desktop +
start-menu shortcuts (PharmaPro icon ke sath), Add/Remove Programs mein
uninstaller, .NET Framework 4.8 check (na ho to download page ka link de kar
ruk jata hai), aur %AppData%\PharmaPro ka data upgrade/uninstall par
kabhi delete nahi hota.
