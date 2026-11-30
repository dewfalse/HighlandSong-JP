# A Highland Song 日本語化MOD（HighlandSong-JP）のアンインストール。配布物の uninstall.bat から実行する。
#   uninstall.bat [ゲームのフォルダ]
# インストールの記録（ゲームフォルダの HighlandSong-JP.installed.json）にあるファイルを削除し、
# 置き換えたファイルは HighlandSong-JP_backup\ から元に戻す。
# BepInEx をこのMODと一緒に入れた場合は、BepInEx が起動時に作ったファイル（ログ、設定など）も削除する。
# ほかの MOD のファイルは削除しない。
param([string]$GameDir)
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\common.ps1"

function Remove-IfExists([string]$Path) {
    if (Test-Path -LiteralPath $Path) { Remove-Item -LiteralPath $Path -Recurse -Force }
}

try {
    Write-Host 'A Highland Song 日本語化MOD のアンインストール'
    Write-Host ''
    $game = Find-GameDir $GameDir
    Write-Host "ゲームのフォルダ: $game"
    Assert-GameNotRunning

    $m = Read-Manifest $game
    if ($m) {
        $created = @($m.created)
        $replaced = @($m.replaced)
    } else {
        # 手でコピーした場合など、記録が無いとき: 配布物と同じ内容のファイルをこのMODのものとみなす
        $payload = Join-Path $ModRoot 'GameFolder'
        if (-not (Test-Path -LiteralPath $payload)) { throw 'インストールの記録も、配布物の GameFolder フォルダもありません。' }
        Write-Host 'インストールの記録が無いため、配布物と同じ内容のファイルを削除します。'
        $created = @(Get-RelativeFiles $payload | Where-Object {
            $dst = Join-Path $game $_
            (Test-Path -LiteralPath $dst) -and ((Get-Sha256 (Join-Path $payload $_)) -eq (Get-Sha256 $dst))
        })
        $replaced = @()
    }

    $bepinexByUs = $created -contains 'winhttp.dll'
    $removed = 0; $restored = 0
    foreach ($rel in $created) {
        $p = Join-Path $game $rel
        if (Test-Path -LiteralPath $p) { Remove-Item -LiteralPath $p -Force; $removed++ }
    }
    $backupRoot = Join-Path $game $BackupFolderName
    foreach ($rel in $replaced) {
        $bak = Join-Path $backupRoot $rel
        if (Test-Path -LiteralPath $bak) {
            Copy-Item -LiteralPath $bak -Destination (Join-Path $game $rel) -Force
            Remove-Item -LiteralPath $bak -Force
            $restored++
        } else {
            Write-Warning "退避したファイルが見つからないため、元に戻せませんでした: $rel"
        }
    }

    # このMODのプラグインが作るファイル（未訳の記録、設定）
    Remove-IfExists (Join-Path $game 'BepInEx\plugins\HighlandSongJP')
    Remove-IfExists (Join-Path $game 'BepInEx\config\jp.highlandsong.localization.cfg')

    if ($bepinexByUs) {
        # BepInEx と XUnity.AutoTranslator が起動時に作るファイル
        Remove-IfExists (Join-Path $game 'BepInEx\cache')
        Remove-IfExists (Join-Path $game 'BepInEx\LogOutput.log')
        Remove-IfExists (Join-Path $game 'BepInEx\config\BepInEx.cfg')
        Remove-IfExists (Join-Path $game 'BepInEx\config\gravydevsupreme.xunity.resourceredirector.cfg')
        Remove-IfExists (Join-Path $game 'BepInEx\Translation')
    }

    Remove-EmptyDirs (Join-Path $game 'BepInEx')
    Remove-EmptyDirs $backupRoot
    Remove-IfExists (Join-Path $game $ManifestName)

    Write-Host ''
    Write-Host "削除したファイル $removed 件、元に戻したファイル $restored 件"
    $bep = Join-Path $game 'BepInEx'
    if (Test-Path -LiteralPath $bep) {
        Write-Host 'BepInEx フォルダには、このMOD以外のファイル（ほかの MOD など）が残っています。'
    }
    Write-Host 'アンインストールが完了しました。'
    exit 0
}
catch {
    Write-Host ''
    Write-Host ('エラー: ' + $_.Exception.Message) -ForegroundColor Red
    Write-Host 'アンインストールできませんでした。'
    exit 1
}
