# Puts the report collector on your own free Cloudflare account and connects the site to it.
# Run it again at any time to update the collector. Use -NewKey if you lose the key for the private page.
param([switch]$NewKey)
$ErrorActionPreference = 'Stop'
Set-Location -LiteralPath $PSScriptRoot
$name = 'sdc-reports'
$repo = 'whimsyman/SDC'

$env:WRANGLER_HIDE_BANNER = 'true'

# npx.cmd, because the npx.ps1 that PowerShell prefers loses the arguments passed on from a function.
function Invoke-Wrangler { & npx.cmd --yes wrangler@4 @args; if ($LASTEXITCODE -ne 0) { throw "Cloudflare step failed: $($args -join ' ')" } }
# Skips anything the tool prints around its answer.
function ConvertFrom-WranglerList([string]$Text) {
    $list = [regex]::Match($Text, '(?ms)^\[\s*(\{.*\}\s*)?\]')
    if (-not $list.Success) { throw "Cloudflare gave an unexpected answer: $Text" }
    ConvertFrom-Json $list.Value
}
foreach ($tool in 'npx.cmd', 'gh') { if (-not (Get-Command $tool -ErrorAction SilentlyContinue)) { throw "Install $tool first." } }

Write-Host '1 of 5  Checking your Cloudflare sign-in.'
if ((& npx.cmd --yes wrangler@4 whoami | Out-String) -match 'not authenticated') {
    Write-Host '        Sign in or create a free account in the browser window that opens.'
    Invoke-Wrangler login
}

Write-Host '2 of 5  Creating the database.'
$databases = ConvertFrom-WranglerList (Invoke-Wrangler d1 list --json | Out-String)
$database = $databases | Where-Object { $_.name -eq $name } | Select-Object -First 1
if (-not $database) {
    Invoke-Wrangler d1 create $name | Out-Null
    $databases = ConvertFrom-WranglerList (Invoke-Wrangler d1 list --json | Out-String)
    $database = $databases | Where-Object { $_.name -eq $name } | Select-Object -First 1
}
if (-not $database.uuid) { throw 'Cloudflare did not return the database.' }
$config = @"
name = "$name"
main = "worker.js"
compatibility_date = "2026-10-01"
workers_dev = true

[observability]
enabled = false

[triggers]
crons = ["17 4 * * *"]

[[d1_databases]]
binding = "DB"
database_name = "$name"
database_id = "$($database.uuid)"
"@
[IO.File]::WriteAllText((Join-Path $PSScriptRoot 'wrangler.toml'), $config)
Invoke-Wrangler d1 execute $name --remote --yes --file schema.sql

Write-Host '3 of 5  Starting the collector.'
Write-Host '        A new account may ask for a workers.dev name. Any name works.'
$log = Join-Path $env:TEMP ('sdc-' + [guid]::NewGuid().ToString('N') + '.log')
$env:WRANGLER_OUTPUT_FILE_PATH = $log
try {
    # Not captured, so Cloudflare's tool can ask its questions here.
    & npx.cmd --yes wrangler@4 deploy
    if ($LASTEXITCODE -ne 0) { throw 'Cloudflare did not start the collector. Open Workers & Pages once at https://dash.cloudflare.com, then run this script again.' }
    $output = if (Test-Path -LiteralPath $log) { [IO.File]::ReadAllText($log) } else { '' }
}
finally {
    Remove-Item Env:WRANGLER_OUTPUT_FILE_PATH
    if (Test-Path -LiteralPath $log) { Remove-Item -LiteralPath $log }
}
$address = [regex]::Match($output, 'https://[a-z0-9.-]+\.workers\.dev').Value
if (-not $address) { $address = (Read-Host 'Paste the https address ending in workers.dev that is shown above').Trim().TrimEnd('/') }
if ($address -notmatch '^https://[a-z0-9.-]+\.workers\.dev$') { throw 'That is not a workers.dev address.' }

Write-Host '4 of 5  Setting the key for your private page.'
$key = $null
$secrets = ConvertFrom-WranglerList (Invoke-Wrangler secret list --format json | Out-String)
if ($NewKey -or -not ($secrets | Where-Object { $_.name -eq 'KEY_HASH' })) {
    $bytes = New-Object byte[] 32
    $random = [Security.Cryptography.RandomNumberGenerator]::Create()
    $random.GetBytes($bytes)
    $key = 'sdc-' + [Convert]::ToBase64String($bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_')
    # Cloudflare only gets a fingerprint of the key.
    $hash = [Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($key))
    $file = Join-Path $env:TEMP ('sdc-' + [guid]::NewGuid().ToString('N') + '.json')
    try {
        $fingerprint = -join ($hash | ForEach-Object { $_.ToString('x2') })
        [IO.File]::WriteAllText($file, (@{ KEY_HASH = $fingerprint } | ConvertTo-Json -Compress))
        Invoke-Wrangler secret bulk $file
    }
    finally { if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file } }
}

Write-Host '5 of 5  Telling the site where reports go.'
$content = [Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes("{`n  `"reports`": `"$address`"`n}`n"))
$old = (gh api "repos/$repo/contents/app.json?ref=gh-pages" | Out-String) | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or -not $old.sha) { throw 'Could not read the site on GitHub.' }
if (($old.content -replace '\s', '') -ne $content) {
    gh api --method PUT "repos/$repo/contents/app.json" -f message='Connect the report collector' -f content=$content -f sha=$($old.sha) -f branch=gh-pages `
        -f 'author[name]=whimsyman' -f 'author[email]=179402509+whimsyman@users.noreply.github.com' `
        -f 'committer[name]=whimsyman' -f 'committer[email]=179402509+whimsyman@users.noreply.github.com' --silent
    if ($LASTEXITCODE -ne 0) { throw 'Could not update the site on GitHub.' }
}

Write-Host ''
Write-Host 'Done. Your private page: https://sdc.justloofy.dev/private/'
if ($key) {
    Set-Clipboard -Value $key
    Write-Host 'Your key is below and on the clipboard. Save it in a password manager. It is not shown again.'
    Write-Host $key -ForegroundColor Green
}
