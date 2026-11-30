# 開発用: プラグインをビルドして、ゲームの BepInEx\plugins\HighlandSongJP に配置する。
#   powershell -ExecutionPolicy Bypass -File scripts\deploy.ps1 [-GameDir <ゲームのフォルダ>] [-Packed]
# ゲームのフォルダは省略すると Steam のライブラリ設定から自動で探す（環境変数 HIGHLAND_SONG_DIR でも指定できる）。
# -Packed を付けると、translations\ を配布用の形式（原文をハッシュ値にしたもの）に変換して配置する（配布物と同じ状態で確かめるとき）。
param(
    [string]$GameDir,
    [switch]$Packed
)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

$repo = $ModRoot
$game = Find-GameDir $GameDir -NoPrompt
Write-Host "ゲームのフォルダ: $game"
if (-not (Test-Path -LiteralPath (Join-Path $game 'BepInEx\core\BepInEx.dll'))) {
    throw 'ゲームに BepInEx 5 が入っていません。先に配布物（または BepInEx 5）をインストールしてください。'
}

dotnet build (Join-Path $repo 'HighlandSongJP.csproj') -c Release -nologo -v q "-p:GameDir=$game"
if ($LASTEXITCODE -ne 0) { throw 'ビルドに失敗しました' }

$dest = Join-Path $game 'BepInEx\plugins\HighlandSongJP'
$trDest = Join-Path $dest 'Translation'
New-Item -ItemType Directory -Force $trDest | Out-Null
Copy-Item -LiteralPath (Join-Path $repo 'bin\Release\HighlandSongJP.dll') -Destination $dest -Force

$trSrc = Join-Path $repo 'translations'
if (-not (Get-ChildItem -LiteralPath $trSrc -Filter *.txt -ErrorAction SilentlyContinue)) {
    Write-Warning "translations\ に翻訳ファイルがありません（翻訳ファイルはリポジトリに含めていません。docs\DEVELOPMENT.md を参照）"
} elseif ($Packed) {
    $version = (Get-Content -LiteralPath (Join-Path $repo 'VERSION') -Raw).Trim()
    dotnet run -c Release --project (Join-Path $repo 'tools\TranslationPacker') -- pack $trSrc $trDest $version
    if ($LASTEXITCODE -ne 0) { throw '翻訳ファイルの変換に失敗しました' }
} else {
    Copy-Item -Path (Join-Path $trSrc '*.txt') -Destination $trDest -Force
}

# XUnity.AutoTranslator 用の UI の辞書（メニューなど固定の UI）
$xua = Join-Path $game 'BepInEx\Translation\ja\Text'
$xuaSrc = Join-Path $repo 'xunity'
if ((Test-Path -LiteralPath $xua) -and (Get-ChildItem -LiteralPath $xuaSrc -Filter *.txt -ErrorAction SilentlyContinue)) {
    Copy-Item -Path (Join-Path $xuaSrc '*.txt') -Destination $xua -Force
}
Write-Host "配置しました: $dest"
