# Plán ďalšieho zostavenia

## Prehrávanie videa

Už funguje (prototyp 0.1): režim playlist prehrá `mp4`, `m4v` a `webm` vo WebView2 (Edge Chromium) s hardvérovým
dekódovaním grafickou kartou. Video sa nahrá ako bežné médium a zaradí do playlistu; dĺžka 0 = celé video,
inak sa po zadanom čase prepne na ďalšiu položku. Vyvolanie pacienta sa ukáže ako vrstva nad videom.

Doplniť v ďalšom zostavení:

- [ ] Voľba obsahu obrazovky v konzole (a v sprievodcovi inštalátora) popri prezentácii ppt/pptx/odp:
      **prezentácia**, **len obrázky**, **obrázky + video** a **len video**. Konzola podľa voľby ponúkne
      vhodné médiá z knižnice a pri prezentácii aj kombináciu slajdy + video.
- [ ] Vizualizácia v konzole, ako sa bude obsah prehrávať: časová os playlistu (poradie, dĺžky,
      celková dĺžka slučky), náhľad obrazovky s miestom, kde sa ukáže vyvolanie a informačné okienko,
      a tlačidlo „Prehrať náhľad“ priamo v konzole.

- [ ] Kontrola videa pri nahratí: kodek (H.264/AAC v mp4, VP9 vo webm), rozlíšenie a bitrate; varovanie,
      ak video na slabom mini-PC nepôjde plynulo (odporúčanie: H.264, 1080p, do 8 Mbit/s, 4K len s HW dekódovaním).
- [ ] Náhľad videa v konzole (prvý snímok) a zobrazenie dĺžky.
- [ ] Zvuk videa: voliteľne zapnúť pre obrazovku (dnes vždy stlmené), pri vyvolaní stíšiť a zahrať gong.
- [ ] Pri vyvolaní video pozastaviť a po skončení pokračovať (dnes beží pod vrstvou ďalej).
- [ ] Prednačítanie ďalšej položky playlistu, aby prechod medzi videami nebol čierny.
- [ ] Video aj v režimoch PowerPoint a LibreOffice: medzi slajdmi prezentácie prehrať video z knižnice
      (dnes len video vložené priamo v prezentácii).
- [ ] Hlásenie chyby prehrávania (nepodporovaný kodek) do konzoly a do heartbeatu.
- [ ] Test na reálnom mini-PC: CPU/GPU záťaž pri 1080p H.264 a pri 4K.

## TV cez HDMI

TV je k mini-PC pripojená cez HDMI. Hotové: prehrávač bráni uspaniu displeja a šetriču (SetThreadExecutionState)
a pri zmene zobrazenia (TV vypnutá/zapnutá, iné rozlíšenie) sa znovu umiestni na správny monitor.

- [ ] Zvuk (gong, video) cez HDMI: v konzole voľba zvukového výstupu, kontrola, že predvolené zariadenie je HDMI TV.
- [ ] Keď sa TV vypne, Windows môže HDMI monitor „odpojiť“: overiť návrat okna na TV po zapnutí, hlásiť v konzole „TV nepripojená“.
- [ ] Rozlíšenie TV (1080p / 4K) a mierka Windows: zobraziť v konzole, prispôsobiť veľkosť písma vyvolania.
- [ ] Inštalátor: nastaviť napájanie (nikdy nevypínať displej, neuspávať PC) cez powercfg.
- [ ] Voliteľne zapínanie/vypínanie TV podľa ordinačných hodín (HDMI-CEC len s USB-CEC adaptérom, väčšina mini-PC CEC nemá).

## Názov pracoviska a dvere

Hotové: názov pracoviska (Nastavenia → „Názov pracoviska“, v inštalátore /SITE=) sa ukazuje na TV hore vľavo a pri vyvolaní,
posiela sa aj do centrály v heartbeate.

- [ ] Hierarchia Pracovisko → ambulancie/oddelenia → dvere (napr. poliklinika so 4+ ambulanciami): každé dvere patria ambulancii
      s vlastným názvom, logom a farbou; na TV „Ambulancia X – dvere 2“.
- [ ] Názov pracoviska a logo aj v sprievodcovi inštalátora na samostatnej stránke a na úvodnej stránke konzoly.
