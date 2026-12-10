# PatientFlow Čakáreň

Náhrada starého vyvolávacieho systému **ACekarna.exe** do čakárne. Z nemocničného systému (NIS) dostane poradové
číslo pacienta a dvere a ukáže ho na TV v čakárni. NIS sa nemení: služba číta rovnaké XML ako stará ACekarna.

> **Prototyp.** Jadro, služba, konzola, migrácia a testy bežia; prehrávač pre Windows (WebView2, PowerPoint, LibreOffice)
> a inštalátor sú napísané, ale ešte neboli vyskúšané na reálnom mini-PC.
> V repozitári sú iba **anonymizované** údaje (fiktívne pracovisko „Diagnostické centrum Lipa“, len poradové čísla).

| Vyvolanie na TV | Slučka s informačným okienkom |
|---|---|
| ![](docs/img/tv-vyvolanie.png) | ![](docs/img/tv-slucka.png) |

![Konzola](docs/img/konzola-stav.png)

## Ako to funguje

```
NIS ──XML (windows-1250)──► C:\acekarna\pacienti ──► PatientFlow.Service (Windows služba)
                                                     │  REST API + webová konzola :8080
                                                     │  SQLite, archív XML, heartbeat do centrály
                                                     ▼  Server-Sent Events
                                         PatientFlow.Player (v relácii používateľa)
                                           ├─ Playlist  – WebView2, obrázky/videá, vyvolanie ako vrstva (predvolený)
                                           ├─ PowerPoint – COM, ppt/pptx/odp, zástupné texty ako ACekarna
                                           └─ LibreOffice – Impress, ppt/pptx/odp
```

Služba a prehrávač sú oddelené, lebo Windows služba beží v izolovanej relácii 0 a nemôže kresliť na obrazovku.
Prehrávač sa spúšťa pri prihlásení; ak 90 s neposiela heartbeat, služba ho spustí znova v relácii prihláseného používateľa.

### Správa z NIS

```xml
<?xml version="1.0" encoding="windows-1250"?>
<CEKARNA>
  <CISLOPACIENTA>112</CISLOPACIENTA>
  <DVEREID>1</DVEREID>
  <DVERE>1</DVERE>
</CEKARNA>
```

