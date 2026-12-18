[CmdletBinding()]
param(
    [switch]$Speech,
    [switch]$Office,
    [string]$App = (Join-Path $PSScriptRoot 'Duet.exe')
)
$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $App -PathType Leaf)) { throw 'Build Duet.exe with .\build.ps1 first.' }
$reports = Join-Path ([IO.Path]::GetTempPath()) ('Duet-check-' + [guid]::NewGuid().ToString('N'))
function Invoke-DuetCheck([string]$Language, [string]$Check, [string]$Directory) {
    $file = Join-Path $Directory "$Check.json"
    & $App --lang $Language "--verify-$Check" $file | Out-Null
    $code = $LASTEXITCODE
    if ($code -ne 0 -or -not (Test-Path -LiteralPath $file -PathType Leaf)) {
        throw "Duet $Language $Check failed (exit $code). See $file"
    }
    $result = Get-Content -Raw -Encoding UTF8 -LiteralPath $file | ConvertFrom-Json
    if ($result[0].locale -ne $Language) { throw "Locale mismatch in $file" }
    Write-Output "PASS  $Language  $Check"
}
Write-Output "Reports: $reports"
foreach ($lang in 'en-US','zh-CN') {
    $folder = Join-Path $reports $lang
    New-Item -ItemType Directory -Path $folder -Force | Out-Null
    Invoke-DuetCheck $lang 'i18n' $folder
    if ($Speech) {
        Copy-Item -LiteralPath (Join-Path $PSScriptRoot "recording\$lang\caller") -Destination $folder -Recurse
        Invoke-DuetCheck $lang 'conversation' $folder
    }
    if ($Office) { Invoke-DuetCheck $lang 'monthly' $folder }
}
