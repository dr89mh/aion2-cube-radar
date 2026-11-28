# Anleitung: Cube Radar für Aion 2

Cube Radar zeigt in einem kleinen Mini-Radar über dem Spiel, wo gerade Hidden Cubes stehen: Entfernung, Richtung
und Höhe. Es liest den Netzwerkverkehr von Aion 2 nur passiv mit (wie Wireshark). Es liest keinen Speicher,
verändert nichts am Spiel und sendet nichts an das Spiel. Ins Internet geht es nur für die Suche nach Updates bei
GitHub, und die lässt sich abschalten (siehe [Updates](#8-updates)).

> **Achtung:** Laut einem anderen Tool-Autor stuft der NCSOFT-Support Software, die Spieldaten mitliest, als Verstoß
> gegen die Nutzungsbedingungen ein. Die Nutzung erfolgt auf eigenes Risiko.

## 1. Voraussetzungen

- Windows 10 oder 11 (64 Bit)
- **Npcap**, kostenlos von [npcap.com](https://npcap.com). Den Installer mit den Standardoptionen ausführen.
- Aion 2 **Global** im **Fenster- oder randlosen Vollbildmodus**. Über exklusivem Vollbild kann Windows nichts
  einblenden.

## 2. Starten und beenden

1. Unter [Releases](https://github.com/dr89mh/aion2-cube-radar/releases/latest) `Cube.Radar.exe`
   herunterladen und irgendwohin legen, z. B. auf den Desktop. Eine Installation ist nicht nötig.
2. Doppelklick auf die exe. Meldet Windows SmartScreen eine unbekannte App: „Weitere Informationen“ →
   „Trotzdem ausführen“. Danach fragt Windows, ob Cube Radar Änderungen vornehmen darf: „Ja“ (Admin-Rechte, damit
   das Mini-Radar die Alt-Taste erkennt, siehe [Bedienen](#4-bedienen)).
3. Unten rechts in der Taskleiste erscheint ein Radar-Symbol (evtl. hinter dem kleinen ^-Pfeil). Ein Fenster gibt
   es nicht, das Radar läuft im Hintergrund.
4. Aion 2 starten und in die Welt gehen. Das Mini-Radar erscheint, sobald Aion 2 das aktive Fenster ist.

**Beenden:** ⚙ im Mini-Radar → „Radar beenden“, oder Rechtsklick auf das Radar-Symbol in der Taskleiste →
„Beenden“.

Es läuft immer nur ein Radar; ein zweiter Doppelklick meldet „Cube Radar läuft bereits“.

## 3. Das Mini-Radar lesen

```
┌ CUBE RADAR   ● Pos. 2 s   120 m ⚙ ┐   Kopfzeile: Alter deiner Position, Zoom, Einstellungen
│                N                  │   Norden ist oben
│          ·  ·  ·  ·  ·            │
│       ·     60 m        ·         │   Ringe mit Meterangabe
│      ·        ▲ 86 m ▲38   ·      │   Cube: 86 m entfernt, 38 m über dir
│      ·         ●            ·     │   ● = du, dünne Linie = deine letzte Laufspur
│       ·                   ·    »  │   » = Cube außerhalb des Zooms, in diese Richtung
│          ·  ·  ·  ·  ·            │
└───────────────────────────────────┘
```

**Du:** Der blaue Punkt in der Mitte bist du. Die dünne blaue Linie ist deine letzte Laufspur. Sie zeigt, woher
du kommst, denn das Spiel sendet keine Blickrichtung. Der gestrichelte Kreis ist die Sichtweite von etwa 100 m:
Nur Cubes in diesem Umkreis schickt der Server überhaupt.

**Cubes:**

- Symbol nach Höhe: **▲** = über dir, **▼** = unter dir, **■** = etwa auf deiner Höhe (± 3 m).
- Beschriftung: `86 m ▲38` heißt 86 m entfernt und 38 m über dir; `≈` steht für gleiche Höhe.
- Farbe nach Zustand:
  - **grün, gefüllt:** gerade sichtbar
  - **orange, hohl:** außer Sicht, steht vermutlich noch da
  - **gelb:** wird gerade geöffnet
- Geöffnete oder verschwundene Cubes verschwinden vom Radar.
- Bei jedem neuen Cube ertönt ein Piepton.
- Kommst du an einen Cube nicht heran, blende ihn aus (siehe [Cubes ausblenden](#cubes-ausblenden)). Cubes, die
  10 Minuten lang weder geöffnet noch neu gemeldet wurden, verschwinden von selbst.

**Eigene Position (Kopfzeile, mit farbigem Punkt):** Das Spiel schickt die eigene Position nicht laufend, sondern
nur bei Ereignissen, etwa wenn du einen Buff wirkst oder angegriffen wirst.

- `Pos. 2 s` in **grün**: frisch (bis 5 s)
- `Pos. 20 s` in **orange**: etwas älter (bis 30 s)
- `Pos. 90 s` in **rot**: veraltet; Entfernungen können deutlich daneben liegen
- `± 40 m`: Die Position ist nur geschätzt; der gepunktete Kreis um dich zeigt die Unsicherheit.
- `Pos. ?` bzw. „eigene Position unbekannt“: **einmal einen Buff auf dich selbst wirken**, dann ist sie da.

### Pfeil über dem Charakter

Statt (oder zusätzlich zu) dem Mini-Radar kann ein **grüner Pfeil über deinem Charakter** zeigen, wohin du laufen
musst. Umschalten unter **⚙ → Overlay → Anzeige** (Mini-Radar / Pfeil über dem Charakter / Radar und Pfeil) oder per
Rechtsklick auf das Radar-Symbol → **Anzeige**.

- Der Pfeil liegt wie ein Wegweiser flach in der Landschaft: **zeigt er nach oben (in den Bildschirm hinein), liegt
  der Cube vor dir**, nach rechts heißt rechts von dir, nach unten hinter dir.
- Darunter stehen Entfernung und Höhe (`86 m ▲38` = 38 m über dir). Unter 4 m zeigt ein pulsierender Ring „hier“.
- Er zeigt zum nächsten sichtbaren Cube (oder einem, der gerade geöffnet wird); gibt es keinen, zum nächsten Cube
  „außer Sicht“. Ohne Cube ist kein Pfeil zu sehen.
- Farben wie im Radar: **grün** sichtbar, **orange** außer Sicht, **gelb** wird geöffnet. Blass mit orangem Hinweis
  („Position 25 s alt“) heißt: Deine eigene Position ist alt oder geschätzt; ein Buff auf dich selbst hilft.
- **Woher kennt er die Blickrichtung?** Das Spiel sendet sie nicht. Cube Radar liest sie am hellen **Sichtkegel der
  Minimap** oben rechts ab, etwa 12-mal pro Sekunde, nur die Bildpunkte dieser Stelle (wie ein Screenshot). Ist die
  Minimap verdeckt oder ausgeblendet (Menü, Ladebildschirm, große Karte), erscheint statt des Pfeils ein
  grauer Kreis mit „?“ und „Minimap nicht erkannt“.
- **Verschieben:** Solange die Einstellungen offen sind, zeigt der Pfeil einen gestrichelten Rahmen und lässt sich mit
  der Maus an die richtige Stelle ziehen (Standard: über dem Kopf, Bildmitte). Sonst gehen Mausklicks durch ihn hindurch.
- **Minimap woanders?** Bei geänderter Oberflächengröße in Aion 2 unter ⚙ → „Minimap suchen“ drücken, während die
  Minimap im Spiel zu sehen ist. Die Zeile darüber zeigt live, ob der Sichtkegel erkannt wird.

## 4. Bedienen

### Cubes ausblenden

Manche Cubes kann man nicht einsammeln, etwa weil sie unerreichbar stehen. Damit Radar und Pfeil nicht weiter auf
sie zeigen, gibt es zwei Wege:

- **Von Hand:**
  - `Strg+Umschalt+Entf` blendet den Cube aus, auf den der Pfeil zeigt, also den nächsten. Der Pfeil springt dann zum
    nächsten Cube. Das klappt auch, wenn nur das Mini-Radar an ist.
  - Oder im Mini-Radar **auf den Cube klicken**. Im Spiel dazu `Alt` halten, damit der Mauszeiger erscheint. Über
    einem Cube wird der Zeiger zur Hand.
  - Oder in der Web-Ansicht bei einem Cube auf **„ausblenden“** klicken.

  Ein ausgeblendeter Cube bleibt weg, solange es ihn gibt, auch wenn er außer Sicht gerät und wiederkommt. Er piept
  dann auch nicht noch einmal. Zurückholen: Rechtsklick auf das Radar-Symbol → „Ausgeblendete Cubes wieder zeigen“,
  ⚙ → „Ausgeblendete wieder zeigen“ oder „wieder zeigen“ in der Web-Ansicht.
- **Automatisch:** Ein Cube, der 10 Minuten lang weder geöffnet noch neu gemeldet wurde, verschwindet von selbst.
  Einstellbar unter ⚙ → „Cubes ausblenden“ (nie, 5, 10, 20 oder 30 min). Die Zeit läuft neu, sobald es etwas
  Neues gibt, etwa wenn der Cube außer Sicht gerät oder jemand ihn zu öffnen beginnt. Kommt er später wieder in
  Sicht, erscheint er neu und piept, denn dann steht er offenbar noch.
  - Warum 10 Minuten: In 164 ausgewerteten Fällen wurde jeder Cube spätestens 5 Minuten nach der ersten Sichtung
    geöffnet, von dir oder anderen.

### Gegneranzeige ab 0.9.0 (erste Testversion)

- **Rote Rauten** stehen für zugeordnete Spieler der Gegenfraktion. Unter dem Radar stehen die nächsten drei
  Kontakte mit Name, Fraktion und PvP-/Abyss-Rang; in der Web-Ansicht gibt es eine zusätzliche Gegnerliste.
- Ab **0.9.1** enthält jede Raute die Soldatenklasse **1–9**, **T** für Trainee oder **?** bei unbekannter Klasse.
  Das ist die Klasse, nicht der Protokollcode: Code 14 erscheint beispielsweise als **5**. Name und Entfernung stehen
  daneben, der volle Rang weiterhin in der Liste. Bei Platzmangel kann die Namensbeschriftung entfallen; die Ziffer bleibt im Symbol.
- Unter **⚙ → Gegner → Eigene Fraktion** Elyos oder Asmodier wählen. „Automatisch“ funktioniert erst nach einer
  eigenen Charakterinfo; bei Start mitten in einer Sitzung kann sie fehlen. Unbekannte Fraktionen werden nicht als Gegner ausgegeben.
- Beobachtet sind **19 = Trainee**, **17 = Eighth-Class Soldier**, **16 = Seventh-Class Soldier** und
  **15 = Sixth-Class Soldier** und **14 = Fifth-Class Soldier**. Die übrige angenommene Zählweise
  18 = Ninth-Class Soldier … 10 = First-Class Soldier (kleinere Codes = höherer Rang) trägt **`*`**.
  Weitere Paketvarianten können noch „Rang unbekannt“ zeigen.
- **`~`/`≈` vor der Entfernung:** Die eigene oder gegnerische Position ist alt/geschätzt; auch die Richtung kann abweichen.
  Ein eigener Buff kann eine frischere Position liefern. Über 10 s alte Gegnerpositionen verschwinden als Live-Punkt.
- Unter ⚙ lässt sich die zusätzliche Gegneranzeige abschalten; das Cube-Radar bleibt erhalten.

### Tasten und Sichtbarkeit

- **Verschieben:** `Strg+Umschalt+F11` öffnet die Einstellungen. Solange sie offen sind, bleibt das Radar sichtbar
  und lässt sich mit der Maus ziehen. Die Stelle wird gespeichert. Noch einmal `Strg+Umschalt+F11` schließt die
  Einstellungen wieder.
- **Zoom:** `Strg+Umschalt+F12`, oder das Mausrad über dem Radar (hoch = näher), solange die Einstellungen offen
  sind. Stufen: 60 / 120 / 250 m.
- **Ganz aus/an:** `Strg+Umschalt+F10`.
- **Cube ausblenden:** `Strg+Umschalt+Entf` (der nächste Cube, siehe [Cubes ausblenden](#cubes-ausblenden)).
- **Automatisch ausblenden:** Das Radar ist nur sichtbar, wenn Aion 2 das aktive Fenster ist. In Menüs (solange
  der Mauszeiger sichtbar ist) blendet es sich ebenfalls aus, auch wenn der Zeiger an seiner Stelle steht. So
  verdeckt es nie ein Menü. Hältst du `Alt` gedrückt (Aion 2 zeigt dann den Zeiger), bleibt es dagegen sichtbar,
  bis du loslässt. Beides lässt sich in den Einstellungen abschalten.
- **Warum Admin-Rechte?** Aion 2 läuft mit Admin-Rechten, und solange es vorne ist, verbirgt Windows die Tastatur
  vor Programmen ohne sie. Nur mit Admin-Rechten sieht das Radar, dass `Alt` gedrückt ist, und hält den Zeiger dann
  nicht für ein Menü. Deshalb fragt Windows beim Start nach. Lehnst du ab, läuft das Radar trotzdem, nur blendet
  `Alt` es dann wie ein Menü aus. Browser und Explorer öffnet es weiterhin ohne Admin-Rechte.
- Das Radar liegt immer im Vordergrund, nimmt dem Spiel aber nie den Fokus.

**Rechtsklick auf das Radar-Symbol in der Taskleiste:**
Einstellungen (auch per Doppelklick auf das Symbol), Overlay ein/aus, Anzeige (Mini-Radar / Pfeil / beides),
Zoom wechseln, nächsten Cube ausblenden, ausgeblendete Cubes wieder zeigen, Web-Ansicht öffnen,
Aufnahmen-Ordner öffnen, Beenden.

## 5. Einstellungen

Öffnen mit `Strg+Umschalt+F11` (auch im Spiel), per Doppelklick auf das Radar-Symbol oder über ⚙ oben rechts im
Mini-Radar. Änderungen wirken sofort und werden gespeichert. Solange das Fenster offen ist, bleibt das Mini-Radar
sichtbar, damit du es verschieben und zoomen kannst.

- **Ton bei neuem Cube:** an/aus, „Testen“, Lautstärke (beim Verstellen hörst du den Ton) und optional eine
  eigene `.wav`-Datei statt des Standard-Pieptons. Im Windows-Lautstärkemixer steht „Cube Radar“ als eigene App
  und lässt sich dort zusätzlich regeln oder stummschalten.
- **Cubes ausblenden:** nach wie vielen Minuten ohne Neuigkeit ein Cube von selbst verschwindet (nie, 5, 10, 20,
  30 min; Standard 10) und „Ausgeblendete wieder zeigen“ (siehe [Cubes ausblenden](#cubes-ausblenden)).
- **Overlay:** Anzeige (Mini-Radar, Pfeil über dem Charakter oder beides), Zoom, Größe (75–150 %), Deckkraft für das
  Radar und – getrennt davon – für die Namensliste der Gegner darunter.
- **Pfeil über dem Charakter:** Größe (75–200 %), Deckkraft, eine Live-Zeile zur Erkennung der Blickrichtung,
  „Minimap suchen“, „Standard-Lage“ und „Pfeil-Position zurücksetzen“ (siehe [Pfeil](#pfeil-über-dem-charakter)).
- **Gegner:** Gegneranzeige an/aus, eigene Fraktion (Automatisch / Elyos / Asmodier).
- **Norden:** Zeigt der Cube in eine andere Richtung als auf der Minimap im Spiel (gespiegelt oder um 90° gedreht),
  hier umstellen, bis es passt. Standard ist „−Y“.
- **Wann ist das Overlay sichtbar?** „Nur wenn Aion 2 im Vordergrund ist“, „In Menüs ausblenden“ und „Mit
  Admin-Rechten starten, damit Alt erkannt wird“ (wirkt ab dem nächsten Start).
- **Updates:** automatische Suche an/aus, „Jetzt prüfen“, „Jetzt aktualisieren“, „Versionen auf GitHub“ (siehe
  [Updates](#8-updates)).
- **Sonstiges:** Position zurücksetzen (falls das Radar außerhalb des Bildschirms gelandet ist), Web-Ansicht öffnen,
  Aufnahmen-Ordner öffnen, „Aufnahmen löschen“ nach 3/7/14/30 Tagen oder nie (Standard 7, siehe
  [Daten](#10-daten-und-deinstallation)), Radar beenden.

## 6. Web-Ansicht (optional)

Über „Web-Ansicht öffnen“ öffnet sich im Browser eine große Ansicht (`http://127.0.0.1:5313`, nur auf deinem PC
erreichbar):

- großes Radar mit Höhenleiste
- Karte mit allen Cubes der Sitzung und deiner Spur
- Liste mit Entfernung, Kompassrichtung, Höhe, „gesehen vor“, „existiert seit“ und Status, Export als CSV/JSON
- „ausblenden“ je Cube und „wieder zeigen“ über der Liste (wie im Overlay)
- „Ton an“ und „Hinweise an“ für Ton bzw. Desktop-Benachrichtigung bei jedem neuen Cube

## 7. Wo funktioniert es?

Der Hidden Cube ist in **Verteron** bestätigt. In anderen Gebieten, z. B. **Altgard**, ist die Cube-Kennung noch
nicht an eigenen Daten bestätigt. Das Radar lernt sie, sobald dort in deiner Nähe ein Cube mit Schlüssel geöffnet
wird.

## 8. Updates

Das Radar sucht beim Start und danach alle 6 Stunden bei GitHub nach einer neuen Version.
Ab 0.9.0 prüft es `dr89mh/aion2-cube-radar`. Frühere Builds können noch auf das ursprüngliche Repository zeigen:
in diesem Fall 0.9.0 einmal manuell herunterladen und bei beendetem Radar ersetzen. Einstellungen bleiben erhalten.

- Gibt es eine, erscheint unten rechts ein Hinweis, und im Menü des Radar-Symbols steht „Update auf … installieren“.
  Ein Klick darauf (oder Einstellungen → „Jetzt aktualisieren“) fragt nach, lädt die neue Version, prüft ihre
  Prüfsumme, beendet das Radar und startet es nach ein paar Sekunden in der neuen Version neu. Einstellungen und Daten
  bleiben erhalten. Ohne deine Zustimmung wird nichts installiert.
- Dabei taucht neben der exe kurz eine `Cube Radar.update.exe` auf; sie verschwindet nach dem Neustart von selbst.
- Was GitHub dabei sieht: eine Anfrage nach der neuesten Version mit deiner IP-Adresse und der Kennung
  `CubeRadar/<Version>`. Sonst nichts, insbesondere keine Spieldaten.
- **Abschalten:** Einstellungen → „Automatisch nach Updates suchen“. Dann verbindet sich das Radar gar nicht mehr mit
  dem Internet; „Jetzt prüfen“ fragt nur, wenn du es anklickst.
- Liegt die exe in einem Ordner ohne Schreibrecht (z. B. unter „Programme“), kann sie sich nicht selbst ersetzen. Dann
  die neue Version von der [Release-Seite](https://github.com/dr89mh/aion2-cube-radar/releases/latest)
  herunterladen.

## 9. Probleme lösen

- **Radar erscheint nicht:** Ist Aion 2 das aktive Fenster? Läuft das Spiel im Fenster- oder randlosen
  Vollbildmodus? Mit `Strg+Umschalt+F10` versehentlich ausgeschaltet? Notfalls Einstellungen → „Position
  zurücksetzen“.
- **„wartet auf Daten …“ bleibt stehen:** Bist du im Spiel in der Welt? Ist Npcap installiert? Wurde bei der
  Npcap-Installation „Restrict Npcap driver's access to Administrators only“ angehakt, die exe per Rechtsklick
  „Als Administrator ausführen“.
- **`Pos. ?` oder „eigene Position unbekannt“:** einen Buff auf dich selbst wirken.
- **Richtung stimmt nicht:** Einstellungen → „Norden“ umstellen.
- **Pfeil zeigt „?“ / „Minimap nicht erkannt“:** Ist die Minimap oben rechts zu sehen und nicht vom Radar-Overlay
  verdeckt? Bei anderer Oberflächengröße ⚙ → „Minimap suchen“. Zeigt der Pfeil stur um 90° oder 180° daneben,
  „Norden“ prüfen: Radar und Pfeil müssen zur Minimap passen.
- **Kein Ton:** Einstellungen → „Ton abspielen“ an? „Testen“ drücken. Im Windows-Lautstärkemixer „Cube Radar“
  prüfen.
- **Nach einem Spiel-Patch keine Cubes mehr:** Das Spiel hat vermutlich seine Paketnummern geändert. In der
  Web-Ansicht erscheint dann ein roter Hinweis. Bitte auf eine neue Version warten.

## 10. Daten und Deinstallation

- Alles, was das Radar speichert, liegt in `%LOCALAPPDATA%\CubeRadar` (Explorer-Adressleiste): Aufnahmen,
  Cube-Datenbank, Einstellungen, Log.
- Die Aufnahmen enthalten deinen mitgeschnittenen Spielverkehr, **inklusive Charakternamen und Chat**. Lade sie
  nirgends öffentlich hoch, auch nicht in ein GitHub-Issue.
- Eine Aufnahme braucht etwa 100–700 MB pro Abend. Sitzungen, die älter als **7 Tage** sind, löscht das Radar
  deshalb selbst, beim Start und danach alle 6 Stunden. Einstellbar unter ⚙ → Sonstiges → „Aufnahmen löschen“
  (3, 7, 14, 30 Tage oder nie). Die Cube-Datenbank und die Einstellungen bleiben. Willst du eine Aufnahme behalten,
  kopiere ihren Ordner woandershin.
- **Deinstallieren:** Radar beenden, `Cube.Radar.exe` löschen und den Ordner `%LOCALAPPDATA%\CubeRadar` löschen.
  Npcap lässt sich bei Bedarf über „Apps“ in den Windows-Einstellungen entfernen.

## Markierungen (optional)

Wer beim Verbessern helfen will, kann beim Spielen Markierungen in die Aufnahme setzen. Sie landen nur lokal in
der Aufnahme:

- `Strg+Umschalt+F5`: Cube im Spiel gesehen
- `Strg+Umschalt+F6`: Cube geöffnet
- `Strg+Umschalt+F7`: Cube außer Sicht
- `Strg+Umschalt+F8`: Cube wieder in Sicht
- `Strg+Umschalt+F9`: Notiz
