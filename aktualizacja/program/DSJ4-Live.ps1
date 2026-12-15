# DSJ4 Live - czytnik wynikow Deluxe Ski Jump 4 (Windows PowerShell 5.1+, bez instalacji)
# Pilnuje folderu Stats gry, odczytuje Twoj wynik z nowego pliku .txt i wysyla go do wspolnego pokoju.
param([string]$Plik = "", [switch]$Diagnostyka)

$ErrorActionPreference = "Stop"
try { [Console]::OutputEncoding = [Text.Encoding]::UTF8 } catch {}
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$CfgPath = Join-Path $Here "ustawienia.json"
$Inv = [Globalization.CultureInfo]::InvariantCulture
$Version = 1
$ProgVer = "15.12.2026-7"    # wersja programu: tablica i okno programu pokazuja ja; podbijaj razem z aktualizacja/wersja.json

# ------------------------------------------------------------ ustawienia
function Find-StatsDir {
    $docs = [Environment]::GetFolderPath("MyDocuments")
    $home_ = [Environment]::GetFolderPath("UserProfile")
    foreach ($b in @($docs, (Join-Path $home_ "Documents"), (Join-Path $home_ "OneDrive\Dokumenty"), (Join-Path $home_ "OneDrive\Documents"))) {
        $p = Join-Path $b "Deluxe Ski Jump 4\Stats"
        if (Test-Path -LiteralPath $p) { return $p }
    }
    return (Join-Path $docs "Deluxe Ski Jump 4\Stats")
}

# tajny klucz gracza do linku tablicy (?k=...): zamiast nazwy, zeby nikt przypadkiem nie wszedl jako admin
function New-Key {
    $rng = New-Object Security.Cryptography.RNGCryptoServiceProvider
    $bytes = New-Object byte[] 12; $rng.GetBytes($bytes)
    $abc = "abcdefghijkmnpqrstuvwxyz23456789"
    return (-join ($bytes | ForEach-Object { $abc[$_ % $abc.Length] }))
}
function Key-Hash([string]$s) {
    $h = [Security.Cryptography.SHA256]::Create()
    try { $d = $h.ComputeHash([Text.Encoding]::UTF8.GetBytes($s)) } finally { $h.Dispose() }
    return ((($d | ForEach-Object { $_.ToString("x2") }) -join "").Substring(0, 16))
}
$DefaultBoard = "https://dawidek-dj.github.io/ds-x-j4-live/"

function Load-Config {
    $cfg = Get-Content -LiteralPath $CfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
    $changed = $false
    if (-not $cfg.nick) {
        Write-Host ""
        Write-Host "=== DSJ4 Live - pierwsze uruchomienie (pytam tylko raz) ===" -ForegroundColor Cyan
        $cfg.nick = (Read-Host "Twoja nazwa na tablicy (np. Marek)").Trim()
        $changed = $true
    }
    if (-not $cfg.skoczek) {
        $cfg.skoczek = (Read-Host "Imie i nazwisko Twojego skoczka, dokladnie jak w grze").Trim()
        $changed = $true
    }
    if ($cfg.PSObject.Properties.Name -notcontains "konkursy_ps") {
        $ans = (Read-Host "Ile konkursow (skoczni) ma Wasz Puchar Swiata? (np. 25)").Trim()
        $num = 0; [void][int]::TryParse($ans, [ref]$num)
        $cfg | Add-Member -NotePropertyName konkursy_ps -NotePropertyValue $num -Force
        $changed = $true
    }
    if (-not $cfg.folder_stats -or -not (Test-Path -LiteralPath $cfg.folder_stats)) {
        $found = Find-StatsDir
        if (Test-Path -LiteralPath $found) { $cfg.folder_stats = $found }
        else {
            Write-Host "Nie znalazlem folderu Stats gry ($found)." -ForegroundColor Yellow
            $cfg.folder_stats = (Read-Host "Wklej sciezke do folderu Deluxe Ski Jump 4\Stats").Trim('"', ' ')
        }
        $changed = $true
    }
    foreach ($def in @(@("admin", $cfg.nick), @("token", ""), @("zrzuty", $true), @("powtorka", $true), @("powtorka_kl_s", 12), @("auto_eksport", $true), @("blokada_kontynuuj", $true), @("blokada_skok", $true), @("blokada_rywal", $true), @("powiadomienia_info", $false))) {
        if ($cfg.PSObject.Properties.Name -notcontains $def[0]) {
            $cfg | Add-Member -NotePropertyName $def[0] -NotePropertyValue $def[1] -Force; $changed = $true
        }
    }
    if (-not $cfg.admin) { $cfg.admin = $cfg.nick; $changed = $true }
    foreach ($def in @(@("klucz", ""), @("tablica", ""))) {
        if ($cfg.PSObject.Properties.Name -notcontains $def[0]) { $cfg | Add-Member -NotePropertyName $def[0] -NotePropertyValue $def[1] -Force; $changed = $true }
    }
    if (-not $cfg.klucz) { $cfg.klucz = New-Key; $changed = $true }
    # kwalifikacje: true = w konkursach sa kwalifikacje (pierwszy skok to kwalifikacje, nie 1. seria)
    if ($cfg.PSObject.Properties.Name -notcontains "kwalifikacje") { $cfg | Add-Member -NotePropertyName "kwalifikacje" -NotePropertyValue $true -Force; $changed = $true }
    # tablica: pusto = wersja z GitHuba; "lokalna" = plik moja_tablica.html na tym komputerze
    if (-not $cfg.tablica) { $cfg.tablica = $DefaultBoard; $changed = $true }
    # stary adres tablicy (repo przeniesione): zamieniamy na nowy
    if ($cfg.tablica -like "*dawidek-dj.github.io/dsj4-live*") { $cfg.tablica = $DefaultBoard; $changed = $true }
    if ($changed) {
        [IO.File]::WriteAllText($CfgPath, ($cfg | ConvertTo-Json), (New-Object Text.UTF8Encoding($false)))
    }
    return $cfg
}

# ------------------------------------------------------------ odczyt pliku wynikow
function Fold([string]$s) {
    $n = $s.Normalize([Text.NormalizationForm]::FormD)
    $sb = New-Object Text.StringBuilder
    foreach ($c in $n.ToCharArray()) {
        if ([Globalization.CharUnicodeInfo]::GetUnicodeCategory($c) -ne [Globalization.UnicodeCategory]::NonSpacingMark) { [void]$sb.Append($c) }
    }
    return $sb.ToString().ToLowerInvariant().Replace([string][char]0x142, "l").Trim()
}

function Has([string]$txt, [string[]]$words) {
    foreach ($w in $words) { if ($txt.Contains($w)) { return $true } }
    return $false
}

function Get-Kind([string]$file, [string]$head) {
    $name = Fold ([IO.Path]::GetFileName($file)); $h = Fold $head
    $team = @("team", "druzyn", "duet"); $qual = @("qualification", "kwalifikac", "qual")
    $trial = @("trial", "probna", "trening", "training"); $comp = @("competition", "konkurs", "zawody")
    $stand = @("standings", "klasyfikac")
    if (Has $name $team) { return "team" }
    if (Has $name @("klasyfikacja po", "standings after")) { return "standings" }   # "Puchar Swiata ... Klasyfikacja po 1 konkursie"
    if ((Has $name $qual) -or ((-not (Has $name ($comp + $trial))) -and (Has $h $qual))) { return "qual" }
    if ((Has $name $trial) -or ((-not (Has $name $comp)) -and (Has $h $trial))) { return "trial" }
    if ((Has $name $stand) -and -not (Has $name $comp)) { return "standings" }
    return "comp"
}

function Read-Text([string]$path) {
    $bytes = [IO.File]::ReadAllBytes($path)
    try { $t = (New-Object Text.UTF8Encoding($false, $true)).GetString($bytes) }
    catch { $t = [Text.Encoding]::GetEncoding(1250).GetString($bytes) }
    return $t.TrimStart([char]0xFEFF)
}

function ToNum([string]$s) { return [double]::Parse($s.Replace(",", "."), $Inv) }

$DistRe = [regex]'(\d{1,3}(?:[.,]\d{1,2})?)\s?m\b\*?'
$NumRe = [regex]'-?\d+(?:[.,]\d+)?'
$CountryRe = [regex]'[A-Z]{3,}(?![A-Za-z])'
$LeadRe = [regex]'^(?:(\d+)\.\s*)?(?:(\d+)\s+)?(.*)$'

function Parse-Results([string]$path) {
    $lines = (Read-Text $path) -split "`r?`n"
    $nonempty = @($lines | Where-Object { $_.Trim() -ne "" })
    if ($nonempty.Count -lt 3) { return $null }
    $hill = ""
    foreach ($l in ($nonempty | Select-Object -First 4)) {
        $m = [regex]::Match($l.Trim(), '^(.*?(?:HS|K)\s?\d+)')
        if ($m.Success) { $hill = $m.Groups[1].Value.Trim(); break }
    }
    if (-not $hill) { $hill = $nonempty[1].Trim() }
    $kind = Get-Kind $path (($nonempty | Select-Object -First 2) -join " ")
    $rows = New-Object System.Collections.ArrayList
    $lastPlace = $null
    foreach ($l in $lines) {
        $s = $l.Trim()
        $cm = $CountryRe.Matches($s)
        if ($cm.Count -eq 0) { continue }
        $c = $cm[$cm.Count - 1]
        $after = $s.Substring($c.Index + $c.Length)
        if (-not $DistRe.IsMatch($after)) { continue }
        $country = $c.Value.Substring($c.Value.Length - 3)
        $before = $s.Substring(0, $c.Index + $c.Length - 3).Trim()
        $m = $LeadRe.Match($before)
        $place = $lastPlace
        if ($m.Groups[1].Success) { $place = [int]$m.Groups[1].Value }
        $lastPlace = $place
        $jumps = New-Object System.Collections.ArrayList
        foreach ($d in $DistRe.Matches($after)) { [void]$jumps.Add((ToNum $d.Groups[1].Value)) }
        $tail = $DistRe.Replace($after, " ")
        $nums = $NumRe.Matches($tail)
        $total = $null
        if ($nums.Count -gt 0) { $total = ToNum $nums[$nums.Count - 1].Value }
        [void]$rows.Add([pscustomobject]@{
            place = $place; name = (($m.Groups[3].Value -replace '\s+', ' ').Trim()); country = $country
            jumps = [double[]]$jumps.ToArray(); total = $total; raw = $s
        })
    }
    if ($rows.Count -eq 0) { return $null }
    return [pscustomobject]@{ hill = $hill; kind = $kind; rows = $rows }
}

function Find-Me($rows, [string]$jumper) {
    $want = Fold $jumper
    if (-not $want) { return $null }
    foreach ($r in $rows) {
        $n = Fold $r.name
        if ($n -eq $want -or ($n.Length -ge 6 -and ($want.StartsWith($n) -or $n.StartsWith($want)))) { return $r }
    }
    $last = ($want -split ' ')[-1]
    foreach ($r in $rows) { if (((Fold $r.name) -split ' ') -contains $last) { return $r } }
    return $null
}

function Sha1([string]$s) {
    $sha = [Security.Cryptography.SHA1]::Create()
    $h = $sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($s))
    return (($h | ForEach-Object { $_.ToString("x2") }) -join "").Substring(0, 12)
}

function Build-Message($cfg, $parsed, [string]$file) {
    $me = Find-Me $parsed.rows $cfg.skoczek
    if (-not $me) { return $null }
    $ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $fname = [IO.Path]::GetFileName($file)
    $uidSrc = "$($cfg.nick)|$($parsed.hill)|$($parsed.kind)|$(($me.jumps | ForEach-Object { $_.ToString($Inv) }) -join ',')|$($me.total)|$fname"
    $msg = [ordered]@{
        v = $Version; uid = (Sha1 $uidSrc); nick = $cfg.nick; hill = $parsed.hill; kind = $parsed.kind
        series = $me.jumps.Count; jumps = $me.jumps; total = $me.total; place = $me.place; field = $parsed.rows.Count
        raw = $me.raw.Substring(0, [Math]::Min(160, $me.raw.Length)); file = $fname; ts = $ts
        wc = [int]$cfg.konkursy_ps; final = [bool]((Fold $fname) -match 'koncow|final'); adm = $cfg.admin
    }
    return $msg
}

