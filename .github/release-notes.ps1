param([Parameter(Mandatory)][version]$Version)
$ErrorActionPreference = 'Stop'
# The release body also reaches older Skimmer clients as plain text.
$text = (Get-Content CHANGELOG.md -Raw).Replace("`r","").Trim()
$sections = $text -split '(?m)^## (?:Русский|English)\n'
if ($sections.Count -ne 3) { throw 'Expected Russian and English changelogs' }
$previous = $null
$notes = foreach ($i in 1,2) {
    $entries = $sections[$i].Trim() -split '(?m)^### '
    $versions = @()
    if ($i -eq 1) { 'Русский' } else { 'English' }
    foreach ($entry in $entries[1..($entries.Length-1)]) {
        $number, $body = $entry.Trim() -split "`n",2
        if (!$body -or ($versions.Count -and [version]$number -ge $versions[-1])) {
            throw "Missing notes or invalid order at $number"
        }
        $versions += [version]$number
        $body = $body.Trim().Replace('`','')
        if ($body.StartsWith('- ')) { "v$number`n`n$body" } else { "v$number — $body" }
    }
    if ($versions[0] -ne $Version -or $versions[-1] -ne [version]'0.1.0' -or
        ($previous -and $previous -ne ($versions -join ','))) {
        throw 'Check changelog version, ordering and translations'
    }
    $previous = $versions -join ','
}
$result = $notes -join "`n`n"
if ($Version -le [version]'0.9.0' -and $result.ReplaceLineEndings("`r`n").Length -gt 4000) {
    throw 'The 0.8.0 dialog would truncate this release history'
}
$result | Set-Content release-notes.txt -Encoding utf8NoBOM
