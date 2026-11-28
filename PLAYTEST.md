# Playtest-Prüfliste

Was beim Anspielen geprüft werden soll. Neue Punkte bei jeder Änderung ergänzen (mit Commit-Hash).

| # | Prüfen | Stand |
|---|---|---|
| 1 | Installer patcht `ToothAndTail.exe`, legt `.orig` an; erneutes Ausführen ist sicher | noch nicht committet |
| 2 | Uninstaller stellt Original wieder her und entfernt `TTLan.dll` | noch nicht committet |
| 3 | Start ohne GOG-Anmeldung: kein Fehler-Popup (FindLeaderboard), Hauptmenü erreichbar | noch nicht committet |
| 4 | Discovery: Lobby des Hosts erscheint beim Mitspieler unter Multiplayer → Unranked (Match Owner = Name) | noch nicht committet |
| 5 | 1v1: Beitreten, Kommandant/Armee synchron, Match startet, Uhr läuft ohne Desync | noch nicht committet |
| 6 | 2v2 mit 4 Spielern: Teamwahl synchron, alle im Match, gleiche Uhr/Nahrung | noch nicht committet |
| 7 | Lobby-Chat kommt bei allen an | noch nicht committet |
| 8 | Passwort-Lobby: nur mit richtigem Passwort im Filter sichtbar/beitretbar | noch nicht committet |
| 9 | Host verlässt Lobby/Match: Mitspieler bekommen Verbindungsabbruch statt Hänger | noch nicht committet |
| 10 | `Hosts=<IP>` in `TTLan.ini`: Lobby wird ohne Broadcast gefunden | noch nicht committet |
| 11 | `Enabled=false`: Spiel läuft wieder normal mit GOG Galaxy | noch nicht committet |
| 12 | Echte Rechner im LAN (nicht nur Wine-Prefixes auf einem PC), Windows-Firewall-Abfrage | noch nicht committet |

Bereits automatisiert (headless) geprüft: 3, 4, 5, 6.