# ------------------------------------------------------------ wysylka
# Licznik wiadomosci: darmowy ntfy.sh pozwala na 250 dziennie z jednego adresu
$CountPath = Join-Path $Here "licznik.json"
function Count-Today {
    $today = Get-Date -Format "yyyy-MM-dd"
    try { $c = Get-Content -LiteralPath $CountPath -Raw | ConvertFrom-Json; if ($c.d -eq $today) { return [int]$c.n } } catch {}
    return 0
}
function Count-Add {
    $n = (Count-Today) + 1
    # blad zapisu licznika (np. brak prawa zapisu do folderu) nie moze zatrzymac wysylki ani wyslac wiadomosci drugi raz
    try { [IO.File]::WriteAllText($CountPath, (@{ d = (Get-Date -Format "yyyy-MM-dd"); n = $n } | ConvertTo-Json -Compress)) }
    catch { if (-not $script:countWarned) { $script:countWarned = $true; Log "Nie moge zapisac licznika wiadomosci ($CountPath): $($_.Exception.Message)" $false } }
    if ($n -eq 225 -and -not $script:cfgToken) { Log "Uwaga: dzis wyslano juz 225 wiadomosci (limit serwera to 250). Zrzuty ekranu wylaczam do jutra." $false }
}

function Auth-Headers($cfg) {
    $h = @{}
    if ($cfg.token) { $h["Authorization"] = "Bearer " + $cfg.token }
    return $h
}
function Day-Limit($cfg) { if ($cfg.token) { return 2400 } return 250 }

function Post-Image($cfg, [byte[]]$bytes, [string]$title) {
    if ((Count-Today) -ge ((Day-Limit $cfg) - 25)) { return }
    $hdr = Auth-Headers $cfg
    $hdr["Filename"] = "skok.jpg"; $hdr["Title"] = $title
    Invoke-RestMethod -Uri ($cfg.serwer.TrimEnd("/") + "/" + $cfg.pokoj) -Method Put -Body $bytes -Headers $hdr -ContentType "image/jpeg" -TimeoutSec 30 | Out-Null
    try { Count-Add } catch {}
}

function Post-Ntfy($cfg, [string]$topic, [string]$title, [string]$message) {
    $body = [ordered]@{ topic = $topic; title = $title; message = $message } | ConvertTo-Json -Compress
    $bytes = [Text.Encoding]::UTF8.GetBytes($body)
    for ($i = 0; $i -lt 3; $i++) {
        try {
            Invoke-RestMethod -Uri ($cfg.serwer.TrimEnd("/") + "/") -Method Post -Body $bytes -Headers (Auth-Headers $cfg) -ContentType "application/json; charset=utf-8" -TimeoutSec 15 | Out-Null
        } catch {
            if ($i -eq 2) { Log "Wysylka nie powiodla sie: $($_.Exception.Message)" $false; throw }
            Start-Sleep -Seconds (2 + 3 * $i)
            continue
        }
        try { Count-Add } catch {}
        return
    }
}

# bledy, ktore wczesniej byly cicho pomijane: do dziennika, ten sam blad najwyzej raz na 5 minut
$ErrSeen = @{}
function Log-Err([string]$where, $err) {
    $line = 0; try { $line = $err.InvocationInfo.ScriptLineNumber } catch {}
    $key = $where + "|" + $err.Exception.Message
    $now = Get-Date
    if ($ErrSeen.ContainsKey($key) -and ($now - $ErrSeen[$key]).TotalMinutes -lt 5) { return }
    $ErrSeen[$key] = $now
    Log "Blad ($where, linia $line): $($err.Exception.Message)" $false
}

$KindLabel = @{ comp = "Konkurs"; qual = "Kwalifikacje"; trial = "Seria probna"; team = "Druzynowka"; standings = "Klasyfikacja" }

# okno programu (Deluxe Ski Jump 4 - Live.exe) czyta stan z linii "@@STAN {json}"; w zwyklej konsoli nic nie pisze
function Gui-Stan($o) {
    if ($env:DSJ4_GUI -ne "1") { return }
    try { [Console]::Out.WriteLine("@@STAN " + ($o | ConvertTo-Json -Compress -Depth 4)); [Console]::Out.Flush() } catch {}
}

function Log([string]$text, [bool]$ok) {
    $t = Get-Date -Format "HH:mm:ss"
    if ($ok) { Write-Host "$t  OK  $text" -ForegroundColor Green } else { Write-Host "$t  !!  $text" -ForegroundColor Yellow }
}

function Handle-File($cfg, [string]$path) {
    $name = [IO.Path]::GetFileName($path)
    try { $p = Parse-Results $path } catch { Log "${name}: blad odczytu ($($_.Exception.Message))" $false; return }
    if (-not $p) {
        if ((Get-Kind $path "") -eq "standings") { Log "${name}: klasyfikacja Pucharu Swiata - nie jest potrzebna, pomijam" $true; return }
        Log "${name}: to nie wyglada na wyniki - pomijam" $false; return
    }
    if (@("standings", "team", "trial") -contains $p.kind) { Log "${name}: $($KindLabel[$p.kind]) - pomijam" $false; return }
    $msg = Build-Message $cfg $p $path
    if (-not $msg) { Log "${name}: nie znalazlem skoczka '$($cfg.skoczek)' w pliku" $false; return }
    $json = $msg | ConvertTo-Json -Compress -Depth 4
    $jumpsTxt = ($msg.jumps | ForEach-Object { $_.ToString("0.0#", $Inv) + " m" }) -join " / "
    $readable = "$($KindLabel[$msg.kind]), seria $($msg.series): $jumpsTxt - $($msg.total) pkt, miejsce $($msg.place)/$($msg.field)"
    try {
        Post-Ntfy $cfg $cfg.pokoj "dsj4-live" $json
        Gui-Stan ([ordered]@{ t = "zapis"; ok = $true; co = "wyniki"; kind = $msg.kind; series = $msg.series; total = $msg.total; place = $msg.place; final = $msg.final })
        if ($cfg.powiadomienia_info) { try { Post-Ntfy $cfg ($cfg.pokoj + "-info") "$($msg.nick): $($msg.hill)" $readable } catch {} }
        Log "${name}: wyslano - $readable" $true
    } catch {
        Gui-Stan ([ordered]@{ t = "zapis"; ok = $false; co = "wyniki"; kind = $msg.kind })
        Log "${name}: odczytano, ale nie udalo sie wyslac ($($_.Exception.Message))" $false
    }
}

function Sig($f) { return "$($f.LastWriteTimeUtc.Ticks)|$($f.Length)" }


# ------------------------------------------------------------ odczyt ekranu po skoku
# Co 0,4 s program kopiuje z ekranu tylko male pole z miejscem (ok. 80x40 pikseli) na dolnym pasku.
# Gdy po wyladowaniu pojawi sie tam numer miejsca, odczytuje pasek (odleglosc, nota), linie z belka
# i ramki Belka/Wiatr. Cyfry czyta porownujac ich ksztalt z wzorcami czcionki gry (szybko i dokladnie).
# Wbudowane w Windows rozpoznawanie tekstu sluzy tylko do nazwiska i nazwy skoczni.
$Scr = @{ ok = $false; winocr = $false; gamePid = 0 }
$Jmp = @{ state = "idle"; t0 = $null; lay = $null; base = $null; boxes = $null; boxTicks = 0; skip = $false; baseCount = $null; startGate = $null; startChange = $null; juryFrom = $null }

function Init-ScreenReader {
    try {
        $code = [IO.File]::ReadAllText((Join-Path $Here "DsjOcr.cs"))
        Add-Type -TypeDefinition $code -ReferencedAssemblies "System.Drawing"
        [void][DsjWin]::SetProcessDPIAware()
        try { [DsjWind]::Load((Join-Path $Here "wiatr_wzorce.txt")) } catch {}
        try { [DsjWind]::LoadAsym((Join-Path $Here "wiatr_kierunek.txt")) } catch {}
        Add-Type -AssemblyName System.Drawing
        $Scr.ok = $true
    } catch {
        Log "Nie udalo sie uruchomic czytnika ekranu: $($_.Exception.Message)" $false
        return
    }
    try {
        Add-Type -AssemblyName System.Runtime.WindowsRuntime
        $null = [Windows.Media.Ocr.OcrEngine, Windows.Foundation, ContentType = WindowsRuntime]
        $null = [Windows.Graphics.Imaging.BitmapDecoder, Windows.Foundation, ContentType = WindowsRuntime]
        $null = [Windows.Graphics.Imaging.SoftwareBitmap, Windows.Foundation, ContentType = WindowsRuntime]
        $script:AsTaskM = ([System.WindowsRuntimeSystemExtensions].GetMethods() | Where-Object {
            $_.Name -eq "AsTask" -and $_.GetParameters().Count -eq 1 -and $_.GetParameters()[0].ParameterType.Name -eq 'IAsyncOperation`1' })[0]
        $script:OcrEngine = [Windows.Media.Ocr.OcrEngine]::TryCreateFromUserProfileLanguages()
        if ($script:OcrEngine) { $Scr.winocr = $true }
    } catch { $Scr.winocr = $false; Log "Rozpoznawanie tekstu Windows niedostepne: $($_.Exception.Message)" $false }
}

function Await($op, [Type]$type) {
    $task = $script:AsTaskM.MakeGenericMethod($type).Invoke($null, @($op))
    [void]$task.Wait(8000)
    return $task.Result
}

# Uklady ekranu: proporcjonalny do 1920x1080 albo staly rozmiar przy prawej krawedzi
function Get-Layouts {
    $scrW = [DsjWin]::GetSystemMetrics(0); $scrH = [DsjWin]::GetSystemMetrics(1)
    $prop = @{ name = "prop"; sx = $scrW / 1920.0; sy = $scrH / 1080.0; dx = 0; dy = 0 }
    $fixed = @{ name = "fixed"; sx = 1.0; sy = 1.0; dx = $scrW - 1920; dy = $scrH - 1080 }
    if ($scrW -eq 1920 -and $scrH -eq 1080) { return @($prop) }
    return @($prop, $fixed)
}

function Grab($lay, [int]$px, [int]$py, [int]$pw, [int]$ph) {
    $ddx = 0; if ($px -gt 960) { $ddx = $lay.dx }      # elementy po prawej trzymaja sie prawej krawedzi
    $ddy = 0; if ($py -gt 540) { $ddy = $lay.dy }      # dolny pasek trzyma sie dolu
    $gx = [int][Math]::Round($px * $lay.sx + $ddx); $gy = [int][Math]::Round($py * $lay.sy + $ddy)
    $gw = [Math]::Max(8, [int]($pw * $lay.sx)); $gh = [Math]::Max(8, [int]($ph * $lay.sy))
    return [DsjOcr]::Grab($gx, $gy, $gw, $gh)
}

function ReadNum($lay, [int]$px, [int]$py, [int]$pw, [int]$ph) {
    $bmp = Grab $lay $px $py $pw $ph
    try { return [DsjOcr]::Read($bmp) } finally { $bmp.Dispose() }
}

# Pasek na dole ekranu: czy jest widoczny (nazwisko) i ile odleglosci pokazuje
function Bar-Present($lay) {
    # ekran wynikow: podswietlony przycisk "Kontynuuj" (kursor na nim) ma bialy napis w tym samym miejscu co pasek,
    # wiec bez tego sprawdzenia program bral go za pasek skoku i nie klikal "Eksportuj statystyki"
    if (Results-Screen $lay) { return $false }
    $bmp = Grab $lay 125 1013 300 44
    try { return ([DsjOcr]::WhiteCount($bmp) -gt [int](40 * $lay.sx * $lay.sy)) } finally { $bmp.Dispose() }
}
function Bar-Count($lay) {
    $pb = Parse-Bar (ReadNum $lay 960 1013 932 44)
    return $pb.dists.Count
}

function ColorKind($c) {
    if ($c.G -gt $c.R + 30 -and $c.G -gt $c.B + 30) { return "G" }
    if ($c.R -gt $c.G + 30 -and $c.R -gt $c.B + 20) { return "R" }
    return "."
}

# Ramki po prawej: gorna (y 490-522) i dolna (y 529-561), od x=1735
function Box-Colors($lay) {
    $bmp = Grab $lay 1735 486 158 80
    try {
        $res = @()
        foreach ($slot in @(@(11, 33), @(51, 72))) {
            $kinds = @()
            foreach ($xx in @(7, 75, 150)) {
                $yy = $slot[0]; if ($xx -eq 150) { $yy = $slot[1] }
                $pxl = $bmp.GetPixel([Math]::Min($bmp.Width - 1, [int]($xx * $lay.sx)), [Math]::Min($bmp.Height - 1, [int]($yy * $lay.sy)))
                $kinds += (ColorKind $pxl)
            }
            if ($kinds[0] -ne "." -and $kinds[1] -eq $kinds[0] -and $kinds[2] -eq $kinds[0]) { $res += $kinds[0] } else { $res += "" }
        }
        return $res
    } finally { $bmp.Dispose() }
}