Číta sa aj bez deklarácie kódovania a so starším prvkom `CISLODVERI`. Spracovaný súbor sa presunie do
`archiv\RRRR-MM-DD`, chybný do `chyby\`. Ukladá sa len poradové číslo, nikdy meno ani rodné číslo.

### Správanie ako ACekarna (CEKARNA.INI)

| INI | Nastavenie | Predvolené | Význam |
|---|---|---|---|
| Adresar | watchDir | `C:\acekarna\pacienti` | kam NIS zapisuje XML |
| Pripona | extension | xml | prípona súborov |
| Interval | pollIntervalS | 3 | poistná kontrola adresára (FileSystemWatcher reaguje hneď) |
| Doba | callDisplayS | 5 | ako dlho svieti vyvolanie; viac volaní naraz ide za sebou |
| Radky | infoRows | 3 | riadky v informačnom okienku |
| Expirace | expiryS | 60 | po koľkých s riadok zmizne (0 = nemazať) |
| Presentace1 | loopMediaId | | slučka oznamov |
| Presentace2 | callTemplateMediaId | | šablóna vyvolania |

Zástupné texty v šablónach: `%CISPAC%` `%DATUM%` `%CAS%` `%INFO%` `%INFO1%` `%INFO2%` `%STAPRO%` a nové `%DVERE%`, `%TICKER%`.

## Projekty

| Priečinok | Čo to je |
|---|---|
| `src/PatientFlow.Core` | XML z NIS, CEKARNA.INI, logika vyvolania (fronta, okienko, expirácia), SQLite, vyplnenie pptx/odp šablón, migrácia |
| `src/PatientFlow.Service` | Windows služba: sledovanie adresára, REST API, konzola (`wwwroot`), stránka prehrávača, heartbeat, Prometheus `/metrics` |
| `src/PatientFlow.Player` | prehrávač pre Windows (WinForms + WebView2, PowerPoint COM, LibreOffice), prevod PDF → PNG cez `Windows.Data.Pdf` |
| `src/PatientFlow.Migrate` | `PatientFlow.Migrate.exe detect / run / rollback`, volá ho inštalátor |
| `installer/PatientFlow.iss` | inštalátor Inno Setup 7 so sprievodcom migrácie |
| `tests/PatientFlow.Tests` | xUnit testy (46+) na anonymizovaných dátach zo `samples/` |
| `tools/make_samples.py` | vygeneruje ukážkovú ACekarnu (INI, prezentácie, XML) |

**Technológie:** .NET 10 LTS (podpora do 11/2028), ASP.NET Core minimal API (Kestrel), SQLite (Microsoft.Data.Sqlite),
WinForms + WebView2, LibreOffice headless na náhľady slajdov, Inno Setup 7. Bez ťažkých frontend knižníc.

## Spustenie na vývoj

```bash
dotnet test tests/PatientFlow.Tests
# služba s dátami v ./data (na Windows C:\ProgramData\PatientFlow)
PatientFlow__DataDir=./data dotnet run --project src/PatientFlow.Service
# konzola: http://localhost:8080/   TV v prehliadači: http://localhost:8080/player.html?display=tv1
```

Skúšobná migrácia z ukážky:

```bash
dotnet run --project src/PatientFlow.Migrate -- run --source samples/acekarna --data ./data --cutover parallel --dry-run
```

## API (REST, JSON)

| Metóda a cesta | Účel |
|---|---|
| `GET /api/v1/health` | žije služba a prehrávače |
| `GET /api/v1/status` | verzia, uptime, stav adresára NIS, obrazovky, chyby |
| `GET /api/v1/calls?since=&limit=` | história volaní |
| `POST /api/v1/calls` `{"patientNo":"999","doorId":"1"}` | ručné / testovacie vyvolanie |
| `GET, PUT /api/v1/settings` | nastavenia (PUT validuje) |
| `GET, POST, DELETE /api/v1/media` | knižnica médií (POST = multipart `file`, `name`, `validFrom`, `validTo`, `replaceId`) |
| `GET /api/v1/media/{id}/file`, `/slides/{n}.png` | súbor a náhľady slajdov |
| `GET /api/v1/displays`, `/displays/{id}/state` | obrazovky a ich aktuálny stav |
| `GET, PUT /api/v1/playlists/{displayId}` | poradie a dĺžky položiek |
| `POST /api/v1/player/heartbeat`, `/player/restart` | prehrávač |
| `GET /api/v1/events?display=` | živé udalosti (SSE) |
| `GET /api/v1/log` | udalosti služby |
| `GET /metrics` | Prometheus |

Z localhostu je prístup voľný. Zvonka (po zapnutí „Prístup z iných PC“) treba hlavičku `X-Api-Key`.
Voliteľný heartbeat posiela `POST {centralUrl}/api/v1/heartbeat` so stavom každú minútu.

## Inštalátor

`pwsh build\publish.ps1 -Version 0.1.0` zostaví self-contained `win-x64` verzie (na mini-PC netreba .NET) a skompiluje
`installer\PatientFlow.iss`. GitHub Actions (`.github/workflows/build.yml`) to robí na `windows-latest` a výsledný setup
dá ako artefakt.

Sprievodca: stará ACekarna → čo sa prevezme → režim zobrazenia → súbežný test / úplné nahradenie → konzola a API → inštalácia.
Tichá inštalácia pre IT:

```
setup.exe /VERYSILENT /SUPPRESSMSGBOXES /MIGRATE=auto /MODE=playlist /CUTOVER=parallel /LOG=C:\Temp\patientflow.log
```

Pri **súbežnom teste** nová služba číta adresár NIS ako prvá a kópiu každého súboru odloží do `<Adresar>_kopia`,
kam sa presmeruje CEKARNA.INI (pôvodný INI ostane ako `CEKARNA.INI.pred-patientflow`). Odinštalácia vie starú ACekarnu obnoviť.

Plán ďalšieho zostavenia: [docs/BACKLOG.md](docs/BACKLOG.md).

## Čo ešte chýba (známe obmedzenia prototypu)

- Prehrávač a inštalátor neboli spustené na reálnom Windows mini-PC; treba otestovať PowerPoint COM (rôzne verzie Office), umiestnenie na viac monitorov a strážcu prehrávača.
- Režim LibreOffice neprepisuje informačné okienko v slučke priebežne (vyžaduje UNO API); vyvolanie funguje.
- V režime PowerPoint sa pri prepise zástupného textu použije formát prvého znaku tvaru.
- Konzola nemá prihlasovanie (je len na localhost); vzdialený prístup chráni API kľúč, HTTPS treba riešiť cez reverse proxy alebo centrálu.
- Setup nie je podpísaný (SmartScreen); `SignTool` je pripravený v skripte.
