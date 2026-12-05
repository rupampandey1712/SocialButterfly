param([string]$AppUrl='https://localhost:8443', [switch]$ExerciseRateLimit)
$ErrorActionPreference='Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$storage=Join-Path $root 'storage'
$scratch=Join-Path $storage ('nginx-check-'+[guid]::NewGuid().ToString('N'))
$null=New-Item -ItemType Directory -Path $scratch
$certificate=Join-Path $storage 'https/socialmedia.pem'
$headers=Join-Path $scratch 'headers.txt'; $body=Join-Path $scratch 'body.txt'
$checks=[Collections.Generic.List[object]]::new()
function Request([string]$Path,[string[]]$Extra=@()){
    $status=& curl.exe --silent --show-error --cacert $certificate --max-time 30 --dump-header $headers --output $body --write-out '%{http_code}' @Extra "$AppUrl$Path"
    if($LASTEXITCODE -ne 0){throw 'TLS or network verification failed.'}
    return [pscustomobject]@{Status=[int]$status;Headers=[IO.File]::ReadAllText($headers);Body=[IO.File]::ReadAllText($body)}
}
function Check([string]$Name,[bool]$Passed){
    $checks.Add([pscustomobject]@{check=$Name;passed=$Passed})
    if(-not $Passed){throw "Nginx assertion failed: $Name"}
}
try{
    $page=Request '/login'
    Check 'Nginx accepts validated HTTPS and forwards the page' ($page.Status -eq 200 -and $page.Headers -match '(?im)^Server: nginx\s*$')
    Check 'Security headers occur once across proxy and application' ([regex]::Matches($page.Headers,'(?im)^Content-Security-Policy:').Count -eq 1 -and [regex]::Matches($page.Headers,'(?im)^X-Content-Type-Options:').Count -eq 1)
    $asset=[regex]::Match($page.Body,'src="([^"]+\.js)"').Groups[1].Value
    Check 'HTML points to a compiled JavaScript asset' ($asset.StartsWith('/assets/'))
    $static=Request $asset
    Check 'Static assets are served directly by Nginx' ($static.Status -eq 200 -and $static.Headers -match 'application/javascript' -and $static.Headers -notmatch '(?im)^Set-Cookie:')
    Check 'Fingerprinted assets have immutable public caching' ($static.Headers -match 'Cache-Control: public, max-age=31536000, immutable')
    $compressed=Request $asset @('-H','Accept-Encoding: gzip')
    Check 'Nginx compresses JavaScript and varies on encoding' ($compressed.Headers -match 'Content-Encoding: gzip' -and $compressed.Headers -match 'Vary: Accept-Encoding')
    $missing=Request '/assets/nonexistent-security-fixture.js'
    Check 'Missing static assets return an uncached 404' ($missing.Status -eq 404 -and $missing.Headers -match 'Cache-Control: private, no-store')
    $spoofed=Request '/api/Account/session' @('-H','X-Forwarded-Proto: http','-H','X-Forwarded-For: 198.51.100.27','-H','X-Forwarded-Host: attacker.example','-H','Forwarded: proto=http;host=attacker.example')
    Check 'Client-supplied proxy headers cannot downgrade HTTPS or alter routing' ($spoofed.Status -eq 200 -and $spoofed.Headers -notmatch '(?im)^Location:' -and $spoofed.Headers -match '(?im)^Set-Cookie: XSRF-TOKEN=.*secure')
    $badHost=Request '/login' @('-H','Host: attacker.example')
    Check 'An unrecognized Host cannot reach the application' ($badHost.Status -eq 400)
    # Reject from declared length before reading a large body or reaching application auth.
    $oversized=Request '/api/Media' @('--request','POST','-H','Content-Length: 90000000','-H','Expect: 100-continue','--data-binary','x')
    Check 'Oversized requests are rejected at the edge with a private JSON error' ($oversized.Status -eq 413 -and $oversized.Headers -match 'Content-Type: application/problem\+json' -and $oversized.Headers -match 'Cache-Control: private, no-store' -and $oversized.Body -match 'This upload is too large')
    $rateSummary=$null
    if($ExerciseRateLimit){
        $config=Join-Path $scratch 'burst.conf'
        $lines=[Collections.Generic.List[string]]::new()
        $lines.Add('parallel'); $lines.Add('parallel-max = 20'); $lines.Add('silent'); $lines.Add('show-error')
        $ca=$certificate.Replace('\','/')
        foreach($number in 1..220){
            $lines.Add('url = "'+$AppUrl+$asset+'"'); $lines.Add('head'); $lines.Add('cacert = "'+$ca+'"')
            $lines.Add('output = "NUL"'); $lines.Add('write-out = "%{http_code}\n"')
            $lines.Add('dump-header = "'+(Join-Path $scratch ("rate-$number.headers")).Replace('\','/')+'"')
            $lines.Add('header = "X-Forwarded-For: 198.51.100.'+$number+'"')
            if($number -lt 220){$lines.Add('next')}
        }
        [IO.File]::WriteAllLines($config,$lines,[Text.UTF8Encoding]::new($false))
        $statuses=@(& curl.exe --config $config)
        if($LASTEXITCODE -ne 0){throw 'The bounded static-asset rate test encountered a transport error.'}
        $accepted=@($statuses | Where-Object {$_ -eq '200'}).Count
        $limited=@($statuses | Where-Object {$_ -eq '429'}).Count
        Check 'IP-based edge limits reject a burst despite rotating forged X-Forwarded-For values' ($accepted -gt 0 -and $limited -gt 0 -and ($accepted+$limited) -eq 220)
        $limitedHeaders=foreach($number in 1..220){
            $rateHeaders=Join-Path $scratch ("rate-$number.headers")
            if([IO.File]::Exists($rateHeaders)){
                $text=[IO.File]::ReadAllText($rateHeaders)
                if($text -match 'HTTP/[^ ]+ 429'){ $text; break }
            }
        }
        Check 'Edge rate errors are private JSON with a retry interval' ($limitedHeaders -match 'Content-Type: application/problem\+json' -and $limitedHeaders -match 'Retry-After: 5' -and $limitedHeaders -match 'Cache-Control: private, no-store')
        $rateSummary=[pscustomobject]@{requests=220;accepted=$accepted;limited=$limited}
    }
    [pscustomobject]@{target=$AppUrl;passed=$checks.Count;checks=$checks;rateTest=$rateSummary} | ConvertTo-Json -Depth 5
}finally{
    $resolved=[IO.Path]::GetFullPath($scratch)
    if($resolved.StartsWith($storage+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase)){Remove-Item -LiteralPath $resolved -Recurse -Force}
}
