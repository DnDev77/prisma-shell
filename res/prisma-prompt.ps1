# Prisma Shell: avisa na Ilha quando um comando demorado (10 s ou mais) termina.
# Carregado pelo $PROFILE (linha marcada "# Prisma Shell"). Desligue em Ajustes > IA no Prisma Shell.
if (-not $global:__prismaPrompt) {
    $global:__prismaPrompt = $true
    $global:__prismaAgent = Join-Path $PSScriptRoot 'prisma-agent.exe'
    $global:__prismaLastId = 0
    $global:__prismaOrigPrompt = $function:prompt

    function global:prompt {
        $ok = $?
        $code = $global:LASTEXITCODE
        try {
            $h = Get-History -Count 1
            if ($h -and $h.Id -ne $global:__prismaLastId) {
                $global:__prismaLastId = $h.Id
                $secs = [int]($h.EndExecutionTime - $h.StartExecutionTime).TotalSeconds
                if ($secs -ge 10 -and (Test-Path -LiteralPath $global:__prismaAgent)) {
                    $exit = if ($ok) { 0 } elseif ($code) { $code } else { 1 }
                    $cmd = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string]$h.CommandLine))
                    $dir = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes([string](Get-Location).Path))
                    & $global:__prismaAgent shell $exit $secs $cmd $dir $PID
                }
            }
        } catch { }
        $global:LASTEXITCODE = $code
        if ($global:__prismaOrigPrompt) { & $global:__prismaOrigPrompt }
        else { "PS $($executionContext.SessionState.Path.CurrentLocation)$('>' * ($nestedPromptLevel + 1)) " }
    }
}
