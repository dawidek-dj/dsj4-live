#!/usr/bin/env python3
"""Buduje zawartosc publicznego repo (dawidek-dj/ds-x-j4-live) z tego, prywatnego repo.

    python3 narzedzia/publikuj.py <folder_wyjsciowy>

Publiczne repo ma byc "nieme": nic w nim nie moze zdradzac, o czym jest projekt,
zeby wyszukiwanie nazwy gry go nie znajdowalo. Dlatego:
  - index.html (tablica dla GitHub Pages): nazwy zapisane kodami znakow (\\u00XX w skryptach,
    &#NN; w HTML), wiec przegladarka pokazuje je normalnie, a w tekscie pliku ich nie ma;
    do tego <meta name="robots" content="noindex">,
  - pliki programu: spakowane gzipem (pliki binarne, GitHub ich nie indeksuje) pod neutralnymi
    nazwami u/<skrot>.gz; manifest (aktualizacja/wersja.json) jako u/m.gz,
    przy kazdym pliku "sha" = git blob SHA rozpakowanego pliku (starter porownuje go z plikiem na dysku),
  - bez README, opisu i tematow.
Na koncu skrypt sprawdza, czy w jawnych plikach nie zostalo zakazane slowo; jesli tak, konczy sie bledem.
"""
import gzip
import hashlib
import json
import os
import re
import shutil
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
FORBIDDEN = re.compile(r"dsj|deluxe|ski[\s_.-]*jump", re.I)


def blob_sha(data: bytes) -> str:
    return hashlib.sha1(b"blob %d\0" % len(data) + data).hexdigest()


def pack(data: bytes) -> bytes:
    # mtime=0: ten sam plik daje zawsze te same bajty, wiec niezmienione pliki nie zmieniaja sie w repo
    return gzip.compress(data, compresslevel=9, mtime=0)


def hide_words(html: str) -> str:
    """Zamienia jedna litere kazdego zakazanego slowa na kod znaku, zaleznie od miejsca w pliku."""
    zones = []  # (poczatek, koniec, rodzaj) dla <script> i <style>
    for m in re.finditer(r"<(script|style)\b[^>]*>(.*?)</\1\s*>", html, re.S | re.I):
        zones.append((m.start(2), m.end(2), m.group(1).lower()))

    def kind(pos):
        for a, b, k in zones:
            if a <= pos < b:
                return k
        return "html"

    out, last = [], 0
    for m in FORBIDDEN.finditer(html):
        i = m.start() + 2           # trzecia litera: dsJ, deLuxe, skI jump
        ch = html[i]
        k = kind(i)
        if k == "script":
            enc = "\\u%04x" % ord(ch)     # dziala w napisach, szablonach, wyrazeniach regularnych i nazwach
        elif k == "style":
            enc = "\\%06x" % ord(ch)
        else:
            enc = "&#%d;" % ord(ch)
        out.append(html[last:i])
        out.append(enc)
        last = i + 1
    out.append(html[last:])
    return "".join(out)


def build(dst: str) -> None:
    if os.path.isdir(dst):
        shutil.rmtree(dst)
    os.makedirs(os.path.join(dst, "u"))

    with open(os.path.join(ROOT, "aktualizacja", "wersja.json"), encoding="utf-8") as f:
        manifest = json.load(f)

    files = []
    for entry in manifest["pliki"]:
        src = os.path.join(ROOT, entry["zrodlo"])
        with open(src, "rb") as f:
            data = f.read()
        name = "u/" + hashlib.sha1(entry["plik"].encode("utf-8")).hexdigest()[:10] + ".gz"
        with open(os.path.join(dst, name), "wb") as f:
            f.write(pack(data))
        e = dict(entry)
        e["zrodlo"] = name
        e["sha"] = blob_sha(data)
        files.append(e)
    manifest["pliki"] = files
    with open(os.path.join(dst, "u", "m.gz"), "wb") as f:
        f.write(pack(json.dumps(manifest, ensure_ascii=False, indent=1).encode("utf-8")))

    with open(os.path.join(ROOT, "index.html"), encoding="utf-8") as f:
        html = f.read()
    if 'name="robots"' not in html:
        html = html.replace("<head>", '<head>\n<meta name="robots" content="noindex, nofollow, noarchive">', 1)
    html = hide_words(html)
    with open(os.path.join(dst, "index.html"), "w", encoding="utf-8", newline="") as f:
        f.write(html)
    open(os.path.join(dst, ".nojekyll"), "w").close()

    # kontrola: zadnego zakazanego slowa w jawnych plikach ani w nazwach
    bad = []
    for dirpath, _, names in os.walk(dst):
        for n in names:
            p = os.path.join(dirpath, n)
            rel = os.path.relpath(p, dst)
            if FORBIDDEN.search(rel):
                bad.append(rel + " (nazwa)")
            if n.endswith(".gz"):
                continue
            with open(p, "rb") as f:
                t = f.read().decode("utf-8", "replace")
            for m in FORBIDDEN.finditer(t):
                bad.append("%s: ...%s..." % (rel, t[max(0, m.start() - 30):m.end() + 30]))
    if bad:
        sys.exit("Zakazane slowa w publicznych plikach:\n" + "\n".join(bad))
    print("Gotowe: %s (%d plikow programu, wersja %s)" % (dst, len(files), manifest.get("wersja", "?")))


if __name__ == "__main__":
    if len(sys.argv) != 2:
        sys.exit(__doc__)
    build(os.path.abspath(sys.argv[1]))
