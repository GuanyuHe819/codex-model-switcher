param(
    [string]$OutputDirectory = (Join-Path $PSScriptRoot 'dist'),
    [switch]$Test
)
$ErrorActionPreference = 'Stop'
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (!(Test-Path -LiteralPath $compiler)) { throw 'The Windows .NET Framework compiler was not found.' }
New-Item -ItemType Directory -Path $OutputDirectory -Force | Out-Null
$target = Join-Path (Resolve-Path -LiteralPath $OutputDirectory) 'CodexModelSwitcher.exe'
$source = (Get-ChildItem -LiteralPath (Join-Path $PSScriptRoot 'src') -File -Filter '*.cs').FullName
$options = @(
    '/nologo', '/target:winexe', '/langversion:5', '/warn:4', '/optimize+', '/codepage:65001', "/out:$target",
    "/win32manifest:$PSScriptRoot\app.manifest", "/win32icon:$PSScriptRoot\CodexModelSwitcher.ico",
    "/resource:$PSScriptRoot\provider-presets.json,provider-presets.json",
    '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
    '/reference:System.Security.dll', '/reference:System.Web.Extensions.dll', '/reference:System.Net.Http.dll'
)
& $compiler @options $source
if ($LASTEXITCODE -ne 0) { throw "Build failed with exit code $LASTEXITCODE." }
if ($Test) {
    $info = [Diagnostics.ProcessStartInfo]::new($target, '--self-test')
    $info.UseShellExecute = $false
    $info.RedirectStandardOutput = $true
    $info.RedirectStandardError = $true
    $info.CreateNoWindow = $true
    $process = [Diagnostics.Process]::Start($info)
    try {
        if (!$process.WaitForExit(90000)) { throw 'Self-test timed out.' }
        $process.StandardOutput.ReadToEnd()
        $process.StandardError.ReadToEnd()
        if ($process.ExitCode -ne 0) { throw "Self-test failed with exit code $($process.ExitCode)." }
    } finally { $process.Dispose() }
}
Write-Output $target
