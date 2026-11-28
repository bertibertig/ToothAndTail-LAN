# Playtest-Prüfliste

Was beim Anspielen geprüft werden soll. Neue Punkte bei jeder Änderung ergänzen (mit Commit-Hash).

| # | Prüfen | Stand |
|---|---|---|
| 1 | Installer patcht `ToothAndTail.exe`, legt `.orig` an; erneutes Ausführen ist sicher | a03acc8 |
| 2 | Uninstaller stellt Original wieder her und entfernt `TTLan.dll` | a03acc8 |
| 3 | Start ohne GOG-Anmeldung: kein Fehler-Popup (FindLeaderboard), Hauptmenü erreichbar | a03acc8 |
| 4 | Discovery: Lobby des Hosts erscheint beim Mitspieler unter Multiplayer → Unranked (Match Owner = Name) | a03acc8 |
| 5 | 1v1: Beitreten, Kommandant/Armee synchron, Match startet, Uhr läuft ohne Desync | a03acc8 |
| 6 | 2v2 mit 4 Spielern: Teamwahl synchron, alle im Match, gleiche Uhr/Nahrung | a03acc8 |
| 7 | Lobby-Chat kommt bei allen an | a03acc8 |
| 8 | Passwort-Lobby: nur mit richtigem Passwort im Filter sichtbar/beitretbar | a03acc8 |
| 9 | Host verlässt Lobby/Match: Mitspieler bekommen Verbindungsabbruch statt Hänger | a03acc8 |
| 10 | `Hosts=<IP>` in `TTLan.ini`: Lobby wird ohne Broadcast gefunden | a03acc8 |
| 11 | `Enabled=false`: Spiel läuft wieder normal mit GOG Galaxy | a03acc8 |
| 12 | Echte Rechner im LAN (nicht nur Wine-Prefixes auf einem PC), Windows-Firewall-Abfrage | a03acc8 |

Bereits automatisiert (headless) geprüft: 3, 4, 5, 6.
