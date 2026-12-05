param([string]$AppUrl = 'https://localhost:8443', [string]$InboxUrl = 'http://localhost:5080')
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
$mailRun = [guid]::NewGuid().ToString('N').Substring(0, 10)
$mailTarget = "verify.$mailRun@socialbutterfly.test"
$mailPassword = 'Mail-Test-' + [guid]::NewGuid().ToString('N')
$mailHandler = [Net.Http.HttpClientHandler]::new()
$mailHandler.CookieContainer = [Net.CookieContainer]::new()
$mailClient = [Net.Http.HttpClient]::new($mailHandler)
$mailClient.Timeout = [TimeSpan]::FromSeconds(20)
$mailClient.DefaultRequestHeaders.Add('Origin', $AppUrl)
$mailClient.DefaultRequestHeaders.UserAgent.ParseAdd('SocialButterfly-Email-Test/1.0')

function Assert-Status($response, $expected, $step) {
    if ([int]$response.StatusCode -ne $expected) { throw "$step returned HTTP $([int]$response.StatusCode), expected $expected" }
}
function Post-Json($path, $value) {
    $body = [Net.Http.StringContent]::new(($value | ConvertTo-Json), [Text.Encoding]::UTF8, 'application/json')
    try { return $mailClient.PostAsync("$AppUrl$path", $body).GetAwaiter().GetResult() } finally { $body.Dispose() }
}
function Post-Form($path, $value) {
    $encoded = ($value.GetEnumerator() | ForEach-Object { [uri]::EscapeDataString($_.Key) + '=' + [uri]::EscapeDataString([string]$_.Value) }) -join '&'
    $body = [Net.Http.StringContent]::new($encoded, [Text.Encoding]::UTF8, 'application/x-www-form-urlencoded')
    try { return $mailClient.PostAsync("$AppUrl$path", $body).GetAwaiter().GetResult() } finally { $body.Dispose() }
}
try {
    $bootstrap = $mailClient.GetAsync("$AppUrl/api/Account/session").GetAwaiter().GetResult()
    Assert-Status $bootstrap 200 'Session bootstrap'
    $xsrf = ($mailHandler.CookieContainer.GetCookies([uri]$AppUrl) | Where-Object Name -eq 'XSRF-TOKEN').Value
    $mailClient.DefaultRequestHeaders.Add('X-XSRF-TOKEN', $xsrf)
    $registered = Post-Form '/api/Account/register' @{ Name = 'Email confirmation test'; Username = "mail.$mailRun"; Email = $mailTarget; Password = $mailPassword; Dob = '2000-01-01'; Website = '' }
    Assert-Status $registered 200 'Registration'
    $registration = $registered.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
    if ($registration.verification.devCode) { throw 'Registration exposed the confirmation code.' }
    $beforeLogin = Post-Form '/api/Account/login' @{ Identifier = $mailTarget; Password = $mailPassword; Website = '' }
    Assert-Status $beforeLogin 403 'Sign-in before confirmation'
    $gate = $beforeLogin.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
    if ($gate.code -ne 'email_confirmation_required') { throw 'Expected an email confirmation challenge.' }
    $protectedBefore = $mailClient.GetAsync("$AppUrl/api/Account/me/settings").GetAwaiter().GetResult()
    Assert-Status $protectedBefore 401 'Protected account before confirmation'

    $received = $null
    for ($attempt = 0; $attempt -lt 30; $attempt++) {
        $inbox = Invoke-RestMethod "$InboxUrl/api/Messages?searchTerms=$([uri]::EscapeDataString($mailTarget))&pageSize=20" -TimeoutSec 10
        $received = @($inbox.results) | Select-Object -First 1
        if ($received) { break }
        Start-Sleep -Seconds 1
    }
    if (-not $received) { throw 'No confirmation email arrived in smtp4dev.' }
    $plain = Invoke-RestMethod "$InboxUrl/api/Messages/$($received.id)/plaintext" -TimeoutSec 10
    $codeMatch = [regex]::Match([string]$plain, 'confirmation code is:\s*(\d{6})')
    if (-not $codeMatch.Success) { throw 'The captured email had no confirmation code.' }
    $code = $codeMatch.Groups[1].Value
    $wrongCode = if ($code -eq '000000') { '111111' } else { '000000' }
    $wrong = Post-Json '/api/Account/code/confirm' @{ target = $mailTarget; purpose = 'Verify'; code = $wrongCode }
    Assert-Status $wrong 401 'Wrong confirmation code'
    $confirmed = Post-Json '/api/Account/code/confirm' @{ target = $mailTarget; purpose = 'Verify'; code = $code }
    Assert-Status $confirmed 200 'Mailed confirmation code'
    $replayed = Post-Json '/api/Account/code/confirm' @{ target = $mailTarget; purpose = 'Verify'; code = $code }
    Assert-Status $replayed 400 'Already-used code'
    $afterLogin = Post-Form '/api/Account/login' @{ Identifier = $mailTarget; Password = $mailPassword; Website = '' }
    Assert-Status $afterLogin 200 'Sign-in after confirmation'
    $settingsResponse = $mailClient.GetAsync("$AppUrl/api/Account/me/settings").GetAwaiter().GetResult()
    Assert-Status $settingsResponse 200 'Protected account after confirmation'
    $settings = $settingsResponse.Content.ReadAsStringAsync().GetAwaiter().GetResult() | ConvertFrom-Json
    if (-not $settings.emailConfirmed) { throw 'Email confirmation was not persisted.' }
    [pscustomobject]@{ Registration = 200; BeforeConfirmation = 403; ProtectedBefore = 401; CapturedEmail = $true; WrongCode = 401; Confirmation = 200; Replay = 400; AfterConfirmation = 200; ProtectedAfter = 200; EmailConfirmed = $true } | ConvertTo-Json
} finally { $mailClient.Dispose(); $mailHandler.Dispose() }
