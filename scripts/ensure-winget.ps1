<#
  Prisma Shell - garante o winget (App Installer) para o usuario atual.
  Saida 0: winget funcionando (ja existia ou foi instalado agora).
  Saida 1: nao deu para instalar; o motivo fica em <instalacao>\Logs\winget.log.
  Compativel com Windows PowerShell 5.1. Roda sem elevacao (Add-AppxPackage por usuario).
#>
[CmdletBinding()]
param(
    [string]$LogPath = (Join-Path (Split-Path $PSScriptRoot -Parent) 'Logs\winget.log')
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Write-Log([string]$msg) {
    $line = '{0:yyyy-MM-dd HH:mm:ss} {1}' -f (Get-Date), $msg
    Write-Output $line
    try {
        $dir = Split-Path -Parent $LogPath
        if (-not (Test-Path -LiteralPath $dir)) { New-Item -ItemType Directory -Force -Path $dir | Out-Null }
        Add-Content -LiteralPath $LogPath -Value $line -Encoding UTF8
    } catch { }
}

function Get-WingetVersion {
    $candidates = @('winget', (Join-Path $env:LOCALAPPDATA 'Microsoft\WindowsApps\winget.exe'))
    foreach ($exe in $candidates) {
        try {
            $v = & $exe --version 2>$null
            if ($LASTEXITCODE -eq 0 -and $v) { return ($v | Select-Object -First 1).ToString().Trim() }
        } catch { }
    }
    return $null
}

function Save-File([string]$url, [string]$dest) {
    Write-Log "baixando $url"
    Invoke-WebRequest -Uri $url -OutFile $dest -UseBasicParsing -Headers @{ 'User-Agent' = 'PrismaShell-Setup' }
    if (-not (Test-Path -LiteralPath $dest) -or (Get-Item -LiteralPath $dest).Length -eq 0) {
        throw "download vazio: $url"
    }
}

function Add-Package([string]$path) {
    try {
        Add-AppxPackage -Path $path -ErrorAction Stop
        Write-Log "instalado: $(Split-Path -Leaf $path)"
    } catch {
        # versao igual ou maior ja instalada nao e erro para nos
        Write-Log "aviso em $(Split-Path -Leaf $path): $($_.Exception.Message)"
    }
}

$v = Get-WingetVersion
if ($v) {
    Write-Log "winget ja disponivel ($v)"
    exit 0
}

Write-Log 'winget ausente: instalando o App Installer do GitHub (microsoft/winget-cli)'
$work = Join-Path $env:TEMP ('prisma-winget-' + [guid]::NewGuid().ToString('N'))
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
    New-Item -ItemType Directory -Force -Path $work | Out-Null

    $rel = Invoke-RestMethod -Uri 'https://api.github.com/repos/microsoft/winget-cli/releases/latest' -UseBasicParsing -Headers @{ 'User-Agent' = 'PrismaShell-Setup' }
    Write-Log "release: $($rel.tag_name)"
    $bundleAsset = $rel.assets | Where-Object { $_.name -like '*.msixbundle' } | Select-Object -First 1
    $depsAsset = $rel.assets | Where-Object { $_.name -eq 'DesktopAppInstaller_Dependencies.zip' } | Select-Object -First 1
    if (-not $bundleAsset) { throw 'a release nao tem o .msixbundle do App Installer' }

    $deps = @()
    if ($depsAsset) {
        $zip = Join-Path $work $depsAsset.name
        Save-File $depsAsset.browser_download_url $zip
        $depsDir = Join-Path $work 'deps'
        Expand-Archive -LiteralPath $zip -DestinationPath $depsDir -Force
        $deps = @(Get-ChildItem -LiteralPath $depsDir -Recurse -File |
            Where-Object { $_.FullName -match '\\x64\\' -and $_.Extension -in @('.appx', '.msix') } |
            Sort-Object Name)
    }
    if ($deps.Count -eq 0) {
        # releases antigas nao traziam o zip de dependencias
        Write-Log 'zip de dependencias ausente: usando VCLibs e UI.Xaml avulsos'
        $vclibs = Join-Path $work 'Microsoft.VCLibs.x64.14.00.Desktop.appx'
        Save-File 'https://aka.ms/Microsoft.VCLibs.x64.14.00.Desktop.appx' $vclibs
        $xaml = Join-Path $work 'Microsoft.UI.Xaml.2.8.x64.appx'
        Save-File 'https://github.com/microsoft/microsoft-ui-xaml/releases/download/v2.8.6/Microsoft.UI.Xaml.2.8.x64.appx' $xaml
        $deps = @(Get-Item -LiteralPath $vclibs, $xaml)
    }

    # VCLibs primeiro, depois UI.Xaml / WindowsAppRuntime
    $ordered = @($deps | Where-Object { $_.Name -like '*VCLibs*' }) + @($deps | Where-Object { $_.Name -notlike '*VCLibs*' })
    foreach ($d in $ordered) { Add-Package $d.FullName }

    $bundle = Join-Path $work $bundleAsset.name
    Save-File $bundleAsset.browser_download_url $bundle
    Add-AppxPackage -Path $bundle -ErrorAction Stop
    Write-Log "instalado: $($bundleAsset.name)"
} catch {
    Write-Log "[falhou] $($_.Exception.Message)"
} finally {
    try { Remove-Item -LiteralPath $work -Recurse -Force -ErrorAction SilentlyContinue } catch { }
}

Start-Sleep -Seconds 2
$v = Get-WingetVersion
if ($v) {
    Write-Log "winget pronto ($v)"
    exit 0
}
Write-Log 'winget continua indisponivel. Causas comuns: sem internet, servico AppX (AppXSvc) desativado ou Microsoft Store removida. Instale o App Installer manualmente pela Microsoft Store ou por https://aka.ms/getwinget.'
exit 1