function Ocr-Text($bmp) {
    if (-not $Scr.winocr) { return "" }
    $W2 = [Math]::Min(2400, [int]($bmp.Width * 2)); $H2 = [int]($bmp.Height * $W2 / $bmp.Width)
    $big = New-Object System.Drawing.Bitmap $W2, $H2
    $gr = [System.Drawing.Graphics]::FromImage($big)
    $gr.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $gr.DrawImage($bmp, 0, 0, $W2, $H2); $gr.Dispose()
    $ms = New-Object System.IO.MemoryStream
    try {
        $big.Save($ms, [System.Drawing.Imaging.ImageFormat]::Bmp); $ms.Position = 0
        $ras = [System.IO.WindowsRuntimeStreamExtensions]::AsRandomAccessStream($ms)
        $dec = Await ([Windows.Graphics.Imaging.BitmapDecoder]::CreateAsync($ras)) ([Windows.Graphics.Imaging.BitmapDecoder])
        $sbm = Await ($dec.GetSoftwareBitmapAsync()) ([Windows.Graphics.Imaging.SoftwareBitmap])
        $res = Await ($script:OcrEngine.RecognizeAsync($sbm)) ([Windows.Media.Ocr.OcrResult])
        return (@($res.Lines | ForEach-Object { $_.Text }) -join "`n")
    } catch { return "" } finally { $ms.Dispose(); $big.Dispose() }
}

function Levenshtein([string]$s1, [string]$s2) {
    $prev = New-Object 'int[]' ($s2.Length + 1)
    $cur = New-Object 'int[]' ($s2.Length + 1)
    for ($j = 0; $j -le $s2.Length; $j++) { $prev[$j] = $j }
    for ($i = 1; $i -le $s1.Length; $i++) {
        $cur[0] = $i
        for ($j = 1; $j -le $s2.Length; $j++) {
            $cost = 1
            if ($s1[$i - 1] -eq $s2[$j - 1]) { $cost = 0 }
            $up = $prev[$j] + 1
            $left = $cur[$j - 1] + 1
            $diag = $prev[$j - 1] + $cost
            $best = [Math]::Min($up, $left)
            $cur[$j] = [Math]::Min($best, $diag)
        }
        $tmp = $prev; $prev = $cur; $cur = $tmp
    }
    return $prev[$s2.Length]
}

function Is-MyName([string]$ocrName, [string]$jumper) {
    $words = @((Fold $ocrName) -split '[^a-z]+' | Where-Object { $_.Length -ge 3 })
    if ($words.Count -eq 0) { return $true }    # nie udalo sie odczytac nazwiska - nie blokujemy
    $last = ((Fold $jumper) -split ' ')[-1]
    foreach ($w in $words) { if ((Levenshtein $w $last) -le [Math]::Max(1, [int]($last.Length / 4))) { return $true } }
    return $false
}

function Num([string]$s) { return [double]::Parse(($s -replace '[^\d.]', ''), $Inv) }

# upadek: gra stawia gwiazdke przy odleglosci ("212.45 m*"); czytnik cyfr rozpoznaje ja jako '*'
function Parse-Bar([string]$bar) {
    $ms = @([regex]::Matches($bar, '(\d{1,3}\.\d{1,2}) ?(\*)? ?m ?(\*)?'))
    $dists = @($ms | ForEach-Object { Num $_.Groups[1].Value })
    $fall = $false; if ($ms.Count) { $lm = $ms[$ms.Count - 1]; $fall = ($lm.Groups[2].Success -or $lm.Groups[3].Success) }
    $rest = [regex]::Replace($bar, '(\d{1,3}\.\d{1,2}) ?(\*)? ?m ?(\*)?', ' ')
    $decs = @([regex]::Matches($rest, '\d{1,3}\.\d') | ForEach-Object { Num $_.Value })
    $total = $null; if ($decs.Count) { $total = $decs[-1] }
    return @{ dists = $dists; total = $total; fall = $fall }
}

function Read-GateLine($lay) {
    $gl = ReadNum $lay 85 50 400 30
    $r = @{ text = $gl; gate = $null; change = $null; pts = $null; min = $null }
    foreach ($dm in [regex]::Matches($gl, '(\d{2,3}\.\d)')) { $dv = [double]::Parse($dm.Groups[1].Value, $Inv); if ($dv -ge 30) { $r.min = $dv } }
    # "4 (+1) (-2.6 punkty)": belka, zmiana wzgledem belki serii (jury albo trener), punkty za belke; nawiasy okragle albo kwadratowe
    $mg = [regex]::Match($gl, '^\s*(\d{1,2})(?:\s*[\(\[]?\s*([+-]\d{1,2})(?![\d.])\s*[\)\]]?)?(?:\s*[\(\[]?\s*([+-]\d{1,2}\.\d))?')
    if ($mg.Success) {
        $r.gate = [int]$mg.Groups[1].Value
        if ($mg.Groups[2].Success) { $r.change = [int]$mg.Groups[2].Value }
        if ($mg.Groups[3].Success) { $r.pts = [double]::Parse($mg.Groups[3].Value, $Inv) }
    }
    return $r
}

function Read-Base($lay) {
    $d = @{}
    $bar = ReadNum $lay 960 1013 932 44
    $pb = Parse-Bar $bar
    $d.dists = $pb.dists; $d.total = $pb.total; $d.bar = $bar; $d.fall = $pb.fall
    $plc = ReadNum $lay 1594 1017 83 36
    $d.place = $null; if ($plc -match '^\s*(\d{1,3})\s*$') { $d.place = [int]$Matches[1] }
    $g2 = Read-GateLine $lay
    $d.gateLine = $g2.text; $d.gate = $g2.gate; $d.gateChange = $g2.change; $d.gatePtsLine = $g2.pts; $d.min = $g2.min
    # numer HS z pierwszej linii czytany wzorcami cyfr (pewniejszy niz rozpoznawanie tekstu Windows)
    $l1 = ReadNum $lay 20 14 700 36
    $d.hs = $null; $mhs = [regex]::Match($l1, 'HS\s?(\d{2,3})'); if ($mhs.Success) { $d.hs = [int]$mhs.Groups[1].Value }
    $d.name = ""; $d.hill = ""
    if ($Scr.winocr) {
        $bn = Grab $lay 125 1013 560 44
        try { $d.name = Ocr-Text $bn } finally { $bn.Dispose() }
        $bh = Grab $lay 20 14 700 36
        try { $t = Ocr-Text $bh } finally { $bh.Dispose() }
        $mh = [regex]::Match($t, '^(.*?)\s*(?:HS|K)\s?\d*', 'Multiline')
        if ($mh.Success) { $d.hill = $mh.Groups[1].Value.Trim() } else { $d.hill = (($t -split "`n")[0]).Trim() }
    }
    if ($d.hs) { $d.hill = ($d.hill + " HS" + $d.hs).Trim() } elseif ($d.hill -and $d.hill -notmatch 'HS\s?\d') { $d.hill = "" }
    return $d
}

function Read-Boxes($lay, $colors) {
    $r = @{ gate = $null; wind = $null; txt = "" }
    $vals = @($null, $null)
    $slotY = @(490, 529)
    for ($k = 0; $k -lt 2; $k++) {
        if (-not $colors[$k]) { continue }
        $t = ReadNum $lay 1830 $slotY[$k] 62 32
        $r.txt += "[$t]"
        $m = [regex]::Match($t, '([+-]?)\s*(\d{1,2}\.\d)')
        if (-not $m.Success) { continue }
        $v = [double]::Parse($m.Groups[2].Value, $Inv)
        if ($m.Groups[1].Value -eq "-" -or ($m.Groups[1].Value -eq "" -and $colors[$k] -eq "R")) { $v = -$v }
        $vals[$k] = $v
    }
    if ($colors[0] -and $colors[1]) { $r.gate = $vals[0]; $r.wind = $vals[1] }
    else {
        # tylko jedna ramka: sprawdzamy jej podpis
        $k = 0; if ($colors[1]) { $k = 1 }
        $label = ""
        if ($Scr.winocr) { $bl = Grab $lay 1737 $slotY[$k] 95 32; try { $label = Ocr-Text $bl } finally { $bl.Dispose() } }
        if ($label -match '(?i)bel|gat') { $r.gate = $vals[$k] } else { $r.wind = $vals[$k] }
    }
    return $r
}

