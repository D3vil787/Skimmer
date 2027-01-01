param([Parameter(Mandatory)][string]$Exe)
$ErrorActionPreference = 'Stop'
$dir = New-Item -ItemType Directory -Path (Join-Path $PWD "smoke-$([guid]::NewGuid())")
$proc = $null
$locked = $null
try {
    Copy-Item $Exe "$dir/Skimmer.exe"
    $photos = New-Item -ItemType Directory -Path "$dir/Photos"
    Add-Type -AssemblyName System.Drawing
    $image = [Drawing.Bitmap]::new(80, 60)
    try { $image.Save("$photos/test.png", [Drawing.Imaging.ImageFormat]::Png) }
    finally { $image.Dispose() }
    '{"AutoUpdateCheck":false,"BackgroundIndexing":false}' | Set-Content "$dir/Skimmer.settings.json"
    $start = [Diagnostics.ProcessStartInfo]::new("$dir/Skimmer.exe")
    $start.UseShellExecute = $false
    $start.ArgumentList.Add($photos.FullName)
    # Skimmer uses the user profile if launched from TEMP. Keep the smoke test isolated.
    $temp = New-Item -ItemType Directory -Path "$dir/tmp"
    $start.Environment['TEMP'] = $temp.FullName
    $start.Environment['TMP'] = $temp.FullName
    # Hold an exclusive lock through the first decode, then release it without
    # modifying the file. A persistent failure marker would leave the cache empty.
    $locked = [IO.File]::Open("$photos/test.png", 'Open', 'Read', 'None')
    $proc = [Diagnostics.Process]::Start($start)
    $deadline = [DateTime]::UtcNow.AddSeconds(45)
    do {
        Start-Sleep -Milliseconds 250
        $proc.Refresh()
        if ($proc.HasExited) { throw "Unexpected exit: $($proc.ExitCode)" }
        if (Test-Path "$dir/Skimmer.log") { throw (Get-Content "$dir/Skimmer.log" -Raw) }
        $data = Get-ChildItem "$dir/SkimmerCache/*.dat" -ErrorAction SilentlyContinue
        if ($locked -and $data) {
            Start-Sleep -Milliseconds 500
            $locked.Dispose()
            $locked = $null
        }
        $ready = $data | Where-Object Length -gt 0
    } until (($ready -and $proc.MainWindowHandle -ne 0) -or [DateTime]::UtcNow -gt $deadline)
    if (!$ready) { throw 'Missing initial thumbnail' }
    $before = $ready.Length
    Copy-Item "$photos/test.png" "$photos/next.png"
    $deadline = [DateTime]::UtcNow.AddSeconds(30)
    do {
        Start-Sleep -Milliseconds 250
        $ready.Refresh()
        if ($proc.HasExited) { throw 'Unexpected exit during live update' }
    } until ($ready.Length -gt $before -or [DateTime]::UtcNow -gt $deadline)
    if ($ready.Length -le $before) { throw 'No thumbnail after adding a photo to the open folder' }
    if (!$proc.CloseMainWindow() -or !$proc.WaitForExit(10000) -or $proc.ExitCode -ne 0) {
        throw 'Standalone startup, thumbnail generation or shutdown failed'
    }
    Write-Host 'Standalone EXE recovered after a read lock, indexed a new image and exited successfully.'
} finally {
    if ($locked) { $locked.Dispose() }
    if ($proc -and !$proc.HasExited) { $proc.Kill(); $proc.WaitForExit() }
    Remove-Item -LiteralPath $dir.FullName -Recurse -Force
}
