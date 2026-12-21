# Prisma Shell - remove apps pre-instalados que nao servem para dev/jogos.
# Roda uma vez, elevado: pelo firstlogon.cmd na ISO ou pelo pacote "Remover apps" do Prisma Shell Setup. Nunca trava o logon:
# toda falha vai so para o log. Ficam: Xbox (app, Game Bar, identidade), Store, Fotos, Calculadora,
# Recorte e Esboco, Notas Autoadesivas, Paint classico.

$ErrorActionPreference = 'Continue'
$logDir = Join-Path (Split-Path $PSScriptRoot -Parent) 'Logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir 'debloat.log'

function Write-Log([string]$m) {
    try { Add-Content -Path $log -Value ('{0:yyyy-MM-dd HH:mm:ss}  {1}' -f (Get-Date), $m) -Encoding UTF8 } catch {}
}

$names = @(
    'Microsoft.BingWeather',
    'Microsoft.BingNews',
    'Microsoft.GetHelp',
    'Microsoft.Getstarted',
    'Microsoft.Microsoft3DViewer',
    'Microsoft.MicrosoftOfficeHub',
    'Microsoft.MicrosoftSolitaireCollection',
    'Microsoft.MixedReality.Portal',
    'Microsoft.Office.OneNote',
    'Microsoft.People',
    'Microsoft.SkypeApp',
    'Microsoft.Wallet',
    'Microsoft.WindowsFeedbackHub',
    'Microsoft.WindowsMaps',
    'Microsoft.ZuneVideo',
    'Microsoft.YourPhone',
    'Microsoft.Messaging',
    'Microsoft.Print3D',
    'Microsoft.MSPaint',
    'Microsoft.549981C3F5F10',
    'king.com.*',
    '*CandyCrush*',
    '*Disney*',
    '*TikTok*',
    '*Facebook*',
    '*Twitter*'
)

# nunca remover, mesmo que algum padrao acima pegue por engano
$keep = @('Microsoft.WindowsStore', 'Microsoft.StorePurchaseApp', 'Microsoft.Windows.Photos', 'Microsoft.WindowsCalculator',
          'Microsoft.XboxApp', 'Microsoft.GamingApp', 'Microsoft.XboxGameOverlay', 'Microsoft.XboxGamingOverlay',
          'Microsoft.XboxIdentityProvider', 'Microsoft.XboxSpeechToTextOverlay', 'Microsoft.Xbox.TCUI',
          'Microsoft.ScreenSketch', 'Microsoft.MicrosoftStickyNotes', 'Microsoft.DesktopAppInstaller')

Write-Log '=== debloat iniciado'

$prov = @()
try { $prov = @(Get-AppxProvisionedPackage -Online -ErrorAction Stop) }
catch { Write-Log ('lista de provisionados falhou: ' + $_.Exception.Message) }

$removed = 0
foreach ($n in $names) {
    try {
        foreach ($p in @(Get-AppxPackage -Name $n -ErrorAction SilentlyContinue)) {
            if ($keep -contains $p.Name) { continue }
            try {
                Remove-AppxPackage -Package $p.PackageFullName -ErrorAction Stop
                $removed++
                Write-Log ('removido (usuario): ' + $p.Name)
            }
            catch { Write-Log ('falhou (usuario): ' + $p.Name + ' - ' + $_.Exception.Message) }
        }
        foreach ($q in @($prov | Where-Object { $_.DisplayName -like $n })) {
            if ($keep -contains $q.DisplayName) { continue }
            try {
                Remove-AppxProvisionedPackage -Online -PackageName $q.PackageName -ErrorAction Stop | Out-Null
                $removed++
                Write-Log ('removido (provisionado): ' + $q.DisplayName)
            }
            catch { Write-Log ('falhou (provisionado): ' + $q.DisplayName + ' - ' + $_.Exception.Message) }
        }
    }
    catch { Write-Log ('erro em ' + $n + ': ' + $_.Exception.Message) }
}

Write-Log ('=== debloat terminado: ' + $removed + ' remocoes')