$LastJump = @{ sig = ""; t = [datetime]::MinValue }
function Send-Jump($cfg) {
    $b = $Jmp.base
    if (-not $b -or $b.dists.Count -eq 0) { return }
    # ten sam skok odczytany drugi raz (pasek mignal) - nie wysylamy go ponownie
    $sig = "$(($b.dists | ForEach-Object { $_.ToString($Inv) }) -join ',')|$($b.total)"
    if ($sig -eq $LastJump.sig -and ((Get-Date) - $LastJump.t).TotalSeconds -lt 300) { if ($Blk.mode -eq "skok") { Blk-Off "ten sam skok" $false }; Log "Ten sam skok odczytany drugi raz - pomijam" $false; return }
    $LastJump.sig = $sig; $LastJump.t = Get-Date
    if ($Jmp.base.hill) { $GRec.hill = $Jmp.base.hill }
    if (-not $Run.started) { Log "Ten skok bez wiadomosci 'na belce/start': odliczanie widziane: $([bool]$Run.seen), licznik: [$($Run.hist -join ' ')], nazwisko odczytane na belce: '$($Run.nameTxt)' (w ustawieniach: '$($cfg.skoczek)')" $false }
    $State.last = "skok|"
    $boxes = $Jmp.boxes
    $gatePts = $b.gatePtsLine; $windPts = $null
    $dist0 = $null; if ($b.dists.Count) { $dist0 = $b.dists[-1] }
    if ($boxes) {
        # ramka "Belka" = punkty naprawde przyznane; brak tej ramki przy innych ramkach = 0 pkt
        if ($null -ne $boxes.gate) { $gatePts = $boxes.gate } else { $gatePts = $null; if ($b.gatePtsLine) { $gatePts = 0 } }
        $windPts = $boxes.wind
    } elseif ($null -ne $b.min -and $null -ne $dist0 -and $dist0 -lt $b.min -and $b.gatePtsLine -gt 0) {
        $gatePts = 0     # obnizona belka, ale bez 95% HS: punktow za belke nie ma
    }
    # zmiana belki przez jury (automatycznie, np. "Belka 4 (+1)"): zmiana z linii belki plus to, co obnizyl trener
    $coachN = 0; if ($null -ne $Jmp.startGate -and $null -ne $b.gate -and $b.gate -lt $Jmp.startGate) { $coachN = $Jmp.startGate - $b.gate }
    $juryD = $null; if ($null -ne $b.gateChange) { $juryD = $b.gateChange + $coachN; if ($juryD -eq 0) { $juryD = $null } }
    # punkty za belke przy zmianie jury sa zawsze przyznane: gdy ramki "Belka" nie zlapalismy, bierzemy je z linii belki
    if ($null -ne $juryD -and $coachN -eq 0 -and ($null -eq $gatePts -or $gatePts -eq 0) -and $b.gatePtsLine) { $gatePts = $b.gatePtsLine }
    $ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
    $dist = $b.dists[-1]
    $msg = [ordered]@{
        v = $Version; t = "jump"; nick = $cfg.nick; hill = $b.hill; dist = $dist; dists = [double[]]$b.dists
        total = $b.total; place = $b.place; gate = $b.gate; gate_change = $b.gateChange; gate_pts = $gatePts
        wind_pts = $windPts; boxes = [bool]$boxes; ts = $ts
        gate_start = $Jmp.startGate; gate_jury = $Jmp.juryFrom; gate_start_change = $Jmp.startChange; wc = [int]$cfg.konkursy_ps; adm = $cfg.admin
        hs = $b.hs; min = $b.min; gate_jury_d = $juryD
    }
    if ($b.fall) { $msg.fall = $true }
    Gui-Stan $msg
    $msg.uid = Sha1 "jump|$($cfg.nick)|$($b.hill)|$(($b.dists | ForEach-Object { $_.ToString($Inv) }) -join ',')|$($b.total)|$([int]($ts / 30))"
    # powtorka sklejana przed wyslaniem skoku: obciazenie idzie w tej samej wiadomosci (admin widzi je na tablicy)
    $img = $Jmp.shot; $title = "dsj4img|" + $msg.uid + "|" + (Fold $cfg.nick)
    if ($cfg.zrzuty -and (Rep-On $cfg) -and [DsjReplay]::Count -ge 4) {
        try {
            $sw = [Diagnostics.Stopwatch]::StartNew()
            $rb = [DsjReplay]::Build($Jmp.shot, 72, 1900000)
            $sw.Stop()
            if ($rb -and $rb.Length -lt 1900000) {
                $img = $rb; $title += "|R" + [DsjReplay]::Spec
                $kb = [int]($rb.Length / 1024); $avg = [DsjReplay]::AvgMs; $cpu = [DsjReplay]::CpuPct
                $msg.rep_cpu = [Math]::Round($cpu, 1); $msg.rep_ms = [Math]::Round($avg, 1)
                $nfr = [int](([DsjReplay]::Spec -split '\.')[0]); $fps = 0; if ([DsjReplay]::Seconds -gt 0) { $fps = $nfr / [DsjReplay]::Seconds }
                $info = "Powtorka: $nfr klatek w $(([DsjReplay]::Seconds).ToString('0.0', $Inv)) s ($($fps.ToString('0.0', $Inv)) kl./s), klatka sr. $($avg.ToString('0.0', $Inv)) ms, procesor (caly program) $($cpu.ToString('0', $Inv))% jednego rdzenia, sklejanie $($sw.ElapsedMilliseconds) ms, plik $kb KB"
                # za duze obciazenie: powtorka wylaczona do ponownego uruchomienia programu (zrzut ekranu zostaje)
                if ($avg -gt 35 -or $cpu -gt 60) { $Rep.off = $true; $msg.rep_off = $true; Log "$info - za duze obciazenie, wylaczam powtorke do restartu programu" $false }
                else { Log $info $true; $Rep.logged = $Rep.logged + 1 }
            }
        } catch { Log "Powtorka nie wyszla ($($_.Exception.Message)), wysylam zwykly zrzut" $false }
    }
    $json = $msg | ConvertTo-Json -Compress -Depth 4
    $fmt = { param($v) if ($null -eq $v) { "-" } else { $v.ToString("+0.0;-0.0;0.0", $Inv) } }
    $coach = ""
    if ($coachN -gt 0) { $coach = " (trener: $($Jmp.startGate) -> $($b.gate))" }
    if ($null -ne $juryD) { $coach += " (jury: $(([int]$juryD).ToString('+0;-0')))" }
    $txt = "Skok: $($dist.ToString('0.0#', $Inv)) m, nota $($b.total), miejsce $($b.place), belka $($b.gate)$coach $(& $fmt $gatePts), wiatr $(& $fmt $windPts)"
    if ($b.fall) { $txt += " - UPADEK (nie liczy sie do rekordow)" }
    if ($Diagnostyka) {
        $dir = Join-Path $Here "diagnostyka"; [void](New-Item -ItemType Directory -Force -Path $dir)
        $info = "PASEK: $($b.bar)`r`nBELKA: $($b.gateLine)`r`nNAZWA: $($b.name)`r`nSKOCZNIA: $($b.hill)`r`nRAMKI: $(if ($boxes) { $boxes.txt })`r`n$json"
        [IO.File]::WriteAllText((Join-Path $dir ((Get-Date -Format "HHmmss") + "-skok.txt")), $info, (New-Object Text.UTF8Encoding($false)))
    }
    try {
        Post-Ntfy $cfg $cfg.pokoj "dsj4-live" $json
        if ($Blk.mode -eq "skok") { Blk-Off "zapisano" $false }
        # nakladka: "zapisano na tablicy" u gory ekranu gry (gracz nie musi patrzec w telefon)
        Gui-Stan ([ordered]@{ t = "zapis"; ok = $true; co = "skok"; dist = $dist; total = $b.total; place = $b.place; fall = [bool]$b.fall
            gate = $b.gate; gate_start = $Jmp.startGate; gate_jury = $Jmp.juryFrom; gate_jury_d = $juryD; gate_pts = $gatePts; wind_pts = $windPts; wind_ms = $Run.ws; wind_dir = $Run.wdir })
        if ($cfg.powiadomienia_info) { try { Post-Ntfy $cfg ($cfg.pokoj + "-info") "$($cfg.nick): $($b.hill)" $txt } catch {} }
        Log $txt $true
        if ($cfg.zrzuty -and $img) {
            try { Post-Image $cfg $img $title } catch { Log "Nie udalo sie wyslac zrzutu ekranu ($($_.Exception.Message))" $false }
        }
    } catch {
        if ($Blk.mode -eq "skok") { Blk-Off "blad wysylki" $false }
        Gui-Stan ([ordered]@{ t = "zapis"; ok = $false; co = "skok"; dist = $dist })
        Log "Odczytano skok, ale nie udalo sie wyslac ($($_.Exception.Message))" $false
    }
}

function Save-Diag($lay) {
    if (-not $Diagnostyka) { return }
    $dir = Join-Path $Here "diagnostyka"; [void](New-Item -ItemType Directory -Force -Path $dir)
    $full = Grab @{ sx = 1.0; sy = 1.0; dx = 0; dy = 0 } 0 0 ([DsjWin]::GetSystemMetrics(0)) ([DsjWin]::GetSystemMetrics(1))
    try { $full.Save((Join-Path $dir ((Get-Date -Format "HHmmss") + "-ekran.png")), [System.Drawing.Imaging.ImageFormat]::Png) } finally { $full.Dispose() }
}

# ------------------------------------------------------------ dane skoczni z ekranu "Nastepne zawody"
# Ekrany menu gry maja u gory pasek w kolorze ok. (60,100,155) -> (64,143,176). Tylko wtedy (i najwyzej co 6 s)
# program czyta naglowek; jesli to "Nastepne zawody", odczytuje HS, punkt K, wartosc metra i przeliczniki.
$Hub = @{ tick = 0; sent = @{} }
function Menu-Header($lay) {
    $want = @(@(1880, 104, 58, 98, 150), @(1880, 136, 66, 114, 160), @(12, 120, 64, 143, 176))
    foreach ($w in $want) {
        $c = [DsjWin]::Avg([int]($w[0] * $lay.sx), [int]($w[1] * $lay.sy))
        if ([Math]::Abs($c[0] - $w[2]) -gt 16 -or [Math]::Abs($c[1] - $w[3]) -gt 16 -or [Math]::Abs($c[2] - $w[4]) -gt 16) { return $false }
    }
    return $true
}
# Rekordy skoczni z gry: na ekranie wynikow u dolu "LR: <nazwisko> <odl> m" (rekord w grze gracza) i "WR: ..." (rekord swiata).
# Co ok. 10 s poza skokiem czytamy dolny pas ekranu; wysylamy tylko, gdy rekordy dla skoczni sie zmienily (1 wiadomosc).
$GRec = @{ tick = 0; sent = @{}; hill = "" }
function Game-Rec($cfg) {
    $GRec.tick = $GRec.tick + 1
    if ($GRec.tick % 25 -ne 0) { return }
    if (-not $Scr.winocr -or -not $GRec.hill -or -not $Scr.gamePid) { return }
    if ([DsjWin]::ForegroundPid() -ne $Scr.gamePid) { return }
    $lay = @(Get-Layouts)[0]
    if (-not (Results-Screen $lay)) { return }
    # prawy dolny rog ekranu wynikow: "PB: ..." (w trakcie serii), "LR: ...", "WR: ..." i odleglosci przy prawej krawedzi
    $bmp = Grab $lay 1235 975 685 78
    try { $t = Ocr-Text $bmp } finally { $bmp.Dispose() }
    if ($t -notmatch '\b[LW]R\s*[:;.]') { return }
    $names = @{}
    foreach ($m in [regex]::Matches($t, '(?m)\b([LW])R\s*[:;.]?\s*([^\n]+?)(?=\s+\d{2,3}[.,]\d{2}\s*m|\s*$)')) { $names[$m.Groups[1].Value] = $m.Groups[2].Value.Trim() }
    $ds = @([regex]::Matches($t, '(\d{2,3})[.,](\d{2})\s*m') | ForEach-Object { [double]::Parse($_.Groups[1].Value + "." + $_.Groups[2].Value, $Inv) })
    if (-not $names.ContainsKey("L") -or $ds.Count -lt 1) { return }
    # odleglosci od gory: [PB,] LR, WR; PB bez skoku ma "-" (wtedy sa tylko dwie)
    $off = 0; if ($t -match '\bPB\s*[:;.]' -and $ds.Count -ge 3) { $off = 1 }
    if ($ds.Count -le $off) { return }
    $lr = [ordered]@{ n = $names["L"]; d = $ds[$off] }
    $wr = $null; if ($names.ContainsKey("W") -and $ds.Count -ge $off + 2) { $wr = [ordered]@{ n = $names["W"]; d = $ds[$off + 1] } }
    $key = $GRec.hill + "|" + $lr.n + "|" + $lr.d + "|" + $(if ($wr) { $wr.n + "|" + $wr.d })
    if ($GRec.sent[$GRec.hill] -eq $key) { return }
    $GRec.sent[$GRec.hill] = $key
    if ((Count-Today) -ge ((Day-Limit $cfg) - 40)) { return }
    $msg = [ordered]@{ v = $Version; t = "grec"; nick = $cfg.nick; hill = $GRec.hill; lr = $lr; wr = $wr; ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds(); adm = $cfg.admin }
    $msg.uid = Sha1 ("grec|" + $cfg.nick + "|" + $key)
    try { Post-Ntfy $cfg $cfg.pokoj "dsj4-live" ($msg | ConvertTo-Json -Compress -Depth 4); Log "Rekordy z gry ($($GRec.hill)): LR $($lr.n) $($lr.d) m$(if ($wr) { ", WR $($wr.n) $($wr.d) m" })" $true } catch {}
}

function Hill-Info($cfg) {
    $Hub.tick = $Hub.tick + 1
    if ($Hub.tick % 15 -ne 0) { return }                 # co ok. 6 s, tylko poza skokiem
    $lay = @(Get-Layouts)[0]
    if (-not (Menu-Header $lay)) { return }
    if (-not $Scr.winocr) { if (-not (In-Comp)) { Send-State $cfg "menu" }; return }   # gracz jest w menu gry (np. przed konkursem)
    $bh = Grab $lay 20 100 1300 45
    try { $title = Ocr-Text $bh } finally { $bh.Dispose() }
    $ft = Fold $title
    # "Menu glowne": zaden konkurs nie jest odpalony, tablica nie zgaduje skoczni
    if ($ft -match 'menu\s*g\S*wne') { Send-State $cfg "menu" "" ([ordered]@{ scr = "glowne" }); return }
    # ekran wynikow miedzy skokami innych zawodnikow (kwalifikacje/seria trwa): gracz dalej jest w zawodach
    if ($ft -notmatch 'nastepne') { if (-not (In-Comp)) { Send-State $cfg "menu" }; return }
    Send-State $cfg "menu"
    $m = [regex]::Match($title, '(?i):\s*(.+?(?:HS|K)\s?\d+)')
    if (-not $m.Success) { return }
    $hill = $m.Groups[1].Value.Trim()
    Send-State $cfg "menu" $hill                       # tablica od razu wie, ze to nowy konkurs na tej skoczni
    if ($Hub.sent[$hill]) { return }
    $bv = Grab $lay 880 225 420 235
    try { $vals = Ocr-Text $bv } finally { $bv.Dispose() }
    $info = [ordered]@{ v = $Version; t = "hill"; nick = $cfg.nick; hill = $hill; hs = $null; k = $null; mv = $null; head = $null; tail = $null; gf = $null; ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds(); adm = $cfg.admin }
    $meters = @(); $perM = @(); $perMs = @()
    foreach ($ln in ($vals -split "`n")) {
        $f = Fold $ln
        $num = [regex]::Match($ln.Replace(",", "."), '(\d+(?:\.\d+)?)')
        if (-not $num.Success) { continue }
        $v = [double]::Parse($num.Groups[1].Value, $Inv)
        if ($f -match 'm\s*/\s*s') { $perMs += $v } elseif ($f -match 'punkt') { $perM += $v } elseif ($f -match '\bm\b') { $meters += $v }
    }
    if ($meters.Count -ge 2) { $info.hs = $meters[0]; $info.k = $meters[1] }
    if ($perM.Count -ge 1) { $info.mv = $perM[0] }
    if ($perM.Count -ge 2) { $info.gf = $perM[-1] }
    if ($perMs.Count -ge 2) { $info.head = $perMs[0]; $info.tail = $perMs[1] }
    if ($null -eq $info.k -or $null -eq $info.mv) { Log "Ekran Nastepne zawody: nie udalo sie odczytac danych skoczni $hill" $false; $Hub.sent[$hill] = $true; return }
    $info.uid = Sha1 ("hill|" + $cfg.nick + "|" + $hill + "|" + $info.ts)
    try {
        Gui-Stan $info
        Post-Ntfy $cfg $cfg.pokoj "dsj4-live" ($info | ConvertTo-Json -Compress)
        $Hub.sent[$hill] = $true
        Log "Dane skoczni $($hill): K $($info.k), 1 m = $($info.mv) pkt, wiatr $($info.head)/$($info.tail), belka $($info.gf)" $true
    } catch {}
}

