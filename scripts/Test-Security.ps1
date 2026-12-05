param([string]$AppUrl = 'https://localhost:8443', [string]$HttpUrl = 'http://localhost:8080', [switch]$CheckProxyMedia)
$ErrorActionPreference = 'Stop'
$projectRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$storageRoot = Join-Path $projectRoot 'storage'
$scratch = Join-Path $storageRoot ('security-live-' + [guid]::NewGuid().ToString('N'))
$null = New-Item -ItemType Directory -Path $scratch
$certificate = Join-Path $storageRoot 'https/socialmedia.pem'
$cookieFile = Join-Path $scratch 'cookies.txt'
$bodyFile = Join-Path $scratch 'response.txt'
$headerFile = Join-Path $scratch 'headers.txt'
$checks = [Collections.Generic.List[object]]::new()
$ownedMediaId=$null
function Request([string]$Path, [string]$Method = 'GET', [string[]]$Extra = @(), [bool]$Cookies = $true) {
    $target = if ($Path.StartsWith('http')) { $Path } else { $AppUrl + $Path }
    $curlArgs = @('--silent','--show-error','--cacert',$certificate,'--max-time','30','--request',$Method,
        '--output',$bodyFile,'--dump-header',$headerFile,'--write-out','%{http_code}')
    if ($Cookies) { $curlArgs += @('--cookie',$cookieFile,'--cookie-jar',$cookieFile) }
    $status = & curl.exe @curlArgs @Extra $target
    if ($LASTEXITCODE -ne 0) { throw 'TLS or transport verification failed; certificate checking was not disabled.' }
    return [pscustomobject]@{ Status=[int]$status; Headers=[IO.File]::ReadAllText($headerFile); Body=[IO.File]::ReadAllText($bodyFile) }
}
function Check([string]$Name, [bool]$Passed) {
    $checks.Add([pscustomobject]@{check=$Name;passed=$Passed})
    if (-not $Passed) { throw "Security assertion failed: $Name" }
}
try {
    $redirect = Request "$HttpUrl/explore" -Cookies $false
    Check 'HTTP redirects to HTTPS before serving the app or issuing cookies' ($redirect.Status -in 307,308 -and $redirect.Headers -match 'Location: https://localhost:8443/explore' -and $redirect.Headers -notmatch 'Set-Cookie:')
    $page = Request '/login' -Cookies $false
    Check 'HTTPS certificate and hostname validate' ($page.Status -eq 200)
    Check 'CSP blocks inline scripts, framing and plugin objects' ($page.Headers -match "script-src 'self'" -and $page.Headers -notmatch "script-src[^;]*'unsafe-inline'" -and $page.Headers -match "frame-ancestors 'none'" -and $page.Headers -match "object-src 'none'")
    Check 'nosniff and frame-denial headers are present' ($page.Headers -match 'X-Content-Type-Options: nosniff' -and $page.Headers -match 'X-Frame-Options: DENY')
    $anonymous = Request '/api/Admin/GetUserDetail' -Cookies $false
    Check 'Anonymous admin API request is rejected' ($anonymous.Status -eq 401)
    $direct = Request '/tables' -Cookies $false
    Check 'Anonymous direct admin page navigates to login' ($direct.Status -eq 302 -and $direct.Headers -match 'Location: /login')
    $null = Request '/api/Account/session'
    $xsrf = (Get-Content $cookieFile | Where-Object {$_ -notmatch '^#' -and $_ -match '\tXSRF-TOKEN\t'} | Select-Object -Last 1).Split("`t")[-1]
    Check 'CSRF bootstrap issues a token' (-not [string]::IsNullOrEmpty($xsrf))
    $identifier=$env:SECURITY_TEST_IDENTIFIER; $password=$env:SECURITY_TEST_PASSWORD
    if (-not $identifier -or -not $password) {
        $row = Get-Content (Join-Path $projectRoot 'TEST_ACCOUNTS.local.md') | Where-Object {$_ -match '^\| Ava Martin \|'} | Select-Object -First 1
        $cells=$row.Split('|') | ForEach-Object {$_.Trim()}; $identifier=$cells[2]; $password=$cells[3]
    }
    $loginFile=Join-Path $scratch 'login.txt'
    [IO.File]::WriteAllText($loginFile,('Identifier='+[uri]::EscapeDataString($identifier)+'&Password='+[uri]::EscapeDataString($password)+'&Website='),[Text.UTF8Encoding]::new($false))
    $csrfArgs=@('-H',"X-XSRF-TOKEN: $xsrf",'-H',"Origin: $AppUrl")
    $login=Request '/api/Account/login' 'POST' ($csrfArgs + @('-H','Content-Type: application/x-www-form-urlencoded','--data-binary',"@$loginFile"))
    Check 'Local test login succeeds on HTTPS' ($login.Status -eq 200)
    Check 'Session cookie is Secure, HttpOnly and SameSite Strict' ($login.Headers -match '(?im)^Set-Cookie: sb_session=.*secure.*samesite=strict.*httponly')
    $admin=Request '/api/Admin/GetUserDetail'
    Check 'Ordinary member cannot read admin API data' ($admin.Status -eq 403)
    foreach ($path in @('/tables','/maps','/calendar')) { $result=Request $path; Check "Ordinary member cannot open $path directly" ($result.Status -eq 403) }
    $missing=Request '/api/Account/me/password' 'PUT' @('-H','Content-Type: application/json','--data','{}')
    Check 'Cookie-authenticated write without CSRF token is rejected' ($missing.Status -eq 403)
    $forged=Request '/api/Account/me/password' 'PUT' @('-H','Authorization: Bearer forged-token','-H','Content-Type: application/json','--data','{}')
    Check 'Forged Bearer header cannot reuse a cookie to bypass CSRF' ($forged.Status -eq 401)
    $foreign=Request '/api/Account/me/password' 'PUT' @('-H','Origin: https://attacker.example','-H',"X-XSRF-TOKEN: $xsrf",'-H','Content-Type: application/json','--data','{}')
    Check 'Cross-site write is rejected even with a matching CSRF token' ($foreign.Status -eq 403)
    $cors=Request '/api/Account/me/settings' 'OPTIONS' @('-H','Origin: https://attacker.example','-H','Access-Control-Request-Method: PUT','-H','Access-Control-Request-Headers: content-type,x-xsrf-token') $false
    Check 'Foreign origin receives no CORS access grant' ($cors.Headers -notmatch 'Access-Control-Allow-Origin:')
    $badFile=Join-Path $scratch 'spoofed.png'; [IO.File]::WriteAllText($badFile,"<html><script>alert('audit')</script></html>")
    $upload=Request '/api/Media' 'POST' ($csrfArgs + @('-F',"file=@$badFile;type=image/png"))
    Check 'Private media upload rejects HTML disguised as PNG' ($upload.Status -eq 400)
    $post=Request '/api/Post' 'POST' ($csrfArgs + @('-F',"ImageFile=@$badFile;type=image/png"))
    Check 'Public post upload rejects HTML disguised as PNG' ($post.Status -eq 400)
    $private=Request '/api/PublicMedia/private-attachments/nonexistent.png'
    Check 'Public media route cannot read private attachments' ($private.Status -eq 404)
    $account=Request '/api/Account/me/settings'
    Check 'Authenticated API responses prohibit shared caching' ($account.Headers -match 'Cache-Control: private, no-store')
    if($CheckProxyMedia){
        $waveFile=Join-Path $scratch 'nginx-wave-fixture.wav'
        $wave=[byte[]](82,73,70,70,36,0,0,0,87,65,86,69,102,109,116,32,16,0,0,0,1,0,1,0,64,31,0,0,128,62,0,0,2,0,16,0,100,97,116,97,0,0,0,0)
        [IO.File]::WriteAllBytes($waveFile,$wave)
        $created=Request '/api/Media' 'POST' ($csrfArgs + @('-F',"file=@$waveFile;type=audio/wav"))
        $asset=if($created.Status -eq 200){$created.Body | ConvertFrom-Json}else{$null}
        Check 'Synthetic media upload passes through the proxy' ($created.Status -eq 200 -and $asset.type -eq 'audio' -and $asset.name -eq 'nginx-wave-fixture.wav')
        $ownedMediaId=[guid]::Parse($asset.id).ToString()
        $range=Request "/api/Media/$ownedMediaId" 'GET' @('-H','Range: bytes=0-3')
        Check 'Private media preserves byte ranges and no-store through the proxy' ($range.Status -eq 206 -and $range.Body -eq 'RIFF' -and $range.Headers -match 'Cache-Control: private, no-store')
        $deleted=Request "/api/Media/$ownedMediaId" 'DELETE' $csrfArgs
        Check 'The unused synthetic media fixture is removed' ($deleted.Status -eq 204)
        $ownedMediaId=$null
    }
    $invalidFile=Join-Path $scratch 'invalid-ai.json'; [IO.File]::WriteAllText($invalidFile,'{"prompt":""}')
    $last=$null
    foreach ($attempt in 1..7) { $last=Request '/api/GenAi/generate-text' 'POST' ($csrfArgs + @('-H','Content-Type: application/json','--data-binary',"@$invalidFile")) }
    Check 'AI rate limit rejects repeated requests without calling a model' ($last.Status -eq 429)
    [pscustomobject]@{target=$AppUrl;passed=$checks.Count;checks=$checks} | ConvertTo-Json -Depth 5
} finally {
    if($ownedMediaId){$null=Request "/api/Media/$ownedMediaId" 'DELETE' $csrfArgs}
    $resolved=[IO.Path]::GetFullPath($scratch)
    if ($resolved.StartsWith($storageRoot + [IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)) { Remove-Item -LiteralPath $resolved -Recurse -Force }
}
