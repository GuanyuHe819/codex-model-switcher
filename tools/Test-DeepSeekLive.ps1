param([switch]$ApproveCharges, [switch]$CompileOnly)

$ErrorActionPreference = 'Stop'
if (!$ApproveCharges -and !$CompileOnly) {
    throw 'Use -ApproveCharges to allow up to four billable calls to the official DeepSeek endpoint.'
}
$project = Split-Path -Parent $PSScriptRoot
$compiler = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$source = (Get-ChildItem -LiteralPath (Join-Path $project 'src') -File -Filter '*.cs').FullName
$runner = Join-Path $PSScriptRoot 'LiveDeepSeekAcceptance.cs'
$temporary = Join-Path ([IO.Path]::GetTempPath()) ('cms-live-' + [Guid]::NewGuid().ToString('N').Substring(0, 12) + '.exe')
$options = @(
    '/nologo', '/target:exe', '/langversion:5', '/warn:4', '/optimize+', '/codepage:65001', "/out:$temporary",
    '/main:CodexModelSwitcher.LiveDeepSeekAcceptance',
    '/reference:System.Drawing.dll', '/reference:System.Windows.Forms.dll',
    '/reference:System.Security.dll', '/reference:System.Web.Extensions.dll', '/reference:System.Net.Http.dll'
)
try {
    & $compiler @options $source $runner
    if ($LASTEXITCODE -ne 0) { throw 'Live acceptance harness compilation failed.' }
    if ($CompileOnly) { Write-Output 'Live acceptance harness compiled. No key read and no network requests.'; return }
    & $temporary --approve-up-to-four-requests
    if ($LASTEXITCODE -ne 0) { throw 'Live acceptance was blocked or incomplete. Review the fixed result labels above.' }
} finally {
    if (Test-Path -LiteralPath $temporary) { Remove-Item -LiteralPath $temporary }
}
