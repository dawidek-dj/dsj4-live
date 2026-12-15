# Aktualizacje programu DSJ4 Live

To repozytorium (kod) jest prywatne. Gracze pobierają aktualizacje z publicznego, „niemego” repo
`dawidek-dj/ds-x-j4-live`, które buduje `narzedzia/publikuj.py`, a wypycha workflow
`.github/workflows/publikuj.yml` po każdym merge do `main` (sekret `PUBLIC_REPO_TOKEN`).
W publicznym repo jest tylko: `index.html` (tablica na GitHub Pages, `noindex`, nazwy zapisane kodami znaków),
`u/m.gz` (ten manifest, spakowany) i `u/<skrót>.gz` (spakowane pliki programu), bez README, opisu i tematów.
Skrypt kończy się błędem, gdy w jawnym pliku zostanie „dsj”, „deluxe” albo „ski jump”.

DSJ4-Live.exe (starter) przy każdym uruchomieniu:

1. pyta GitHub API o najnowszy commit gałęzi `main` publicznego repo (gdy się nie uda: tego repo, dopóki jest publiczne),
2. czyta `u/m.gz` z tego commita (w starym repo: `aktualizacja/wersja.json`),
3. porównuje skróty plików (git blob SHA rozpakowanego pliku, pole `sha` w manifeście) z plikami na komputerze,
4. pobiera tylko zmienione pliki z `raw.githubusercontent.com/<commit>/...` i rozpakowuje je,
5. uruchamia `program/DSJ4-Live.ps1` w tym samym oknie.

Adres tablicy: `https://dawidek-dj.github.io/ds-x-j4-live/`. Stary adres (`.../dsj4-live/`) w ustawieniach gracza
program i starter same zamieniają na nowy.

Pierwsze uruchomienie pyta o rolę (gracz / admin z hasłem) i zapisuje ją w
`program/instalacja.json`. Gracz ma w `ustawienia.json` pole `admin` = nick admina
z `wersja.json`; admin ma tam swój nick.

## Jak wydać nową wersję

- Zmieniony program wrzuć do `aktualizacja/program/` (ps1, cs), tablicę jak dotąd do `index.html`
  w katalogu głównym (starter bierze ją stamtąd).
- Podbij `wersja` i wpisz `opis` w `aktualizacja/wersja.json` (to widzi gracz w oknie).
  Podbij też `$ProgVer` w `program/DSJ4-Live.ps1` na ten sam numer: okno programu na koniec pokazuje wersję z programu (`pv`).
- Po merge do `main` obaj gracze dostają wersję przy następnym starcie.
- Nowy plik dla graczy: dopisz go do `pliki`. `"rola": "admin"` = tylko u admina,
  `"tylko_gdy_brak": true` = nie nadpisuj (np. douczone wzorce wiatru).
- Nigdy nie dodawaj `ustawienia.json`, `moja_tablica.html`, `licznik.json`, `opcje.json`,
  `instalacja.json`: to pliki gracza. Publiczne repo dostaje te pliki (spakowane): bez kodów pokoju, kluczy, tokenów, hasła.

## Starter

Źródło: `aktualizacja/zrodla/DSJ4-Live-starter.cs`. Kompilacja:

    mcs -sdk:4.5 -target:winexe -win32icon:aktualizacja/zrodla/DSJ4-Live.ico -out:aktualizacja/DSJ4-Live.exe -r:System.Windows.Forms.dll -r:System.Drawing.dll -r:System.Web.Extensions.dll aktualizacja/zrodla/DSJ4-Live-starter.cs aktualizacja/zrodla/OknoGlowne.cs aktualizacja/zrodla/Nakladka.cs

Nowy `DSJ4-Live.exe` w repozytorium starter też podmienia sam (stary plik zmienia nazwę na `.old`).
Opcje: `--bez-aktualizacji`, `--konsola` (pytania w konsoli zamiast okienka), `--galaz=<nazwa>` (test innej gałęzi).

Ikona: `aktualizacja/zrodla/DSJ4-Live.ico`, rysowana skryptem `aktualizacja/zrodla/ikona.py` (Pillow).

## Instalator

`aktualizacja/zrodla/instalator.nsi` (NSIS 3): `cd aktualizacja/zrodla && makensis instalator.nsi`.
Instaluje starter do wybranego folderu (domyślnie Program Files) i daje grupie Użytkownicy prawo zapisu do niego (icacls), więc program, ustawienia i aktualizacje leżą w folderze instalacji. Skróty: program i „Setup” (okno ustawień, `--ustawienia`) w Menu Start, „Setup” też w folderze instalacji.
opcjonalnie na Pulpicie, wpis w „Aplikacje” i `Odinstaluj.exe`. Obok exe kładzie `instalator.txt`: wtedy starter
kopiuje się do `%LOCALAPPDATA%\Deluxe Ski Jump 4 - Live\starter\` i stamtąd działa, a program i ustawienia trzyma
w `%LOCALAPPDATA%\Deluxe Ski Jump 4 - Live\`. Dzięki temu aktualizacje nie potrzebują uprawnień administratora.
Instalatora nie trzeba wydawać przy każdej wersji: zainstalowany starter aktualizuje się sam.
