$ErrorActionPreference = 'Stop'
if (!$env:ANIMASTORY_TOKEN -or !$env:ANIMASTORY_URL) { throw 'Set ANIMASTORY_URL and ANIMASTORY_TOKEN.' }
$auth = @{ Authorization = 'Bearer ' + $env:ANIMASTORY_TOKEN }
$project = 'media-smoke-' + [Guid]::NewGuid().ToString('N')
$data = [byte[]]::new(1200000)
[System.Security.Cryptography.RandomNumberGenerator]::Fill($data)
$hash = [Convert]::ToHexStringLower([System.Security.Cryptography.SHA256]::HashData($data))
$url = $env:ANIMASTORY_URL.TrimEnd('/') + "/api/projects/$project/media/$hash"

function SendChunk($offset, $body, $uri = $url) {
    $headers = $auth.Clone()
    $headers['Upload-Offset'] = "$offset"
    $headers['Upload-Length'] = "$($data.Length)"
    Invoke-WebRequest -Method Patch -Uri $uri -Headers $headers -ContentType 'application/offset+octet-stream' `
        -Body $body -SkipHttpErrorCheck
}

$denied = Invoke-WebRequest -Method Head -Uri $url -SkipHttpErrorCheck
if ($denied.StatusCode -ne 401) { throw 'Anonymous media access was accepted.' }
$first = SendChunk 0 ([byte[]]$data[0..599999])
$head = Invoke-WebRequest -Method Head -Uri $url -Headers $auth
if ($first.StatusCode -ne 204 -or $head.Headers['Upload-Offset'][0] -ne '600000' -or
    $head.Headers['Upload-Complete'][0] -ne '0') { throw 'Partial upload offset was lost.' }
$before = Invoke-WebRequest -Uri $url -Headers $auth -SkipHttpErrorCheck
if ($before.StatusCode -ne 404) { throw 'Partial upload was published.' }
$conflict = SendChunk 0 ([byte[]]$data[0..15])
if ($conflict.StatusCode -ne 409 -or $conflict.Headers['Upload-Offset'][0] -ne '600000') { throw 'Stale offset was not rejected.' }
$last = SendChunk 600000 ([byte[]]$data[600000..1199999])
if ($last.StatusCode -ne 204 -or $last.Headers['Upload-Complete'][0] -ne '1') { throw 'Upload did not complete.' }

$rangeHeaders = $auth.Clone()
$rangeHeaders['Range'] = 'bytes=543210-654321'
$range = Invoke-WebRequest -Uri $url -Headers $rangeHeaders
if ($range.StatusCode -ne 206 -or $range.Headers['Content-Range'][0] -ne 'bytes 543210-654321/1200000' -or
    [Convert]::ToBase64String($range.Content) -ne [Convert]::ToBase64String([byte[]]$data[543210..654321])) {
    throw 'The downloaded range differs from the original.'
}

$wrong = $url.Substring(0, $url.Length - 64) + ('0' * 64)
$null = SendChunk 0 ([byte[]]$data[0..599999]) $wrong
$rejected = SendChunk 600000 ([byte[]]$data[600000..1199999]) $wrong
if ($rejected.StatusCode -ne 422 -or $rejected.Headers['Upload-Offset'][0] -ne '0') { throw 'An invalid digest was accepted.' }
'Verified authorized media access, resumable upload, SHA-256 validation, and byte-range downloads.'