# ------------------------------------------------------------ automatyczny eksport statystyk
# Ekran wynikow ma na dole trzy przyciski w ramkach o kolorze (6,120,158). Gdy je widac, gra jest na wierzchu
# i rozpoznawanie tekstu potwierdzi napis "Eksportuj", program klika ten przycisk (kursor wraca na miejsce).
$Exp = @{ tick = 0; handled = $false; left = ""; clicks = 0; said = @(); colors = ""; noOcr = $false; clickAt = [datetime]::MinValue; fileSeen = $false; title = "" }
function Results-Screen($lay) {
    $pts = @(@(300, 1004), @(512, 1022), @(660, 1004), @(660, 1040), @(808, 1022), @(990, 1004), @(1152, 1022))
    $ok = 0; $cols = @()
    foreach ($pt in $pts) {
        $px = [int]($pt[0] * $lay.sx); $py = [int]($pt[1] * $lay.sy)
        $c = [DsjWin]::Avg($px, $py); $cols += ($c -join ",")
        # ramka zwykla (6,120,158) albo podswietlona, gdy kursor jest na przycisku (42,254,252)
        if ([Math]::Abs($c[0] - 6) -lt 30 -and [Math]::Abs($c[1] - 120) -lt 30 -and [Math]::Abs($c[2] - 158) -lt 30) { $ok++ }
        elseif ([Math]::Abs($c[0] - 42) -lt 35 -and $c[1] -gt 215 -and $c[2] -gt 215) { $ok++ }
    }
    $Exp.colors = "$ok/7 [" + ($cols -join " ") + "]"
    if ($ok -lt 6) { return $false }
    # przerwy miedzy przyciskami nie maja koloru ramki (jednolity pasek u dolu ekranu nie zostanie wziety za przyciski)
    foreach ($pt in @(@(503, 1022), @(817, 1022))) {
        $c = [DsjWin]::Avg([int]($pt[0] * $lay.sx), [int]($pt[1] * $lay.sy))
        if ([Math]::Abs($c[0] - 6) -lt 30 -and [Math]::Abs($c[1] - 120) -lt 30 -and [Math]::Abs($c[2] - 158) -lt 30) { $Exp.colors += " przerwa"; return $false }
    }
    return $true
}
# wpis do dziennika najwyzej raz na jeden ekran wynikow (ten sam powod nie zasmieca dziennika)
function Exp-Log([string]$why, [bool]$ok = $false) {
    if ($Exp.said -contains $why) { return }
    $Exp.said += $why
    Log "Auto-eksport: $why" $ok
}
# Blokada "Kontynuuj": na koncowych wynikach (kwalifikacje, konkurs), gdy przycisk Eksportuj jest aktywny (bialy napis),
# od pojawienia sie ekranu do zapisania pliku statystyk (auto-eksport albo reczne klikniecie), najwyzej 45 s.
# Nigdy przed skokiem, na wynikach w trakcie serii ani po 1. serii (tam Eksportuj jest szary, a Kontynuuj trzeba kliknac,
# zeby gra wczytala wszystkich zawodnikow). W tym czasie okno programu (Deluxe Ski Jump 4 - Live.exe) polyka klikniecie
# w Kontynuuj (i Enter/spacje), a ramka przycisku Eksportuj miga; po eksporcie blyska na zielono.
# Blokada po skoku ("blokada_skok"): od wyladowania naszego skoczka do wyslania skoku na tablice (zwykle 2-4 s, najwyzej 12 s)
# gra nie dostaje klikniec ani Enter/spacji/Esc, zeby nie wyjsc z ekranu skoku przed odczytem ramek Belka/Wiatr.
# Program wysyla tylko "wlacz/wylacz" z prostokatem przycisku (piksele ekranu); okno samo pilnuje limitu czasu,
# wiec gra nie moze sie zablokowac: najwyzej 15 s, potem przerwa, a wyjscie z ekranu wynikow albo zatrzymanie programu zdejmuje blokade.
$Blk = @{ on = $false; skip = $false; at = [datetime]::MinValue; rect = $null; mode = "" }
function Blk-Enabled($cfg) { return ($env:DSJ4_GUI -eq "1" -and $cfg.auto_eksport -and $cfg.blokada_kontynuuj -ne $false) }
function Blk-On($cfg, $lay, [string]$why) {
    if ($Blk.on -or -not (Blk-Enabled $cfg)) { return }
    # lewy przycisk na dole ekranu wynikow (Kontynuuj); Kontynuuj-Rect moze go poprawic po odczycie napisow
    $r = $Blk.rect; if (-not $r) { $r = @(100, 994, 410, 58) }
    $Blk.on = $true; $Blk.at = Get-Date; $Blk.mode = "eksport"
    Gui-Stan ([ordered]@{ t = "blokada"; on = $true; mode = "eksport"; x = [int]($r[0] * $lay.sx); y = [int]($r[1] * $lay.sy); w = [int]($r[2] * $lay.sx); h = [int]($r[3] * $lay.sy); pid = $Scr.gamePid; why = $why
        ex = [int](514 * $lay.sx); ey = [int](996 * $lay.sy); ew = [int](298 * $lay.sx); eh = [int](54 * $lay.sy) })
}
# Blokada po konkursie ("blokada_rywal"): na koncowych wynikach zawodow, po zapisaniu pliku statystyk, Kontynuuj czeka,
# az kolega z sesji tez skonczy ten konkurs (jego wyniki koncowe na tablicy). Program tylko wlacza blokade;
# okno programu samo sprawdza tablice, zdejmuje blokade, gdy kolega skonczy, po 15 min albo po 5 kliknieciach w Kontynuuj.
function Blk-Rival($cfg, $lay) {
    if ($Blk.on -or $env:DSJ4_GUI -ne "1" -or $cfg.blokada_rywal -eq $false) { return }
    if ((Fold $Exp.title) -notmatch 'koncow|final') { return }     # tylko po calym konkursie (nie po kwalifikacjach)
    $r = $Blk.rect
    if (-not $r) { try { $r = Kontynuuj-Rect $lay } catch {}; if ($r) { $Blk.rect = $r } else { $r = @(100, 994, 410, 58) } }
    $Blk.on = $true; $Blk.at = Get-Date; $Blk.mode = "rywal"
    Gui-Stan ([ordered]@{ t = "blokada"; on = $true; mode = "rywal"; x = [int]($r[0] * $lay.sx); y = [int]($r[1] * $lay.sy); w = [int]($r[2] * $lay.sx); h = [int]($r[3] * $lay.sy); pid = $Scr.gamePid; why = "koniec konkursu" })
}
function Blk-Jump($cfg) {
    if ($Blk.on -or $env:DSJ4_GUI -ne "1" -or $cfg.blokada_skok -eq $false) { return }
    $Blk.on = $true; $Blk.at = Get-Date; $Blk.mode = "skok"
    Gui-Stan ([ordered]@{ t = "blokada"; on = $true; mode = "skok"; x = 0; y = 0; w = [DsjWin]::GetSystemMetrics(0); h = [DsjWin]::GetSystemMetrics(1); pid = $Scr.gamePid; why = "skok" })
}
# przycisk Eksportuj aktywny: bialy napis (szary = nieaktywny) albo podswietlony kursorem (ramka (42,254,252))
function Export-Active($lay) {
    $c = [DsjWin]::Avg([int](660 * $lay.sx), [int](1004 * $lay.sy))
    if ($c[0] -lt 90 -and $c[1] -gt 215 -and $c[2] -gt 215) { return $true }
    $bmp = Grab $lay 530 1004 260 36
    try { $n = [DsjOcr]::WhiteCount($bmp) } finally { $bmp.Dispose() }
    $on = $n -gt [int](60 * $lay.sx * $lay.sy)
    Exp-Log "przycisk Eksportuj: $n jasnych pikseli - $(if ($on) { 'aktywny' } else { 'nieaktywny (szary)' })" $true
    return $on
}
function Blk-Off([string]$why, [bool]$skip = $true) {
    if ($skip) { $Blk.skip = $true }
    if (-not $Blk.on) { return }
    $Blk.on = $false
    Gui-Stan ([ordered]@{ t = "blokada"; on = $false; why = $why })
}
# ktory przycisk to Kontynuuj (raz na ekran wynikow, przed kliknieciem Eksportuj): lewy albo prawy
function Kontynuuj-Rect($lay) {
    foreach ($r in @(@(100, 994, 410, 58), @(812, 994, 356, 58))) {
        $bmp = Grab $lay ($r[0] + 20) 1001 ($r[2] - 40) 42
        try { $t = Fold (Ocr-Text $bmp) } finally { $bmp.Dispose() }
        if ($t -match 'kontyn|dalej|continue') { return $r }
    }
    return $null
}
function Auto-Export($cfg) {
    $Exp.tick = $Exp.tick + 1
    if ($Exp.tick % 2 -ne 0) { return }
    if (-not $Scr.winocr) { if (-not $Exp.noOcr) { $Exp.noOcr = $true; Log "Auto-eksport nie dziala: brak rozpoznawania tekstu Windows" $false }; return }
    $fg = [DsjWin]::ForegroundPid()
    # gra na wierzchu: zapamietany proces gry albo (gdy program wystartowal przy menu) proces o nazwie gry
    if ($fg -ne $Scr.gamePid) {
        try { $pn = (Get-Process -Id $fg -ErrorAction Stop).ProcessName } catch { $pn = "" }
        if ($pn -match 'ski|dsj') { $Scr.gamePid = $fg } else { Exp-Reset; return }
    }
    $lay = @(Get-Layouts)[0]
    $byColor = Results-Screen $lay
    if (-not $byColor) { Blk-Off "koniec ekranu wynikow" $false; $Blk.skip = $false }
    # blokada nie dluzej niz 12 s (okno programu i tak zdejmuje ja po 15 s)
    if ($Blk.on -and $Blk.mode -eq "eksport" -and ((Get-Date) - $Blk.at).TotalSeconds -gt 45) { Blk-Off "limit czasu"; Exp-Log "blokada Kontynuuj zdjeta po 45 s bez eksportu" $false }
    # ekran wynikow po kolorach: sprawdzamy co ok. 0,8 s (gracz potrafi szybko kliknac Kontynuuj); inaczej co ok. 4 s po napisie
    if (-not $byColor -and $Exp.tick % 10 -ne 0) { return }
    # po kliknieciu: czy gra zapisala plik? jesli nie w ciagu ok. 4 s, klikamy jeszcze raz (najwyzej 3 razy)
    if ($Exp.handled -and $Exp.fileSeen) {
        # ten ekran juz wyeksportowany; co ok. 4 s sprawdzamy nizej tytul: inny tytul = nowy ekran wynikow
        # (wczesniej program po pierwszym eksporcie juz nigdy nie klikal, az do zmiany okna)
        # (zaraz po pojawieniu sie ekranu wynikow, gdy Kontynuuj jest zablokowane, sprawdzamy od razu)
        if ($Exp.tick % 10 -ne 0 -and -not ($Blk.on -and $Blk.mode -eq "eksport")) { return }
    } elseif ($Exp.handled) {
        $newf = @(Get-ChildItem -LiteralPath $folder -Filter *.txt -File -ErrorAction SilentlyContinue | Where-Object { $_.LastWriteTime -ge $Exp.clickAt.AddSeconds(-1) })
        if ($newf.Count -gt 0) { $Exp.fileSeen = $true; Blk-Off "wyeksportowano"; Log "Auto-eksport: gra zapisala plik $($newf[0].Name)" $true; Blk-Rival $cfg $lay; return }
        if (((Get-Date) - $Exp.clickAt).TotalSeconds -lt 4) { return }
        if ($Blk.on -and -not (Export-Active $lay)) { Blk-Off "Eksportuj nieaktywny" }   # szary przycisk: Kontynuuj od razu wolne
        if ($Exp.clicks -ge 3) { Exp-Log "3 klikniecia programu bez pliku - kliknij Eksportuj statystyki sam (Kontynuuj jest zablokowane najwyzej 45 s)" $false; Exp-Log "3 klikniecia bez pliku w folderze Stats - przycisk Eksportuj jest chyba nieaktywny (szary) na tym ekranie" $false; return }
        $Exp.handled = $false
        Log "Auto-eksport: po kliknieciu nie ma nowego pliku - klikam jeszcze raz" $false
    }
    # 1) tytul ekranu rozstrzyga: "<skocznia> - Wyniki kwalifikacji / Wyniki pierwszej serii zawodow / Wyniki koncowe zawodow" = koncowe
    #    (Eksportuj aktywny); "Klasyfikacja kwalifikacji" = seria trwa; "Puchar Swiata Klasyfikacja" = plik niepotrzebny
    $bt = Grab $lay 20 100 1300 45
    try { $title = ((Ocr-Text $bt) -replace '\s+', ' ').Trim() } finally { $bt.Dispose() }
    $ft = Fold $title
    if ($ft -match 'klasyfik|puchar|swiata' -and $ft -notmatch 'wynik') {
        if ($byColor) { Exp-Log "to nie koncowe wyniki ('$title') - czekam" $true }
        Blk-Off "nie koncowe wyniki"
        return
    }
    $final = $ft -match 'wynik'
    if (-not $final) {
        # tytul nieczytelny: sprawdzamy srodkowy przycisk i "Nastepny zawodnik"
        $bmp = Grab $lay 518 1001 284 42
        try { $mid = ((Ocr-Text $bmp) -replace '\s+', ' ').Trim() } finally { $bmp.Dispose() }
        if ((Fold $mid) -notmatch 'ekspor|ksport|statys|tystyk|eksp') {
            if ($byColor) { Exp-Log "ekran wynikow po kolorach, ale nie widze Eksportuj (tytul: '$title', przycisk: '$mid')"; Blk-Off "brak Eksportuj" }
            else { Exp-Reset }
            return
        }
        $bn = Grab $lay 60 958 1100 38
        try { $nxt = Ocr-Text $bn } finally { $bn.Dispose() }
        if ((Fold $nxt) -match 'nastepny') { Exp-Log "seria jeszcze trwa ('$nxt') - czekam na koncowe wyniki" $true; Blk-Off "seria trwa"; return }
    } elseif (-not $byColor) {
        $bmp = Grab $lay 518 1001 284 42
        try { $mid = ((Ocr-Text $bmp) -replace '\s+', ' ').Trim() } finally { $bmp.Dispose() }
        if ((Fold $mid) -notmatch 'ekspor|ksport|statys|tystyk|eksp') { return }
    }
    if ($title -eq $Exp.title -and $Exp.fileSeen) { if (-not ($Blk.on -and $Blk.mode -eq "rywal")) { Blk-Off "juz wyeksportowano" }; return }   # ten ekran juz wyeksportowany
    if ($Exp.title -and $title -ne $Exp.title) {
        # nowy ekran wynikow (np. po kwalifikacjach wyniki serii albo koncowe): od nowa
        $Exp.clicks = 0; $Exp.said = @(); $Exp.fileSeen = $false; $Exp.handled = $false
    }
    if ($Exp.clicks -ge 3) { return }
    if ($Exp.clicks -eq 0 -and (Blk-Enabled $cfg)) {
        $kr = $null; try { $kr = Kontynuuj-Rect $lay } catch {}
        if ($kr -and (-not $Blk.rect -or $kr[0] -ne $Blk.rect[0])) { $Blk.rect = $kr; if ($Blk.on) { $Blk.on = $false; Blk-On $cfg $lay "przycisk Kontynuuj odczytany" } }
    }
    # blokujemy tylko przy pierwszym kliknieciu i nie po 1. serii (tam Eksportuj jest nieaktywny)
    if ($Exp.clicks -eq 0 -and $ft -notmatch 'pierwsz|1\.?\s*seri' -and (Blk-Enabled $cfg) -and (Export-Active $lay)) { Blk-On $cfg $lay "eksport" }
    $cx = [int](660 * $lay.sx); $cy = [int](1022 * $lay.sy)
    [DsjWin]::ClickStay($cx, $cy)
    $Exp.handled = $true; $Exp.clicks = $Exp.clicks + 1; $Exp.clickAt = Get-Date; $Exp.fileSeen = $false; $Exp.title = $title
    Log "Ekran wynikow: kliknieto Eksportuj statystyki ('$title')" $true
}
function Exp-Reset { $Exp.handled = $false; $Exp.left = ""; $Exp.clicks = 0; $Exp.said = @(); $Exp.fileSeen = $false; $Exp.title = ""; Blk-Off "gra nie na wierzchu albo inny ekran" $false; $Blk.skip = $false }

