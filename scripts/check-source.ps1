$ErrorActionPreference = 'Stop'
Push-Location (Join-Path $PSScriptRoot '..')
try {
    $paths = @(git -c core.quotepath=false ls-files)
    if ($LASTEXITCODE -ne 0 -or !$paths) { throw 'Git inventory failed' }
    foreach ($path in $paths) {
        if ($path -match '(?i)\.(?:camhistory(?:\.lock)?|camtransfer)$') { throw "Shared history in source: $path" }
        if ($path -match '(?i)(^|/)(auth\.json|\.env(?:\..+)?|\.codex|sessions|settings\.json)(/|$)|\.(pfx|pem|db|sqlite|log|bak)$') { throw "Sensitive filename: $path" }
        if ($path -notmatch '\.(?:ico|png|ttf)$' -and (Select-String -LiteralPath $path -Quiet -CaseSensitive -Pattern '-----BEGIN (?:RSA |EC |OPENSSH )?PRIVATE KEY-----|(?:gh[pousr]_|github_pat_|sk-(?:proj-)?)[A-Za-z0-9_-]{24,}|eyJ[A-Za-z0-9_-]{12,}\.eyJ[A-Za-z0-9_-]{12,}')) { throw "Credential-like text: $path" }
    }
    git diff --cached --check
    if ($LASTEXITCODE) { throw 'Staged diff check failed' }
    Write-Output "Source scan passed ($($paths.Count) files)"
} finally { Pop-Location }
