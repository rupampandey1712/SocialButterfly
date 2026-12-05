param([switch]$Trust)
$ErrorActionPreference = 'Stop'
$root=[IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$tls=Join-Path $root 'storage/https'
$null=New-Item -ItemType Directory -Path $tls -Force
$certArgs=@('dev-certs','https','--export-path',(Join-Path $tls 'socialmedia.pem'),'--format','Pem','--no-password')
if($Trust){$certArgs+='--trust'}
& dotnet @certArgs
if($LASTEXITCODE -ne 0){throw 'Could not prepare the localhost HTTPS certificate.'}
$envPath=Join-Path $root '.env'
if(-not(Test-Path -LiteralPath $envPath)){Copy-Item -LiteralPath (Join-Path $root '.env.example') -Destination $envPath}
$config=[IO.File]::ReadAllText($envPath)
$match=[regex]::Match($config,'(?m)^JWT_SECRET=(.*)$')
if(-not $match.Success -or $match.Groups[1].Value.Trim().Length -lt 32 -or $match.Groups[1].Value.Trim() -eq 'JWTRefreshTokenHIGHsecuredPasswordVVVp1OH7Xzyr'){
    $bytes=New-Object byte[] 48; $rng=[Security.Cryptography.RandomNumberGenerator]::Create(); $rng.GetBytes($bytes); $rng.Dispose()
    $line='JWT_SECRET='+[Convert]::ToBase64String($bytes)
    if($match.Success){$config=[regex]::Replace($config,'(?m)^JWT_SECRET=.*$',$line)}else{$config+=[Environment]::NewLine+$line+[Environment]::NewLine}
    [IO.File]::WriteAllText($envPath,$config,[Text.UTF8Encoding]::new($false))
}
Write-Output 'Local HTTPS files and private JWT signing configuration are ready. Keep storage/https and .env private.'
if(-not $Trust){Write-Output 'For browser trust, run this script with -Trust and approve the Windows certificate prompt.'}