# Start skoczka: licznik w prawym gornym rogu (10.0, 9.6 ...) zatrzymuje sie, gdy skoczek rusza z belki.
# Wtedy wysylamy belke (takze po zmianie trenera) i sile wiatru, zeby tablica policzyla odleglosc "do pokonania".
$Run = @{ prev = $null; same = 0; sent = $false; f = $null; a = 0; frozen = $null; seen = $false; mine = $false; hill = $null; lastGate = $null; ticks = 0; hist = @(); nameTxt = "" }
# stan gracza dla tablicy: menu -> belka (odliczanie) -> lot (wiadomosc run) -> skok (wiadomosc jump)
# wysylany tylko przy zmianie, zeby nie zuzywac dziennego limitu wiadomosci
$State = @{ last = "" }
$Rep = @{ off = $false; logged = 0; mode = "rep"; polled = [datetime]::MinValue }
# ustawienie admina z tablicy: "rep" = powtorka, "img" = tylko zdjecie po skoku (wiadomosci z tytulem dsj4-opt)
$OptPath = Join-Path $Here "opcje.json"
try { $o = Get-Content -LiteralPath $OptPath -Raw | ConvertFrom-Json; if ($o.mode) { $Rep.mode = [string]$o.mode } } catch {}
function Rep-On($cfg) { return ($cfg.powtorka -and -not $Rep.off -and $Rep.mode -ne "img") }
function Poll-Opts($cfg) {
    $Rep.polled = Get-Date
    try {
        $url = $cfg.serwer.TrimEnd("/") + "/" + $cfg.pokoj + "/json?poll=1&since=all&title=dsj4-opt"
        $r = Invoke-WebRequest -Uri $url -Headers (Auth-Headers $cfg) -UseBasicParsing -TimeoutSec 5
        $best = $null
        foreach ($line in ($r.Content -split "`n")) {
            if (-not $line.Trim()) { continue }
            try { $e = $line | ConvertFrom-Json; $m = $e.message | ConvertFrom-Json } catch { continue }
            if ($m.t -eq "opt" -and $m.nick -eq $cfg.nick -and $m.by -eq $cfg.admin -and (-not $best -or $m.ts -ge $best.ts)) { $best = $m }
        }
        if ($best -and $best.mode -and [string]$best.mode -ne $Rep.mode) {
            $Rep.mode = [string]$best.mode
            [IO.File]::WriteAllText($OptPath, (@{ mode = $Rep.mode } | ConvertTo-Json -Compress))
            if ($Rep.mode -eq "img") { Log "Admin ustawil: po skoku tylko zdjecie (bez powtorki)" $true } else { Log "Admin ustawil: po skoku powtorka" $true }
        }
    } catch {}
}
function Send-State($cfg, [string]$st, [string]$hill = "", $extra = $null) {
    Gui-Stan ([ordered]@{ t = "state"; st = $st; hill = $hill; x = $extra })
    $key = $st + "|" + $hill
    if ($extra) { $key += "|" + $extra.gate + "|" + $extra.wind_ms + "|" + $extra.scr }
    # zwykle "menu" po "menu glowne" wysylamy (gracz wszedl do zawodow), w innych przypadkach wystarczy pierwszy stan
    if ($State.last -eq $key -or ($hill -eq "" -and -not $extra -and $State.last -like ($st + "|*") -and $State.last -notlike "*|glowne")) { return }
    $State.last = $key
    if ((Count-Today) -ge ((Day-Limit $cfg) - 60)) { return }
    $msg = [ordered]@{ v = $Version; t = "state"; nick = $cfg.nick; st = $st; ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds(); adm = $cfg.admin }
    if ($hill) { $msg.hill = $hill }      # ekran "Nastepne zawody" albo belka: na jakiej skoczni jest konkurs
    if ($extra) { foreach ($k in $extra.Keys) { $msg[$k] = $extra[$k] } }
    $msg.uid = Sha1 ("state|" + $cfg.nick + "|" + $st + "|" + $msg.ts)
    try { Post-Ntfy $cfg $cfg.pokoj "dsj4-live" ($msg | ConvertTo-Json -Compress) } catch {}
}
# Gracz wszedl do zawodow (kwalifikacje albo seria, skacza inni): pasek skoku widac, a nasz skoczek jeszcze nie siedzi na belce.
# Wysylamy stan "zawody" ze skocznia raz po wejsciu (z menu) i co 5 min, dopoki stan sie nie zmieni (tablica trzyma stan 10 min),
# zeby tablica od razu pokazala "w zawodach (kwalifikacje), czeka na swoj skok" zamiast "nastepny konkurs".
$Zaw = @{ n = 0; at = [datetime]::MinValue }
function In-Comp { return ($State.last -like "zawody|*" -and ((Get-Date) - $Zaw.at).TotalMinutes -lt 15) }
function InComp-Watch($cfg, $lay) {
    $Zaw.n = $Zaw.n + 1
    if ($Zaw.n -lt 3 -or ($Zaw.n - 3) % 5 -ne 0) { return }      # pasek widac od ok. 1 s; potem sprawdzamy co ok. 2 s
    $isZ = $State.last -like "zawody|*"
    if (-not ($isZ -or $State.last -eq "" -or $State.last -like "menu|*")) { return }   # po starcie/skoku: inne stany
    if ($isZ -and ((Get-Date) - $Zaw.at).TotalMinutes -lt 5) { return }
    $h = $Run.hill
    if ($null -eq $h -or -not ($h.hs -or $h.hill)) { $h = Read-HillNow $lay }
    if (-not $h.hs -and -not $h.hill) { return }                  # bez skoczni u gory ekranu to nie ekran skoku
    $Run.hill = $h
    if ($isZ) { $State.last = "" }                                # ponowienie co 5 min
    $Zaw.at = Get-Date
    Send-State $cfg "zawody" $h.hill ([ordered]@{ hs = $h.hs; scr = "zawody" })
    if (-not $isZ) { Log "W zawodach: $($h.hill) - tablica pokazuje, ze czekasz na swoj skok" $true }
}
# skocznia z gornej linii ekranu skoku: HS wzorcami cyfr, nazwa przez Windows OCR
function Read-HillNow($lay) {
    $hs = $null; $mhs = [regex]::Match((ReadNum $lay 20 14 700 36), 'HS\s?(\d{2,3})'); if ($mhs.Success) { $hs = [int]$mhs.Groups[1].Value }
    $name = ""
    if ($Scr.winocr) {
        $bh = Grab $lay 20 14 700 36
        try { $t = Ocr-Text $bh } finally { $bh.Dispose() }
        $mh = [regex]::Match($t, '^(.*?)\s*(?:HS|K)\s?\d*', 'Multiline')
        if ($mh.Success) { $name = $mh.Groups[1].Value.Trim() }
    }
    if ($hs) { $name = ($name + " HS" + $hs).Trim() } elseif ($name -notmatch 'HS\s?\d') { $name = "" }
    return @{ hill = $name; hs = $hs }
}
# stan "na belce" z belka (takze po zmianie trenera) i sila wiatru, wysylany od razu, przed startem
function Send-OnBar($cfg, $lay) {
    $g = Read-GateLine $lay
    $w = ReadNum $lay 1745 160 140 32
    $wm = [regex]::Match($w, '(\d{1,2}\.\d)'); $ws = $null; if ($wm.Success) { $ws = [double]::Parse($wm.Groups[1].Value, $Inv) }
    if ($null -eq $Run.hill) { $Run.hill = Read-HillNow $lay }
    $Run.lastGate = $g.gate
    Send-State $cfg "belka" $Run.hill.hill ([ordered]@{ hs = $Run.hill.hs; gate = $g.gate; gate_start = $Jmp.startGate; gate_jury = $Jmp.juryFrom; gate_change = $g.change; wind_ms = $ws })
}
function Arrow-Feature($lay) {
    $ab = Grab $lay 1745 62 140 95
    try { return [DsjWind]::Feature($ab) } finally { $ab.Dispose() }
}
function Arrow-Asym($lay) {
    $ab = Grab $lay 1745 62 140 95
    try { return [DsjWind]::Asym($ab) } finally { $ab.Dispose() }
}
function Run-Watch($cfg, $lay) {
    if ($Jmp.state -ne "idle") { return }
    $t = ReadNum $lay 1780 18 105 24
    $m = [regex]::Match($t, '(\d{1,2}\.\d)\s*$')
    # ostatnie odczyty licznika do dziennika, gdy skok przejdzie bez startu
    $Run.hist += @($(if ($m.Success) { $m.Groups[1].Value } else { "-" })); if ($Run.hist.Count -gt 8) { $Run.hist = @($Run.hist[-8..-1]) }
    if (-not $m.Success) { $Run.prev = $null; $Run.same = 0; return }
    $v = [double]::Parse($m.Groups[1].Value, $Inv)
    if ($Run.sent) {
        # odliczanie znow leci (inna wartosc niz zamrozona) = na belke siada kolejny skoczek:
        # czekamy na jego start i czytamy od nowa belke startowa (wczesniej zostawala z pierwszego skoku)
        # (dwa kolejne odczyty inne niz zamrozony i malejace, zeby jeden zly odczyt nie wywolal drugiego startu)
        if ($null -ne $Run.frozen -and $null -ne $Run.prev -and $v -ne $Run.frozen -and $Run.prev -ne $Run.frozen -and $v -lt $Run.prev) {
            $Run.sent = $false; $Run.same = 0; $Run.prev = $v; $Run.f = $null; $Run.a = 0; $Run.frozen = $null; $Run.seen = $false; $Run.mine = $false; $Run.started = $false
            $sg = Read-GateLine $lay; $Jmp.startGate = $sg.gate; $Jmp.startChange = $sg.change; $Jmp.juryFrom = $null
            return
        }
        $Run.prev = $v
        return
    }
    if ($null -ne $Run.prev -and $v -eq $Run.prev -and $v -le 10.0 -and $v -gt 0) { $Run.same = $Run.same + 1 } else { $Run.same = 0 }
    # odliczanie leci (wartosc maleje): skoczek siedzi na belce; raz na odliczanie sprawdzamy, czy to my
    if (-not $Run.seen -and $null -ne $Run.prev -and $v -lt $Run.prev) {
        $Run.seen = $true
        Blk-Off "odliczanie na belce" $false; $Blk.skip = $false
        if ($Exp.fileSeen) { Exp-Reset }
        $mine = $true
        if ($Scr.winocr) { $bn0 = Grab $lay 125 1013 560 44; try { $Run.nameTxt = Ocr-Text $bn0; $mine = Is-MyName $Run.nameTxt $cfg.skoczek } finally { $bn0.Dispose() } }
        $Run.mine = $mine; $Run.ticks = 0
        if ($mine) {
            # belka startowa = pierwszy odczyt, gdy NASZ skoczek siedzi juz na belce (odliczanie ruszylo).
            # Inna niz wczesniej widziana (poprzedni skoczek) = zmiana jury, nie trenera.
            $old = $Jmp.startGate; $sg = Read-GateLine $lay
            if ($null -ne $sg.gate) {
                if ($null -ne $old -and $old -ne $sg.gate) { $Jmp.juryFrom = $old }
                $Jmp.startGate = $sg.gate; $Jmp.startChange = $sg.change
            }
            Send-OnBar $cfg $lay
        }
    } elseif ($Run.mine) {
        # trener zmienia belke w trakcie odliczania: sprawdzamy co ok. 2 odczyty i od razu wysylamy nowa belke
        $Run.ticks = $Run.ticks + 1
        if ($Run.ticks % 2 -eq 0) { $g2 = Read-GateLine $lay; if ($null -ne $g2.gate -and $g2.gate -ne $Run.lastGate) { Send-OnBar $cfg $lay } }
    }
    $Run.prev = $v
    # zamrozony licznik = start. Start od razu po siadnieciu na belce zamraza go na 10.0 (wtedy odliczania
    # w ogole nie widac): dla 10.0 czekamy dluzej (ok. 2 s), bo przez chwile przed odliczaniem tez stoi 10.0
    $need = 2; if ($v -ge 10.0) { $need = 4 }
    if ($Run.same -lt $need) { return }
    $Run.sent = $true; $Run.frozen = $v
    if ($Scr.winocr) {                                   # tylko wlasne skoki (nie zawodnikow komputera)
        $bn = Grab $lay 125 1013 560 44
        try { $nm = Ocr-Text $bn } finally { $bn.Dispose() }
        $Run.nameTxt = $nm
        if (-not (Is-MyName $nm $cfg.skoczek)) { return }
    }
    $Run.started = $true
    # powtorka skoku: male klatki ekranu w tle az do ladowania (wylaczenie: "powtorka": false)
    # plynna powtorka calego skoku: od startu z belki do ladowania (najwyzej 25 s), domyslnie 12 klatek na sekunde (ustawienie "powtorka_kl_s", 4-20)
    if ($cfg.zrzuty -and (Rep-On $cfg)) {
        $kls = 12; try { if ($cfg.powtorka_kl_s) { $kls = [int]$cfg.powtorka_kl_s } } catch {}
        $kls = [Math]::Max(4, [Math]::Min(20, $kls)); $iv = [int](1000 / $kls)
        try { [DsjReplay]::Start($iv, [int](25000 / $iv) + 2) } catch { $Rep.off = $true }
    }
    if ((Count-Today) -ge ((Day-Limit $cfg) - 50)) { Log "Start skoczka nie wyslany: blisko dziennego limitu wiadomosci" $false; return }
    $dir = $null; $pred = 0
    try { $Run.f = Arrow-Feature $lay; $pred = [DsjWind]::Predict($Run.f) } catch {}
    try { $Run.a = Arrow-Asym $lay } catch { $Run.a = 0 }
    if ($pred -ge 0.6) { $dir = "tail" } elseif ($pred -le -0.6) { $dir = "head" }
    else { $pa = 0; try { $pa = [DsjWind]::PredictAsym($Run.a) } catch {}; if ($pa -gt 0) { $dir = "tail" } elseif ($pa -lt 0) { $dir = "head" } }
    $g = Read-GateLine $lay
    $w = ReadNum $lay 1745 160 140 32
    $wm = [regex]::Match($w, '(\d{1,2}\.\d)')
    $ws = $null; if ($wm.Success) { $ws = [double]::Parse($wm.Groups[1].Value, $Inv) }
    $Run.ws = $ws; $Run.wdir = $dir                        # do napisu "zapisano na tablicy" po skoku
    $bar = Parse-Bar (ReadNum $lay 960 1013 932 44)
    # skocznia przy starcie: tablica przypisze start do wlasciwego konkursu
    if ($null -eq $Run.hill) { $Run.hill = Read-HillNow $lay }
    $rhill = $Run.hill.hill; $rhs = $Run.hill.hs
    $msg = [ordered]@{ v = $Version; t = "run"; nick = $cfg.nick; hill = $rhill; hs = $rhs; gate = $g.gate; gate_change = $g.change; gate_pts = $g.pts
        gate_start = $Jmp.startGate; gate_jury = $Jmp.juryFrom; min = $g.min; wind_ms = $ws; wind_dir = $dir; wind_n = [DsjWind]::Count; series = ($bar.dists.Count + 1); ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds(); adm = $cfg.admin }
    $msg.uid = Sha1 ("run|" + $cfg.nick + "|" + $msg.ts)
    Gui-Stan $msg
    $dtxt = "kierunek: ucze sie"; if ($dir -eq "tail") { $dtxt = "w plecy" } elseif ($dir -eq "head") { $dtxt = "pod narty" }
    $State.last = "lot|"
    try { Post-Ntfy $cfg $cfg.pokoj "dsj4-live" ($msg | ConvertTo-Json -Compress); Log "Start skoczka: belka $($g.gate), wiatr $ws m/s ($dtxt; strzalka $(([double]$Run.a).ToString('0.000', $Inv)), probek $([DsjWind]::AsymCount))" $true } catch {}
}

