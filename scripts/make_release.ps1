# 配布物（フォルダと zip）を作る。
#   powershell -ExecutionPolicy Bypass -File scripts\make_release.ps1 [-GameDir <ゲームのフォルダ>] [-OutDir <出力先>] [-SkipTests]
#
# - ゲームのフォルダは、プラグインのビルドでゲームの DLL を参照するためだけに使う（省略すると Steam の設定から探す）。
# - 出力先の既定は、リポジトリの隣の release フォルダ（<リポジトリ>\..\release）。
# - BepInEx と XUnity.AutoTranslator は公式の配布 zip を .deps\ に置いて使う（無ければ GitHub から取得し、SHA-256 を確かめる）。
# - 翻訳ファイル（translations\、xunity\）はリポジトリに含めていない。手元にあるものを配布用の形式に変換して入れる。
param(
    [string]$GameDir,
    [string]$OutDir,
    [switch]$SkipTests
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"
$repo = $ModRoot

# ---------------------------------------------------------------- 同梱する外部の配布物（公式の zip）
$Deps = @(
    @{ Name = 'BepInEx_win_x64_5.4.23.5.zip'
       Url = 'https://github.com/BepInEx/BepInEx/releases/download/v5.4.23.5/BepInEx_win_x64_5.4.23.5.zip'
       Sha256 = '82F9878551030F54657792C0740D9D51A09500EEAE1FBA21106B0C441E6732C4'
       # ゲームフォルダの直下に changelog.txt を置かないように除く（BepInEx 自体の変更履歴）
       Exclude = @('changelog.txt') },
    @{ Name = 'XUnity.AutoTranslator-BepInEx-5.6.1.zip'
       Url = 'https://github.com/bbepis/XUnity.AutoTranslator/releases/download/v5.6.1/XUnity.AutoTranslator-BepInEx-5.6.1.zip'
       Sha256 = 'FBB7D1BBE2C7CC168DA6DCCBC500FB74786A85A548F52495C8A1592AC46407F5'
       Exclude = @() }
)

function Step([string]$Text) { Write-Host ''; Write-Host "== $Text" -ForegroundColor Cyan }

function Write-TextFile([string]$Path, [string]$Text, [switch]$Bom) {
    $t = ($Text -replace "`r`n", "`n") -replace "`n", "`r`n"
    New-Item -ItemType Directory -Force (Split-Path -Parent $Path) | Out-Null
    [IO.File]::WriteAllText($Path, $t, (New-Object Text.UTF8Encoding($Bom.IsPresent)))
}

# ---------------------------------------------------------------- 版
$version = (Get-Content -LiteralPath (Join-Path $repo 'VERSION') -Raw).Trim()
$pluginCs = Get-Content -LiteralPath (Join-Path $repo 'src\Plugin.cs') -Raw -Encoding UTF8
if ($pluginCs -notmatch 'Version = "([^"]+)"') { throw 'src\Plugin.cs に Version がありません' }
if ($Matches[1] -ne $version) { throw "VERSION ($version) と src\Plugin.cs の Version ($($Matches[1])) が違います" }
$name = "HighlandSong-JP-v$version"
if (-not $OutDir) { $OutDir = Join-Path (Split-Path -Parent $repo) 'release' }
New-Item -ItemType Directory -Force $OutDir | Out-Null
$OutDir = (Resolve-Path -LiteralPath $OutDir).Path
$stage = Join-Path $OutDir $name
$zipPath = Join-Path $OutDir "$name.zip"
Write-Host "版: $version  出力先: $OutDir"

$trDir = Join-Path $repo 'translations'
$xuDir = Join-Path $repo 'xunity'
if (-not (Get-ChildItem -LiteralPath $trDir -Filter *.txt -ErrorAction SilentlyContinue)) { throw 'translations\ に翻訳ファイルがありません' }
if (-not (Get-ChildItem -LiteralPath $xuDir -Filter *.txt -ErrorAction SilentlyContinue)) { throw 'xunity\ に UI の辞書がありません' }

# ---------------------------------------------------------------- 外部の配布物の取得と展開
Step 'BepInEx と XUnity.AutoTranslator の公式 zip'
$depDir = Join-Path $repo '.deps'
New-Item -ItemType Directory -Force $depDir | Out-Null
foreach ($d in $Deps) {
    $zip = Join-Path $depDir $d.Name
    if (-not (Test-Path -LiteralPath $zip)) {
        Write-Host "取得: $($d.Url)"
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest -Uri $d.Url -OutFile $zip -UseBasicParsing
    }
    $h = Get-Sha256 $zip
    if ($h -ne $d.Sha256) { Remove-Item -LiteralPath $zip -Force; throw "$($d.Name) の SHA-256 が公式のものと違います: $h" }
    $x = Join-Path $depDir ([IO.Path]::GetFileNameWithoutExtension($d.Name))
    if (Test-Path -LiteralPath $x) { Remove-Item -LiteralPath $x -Recurse -Force }
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $x)
    $d.Dir = $x
    Write-Host "OK  $($d.Name)"
}
$bepCore = Join-Path $Deps[0].Dir 'BepInEx\core'

