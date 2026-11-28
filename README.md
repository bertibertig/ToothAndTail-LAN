# Tooth and Tail – LAN Mode

**[Deutsch](#deutsch) · [English](#english)**

An unofficial mod that adds a **LAN mode** to *Tooth and Tail* (GOG version). Lobbies are found
automatically in the local network – no GOG Galaxy account or internet connection needed.

> This repository contains **no game files**. You need your own copy of the game.
> Not affiliated with Pocketwatch Games or GOG.

---

## Deutsch

### Was ist das?

Der Mod ersetzt die GOG-Galaxy-Lobbys und die Online-Verbindung des Spiels durch eine LAN-Variante:

- **Lobby-Suche im LAN** per UDP-Broadcast – Lobbys tauchen in der normalen Lobby-Liste des Spiels auf.
- **Host = Lobby-Ersteller.** Alle anderen verbinden sich per TCP zum Host; der Host leitet die Spieldaten weiter.
- **1v1, 2v2, 3v3, Free-for-All, Bots, Zuschauer** – alles, was die „Unranked"-Lobbys des Spiels können.
- Getestet: 1v1 und 2v2 mit 4 Spielern bis ins laufende Match, synchron ohne Desync (Spielversion 1.10.0.0, GOG).

### Voraussetzungen

- *Tooth and Tail* (GOG-Version, getestet mit 1.10.0.0) – unter Windows oder Linux (Wine/Proton).
- **Alle Spieler brauchen den Mod** und dieselbe Spielversion.
- Alle Rechner im selben Netzwerk (LAN, WLAN oder VPN wie Tailscale/ZeroTier/Hamachi).

### Installation (Release-Paket)

1. Lade das passende Paket von der [Releases-Seite](../../releases) herunter:
   `TTLan-vX.Y.Z-windows.zip` oder `TTLan-vX.Y.Z-linux.zip`.
2. Entpacke **alle Dateien in den Spielordner** (dorthin, wo `ToothAndTail.exe` liegt).
   - GOG Galaxy: Spiel → *Weitere* → *Installation verwalten* → *Ordner anzeigen*.
3. Starte im Spielordner:
   - Windows: `TTLan-install.bat` (Doppelklick)
   - Linux: `./TTLan-install.sh`
4. Fertig. Das Original wird als `ToothAndTail.exe.orig` gesichert. Das Spiel startet ab jetzt im LAN-Modus.

**Deinstallieren:** `TTLan-uninstall.bat` bzw. `./TTLan-uninstall.sh` stellt die Original-EXE wieder her.
Nach einem Spiel-Update den Installer einfach erneut ausführen.

### Anleitung: Vom Hauptmenü ins Spiel

**Host (erstellt die Lobby):**

1. Spiel starten und im Titelbild eine Taste drücken. (Beim allerersten Start fragt das Spiel nach einer Region –
   egal welche, sie spielt im LAN keine Rolle.)
2. Im Hauptmenü **Multiplayer** wählen.
3. **Unranked** wählen. Das Spiel sucht jetzt ca. 1 Sekunde lang im LAN nach Lobbys.
4. Wird keine gefunden, fragt das Spiel *„No matches found, would you like to create one?"* → **Yes** (`Leertaste`).
   Steht bereits eine Liste da, kannst du mit **`X` – Create Match** selbst eine Lobby erstellen.
5. Im Bildschirm **Create a Match**:
   - **Change Map and Mode** → bei *Game Type* den Modus wählen (1v1, 2v2, 3v3, FFA …), optional Umgebung, Größe usw. → **Continue**.
   - Optional **Set Password** – Mitspieler müssen das Passwort dann im Lobby-Filter (`Tab`) eintragen.
   - **Continue** – die Lobby ist jetzt im LAN sichtbar.
6. In der Lobby (**Select Commander**) warten, bis die Mitspieler auftauchen. Bots kannst du über die Spieler-Slots hinzufügen.
7. Weiter wie unten bei „Alle Spieler".

**Mitspieler (treten bei):**

1. Spiel starten → Taste drücken → **Multiplayer** → **Unranked**.
2. In der Liste **Find a Match** steht die Lobby des Hosts (Spalte *Match Owner* = Name des Hosts).
   Nicht da? Mit **`R` – Refresh** neu suchen (siehe auch *Fehlerbehebung*).
3. Lobby auswählen und **`Leertaste` – Join** drücken.

**Alle Spieler:**

1. **Select Commander:** Kommandanten mit `←`/`→` wählen und mit `Leertaste` bestätigen.
2. In Team-Modi (z. B. 2v2) danach das **Team** mit `←`/`→` wählen und mit `Leertaste` bestätigen.
3. **Recruit your Army:** Einheiten auswählen – oder `Z` für eine zufällige Armee.
4. Mit **`Leertaste` – Let's Go!** bereit melden.
5. Sobald alle bereit sind, startet das Match automatisch. Viel Spaß!

> Tastenbelegung wie im Spiel angezeigt (Tastatur-Standard). Mit Controller funktionieren die angezeigten Tasten genauso.

### Einstellungen (`TTLan.ini`)

Wird beim ersten Start im Spielordner angelegt:

| Schlüssel | Standard | Bedeutung |
|---|---|---|
| `Enabled` | `true` | `false` = zurück zu GOG-Galaxy-Online (ohne Deinstallation) |
| `PlayerName` | Benutzername | Dein Name in der Lobby |
| `Port` | `27820` | TCP-Port des Hosts (ist er belegt, werden 27821–27829 probiert) |
| `DiscoveryPort` | `27821` | UDP-Port für die Lobby-Suche – muss bei allen gleich sein |
| `Hosts` | leer | Feste Host-IPs, falls Broadcast nicht klappt, z. B. `Hosts=192.168.1.20,100.64.0.5` |

Pro Start überschreibbar mit `--lan-name NAME`, `--lan-port N`, `--lan-hosts a,b`, `--lan-off`
oder den Umgebungsvariablen `TTLAN_NAME`, `TTLAN_PORT`, `TTLAN_HOSTS`, `TTLAN_ENABLED=0`.

### Fehlerbehebung

- **Lobby wird nicht gefunden:** Firewall auf dem Host-Rechner für **UDP 27821** und **TCP 27820–27829** freigeben
  (Windows fragt beim ersten Erstellen einer Lobby – „Private Netzwerke" erlauben). In VPNs/WLANs mit
  Client-Isolation funktioniert Broadcast oft nicht: dann beim Mitspieler `Hosts=<IP des Hosts>` in `TTLan.ini` eintragen.
- **„Andere Spielversion":** Alle müssen dieselbe Spielversion und denselben Mod haben.
- **Log:** `TTLan.log` im Spielordner zeigt Suche, Verbindungen und Fehler.

### Einschränkungen

- **Host verlässt das Spiel** → für alle anderen endet die Verbindung (alle Daten laufen über den Host).
- **Ranked / Arena** und **Freunde einladen** sind im LAN-Modus nicht verfügbar – im LAN über *Unranked* spielen.
- Statistiken/Erfolge funktionieren nur, wenn GOG Galaxy nebenbei angemeldet ist (wie offline).
- Getestet mit der GOG-Version. Die Steam-Version nutzt ein anderes Online-Backend und wird nicht unterstützt.

### Aus dem Quellcode bauen

Voraussetzung: [.NET SDK 8+](https://dotnet.microsoft.com/download). Spieldateien nach `game_files/` kopieren
(der Ordner ist per `.gitignore` ausgeschlossen – niemals committen):

```bash
./install.sh                    # baut den Mod und patcht ./game_files
./install.sh /pfad/zum/spiel    # anderer Spielordner
./install.sh /pfad --restore    # Original wiederherstellen
tools/package.sh                # Release-Zips nach dist/
```

`tools/test-instance.sh` startet Testinstanzen unsichtbar (Xvfb) und stumm in eigenen Wine-Prefixes –
so lassen sich mehrere Spieler auf einem Rechner testen.

### Wie funktioniert es?

- `src/TTLan` (`TTLan.dll`, .NET Framework 4.6): LAN-Plattform (`LanPlatformManager`), Lobby-/Netzwerkschicht
  (`LanMatchmaking`: UDP-Discovery, TCP-Host mit Lobby-Daten, Chat- und Paket-Relay).
- `src/TTLan.Patcher` (Mono.Cecil): patcht `ToothAndTail.exe` statisch. `new GalaxyManager()` wird durch
  `LanBootstrap.CreatePlatformManager()` ersetzt, die Methoden von `PlatformMatchmaking` bekommen einen Prefix,
  der im LAN-Modus an `LanMatchmaking` mit gleicher Signatur weiterleitet. Der Spielcode selbst bleibt unverändert.

---

## English

### What is this?

The mod replaces the game's GOG Galaxy lobbies and online connection with a LAN version:

- **LAN lobby discovery** via UDP broadcast – lobbies show up in the game's normal lobby list.
- **Host = lobby creator.** Everyone else connects to the host via TCP; the host relays the game traffic.
- **1v1, 2v2, 3v3, free-for-all, bots, spectators** – everything the game's "Unranked" lobbies support.
- Tested: 1v1 and 2v2 with 4 players into a running match, in sync without desyncs (game version 1.10.0.0, GOG).

### Requirements

- *Tooth and Tail* (GOG version, tested with 1.10.0.0) – on Windows or Linux (Wine/Proton).
- **Every player needs the mod** and the same game version.
- All computers on the same network (LAN, Wi-Fi or a VPN such as Tailscale/ZeroTier/Hamachi).

### Installation (release package)

1. Download the matching package from the [releases page](../../releases):
   `TTLan-vX.Y.Z-windows.zip` or `TTLan-vX.Y.Z-linux.zip`.
2. Extract **all files into the game folder** (where `ToothAndTail.exe` is).
   - GOG Galaxy: game → *More* → *Manage installation* → *Show folder*.
3. Run in the game folder:
   - Windows: `TTLan-install.bat` (double-click)
   - Linux: `./TTLan-install.sh`
4. Done. The original is backed up as `ToothAndTail.exe.orig`. The game now starts in LAN mode.

**Uninstall:** `TTLan-uninstall.bat` or `./TTLan-uninstall.sh` restores the original exe.
After a game update, simply run the installer again.

### Guide: from the main menu into the game

**Host (creates the lobby):**

1. Start the game and press a key on the title screen. (On the very first start the game asks for a region –
   pick any, it does not matter on LAN.)
2. In the main menu choose **Multiplayer**.
3. Choose **Unranked**. The game now searches the LAN for lobbies for about one second.
4. If none is found, the game asks *"No matches found, would you like to create one?"* → **Yes** (`Space`).
   If a list is shown, use **`X` – Create Match** to create your own lobby.
5. On the **Create a Match** screen:
   - **Change Map and Mode** → pick the mode under *Game Type* (1v1, 2v2, 3v3, FFA …), optionally environment, size etc. → **Continue**.
   - Optional **Set Password** – other players then have to enter it in the lobby filter (`Tab`).
   - **Continue** – the lobby is now visible on the LAN.
6. In the lobby (**Select Commander**) wait until the other players show up. You can add bots via the player slots.
7. Continue with "All players" below.

**Other players (join):**

1. Start the game → press a key → **Multiplayer** → **Unranked**.
2. The **Find a Match** list shows the host's lobby (column *Match Owner* = the host's name).
   Not there? Search again with **`R` – Refresh** (see also *Troubleshooting*).
3. Select the lobby and press **`Space` – Join**.

**All players:**

1. **Select Commander:** choose a commander with `←`/`→` and confirm with `Space`.
2. In team modes (e.g. 2v2) then choose the **team** with `←`/`→` and confirm with `Space`.
3. **Recruit your Army:** pick your units – or press `Z` for a random army.
4. Press **`Space` – Let's Go!** to get ready.
5. As soon as everyone is ready, the match starts automatically. Have fun!

> Keys as shown in the game (default keyboard layout). With a controller, the shown buttons work the same way.

### Settings (`TTLan.ini`)

Created in the game folder on first start:

| Key | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | `false` = back to GOG Galaxy online (without uninstalling) |
| `PlayerName` | user name | Your name in the lobby |
| `Port` | `27820` | Host TCP port (if taken, 27821–27829 are tried) |
| `DiscoveryPort` | `27821` | UDP port for lobby discovery – must be the same for everyone |
| `Hosts` | empty | Fixed host IPs if broadcast does not work, e.g. `Hosts=192.168.1.20,100.64.0.5` |

Can be overridden per launch with `--lan-name NAME`, `--lan-port N`, `--lan-hosts a,b`, `--lan-off`
or the environment variables `TTLAN_NAME`, `TTLAN_PORT`, `TTLAN_HOSTS`, `TTLAN_ENABLED=0`.

### Troubleshooting

- **Lobby not found:** allow **UDP 27821** and **TCP 27820–27829** in the host's firewall
  (Windows asks when you create a lobby for the first time – allow "private networks"). Broadcast often does not work
  in VPNs or Wi-Fi with client isolation: then add `Hosts=<host IP>` to the joining player's `TTLan.ini`.
- **"Andere Spielversion" (different game version):** everyone needs the same game version and mod.
- **Log:** `TTLan.log` in the game folder shows discovery, connections and errors.

### Limitations

- **Host leaves** → the connection ends for everyone else (all traffic goes through the host).
- **Ranked / Arena** and **inviting friends** are not available in LAN mode – play LAN games via *Unranked*.
- Stats/achievements only work when GOG Galaxy is signed in alongside (same as offline).
- Tested with the GOG version. The Steam version uses a different online backend and is not supported.

### Building from source

Requirement: [.NET SDK 8+](https://dotnet.microsoft.com/download). Copy the game files to `game_files/`
(the folder is excluded via `.gitignore` – never commit it):

```bash
./install.sh                    # builds the mod and patches ./game_files
./install.sh /path/to/game      # another game folder
./install.sh /path --restore    # restore the original
tools/package.sh                # release zips into dist/
```

`tools/test-instance.sh` starts test instances invisibly (Xvfb) and muted in separate Wine prefixes –
this way several players can be tested on one machine.

### How does it work?

- `src/TTLan` (`TTLan.dll`, .NET Framework 4.6): LAN platform (`LanPlatformManager`), lobby/network layer
  (`LanMatchmaking`: UDP discovery, TCP host holding the lobby data, chat and packet relay).
- `src/TTLan.Patcher` (Mono.Cecil): patches `ToothAndTail.exe` statically. `new GalaxyManager()` is replaced with
  `LanBootstrap.CreatePlatformManager()`, and the `PlatformMatchmaking` methods get a prefix that forwards to
  `LanMatchmaking` (same signatures) in LAN mode. The game code itself stays unchanged.