# Nakladka na ekran gry (w oknie programu) pokazuje tabelke z rywalem na ekranie wynikow gry: co ok. 2 s
# sprawdzamy kilka pikseli ramek przyciskow (to samo co przy eksporcie) i wysylamy do okna tylko zmiane
$ResW = @{ tick = 0; on = $false }
function Results-Watch {
    if ($env:DSJ4_GUI -ne "1") { return }
    $ResW.tick = $ResW.tick + 1
    if ($ResW.tick % 5 -ne 0) { return }
    $on = [bool](Results-Screen (@(Get-Layouts)[0]))
    if ($on -ne $ResW.on) { $ResW.on = $on; Gui-Stan ([ordered]@{ t = "state"; st = "wyniki"; on = $on }) }
}

# Wyladowanie = na pasku pojawia sie nowa odleglosc (w 1. serii pierwsza, w 2. serii druga).
# Liczbe odleglosci zapamietujemy w chwili, gdy pasek sie pojawia (na rozbiegu), i czekamy na jej wzrost.
# Utrata ekranu: Windows na chwile nie daje kopiowac ekranu (blokada, okno UAC, Ctrl+Alt+Del, wygaszacz,
# zmiana trybu ekranu gry). Czytnik zwraca wtedy czarny obraz i ustawia [DsjOcr]::Lost. Program nie zmienia
# stanu skoku na podstawie czarnego obrazu, sprawdza co ok. 2 s, czy ekran wrocil, i wtedy czyta dalej.
$ScrLost = @{ on = $false; since = $null; probe = 0; warned = $false }
function Screen-Health {
    if ([DsjOcr]::Lost) {
        if (-not $ScrLost.on) {
            $ScrLost.on = $true; $ScrLost.since = Get-Date; $ScrLost.warned = $false
            Log "Odczyt ekranu: Windows chwilowo nie daje dostepu do ekranu ($([DsjOcr]::LastError)). Zwykle to blokada ekranu, okno UAC albo zmiana trybu gry. Czekam i wznowie sam (uchwyty GDI: $([DsjOcr]::GdiHandles()))." $false
        } elseif (-not $ScrLost.warned -and ((Get-Date) - $ScrLost.since).TotalMinutes -ge 3) {
            $ScrLost.warned = $true
            Log "Odczyt ekranu wciaz niedostepny od 3 minut (uchwyty GDI: $([DsjOcr]::GdiHandles())). Jesli gra jest na ekranie, kliknij w oknie programu 'Uruchom ponownie'." $false
        }
    } elseif ($ScrLost.on) {
        $ScrLost.on = $false
        Log "Odczyt ekranu znow dziala (przerwa $([int]((Get-Date) - $ScrLost.since).TotalSeconds) s)." $true
    }
}
function Screen-Tick($cfg) {
    $now = Get-Date
    if ([DsjOcr]::Lost) {
        # sprawdzamy malym zrzutem co ok. 2 s, czy ekran wrocil
        $ScrLost.probe = $ScrLost.probe + 1
        if ($ScrLost.probe % 5 -ne 0) { return }
        $pb = [DsjOcr]::Grab(0, 0, 4, 4); $pb.Dispose()
        if ([DsjOcr]::Lost) { return }
    }
    if ($Jmp.state -eq "idle") {
        $found = $null
        foreach ($lay in (Get-Layouts)) { if (Bar-Present $lay) { $found = $lay; break } }
        if ([DsjOcr]::Lost) { return }                 # czarny obraz: nie resetujemy stanu belki
        if (-not $found) {
            if ([DsjReplay]::Running) { [DsjReplay]::Clear() }
            $Jmp.baseCount = $null; $Jmp.startGate = $null; $Jmp.startChange = $null; $Jmp.juryFrom = $null
            $Run.prev = $null; $Run.same = 0; $Run.sent = $false; $Run.f = $null; $Run.a = 0; $Run.frozen = $null; $Run.seen = $false; $Run.mine = $false; $Run.started = $false; $Run.hill = $null; $Run.nameTxt = ""; $Run.ws = $null; $Run.wdir = $null
            $Zaw.n = 0
            if ($cfg.auto_eksport) { try { Auto-Export $cfg } catch { Log-Err "eksport" $_ } }
            try { Hill-Info $cfg } catch { Log-Err "menu" $_ }
            try { Game-Rec $cfg } catch { Log-Err "rekordy" $_ }
            try { Results-Watch } catch {}
            return
        }
        $Scr.gamePid = [DsjWin]::ForegroundPid()      # pasek skoku widac tylko w grze: zapamietujemy jej proces
        if ($ResW.on) { $ResW.on = $false; Gui-Stan ([ordered]@{ t = "state"; st = "wyniki"; on = $false }) }
        # ekran wynikow, ktorego kolory nie pasuja (np. inna wersja gry), z kursorem na "Kontynuuj" wyglada jak pasek skoku:
        # dopoki nie ruszylo odliczanie, auto-eksport sprawdza tez napis na przyciskach
        if ($cfg.auto_eksport -and -not $Run.seen -and -not $Run.sent) { try { Auto-Export $cfg } catch { Log-Err "eksport" $_ } }
        $n = Bar-Count $found
        if ($null -ne $Jmp.baseCount -and $null -eq $Jmp.startGate -and $Jmp.state -eq "idle") {
            $sg2 = Read-GateLine $found; $Jmp.startGate = $sg2.gate; $Jmp.startChange = $sg2.change
        }
        Run-Watch $cfg $found
        if (-not $Run.mine -and -not $Run.sent) { try { InComp-Watch $cfg $found } catch { Log-Err "zawody" $_ } }
        if ($null -eq $Jmp.baseCount) {
            # pasek wlasnie sie pojawil (rozbieg): zapamietujemy belke startowa, zanim trener ja zmieni
            $Jmp.baseCount = $n
            $sg = Read-GateLine $found
            $Jmp.startGate = $sg.gate; $Jmp.startChange = $sg.change
            return
        }
        if ($n -lt $Jmp.baseCount) { $Jmp.baseCount = $n; return }
        if ($n -gt $Jmp.baseCount) {
            $Jmp.baseCount = $n
            $Jmp.state = "landed"; $Jmp.t0 = $now; $Jmp.lay = $found; $Jmp.base = $null
            $Jmp.boxes = $null; $Jmp.boxTicks = 0; $Jmp.skip = $false; $Jmp.shot = $null
        }
        return
    }
    # stan "landed": zbieramy dane, dopoki ekran po skoku jest widoczny
    $lay = $Jmp.lay
    $ms = ($now - $Jmp.t0).TotalMilliseconds
    if ($ms -ge 1200 -and [DsjReplay]::Running) { [DsjReplay]::Stop() }
    $barOn = Bar-Present $lay
    if ([DsjOcr]::Lost) { return }                     # ekran niedostepny: czekamy, skok nie przepada
    if ($Blk.on -and $Blk.mode -eq "skok" -and ((Get-Date) - $Blk.at).TotalSeconds -gt 12) { Blk-Off "limit po skoku" $false }
    if (-not $barOn) {
        if ($Jmp.base -and -not $Jmp.skip) { Send-Jump $cfg }
        if ($Blk.mode -eq "skok") { Blk-Off "koniec ekranu skoku" $false }
        $Jmp.state = "idle"; $Jmp.baseCount = $null; return
    }
    if (-not $Jmp.base -and $ms -ge 300) {
        $Jmp.base = Read-Base $lay
        if ([DsjOcr]::Lost) { $Jmp.base = $null; return }   # odczyt z czarnego obrazu - powtorzymy
        if ($cfg.zrzuty) { try { $Jmp.shot = [DsjWin]::ShotJpeg(70) } catch { $Jmp.shot = $null } }
        if (-not (Is-MyName $Jmp.base.name $cfg.skoczek)) {
            Log "Skok innego zawodnika ($($Jmp.base.name.Trim())) - pomijam" $false
            [DsjReplay]::Clear()
            $Jmp.state = "idle"; return
        }
        Blk-Jump $cfg            # nasz skok: do wyslania na tablice gra nie dostaje klikniec (wyjscie z ekranu skoku)
    }
    $cols = Box-Colors $lay
    if ($cols[0] -or $cols[1]) { $Jmp.boxTicks = $Jmp.boxTicks + 1 } else { $Jmp.boxTicks = 0 }
    # linia belki pokazuje zmiane/punkty, a widac tylko jedna ramke: ramka "Belka" moze pojawic sie chwile pozniej, czekamy do 3 s
    $oneBox = [bool]($cols[0]) -ne [bool]($cols[1])
    $waitGate = $Jmp.base -and $oneBox -and -not $cols[0] -and ($Jmp.base.gateChange -or $Jmp.base.gatePtsLine) -and $ms -lt 3000
    if ($Jmp.base -and -not $waitGate -and ($Jmp.boxTicks -ge 2 -or $ms -gt 3500)) {
            if ($Jmp.boxTicks -ge 2) {
                $Jmp.boxes = Read-Boxes $lay $cols
                $wv = $Jmp.boxes.wind
                if ($null -ne $wv -and $wv -ne 0) {            # nauka: jak wygladala strzalka przy tym wietrze
                    $sgn = 1; if ($wv -lt 0) { $sgn = -1 }
                    try { [DsjWind]::Add((Arrow-Feature $lay), $sgn); if ($Run.f) { [DsjWind]::Add($Run.f, $sgn) } } catch {}
                    try { if ($Run.a) { [DsjWind]::AddAsym($Run.a, $sgn) } else { [DsjWind]::AddAsym((Arrow-Asym $lay), $sgn) } } catch {}
                }
            }
        $again = Parse-Bar (ReadNum $lay 960 1013 932 44)          # nota mogla pojawic sie pozniej
        if ($again.dists.Count -ge $Jmp.base.dists.Count -and $again.dists.Count -gt 0) { $Jmp.base.dists = $again.dists }
        if ($null -ne $again.total) { $Jmp.base.total = $again.total }
        if ($again.fall) { $Jmp.base.fall = $true }
        $plc = ReadNum $lay 1594 1017 83 36
        if ($plc -match '^\s*(\d{1,3})\s*$') { $Jmp.base.place = [int]$Matches[1] }
        if ($cfg.zrzuty) { try { $Jmp.shot = [DsjWin]::ShotJpeg(70) } catch {} }
        Save-Diag $lay
        Send-Jump $cfg
        $Jmp.state = "idle"     # baseCount zostaje, wiec ten sam pasek nie wywola drugiego odczytu
    }
}