# ---------------------------------------------------------------- ビルドとテスト
Step 'プラグインのビルド'
$game = Find-GameDir $GameDir -NoPrompt
Write-Host "参照するゲームのフォルダ: $game"
$binDir = Join-Path $repo 'bin\Release'
if (Test-Path -LiteralPath $binDir) { Remove-Item -LiteralPath $binDir -Recurse -Force }
dotnet build (Join-Path $repo 'HighlandSongJP.csproj') -c Release -nologo -v q "-p:GameDir=$game" "-p:BepInExCoreDir=$bepCore"
if ($LASTEXITCODE -ne 0) { throw 'ビルドに失敗しました' }
$dll = Join-Path $binDir 'HighlandSongJP.dll'

if (-not $SkipTests) {
    Step 'テスト'
    dotnet run --project (Join-Path $repo 'tests') | Select-Object -Last 3
    if ($LASTEXITCODE -ne 0) { throw 'テストに失敗しました' }
}

# ---------------------------------------------------------------- 配布物のフォルダ
Step "配布物のフォルダ: $stage"
if (Test-Path -LiteralPath $stage) { Remove-Item -LiteralPath $stage -Recurse -Force }
if (Test-Path -LiteralPath $zipPath) { Remove-Item -LiteralPath $zipPath -Force }
$gf = Join-Path $stage 'GameFolder'
New-Item -ItemType Directory -Force $gf | Out-Null

foreach ($d in $Deps) {
    foreach ($rel in Get-RelativeFiles $d.Dir) {
        if ($d.Exclude -contains $rel) { continue }
        $dst = Join-Path $gf $rel
        New-Item -ItemType Directory -Force (Split-Path -Parent $dst) | Out-Null
        Copy-Item -LiteralPath (Join-Path $d.Dir $rel) -Destination $dst
    }
}

$plug = Join-Path $gf 'BepInEx\plugins\HighlandSongJP'
New-Item -ItemType Directory -Force (Join-Path $plug 'Translation') | Out-Null
Copy-Item -LiteralPath $dll -Destination $plug
dotnet run -c Release --project (Join-Path $repo 'tools\TranslationPacker') -- pack $trDir (Join-Path $plug 'Translation') $version
if ($LASTEXITCODE -ne 0) { throw '翻訳ファイルの変換に失敗しました' }

$xuDst = Join-Path $gf 'BepInEx\Translation\ja\Text'
New-Item -ItemType Directory -Force $xuDst | Out-Null
Copy-Item -Path (Join-Path $xuDir '*.txt') -Destination $xuDst
New-Item -ItemType Directory -Force (Join-Path $gf 'BepInEx\config') | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'dist\AutoTranslatorConfig.ini') -Destination (Join-Path $gf 'BepInEx\config')

