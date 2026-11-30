# A Highland Song 日本語化MOD（HighlandSong-JP）のインストール。配布物の install.bat から実行する。
#   install.bat [ゲームのフォルダ]
# 配布物の GameFolder\ の中身を、ゲームのフォルダにコピーする。
# もともとあった別の内容のファイルは、上書きする前に HighlandSong-JP_backup\ に退避し、アンインストールで元に戻す。
param([string]$GameDir)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

try {
    $version = (Get-Content -LiteralPath (Join-Path $ModRoot 'VERSION') -Raw).Trim()
    Write-Host "A Highland Song 日本語化MOD v$version のインストール"
    Write-Host ''

    $payload = Join-Path $ModRoot 'GameFolder'
    if (-not (Test-Path -LiteralPath $payload)) { throw "配布物の GameFolder フォルダがありません: $payload（zip をすべて展開してから実行してください）" }

    $game = Find-GameDir $GameDir
    Write-Host "ゲームのフォルダ: $game"
    Assert-GameNotRunning

    # BepInEx 6 が入っている場合は混ぜない（このMODは BepInEx 5 用）
    if ((Test-Path -LiteralPath (Join-Path $game 'BepInEx\core\BepInEx.Core.dll')) -or
        (Test-Path -LiteralPath (Join-Path $game 'BepInEx\core\BepInEx.Unity.Mono.dll'))) {
        throw 'ゲームに BepInEx 6 が入っています。このMODは BepInEx 5 用です。BepInEx 6 を取り除いてから、もう一度実行してください。'
    }

    $old = Read-Manifest $game
    $oldCreated = @(); $oldReplaced = @()
    if ($old) {
        $oldCreated = @($old.created)
        $oldReplaced = @($old.replaced)
        Write-Host "以前にインストールした v$($old.version) を上書きします。"
    }
    $backupRoot = Join-Path $game $BackupFolderName

    $created = New-Object System.Collections.Generic.List[string]
    $replaced = New-Object System.Collections.Generic.List[string]
    $kept = 0
    foreach ($rel in Get-RelativeFiles $payload) {
        $src = Join-Path $payload $rel
        $dst = Join-Path $game $rel
        if ($oldCreated -contains $rel) { $created.Add($rel) }
        elseif ($oldReplaced -contains $rel) { $replaced.Add($rel) }
        elseif (Test-Path -LiteralPath $dst) {
            if ((Get-Sha256 $src) -eq (Get-Sha256 $dst)) { $kept++; continue }  # もともと同じもの（導入済みの BepInEx など）
            $bak = Join-Path $backupRoot $rel
            if (-not (Test-Path -LiteralPath $bak)) {
                New-Item -ItemType Directory -Force (Split-Path -Parent $bak) | Out-Null
                Copy-Item -LiteralPath $dst -Destination $bak -Force
            }
            $replaced.Add($rel)
        }
        else { $created.Add($rel) }
        New-Item -ItemType Directory -Force (Split-Path -Parent $dst) | Out-Null
        Copy-Item -LiteralPath $src -Destination $dst -Force
    }

    $manifest = [ordered]@{
        mod = 'HighlandSong-JP'
        version = $version
        installed = (Get-Date).ToString('yyyy-MM-dd HH:mm:ss')
        created = @($created)
        replaced = @($replaced)
    }
    [IO.File]::WriteAllText((Join-Path $game $ManifestName), ($manifest | ConvertTo-Json -Depth 3), (New-Object Text.UTF8Encoding($false)))

    Write-Host ''
    Write-Host "コピーしたファイル: 新規 $($created.Count) 件、置き換え $($replaced.Count) 件（同じ内容で導入済み $kept 件）"
    if ($replaced.Count -gt 0) { Write-Host "置き換える前のファイルは $BackupFolderName フォルダに退避しました（アンインストールで元に戻します）。" }
    Write-Host ''
    Write-Host 'インストールが完了しました。Steam からいつもどおりゲームを起動してください。'
    Write-Host '（最初の起動は BepInEx の準備のため、タイトルが出るまで少し時間がかかります）'
    exit 0
}
catch {
    Write-Host ''
    Write-Host ('エラー: ' + $_.Exception.Message) -ForegroundColor Red
    Write-Host 'インストールできませんでした。'
    exit 1
}
