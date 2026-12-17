# VoiceExactTest — software wala exact voice test

FAISAL ki mang (2026-12-17): *"Test ka koi aysa tareeqa banao ke us
tarah ka test ho ke mere software ke andar karne me jo result
aayenge exact wohi yahan aayen, agr mera mic thk hai to meri voices
to tumhare pass hain padin."*

## Chalana

```bash
tools/VoiceExactTest/run.sh ~/workspace/user/files/upload.mp3
tools/VoiceExactTest/run.sh --wholesale file1.ogg file2.mp3
```

Har file alag test hai: naya khaali bill, Retail mode (app ka
default), koi party nahi, Admin login, seed DB (23,012 dawaiyan)
ki taaza copy. `--wholesale` se shuru ka mode wholesale.

Pehli dafa whisper.cpp build chahye (Linux par Windows exe nahi
chalta): `~/workspace/voice-exact-test/whisper.cpp` mein clone +
`cmake -B build && cmake --build build --target whisper-cli`, ya
`WHISPER_CLI=/path/to/whisper-cli` set karen.

## Exact kya hai (software wala wohi rasta)

1. **Format** — file 16kHz mono 16-bit PCM mein, app ke mic wala
   format. Shuru mein 1s aur aakhir mein 3s khamoshi jodi jati hai:
   app mein baat 2.2s khamoshi par khatam hoti hai aur woh khamoshi
   record mein shamil hoti hai, voice note file bolte hi khatam ho
   jati hai — pad ke baghair Whisper ko woh input nahi milta jo
   app deta hai.
2. **Segmentation** — Core ki `VoiceVad` class, app bhi yehi
   istemal karta hai (naqal nahi, wohi code): pehle 0.5s shor
   naapa jata hai, bolna shor se wazeh zyada awaaz par shuru,
   2.2s khamoshi = baat khatam, 30s had. Whisper ko bhejne se
   pehle `VoiceAudio.TrimAndCompress` khamoshi kaat/chhoti
   karta hai — app mein bhi yehi hota hai.
3. **Whisper** — installer wala wohi model file
   (`dist/PharmaPro/voice/ggml-base-q5_1.bin`, chhota base) aur wohi
   arguments: `-l ur -nt -bs 5 -bo 1 -nf -ac <lambai> -t 4 --prompt ...`. Prompt
   pending halat (dawai choice / party naam) ke hisaab se wohi jo
   `WhisperPrompt()` deta hai.
4. **Parser / Matcher / Calculator / SearchMedicines** —
   `Pharmacy.Core` ka asal code, seed DB ki copy par (asal rates,
   asal 23,012 dawaiyan). Candidate search (poora naam, pehla lafz,
   4 harf) aur `Rank(...,5)` + `Confident()` app walay.
5. **Execute logic** — `VoiceAssistant.Execute/ExecuteOne` aur
   `BillingView` ke Voice* tareeqon ki naqal: choice pending +
   queue, party-naam context + ruka print/save khud chalna,
   look-away (reports) par context mehfooz, duplicate row par
   tabdeeli, BareQty wholesale=dabba/retail=loose, medicine ke
   default discount/GST, Lock for Sale, print/save blocker
   (empty/party), panel walay message hu-ba-hu.

## Exact kya NAHI ho sakta (sachai)

- **Mic vs file**: app asal mic ki raw awaaz sunta hai — mic ka
  gain, faasla, dukaan ka shor RMS/threshold badal sakta hai.
  WhatsApp file compressed aur phone-processed hai. Mic theek aur
  awaaz saaf ho to result yehi ana chahye, lekin mic ki halat
  result badal sakti hai.
- **Whisper exe**: yahan Linux build hai, PC par Windows
  `whisper-cli.exe`. Model file aur settings wohi hain; engine ka
  version mukhtalif ho to transcript mein halka farq mumkin hai.
- **Processing ke doran bolna**: app mein Whisper+Execute chalte
  waqt mic band rehta hai (phir 400ms ruk kar dobara sunta hai) —
  us doran boli baat gum ho jati hai. File test farz karta hai ke
  har baat ke baad ruk kar jawab ka intezaar hua.
- **Screen walay kaam** (reports khulna, F8/F9, shortcuts) sirf
  message hain — app mein bhi bill nahi badalta. Undo/redo/draft/
  last-bill simulate nahi hote, message mein `[test: ...]` likha
  ata hai. Delete par app confirmation mangta hai; test row nahi
  hatata, bata deta hai.
- **DB halat**: seed DB hai — stock khaali, party koi nahi, rates
  seed walay. Asal PC par party/stock/rates mukhtalif hon to
  party match aur total mukhtalif hoga.

## Natija files

- `results-2026-12-17.txt` — pehla exact test: "calpol syrup"
  par choice mein sirf Calpol Tab ati thi (DB mein "Syp" hai,
  matcher syrup≠syp samajhta tha, score 0.44 < 0.45 cutoff),
  aur upload.mp3 mein "kojoh krte" jhooti dawai bani thi.
- `results-2026-12-17-after-form-fix.txt` — form-synonym fix
  ke baad wohi 4 files: Calpol syrup par sirf 2 Syp wali
  choices, "kojoh krte" gayab. Bill phir bhi choice par
  rukta hai jahan asal mein kai variants hain (Calpol Syp
  100ml vs Calpol 6 + Syp, bina form wala Brufen) — ye
  sahi rawaiya hai, number bol kar chunna parega.

## Sync ki zimmedari

`Sim.cs` mein prompt aur Execute logic naqal hai. Jab
`VoiceAssistant.cs` / `BillingView.cs` ka voice hissa badle, yahan
bhi badlen — warna test purana ho jayega. Parser/Matcher/Core
badalne par kuch nahi karna, woh asal code chalta hai.