# 説明書・ライセンス（メモ帳で読めるように .txt、CRLF、BOM 付き UTF-8）
Write-TextFile (Join-Path $stage 'README.txt') (Get-Content -LiteralPath (Join-Path $repo 'INSTALL.txt') -Raw -Encoding UTF8) -Bom
Write-TextFile (Join-Path $stage 'LICENSE.txt') (Get-Content -LiteralPath (Join-Path $repo 'LICENSE') -Raw -Encoding UTF8) -Bom
Write-TextFile (Join-Path $stage 'THIRD_PARTY_NOTICES.txt') (Get-Content -LiteralPath (Join-Path $repo 'THIRD_PARTY_NOTICES.md') -Raw -Encoding UTF8) -Bom
Write-TextFile (Join-Path $stage 'CHANGELOG.txt') (Get-Content -LiteralPath (Join-Path $repo 'CHANGELOG.md') -Raw -Encoding UTF8) -Bom
Write-TextFile (Join-Path $stage 'VERSION') $version
foreach ($f in Get-ChildItem -LiteralPath (Join-Path $repo 'licenses') -File) {
    Write-TextFile (Join-Path $stage "licenses\$($f.Name)") (Get-Content -LiteralPath $f.FullName -Raw -Encoding UTF8) -Bom
}
foreach ($f in @('install.bat', 'uninstall.bat')) {
    Write-TextFile (Join-Path $stage $f) (Get-Content -LiteralPath (Join-Path $repo "dist\$f") -Raw)
}
foreach ($f in @('common.ps1', 'install.ps1', 'uninstall.ps1')) {
    Write-TextFile (Join-Path $stage "scripts\$f") (Get-Content -LiteralPath (Join-Path $repo "scripts\$f") -Raw -Encoding UTF8) -Bom
}

# ---------------------------------------------------------------- このPCに依存する情報が混ざっていないか
Step '確認: このPCのパスやユーザー名が含まれていないか'
$needles = @($repo, (Split-Path -Parent $repo), $game, $env:USERPROFILE, $env:USERNAME, $env:COMPUTERNAME) |
    Where-Object { $_ -and $_.Length -ge 3 } | Select-Object -Unique
# 公式の zip から入れたもの（SHA-256 で確認済み）以外の、このMODのファイルをすべて調べる
$thirdParty = @("$gf\BepInEx\core\*", "$gf\BepInEx\plugins\XUnity.*", "$gf\BepInEx\plugins\README (AutoTranslator).md",
                "$gf\winhttp.dll", "$gf\doorstop_config.ini", "$gf\.doorstop_version")
$ourFiles = @(Get-ChildItem -LiteralPath $stage -Recurse -File -Force | Where-Object {
    $p = $_.FullName
    -not ($thirdParty | Where-Object { $p -like $_ })
})
$leaks = @()
foreach ($f in $ourFiles) {
    $bytes = [IO.File]::ReadAllBytes($f.FullName)
    $texts = @([Text.Encoding]::UTF8.GetString($bytes), [Text.Encoding]::Unicode.GetString($bytes))
    foreach ($n in $needles) {
        foreach ($t in $texts) {
            if ($t.IndexOf($n, [StringComparison]::OrdinalIgnoreCase) -ge 0) { $leaks += "$($f.FullName.Substring($stage.Length + 1)): $n"; break }
        }
    }
}
if ($leaks) { $leaks | ForEach-Object { Write-Host "  $_" -ForegroundColor Red }; throw 'このPCのパスなどが配布物に含まれています' }
Write-Host "OK（$(@($ourFiles).Count) ファイルを確認）"

# ---------------------------------------------------------------- zip
Step "zip: $zipPath"
# ZipFile.CreateFromDirectory は Windows PowerShell 5.1 だとパスの区切りが「\」になる（ほかのツールで展開できない）ので、
# 1 ファイルずつ「/」区切りの名前で入れる
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem
$files = @(Get-RelativeFiles $stage)
$fs = [IO.File]::Open($zipPath, [IO.FileMode]::CreateNew)
try {
    $za = New-Object IO.Compression.ZipArchive($fs, [IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($rel in $files) {
            $entry = "$name/" + ($rel -replace '\\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($za, (Join-Path $stage $rel), $entry, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $za.Dispose() }
} finally { $fs.Dispose() }
$count = $files.Count
Write-Host "ファイル $count 件、$([math]::Round((Get-Item -LiteralPath $zipPath).Length / 1KB)) KB"
Write-Host "SHA-256: $(Get-Sha256 $zipPath)"
