# MoonDisplay

Een tray-app voor Windows die een **virtueel scherm** beheert voor streamen met **Sunshine + Moonlight**.
De app staat in het systeemvak. Bij het starten van een stream zet ze het virtuele scherm aan, op de resolutie, framerate en HDR van de Moonlight-client. Na de stream zet ze alles terug.

MoonDisplay is zelf geen driver. Het stuurt de open-source **Virtual Display Driver**
(VirtualDrivers/Virtual-Display-Driver, hardware-ID `Root\MttVDD`) aan.

## Functies

- Tray-icoon met de status in kleur: grijs = uit, groen = aan, blauw = stream bezig, rood = driver niet gevonden.
- Snelmenu om het scherm aan/uit te zetten, de resolutie te kiezen of de driver te herstarten.
- Instellingenvenster in de stijl van Windows 11 Instellingen. Het volgt licht/donker en de accentkleur van Windows, en wijzigingen worden meteen bewaard:
  - **Overzicht**: grote statuskaart met aan/uit-schakelaar, snel een resolutie kiezen en een checklist "Klaar voor gebruik" (driver, autostart, Sunshine).
  - **Virtueel scherm**: driverinstellingen en resoluties als chips. Wijzigingen pas je toe via een balk onderaan.
  - **Streaming**: wat er gebeurt bij de start, tijdens en na een stream.
  - **Sunshine**: koppelen in één klik, of de commando's kopiëren om ze handmatig in te stellen.
  - **Geavanceerd**: herkenning, lijst van actieve schermen en een live logboek.
- Tijdens een stream:
  - de resolutie en framerate van de client volgen; ontbrekende resoluties worden automatisch aan de driver toegevoegd;
  - HDR volgen;
  - het virtuele scherm primair maken, of zelfs het enige actieve scherm;
  - na afloop het scherm uitzetten en de oorspronkelijke schermindeling herstellen.
- Bij het afsluiten van MoonDisplay, en bij afmelden of uitschakelen van Windows, wordt het virtuele scherm uitgezet. Je kan dit uitschakelen op het Overzicht.

## Bouwen

Vereist: Windows 10/11 x64 en de .NET 8 SDK. `build.cmd` installeert de SDK via winget als die ontbreekt.

```
build.cmd              -> dist\MoonDisplay.exe (klein, vereist de .NET 8 Desktop Runtime)
build.cmd standalone   -> ook dist-standalone\MoonDisplay.exe (± 60 MB, geen runtime nodig)
```

Of push de map naar GitHub: de workflow in `.github/workflows/build.yml` bouwt de exe dan voor je.

## Installatie

1. Installeer de Virtual Display Driver (als dat nog niet gebeurd is):
   `winget install --id=VirtualDrivers.Virtual-Display-Driver -e`
2. Start `MoonDisplay.exe` met een dubbelklik. Je krijgt het installatievenster: kies **Installeren** en bevestig de UAC-vraag.

Wat de installatie doet:

- zet MoonDisplay in `C:\Program Files\MoonDisplay\`;
- registreert de **MoonDisplay-service**. Die start mee met Windows, vóór iemand zich aanmeldt. Ze start een helper als SYSTEM in de console-sessie, waar ook het aanmeldscherm draait. Zo kan je via Moonlight het aanmeldscherm overnemen;
- koppelt Sunshine. De `global_prep_cmd` draait met "elevated": true, dus als SYSTEM, ook als niemand aangemeld is. Sunshine herstart daarna even;
- zet het tray-icoon in de autostart van je account. Het icoon draait zonder beheerdersrechten en is alleen de bediening;
- maakt een snelkoppeling in het startmenu en een vermelding in *Apps & onderdelen*;
- neemt instellingen van een oudere versie over en ruimt de oude Taakplanner-taak op.

**Bijwerken:** start de nieuwe `MoonDisplay.exe` en kies **Bijwerken**. **Verwijderen:** via *Apps & onderdelen*, of via **Geavanceerd → MoonDisplay verwijderen**.

### Updates

MoonDisplay controleert bij het opstarten en daarna elke 12 uur of er op GitHub een nieuwere release is. Je kan dit uitzetten via **Geavanceerd → Automatisch controleren op updates**. Is er een update, dan verschijnt een melding en een knop **Bijwerken**, op het Overzicht en in het tray-menu. Daarna gebeurt dit:

1. De nieuwe `MoonDisplay.exe` wordt gedownload en de SHA-256 wordt nagekeken.
2. De nieuwe versie start als installer. Windows vraagt één keer om toestemming.
3. De installer stopt de service, vervangt het programma, start alles opnieuw en opent het icoon.

Heb je de standalone-versie geïnstalleerd, dan haalt MoonDisplay ook de standalone-update op.

### Een release maken

```
git tag v2.2.0
git push origin v2.2.0
```

De workflow `release.yml` bouwt `MoonDisplay.exe` en `MoonDisplay-standalone.exe`, met telkens een `.sha256`-bestand, en publiceert ze als GitHub-release. Het versienummer komt uit de tag.

### Onderdelen

| Onderdeel | Draait als | Taak |
|---|---|---|
| Service (`--service`) | LocalSystem, sessie 0 | start en bewaakt de agent, ruimt op bij afsluiten |
| Agent (`--agent`) | SYSTEM, console-sessie | driver en scherm aanpassen, ook op het aanmeldscherm; ontvangt commando's |
| Tray | jouw account | icoon en instellingenvenster |
| Commando's (`--stream-start` …) | Sunshine | sturen de opdracht door naar de agent |

## Commandoregel

```
MoonDisplay.exe --on | --off | --toggle | --restart | --status | --settings
MoonDisplay.exe --res 2560x1440@120
MoonDisplay.exe --stream-start                 (leest SUNSHINE_CLIENT_WIDTH/HEIGHT/FPS/HDR)
MoonDisplay.exe --stream-start 3840x2160@60 true
MoonDisplay.exe --stream-end
```

## Bestanden

- Instellingen, toestand en logboek: `C:\ProgramData\MoonDisplay\`
- Driverconfig: `C:\VirtualDisplayDriver\vdd_settings.xml`. Bij de eerste wijziging maakt MoonDisplay een backup als `*.moondisplay.bak`.
- Bij een wijziging aan `sunshine.conf` maakt MoonDisplay eerst een backup als `sunshine.conf.moondisplay.bak`.

## Problemen

- **"Virtueel scherm verscheen niet"**: open **Geavanceerd** → **Actieve schermen**. Zoek het virtuele scherm en vul een stukje van de naam of het pad in bij *Monitor-herkenning*.
- **De driver heeft een andere hardware-ID** (bijvoorbeeld een oudere versie of een fork): pas die aan bij **Geavanceerd**. Meerdere ID's scheid je met `;`.
- **HDR werkt niet**: HDR op een virtueel scherm vereist Windows 11 23H2 of later, en HDR moet aan staan in `vdd_settings.xml`.
- **Werkt niet op het aanmeldscherm**: kijk op het **Overzicht** of de service draait (groen vinkje) en of de koppeling met Sunshine actueel is. Staat daar "bijwerken", klik dan op **Bijwerken**. Daarna vind je in het logboek regels van `[agent]` met "Stream gestart".
- **Moonlight kan niet verbinden als de monitor uit staat**: Sunshine weigert elke verbinding als Windows geen enkel actief scherm heeft. Het meldt dan "Unable to find display or encoder during startup". Dat gebeurt nog vóór de prep-commando's lopen. Laat daarom **Streaming → Altijd een scherm beschikbaar houden** aan: MoonDisplay zet dan het virtuele scherm aan als er geen monitor aangesloten is. Sluit je een monitor aan, dan schakelt het terug naar die monitor (niet tijdens een stream).
