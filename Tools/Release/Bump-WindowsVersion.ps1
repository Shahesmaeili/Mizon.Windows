[CmdletBinding(SupportsShouldProcess)]
param(
    [ValidateSet('Major', 'Minor', 'Patch')]
    [string] $Part = 'Patch'
)

$manifest = Join-Path $PSScriptRoot '../../Package.appxmanifest'
$text = [IO.File]::ReadAllText($manifest)
$identityVersion = [regex] '(<Identity\s[^>]*\bVersion=")(?<version>\d+(?:\.\d+){3})(")'
$found = $identityVersion.Matches($text)
if ($found.Count -ne 1) {
    throw 'Expected one package identity version in Package.appxmanifest.'
}

$current = [version] $found[0].Groups['version'].Value
$next = switch ($Part) {
    'Major' { [version]::new($current.Major + 1, 0, 0, 0) }
    'Minor' { [version]::new($current.Major, $current.Minor + 1, 0, 0) }
    'Patch' { [version]::new($current.Major, $current.Minor, $current.Build + 1, 0) }
}
if ($next.Major -gt 65535 -or $next.Minor -gt 65535 -or $next.Build -gt 65535) {
    throw 'MSIX version components must not exceed 65535.'
}

if ($PSCmdlet.ShouldProcess($manifest, "Raise the Windows package version from $current to $next")) {
    $version = $found[0].Groups['version']
    $updated = $text.Remove($version.Index, $version.Length).Insert($version.Index, $next.ToString())
    [IO.File]::WriteAllText($manifest, $updated)
    Write-Output $next.ToString()
}
