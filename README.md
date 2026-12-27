<img src="assets/icon.svg" width="64" height="64" alt="">

# Lautstärkenmixer

Stellt die Lautstärke jeder App einzeln von 0 % bis 200 % ein. Für Windows 11 und Windows 10 ab Version 2004.

## Starten

`Lautstaerkenmixer.exe` öffnen. Falls die Datei fehlt, erst bauen (es muss nichts installiert werden):

    powershell -ExecutionPolicy Bypass -File build.ps1

- **Minimieren** legt das Fenster in die Taskleiste, **Schließen (X)** legt es als Symbol neben die Uhr.
- **Klick auf das Symbol** zeigt nur die Regler, direkt über der Taskleiste. Ein Klick daneben oder Esc schließt sie wieder.
- **Rechtsklick auf das Symbol**: Fenster öffnen oder ganz beenden.
- **Nur die App im Fokus hören**: Alle anderen Apps sind stumm, bis du zu ihnen wechselst. Systemsounds bleiben an.
  Bei Taskleiste, Desktop und Startmenü bleibt die zuletzt benutzte App hörbar. Das gilt pro Programm: Browser geben
  den Ton aller Tabs gemeinsam aus, einzelne Tabs lassen sich von außen nicht trennen.
- Klick auf den Prozentwert setzt die App auf 100 % zurück.
- Verstärkungen über 100 % werden pro App gemerkt.

## Wie die 200 % funktionieren

Windows kann Apps nur leiser machen. Über 100 % senkt der Mixer das Original stark ab, greift den Ton der App ab
und gibt ihn verstärkt wieder aus. Ein Begrenzer verhindert Übersteuern. Daraus folgt:

- Über 100 % wirkt nur, solange der Mixer läuft. Beim Beenden gehen die Apps auf 100 % zurück.
- Verstärkter Ton kommt etwas verzögert (Puffer etwa 20 ms) und in Stereo.
- Was schon voll ausgesteuert ist, wird durch den Begrenzer dichter statt doppelt so laut.
- Systemsounds gehen nur bis 100 %.
- Startet eine App andere Apps mit eigenem Ton (Steam und ein Spiel), lässt sich die startende App währenddessen
  nicht verstärken, das Spiel selbst schon.
- Wird der Mixer hart beendet (Task-Manager), bleiben verstärkte Apps sehr leise, bis er wieder gestartet wird.

## Test

`test\test.ps1` prüft die Audio-Engine auf einem Wiedergabegerät, das nicht zu hören ist (siehe Parameter `-Device`).

## Logo

`assets\make-icon.ps1` erzeugt `icon.svg` und `app.ico`.
