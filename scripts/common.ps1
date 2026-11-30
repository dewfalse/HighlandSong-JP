# 開発用スクリプト（deploy.ps1 / make_release.ps1）と、配布物の install.ps1 / uninstall.ps1 の共通処理。
# ドットソース（. "$PSScriptRoot\common.ps1"）で読み込む。Windows PowerShell 5.1 でも動くように書くこと。
# このファイルは UTF-8（BOM 付き）で保存する（BOM が無いと Windows PowerShell 5.1 が日本語を読み違える）。

$ModRoot = Split-Path -Parent $PSScriptRoot
$GameExe = 'A Highland Song.exe'
$GameProcess = 'A Highland Song'
$GameFolderName = 'A Highland Song'
$ManifestName = 'HighlandSong-JP.installed.json'
$BackupFolderName = 'HighlandSong-JP_backup'

function Test-GameDir([string]$Dir) {
    if (-not $Dir) { return $false }
    return (Test-Path -LiteralPath (Join-Path $Dir $GameExe)) -and
           (Test-Path -LiteralPath (Join-Path $Dir 'A Highland Song_Data\Managed\Assembly-CSharp.dll'))
}

# Steam のライブラリフォルダの一覧（Steam 本体の場所と、libraryfolders.vdf に書かれた追加のライブラリ）
function Get-SteamLibraries {
    $roots = @()
    $keys = @(@('HKCU:\Software\Valve\Steam', 'SteamPath'),
              @('HKLM:\SOFTWARE\WOW6432Node\Valve\Steam', 'InstallPath'),
              @('HKLM:\SOFTWARE\Valve\Steam', 'InstallPath'))
    foreach ($k in $keys) {
        try {
            $v = (Get-ItemProperty -Path $k[0] -Name $k[1] -ErrorAction Stop).($k[1])
            if ($v) { $roots += ($v -replace '/', '\') }
        } catch {}
    }
    $libs = @()
    foreach ($r in ($roots | Select-Object -Unique)) {
        $libs += $r
        $vdf = Join-Path $r 'steamapps\libraryfolders.vdf'
        if (Test-Path -LiteralPath $vdf) {
            foreach ($m in [regex]::Matches((Get-Content -LiteralPath $vdf -Raw -Encoding UTF8), '"path"\s+"([^"]+)"')) {
                $libs += ($m.Groups[1].Value -replace '\\\\', '\')
            }
        }
    }
    return $libs | Select-Object -Unique
}

# ゲームのフォルダを探す: 引数 → 環境変数 HIGHLAND_SONG_DIR → Steam のライブラリ → 入力してもらう
function Find-GameDir([string]$GameDir, [switch]$NoPrompt) {
    if ($GameDir) {
        $GameDir = $GameDir.Trim().Trim('"')
        if (Test-GameDir $GameDir) { return (Resolve-Path -LiteralPath $GameDir).Path.TrimEnd('\') }
        throw "A Highland Song のフォルダではありません: $GameDir"
    }
    if ($env:HIGHLAND_SONG_DIR -and (Test-GameDir $env:HIGHLAND_SONG_DIR)) {
        return (Resolve-Path -LiteralPath $env:HIGHLAND_SONG_DIR).Path.TrimEnd('\')
    }
    foreach ($lib in Get-SteamLibraries) {
        $d = Join-Path $lib "steamapps\common\$GameFolderName"
        if (Test-GameDir $d) { return (Resolve-Path -LiteralPath $d).Path.TrimEnd('\') }
    }
    if ($NoPrompt) {
        throw 'ゲームのフォルダが見つかりません。-GameDir か環境変数 HIGHLAND_SONG_DIR で指定してください。'
    }
    Write-Host 'ゲームのフォルダが自動で見つかりませんでした。'
    Write-Host '「A Highland Song.exe」があるフォルダのパスを入力して Enter を押してください。'
    Write-Host '（Steam のライブラリでゲームを右クリック →「管理」→「ローカルファイルを閲覧」で開くフォルダです。'
    Write-Host '  そのフォルダをこの画面にドラッグ＆ドロップしても入力できます）'
    for ($i = 0; $i -lt 3; $i++) {
        $d = (Read-Host 'ゲームフォルダ').Trim().Trim('"')
        if (Test-GameDir $d) { return (Resolve-Path -LiteralPath $d).Path.TrimEnd('\') }
        Write-Host "A Highland Song のフォルダではありません: $d"
    }
    throw 'ゲームフォルダが指定されませんでした。'
}

function Assert-GameNotRunning {
    if (Get-Process -Name $GameProcess -ErrorAction SilentlyContinue) {
        throw 'ゲームが起動しています。ゲームを終了してから、もう一度実行してください。'
    }
}

function Get-Sha256([string]$Path) {
    # Get-FileHash は環境によって使えないことがあるため .NET で計算する（大文字の16進）
    $sha = [Security.Cryptography.SHA256]::Create()
    $fs = [IO.File]::OpenRead($Path)
    try { return [BitConverter]::ToString($sha.ComputeHash($fs)).Replace('-', '') } finally { $fs.Dispose(); $sha.Dispose() }
}

# フォルダ内のファイルを、そのフォルダからの相対パスで列挙する（隠しファイルも含む）
function Get-RelativeFiles([string]$Root) {
    $root = (Resolve-Path -LiteralPath $Root).Path.TrimEnd('\')
    Get-ChildItem -LiteralPath $root -Recurse -File -Force | ForEach-Object { $_.FullName.Substring($root.Length + 1) } | Sort-Object
}

function Read-Manifest([string]$Game) {
    $p = Join-Path $Game $ManifestName
    if (-not (Test-Path -LiteralPath $p)) { return $null }
    return (Get-Content -LiteralPath $p -Raw -Encoding UTF8 | ConvertFrom-Json)
}

# 空になったフォルダを下の階層から削除する
function Remove-EmptyDirs([string]$Dir) {
    if (-not (Test-Path -LiteralPath $Dir)) { return }
    Get-ChildItem -LiteralPath $Dir -Recurse -Directory -Force | Sort-Object { $_.FullName.Length } -Descending | ForEach-Object {
        if (-not (Get-ChildItem -LiteralPath $_.FullName -Force)) { Remove-Item -LiteralPath $_.FullName -Force }
    }
    if (-not (Get-ChildItem -LiteralPath $Dir -Force)) { Remove-Item -LiteralPath $Dir -Force }
}