# ------------------------------------------------------------ tryb testu pliku
if ($Plik) {
    $p = Parse-Results $Plik
    if (-not $p) { Write-Host "Nie znalazlem w tym pliku wierszy z wynikami."; exit }
    Write-Host "Skocznia: $($p.hill)   Rodzaj: $($KindLabel[$p.kind])   Zawodnikow: $($p.rows.Count)"
    foreach ($r in ($p.rows | Select-Object -First 60)) {
        $j = ($r.jumps | ForEach-Object { $_.ToString("0.0#", $Inv) }) -join " / "
        Write-Host ("  {0,3}. {1,-26} {2}  {3,-14} {4}" -f $r.place, $r.name, $r.country, $j, $r.total)
    }
    $cfg = Get-Content -LiteralPath $CfgPath -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($cfg.skoczek) {
        $m = Build-Message $cfg $p $Plik
        if ($m) { Write-Host "`nTwoj wiersz: $($m | ConvertTo-Json -Compress)" -ForegroundColor Green }
        else { Write-Host "`nNie znalazlem skoczka '$($cfg.skoczek)'." -ForegroundColor Yellow }
    }
    exit
}

# ------------------------------------------------------------ praca w tle
$cfg = Load-Config
$script:cfgToken = [bool]$cfg.token
$folder = $cfg.folder_stats
$board = $cfg.tablica
if ($board -eq "lokalna") { $board = "" }
$online = [bool]$board
if ($board) {
    $board = $board.TrimEnd("/") + "/?pokoj=" + $cfg.pokoj + "&k=" + $cfg.klucz
    if ($cfg.token) { $board += "&token=" + [Uri]::EscapeDataString([string]$cfg.token) }
}
else {
    # lokalna kopia tablicy z wpisanym pokojem (dziala w przegladarce na tym komputerze)
    $src = Join-Path $Here "tablica\index.html"
    if (Test-Path -LiteralPath $src) {
        $html = [IO.File]::ReadAllText($src, [Text.Encoding]::UTF8)
        $html = $html.Replace('/*POKOJ*/""', '"' + $cfg.pokoj + '"').Replace('/*JA*/""', ($cfg.nick | ConvertTo-Json)).Replace('/*TOKEN*/""', ([string]$cfg.token | ConvertTo-Json)).Replace('/*ADMIN*/""', ([string]$cfg.admin | ConvertTo-Json)).Replace('/*KLUCZ*/""', ([string]$cfg.klucz | ConvertTo-Json))
        $board = Join-Path $Here "moja_tablica.html"
        [IO.File]::WriteAllText($board, $html, (New-Object Text.UTF8Encoding($false)))
    }
}

if ($env:DSJ4_GUI -ne "1") { Clear-Host }
Write-Host "==============================================================" -ForegroundColor Cyan
Write-Host " DSJ4 Live $ProgVer dziala.   Gracz: $($cfg.nick)   Pokoj: $($cfg.pokoj)"
Write-Host " Pilnuje folderu: $folder"
if ($online) {
    Write-Host " Twoj link do tablicy (tylko dla Ciebie, nie wysylaj go nikomu):" -ForegroundColor White
    Write-Host " $board" -ForegroundColor Yellow
}
Write-Host " Po wyladowaniu poczekaj ok. 2 s (az pojawia sie ramki Belka/Wiatr) - skok sam poleci na tablice."
if ($cfg.auto_eksport) { Write-Host " Eksport statystyk na ekranie wynikow program klika sam (auto_eksport w ustawieniach)." }
else { Write-Host " Po kazdej serii kliknij w grze Eksportuj statystyki - to uzupelni klasyfikacje." }
Write-Host " Nie zamykaj tego okna w trakcie gry (mozesz je zminimalizowac)."
Write-Host "==============================================================" -ForegroundColor Cyan
# "hello": tablica rozpoznaje gracza po skrocie klucza z linku; admin dostaje ah = true
$hello = [ordered]@{ v = $Version; t = "hello"; nick = $cfg.nick; kh = (Key-Hash $cfg.klucz); ah = [bool]($cfg.nick -eq $cfg.admin); pv = $ProgVer; q = [bool]$cfg.kwalifikacje; adm = $cfg.admin; ts = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds() }
$hello.uid = Sha1 ("hello|" + $cfg.nick + "|" + $hello.kh + "|" + $ProgVer + "|" + $hello.q)
Gui-Stan ([ordered]@{ t = "hello"; nick = $cfg.nick; pokoj = $cfg.pokoj; pv = $ProgVer; board = $board })
if ($board) { try { Start-Process $board } catch {} }
try { Post-Ntfy $cfg $cfg.pokoj "dsj4-live" ($hello | ConvertTo-Json -Compress) } catch {}

if ($cfg.PSObject.Properties.Name -notcontains "odczyt_ekranu" -or $cfg.odczyt_ekranu -ne $false) { Init-ScreenReader }
if ($Scr.ok) {
    $extra = ""; if (-not $Scr.winocr) { $extra = " (bez rozpoznawania nazwiska i nazwy skoczni)" }
    $bits = "32-bit"; if ([Environment]::Is64BitProcess) { $bits = "64-bit" }
    Log "Odczyt ekranu po skoku: wlaczony$extra (PowerShell $($PSVersionTable.PSVersion) $bits, folder $Here)." $true
} else { Log "Odczyt ekranu po skoku: niedostepny - dziala tylko odczyt plikow." $false }

$seen = @{}
if (Test-Path -LiteralPath $folder) {
    foreach ($f in Get-ChildItem -LiteralPath $folder -Filter *.txt -File) { $seen[$f.FullName] = Sig $f }
}
$pending = @{}
$warned = $false
$tick = 0
while ($true) {
    Start-Sleep -Milliseconds 400
    $tick++
    if ($Scr.ok) { try { Screen-Tick $cfg } catch { Log-Err "odczyt ekranu" $_ }; try { Screen-Health } catch {} }
    if ($Jmp.state -eq "idle" -and -not $Run.sent -and ((Get-Date) - $Rep.polled).TotalSeconds -ge 60) { Poll-Opts $cfg }
    if ($tick % 3 -ne 0) { continue }          # folder sprawdzamy co ok. 1,2 s
    if (-not (Test-Path -LiteralPath $folder)) {
        if (-not $warned) { Log "Nie ma folderu $folder - czekam, az gra go utworzy" $false; $warned = $true }
        continue
    }
    $warned = $false
    foreach ($f in Get-ChildItem -LiteralPath $folder -Filter *.txt -File) {
        $s = Sig $f
        if ($seen[$f.FullName] -ne $s) { $seen[$f.FullName] = $s; $pending[$f.FullName] = Get-Date }
    }
    foreach ($k in @($pending.Keys)) {
        if (((Get-Date) - $pending[$k]).TotalMilliseconds -lt 800) { continue }
        $pending.Remove($k)
        Handle-File $cfg $k
    }
}
